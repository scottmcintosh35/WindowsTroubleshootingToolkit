using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace WindowsTroubleshootingToolkit;

internal record DayHeading(string Text);

public partial class MainWindow
{
    private TimelineWindow? _timeline;

    private void ShowTimeline()
    {
        if(_timeline==null)
        {
            _timeline=new TimelineWindow{Owner=this};
            _timeline.Closed+=(_,_)=>_timeline=null;
            _timeline.Show();
        }
        else if(_timeline.WindowState==WindowState.Minimized)_timeline.WindowState=WindowState.Normal;
        _timeline.Activate();
    }
}

public partial class TimelineWindow : Window
{
    private readonly CancellationTokenSource _lifetime=new();
    private CancellationTokenSource? _read;
    private TimelineReport? _report;
    private List<Change> _shown=[];
    private int _days=14;
    private string? _kind;

    public TimelineWindow()
    {
        InitializeComponent();
        foreach(int days in new[]{7,14,30,90})
            AddChoice(Periods,"Period",$"{days} days",days==_days,()=>{_days=days;ReadAgain();});
        AddChoice(KindFilters,"Kind","Everything",true,()=>{_kind=null;ApplyFilter();});
        foreach(string kind in Timeline.Kinds)
            AddChoice(KindFilters,"Kind",kind=="Crash"?"Crashes":kind+"s",false,()=>{_kind=kind;ApplyFilter();});
        ShowRoutine.Click+=(_,_)=>ApplyFilter();
        SearchBox.TextChanged+=(_,_)=>ApplyFilter();
        Loaded+=(_,_)=>ReadAgain();
        Closed+=(_,_)=>{_lifetime.Cancel();_lifetime.Dispose();};
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){e.Handled=true;Close();}
            if(e.Key==Key.F5){e.Handled=true;ReadAgain();}
            if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;SearchBox.Focus();SearchBox.SelectAll();}
        };
    }

    private void AddChoice(Panel panel,string group,string text,bool selected,Action action)
    {
        var b=new RadioButton{Content=text,GroupName=group,IsChecked=selected,Style=(Style)FindResource("Category"),Margin=new Thickness(0,0,6,4)};
        b.Checked+=(_,_)=>action();
        panel.Children.Add(b);
    }

    private void Dismiss(object sender,RoutedEventArgs e)=>Close();
    private void RefreshClick(object sender,RoutedEventArgs e)=>ReadAgain();
    private async void ReadAgain()=>await ReadAsync();

    // Choosing another period replaces a read that is still running.
    internal async Task ReadAsync()
    {
        _read?.Cancel();
        using var read=CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _read=read;
        var token=read.Token;
        int days=_days;
        _report=null;
        Results.ItemsSource=null;
        Export.IsEnabled=Refresh.IsEnabled=false;
        Summary.Text="Reading Windows logs…";
        Stamp.Text=$"Last {days} days. This usually takes 5 to 15 seconds.";
        try
        {
            var report=await Task.Run(()=>Timeline.CaptureAsync(days,token),token);
            if(!token.IsCancellationRequested)Display(report);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            Summary.Text="The change history could not be read";
            Stamp.Text=ex.Message;
        }
        finally
        {
            if(_read==read)
            {
                _read=null;
                if(!_lifetime.IsCancellationRequested){Refresh.IsEnabled=true;MainWindow.Announce(Summary);}
            }
        }
    }

    internal void Display(TimelineReport report)
    {
        _report=report;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if(_report is not {} report)return;
        string find=SearchBox.Text.Trim();
        var matches=report.Changes.Where(c=>(_kind==null || c.Kind==_kind) && (find.Length==0 ||
            c.Title.Contains(find,StringComparison.CurrentCultureIgnoreCase) || c.Detail.Contains(find,StringComparison.CurrentCultureIgnoreCase))).ToList();
        _shown=matches.Where(c=>ShowRoutine.IsChecked==true || !c.Routine).ToList();
        int hidden=matches.Count-_shown.Count;
        var rows=new List<object>();
        foreach(var day in _shown.GroupBy(c=>c.When.Date))
        {
            rows.Add(new DayHeading(day.First().Day));
            rows.AddRange(day);
        }
        Results.ItemsSource=rows;
        Summary.Text=_shown.Count==0?"Nothing matches":$"{_shown.Count} {(_shown.Count==1?"item":"items")} in the last {report.Days} days, newest first";
        Stamp.Text=string.Join("  ",new[]{hidden>0?$"{hidden} routine {(hidden==1?"item":"items")} hidden.":""}.Concat(report.Notes).Where(t=>t.Length>0));
        Export.IsEnabled=_shown.Count>0;
    }

    private void ExportList(object sender,RoutedEventArgs e)
    {
        if(_report is not {} report)return;
        // Save exactly what the filters show.
        var list=report with{Changes=[.._shown]};
        var dialog=new SaveFileDialog{Title="Save the changes shown (includes program and account names)",FileName="Changes-"+report.Captured.ToString("yyyyMMdd-HHmmss"),
            Filter="Printable HTML|*.html|CSV spreadsheet|*.csv",AddExtension=true,OverwritePrompt=true};
        try
        {
            if(dialog.ShowDialog(this)!=true)return;
            string ext=Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if(ext is not (".html" or ".csv"))throw new IOException("Choose an .html or .csv file.");
            File.WriteAllText(dialog.FileName,list.Export(ext==".html"),new UTF8Encoding(true));
            Stamp.Text="Saved "+Path.GetFileName(dialog.FileName);
            MainWindow.Announce(Stamp);
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Export failed",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
