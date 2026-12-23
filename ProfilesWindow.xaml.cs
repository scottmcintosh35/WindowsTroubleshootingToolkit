using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace WindowsTroubleshootingToolkit;

public partial class MainWindow
{
    internal static bool Eligible(Tool t)=>t.Inputs.Count==0 && !t.OpenWindow &&
        (t.AddedIn=="1.6" || t.Command is "sfc /scannow" or "DISM /Online /Cleanup-Image /RestoreHealth" or
            "toolkit:guided-repair" or "toolkit:restore-show" or "toolkit:restore-new" or "toolkit:license-state" or
            "toolkit:top-ram" or "toolkit:top-cpu" or "toolkit:top-io" or "toolkit:boot-times" or "toolkit:thermal"
            or "toolkit:net-rate" or "toolkit:net-stats" or "toolkit:storage-health" or "toolkit:bitlocker-state"
            or "toolkit:recent-errors" or "toolkit:ticket-summary" or "toolkit:usb-info" or "toolkit:service-tag");

    private async void ProfilesClick(object sender,RoutedEventArgs e)
    {
        if(_batch || _running || !Cards.IsEnabled){Warn("Please finish the current operation first.");return;}
        var available=_tools.Where(t=>Eligible(t) && _builtIns.Contains(JsonSerializer.Serialize(t)) &&
            (!_prefs.Data.Standard || (!t.NeedsAdmin && !t.Confirm))).DistinctBy(t=>t.Id).ToList();
        var dlg=new ProfilesWindow(_prefs,available,PreviewOnly.IsChecked==true){Owner=this};
        if(dlg.ShowDialog()!=true)return;
        await RunProfile(dlg.Choice);
    }

    internal async Task RunProfile(IReadOnlyList<Tool> jobs)
    {
        if(_running||_batch||jobs.Count==0)return;
        if(jobs.Any(t=>!Eligible(t)||!_tools.Contains(t)||!_builtIns.Contains(JsonSerializer.Serialize(t))||
            (_prefs.Data.Standard && (t.NeedsAdmin || t.Confirm)))){Warn("This profile needs review. Choose the available built-in tools again.");return;}
        bool preview=PreviewOnly.IsChecked==true;
        if(!preview && jobs.Any(t=>t.NeedsAdmin) && !_admin){Warn("Restart as Admin before running this profile.");return;}
        if(!preview && MessageBox.Show(this,"Run these local steps in order?\n\n"+string.Join("\n",jobs.Select(t=>t.Label))+
            "\n\nYou will be prompted separately for changes. A cancellation or failure stops the sequence.",
            "Review profile",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await ProfileCore(jobs,preview,()=>Task.Run(()=>Health.CaptureAsync(default)),RunSelectedAsync,Close);
    }

    private async Task ProfileCore(IReadOnlyList<Tool> jobs,bool preview,Func<Task<HealthReport>> capture,Func<Task> run,Action finish)
    {
        _stopRequested=false;
        _restartRequired=false;
        _batch=true;
        HideFields();
        PreviewOnly.IsEnabled=ModeButton.IsEnabled=false;
        var log=new StringBuilder();
        try
        {
            if(!preview)
            {
                SetRunning(true);StopButton.IsEnabled=false;
                SetStatus("Reading baseline", "#87D3FF");
                var before=await capture();
                log.AppendLine("BEFORE").AppendLine(Ticket(before,"",false)).AppendLine("STEPS");
                SetRunning(false);
            }
            foreach(var t in jobs)
            {
                if(_closeAfterStop || _stopRequested)return;
                _selected=t;
                await run();
                log.AppendLine($"{t.Label}   /   {_last}");
                if(_closeAfterStop)return;
                if(!preview && _last!="Exit 0")break;
            }
            if(!preview)
            {
                SetRunning(true);StopButton.IsEnabled=false;
                SetStatus("Reading results","#87D3FF");
                var after=await capture();
                log.AppendLine().AppendLine("AFTER").AppendLine(Ticket(after,"",false));
                _comparison=log.ToString();
                Append(_comparison);
                SetStatus(WithRestart("Profile ended"),"#87D3FF");
            }
        }
        catch(Exception ex){Append("Profile stopped. "+ex.Message);if(!preview)_comparison=log.AppendLine("Incomplete").ToString();}
        finally
        {
            HideFields();SetRunning(false);
            _batch=false;
            PreviewOnly.IsEnabled=ModeButton.IsEnabled=true;
            if(_closeAfterStop)FinishClose(finish);
        }
    }
}

public partial class ProfilesWindow : Window
{
    private readonly Preferences _prefs;
    private readonly List<Tool> _available;
    internal List<Tool> Choice {get;}=[];
    internal ProfilesWindow(Preferences prefs,List<Tool> available,bool preview)
    {
        InitializeComponent();
        _prefs=prefs;
        _available=available;
        Start.Content=preview?"Preview steps":"Review and run";
        foreach(var t in available)
        {
            var button=new Button {Content="+  "+t.Label+(t.NeedsAdmin?"   ·   Admin":""),ToolTip=t.Description,
                HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,4,5),FontSize=13};
            button.Click+=(_,_)=>{if(!Choice.Contains(t)){Choice.Add(t);RefreshSteps();}};
            CatalogList.Children.Add(button);
        }
        SavedList();
        RefreshSteps();
    }

    private void SavedList()
    {
        Saved.Children.Clear();
        foreach(var (name,ids) in _prefs.Data.Profiles)
        {
            var button=new Button{Content=name,Margin=new Thickness(0,0,6,5)};
            button.Click+=(_,_)=>{
                var selected=ids.Select(id=>_available.Find(t=>t.Id==id)).ToList();
                if(selected.Any(t=>t==null)){MessageBox.Show(this,"Some steps are missing or hidden. Check Technician view and the catalog.");return;}
                Choice.Clear(); Choice.AddRange(selected.OfType<Tool>()); ProfileName.Text=name;RefreshSteps();
            };
            Saved.Children.Add(button);
        }
    }

    private void RefreshSteps()
    {
        Steps.Children.Clear();
        int index=0;
        foreach(var t in Choice)
        {
            var button=new Button{Content=$"{++index}. {t.Label}   ×",ToolTip="Remove this step",
                HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,4,5),FontSize=13};
            button.Click+=(_,_)=>{Choice.Remove(t);RefreshSteps();};
            Steps.Children.Add(button);
        }
        Start.IsEnabled=Choice.Count>0;
    }

    private void Save(object sender,RoutedEventArgs e)
    {
        string name=ProfileName.Text.Trim();
        if(name.Length==0 || Choice.Count==0){MessageBox.Show(this,"Enter a name and select steps.");return;}
        var copy=new Dictionary<string,string[]>(_prefs.Data.Profiles);
        if(copy.ContainsKey(name) && MessageBox.Show(this,"Replace this saved profile?",Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        copy[name]=Choice.Select(t=>t.Id).ToArray();
        Persist(copy);
    }

    private void Remove(object sender,RoutedEventArgs e)
    {
        var copy=new Dictionary<string,string[]>(_prefs.Data.Profiles);
        if(!copy.Remove(ProfileName.Text.Trim())){MessageBox.Show(this,"Select a saved profile first.");return;}
        if(MessageBox.Show(this,"Delete the saved profile?",Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)Persist(copy);
    }
    private void Persist(Dictionary<string,string[]> copy)
    {
        try{_prefs.Save(_prefs.Data with {Profiles=copy});SavedList();}
        catch(Exception ex){MessageBox.Show(this,ex.Message);}
    }
    private void Run(object sender,RoutedEventArgs e)=>DialogResult=true;
}
