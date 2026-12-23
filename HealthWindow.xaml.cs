using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using Microsoft.Win32;

namespace WindowsTroubleshootingToolkit;

public partial class MainWindow
{
    private HealthWindow? _health;
    private HealthWindow? _remoteHealth;

    internal static void Announce(UIElement element)
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ShowHealth(object sender,RoutedEventArgs e)
    {
        if (_health==null)
        {
            _health=new HealthWindow { Owner=this };
            _health.Closed+=(_,_)=>_health=null;
            _health.RemoteRequested+=ShowRemoteHealth;
            _health.Show();
        }
        else
        {
            if (_health.WindowState==WindowState.Minimized) _health.WindowState=WindowState.Normal;
            _health.Activate();
            _health.RunAgain();
        }
        // Standard view hides Remote Support, so hide its shortcut here too.
        _health.RemoteButton.Visibility=_prefs.Data.Standard?Visibility.Collapsed:Visibility.Visible;
    }

    private void ShowRemoteHealth()
    {
        if(_remoteHealth==null)
        {
            _remoteHealth=new HealthWindow(true){Owner=this};
            _remoteHealth.Closed+=(_,_)=>_remoteHealth=null;
            _remoteHealth.Show();
        }
        else if(_remoteHealth.WindowState==WindowState.Minimized)_remoteHealth.WindowState=WindowState.Normal;
        _remoteHealth.Activate();
        _remoteHealth.TargetBox.Focus();
    }
}

public partial class HealthWindow : Window
{
    private readonly CancellationTokenSource _lifetime=new();
    private readonly bool _remote;
    private CancellationTokenSource? _check;
    private HealthReport? _report;
    private bool _busy;
    internal event Action? RemoteRequested;

    public HealthWindow() : this(false) { }
    internal HealthWindow(bool remote)
    {
        InitializeComponent();
        _remote=remote;
        if(remote)
        {
            Title=Heading.Text="Remote health check";
            Intro.Text="Reads another PC over the network and changes nothing on it. Your Windows account must be an administrator there. Check only PCs you support.";
            TargetPanel.Visibility=Visibility.Visible;
            Refresh.Visibility=RemoteButton.Visibility=Visibility.Collapsed;
            Summary.Text="Enter a PC name to begin";
            Stamp.Text="A check usually takes 10 to 60 seconds.";
        }
        Loaded+=(_,_)=>{if(_remote)TargetBox.Focus();else RunAgain();};
        Closed+=(_,_)=>{_lifetime.Cancel();_lifetime.Dispose();};
        PreviewKeyDown+=(_,e)=>
        {
            if (e.Key==Key.Escape){e.Handled=true;Close();}
            if (e.Key==Key.F5 && !_busy){e.Handled=true;RunAgain();}
        };
    }

    private void Dismiss(object sender,RoutedEventArgs e)=>Close();
    private void RemoteClick(object sender,RoutedEventArgs e)=>RemoteRequested?.Invoke();
    private void RefreshClick(object sender,RoutedEventArgs e)
    {
        // The same button cancels a remote check while it runs.
        if(_busy)_check?.Cancel();else RunAgain();
    }
    internal async void RunAgain()=>await RunAsync();
    internal async Task RunAsync()
    {
        if (_busy) return;
        string target="";
        if(_remote)
        {
            try{target=SupportTools.Target(TargetBox.Text);}
            catch(ArgumentException ex){Summary.Text="Check the PC name";Stamp.Text=ex.Message;TargetBox.Focus();return;}
        }
        _busy=true;
        using var check=CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _check=check;
        var token=check.Token;
        _report=null;
        Refresh.IsEnabled=Export.IsEnabled=false;
        TargetBox.IsEnabled=false;
        CheckButton.Content="Cancel";
        Summary.Text=_remote?$"Checking {target}…":"Reading local counters…";
        Stamp.Text=_remote?"Connecting. Results appear as they arrive.":"Measuring activity for just over a second.";
        var rows=new ObservableCollection<Finding>();
        Results.ItemsSource=_remote?rows:null;
        try
        {
            var progress=new Progress<Finding>(f=>{if(_busy && !token.IsCancellationRequested){rows.Add(f);Stamp.Text=$"{rows.Count} checks finished.";}});
            var result=await Task.Run(()=>_remote?RemoteHealth.CaptureAsync(target,((IProgress<Finding>)progress).Report,token):Health.CaptureAsync(token),token);
            if (!token.IsCancellationRequested) Display(result);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested)
        {
            if(!_lifetime.IsCancellationRequested){Results.ItemsSource=null;Summary.Text="Check canceled";Stamp.Text="Nothing was changed.";}
        }
        catch(Exception ex)
        {
            Results.ItemsSource=null;
            Summary.Text=_remote?$"Could not check {target}":"Health check unavailable";
            Stamp.Text=_remote?ex.Message:"Check access to local performance counters and try again.";
        }
        finally
        {
            _busy=false;
            _check=null;
            if(!_lifetime.IsCancellationRequested)
            {
                Refresh.IsEnabled=TargetBox.IsEnabled=true;
                CheckButton.Content="Check";
                MainWindow.Announce(Summary);
            }
        }
    }

    internal void Display(HealthReport report)
    {
        _report=report;
        // A remote report has more rows, so put the ones to review right after the computer name.
        Results.ItemsSource=report.Target==null?report.Checks:
            report.Checks.OrderBy(f=>f.Name=="Computer"?0:f.Status=="Review"?1:2).ToList();
        Summary.Text=report.Summary;
        Stamp.Text=(report.Target==null?"":report.Target+"    ·    ")+$"Windows {report.WindowsBuild}    ·    {report.Captured.LocalDateTime:G} local time";
        Scroller.ScrollToTop();
        Export.IsEnabled=true;
    }

    private void ExportReport(object sender,RoutedEventArgs e)
    {
        if(_report is not HealthReport report)return;
        var dialog=new SaveFileDialog { Title=report.Target==null?"Save local health readings and Windows version":"Save health readings (includes PC, user and app names)",
            FileName="Health-"+(report.Target==null?"":string.Concat(report.Target.Split(Path.GetInvalidFileNameChars()))+"-")+report.Captured.ToString("yyyyMMdd-HHmmss") + "Z",
            Filter="Printable HTML|*.html|JSON data|*.json", AddExtension=true,OverwritePrompt=true };
        try
        {
            if (dialog.ShowDialog(this)!=true) return;
            string ext=Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if(ext is not (".html" or ".json")) throw new IOException("Choose an .html or .json file.");
            File.WriteAllText(dialog.FileName,report.Export(ext==".html"));
            Stamp.Text="Saved "+Path.GetFileName(dialog.FileName)+"    ·    "+report.Captured.ToString("u");
            MainWindow.Announce(Stamp);
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Export failed",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
