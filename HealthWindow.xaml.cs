using System;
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
            _health.Show();
        }
        else
        {
            if (_health.WindowState==WindowState.Minimized) _health.WindowState=WindowState.Normal;
            _health.Activate();
            _health.RunAgain();
        }
    }
}

public partial class HealthWindow : Window
{
    private readonly CancellationTokenSource _lifetime=new();
    private HealthReport? _report;
    private bool _busy;

    public HealthWindow()
    {
        InitializeComponent();
        Loaded+=(_,_)=>RunAgain();
        Closed+=(_,_)=>{_lifetime.Cancel();_lifetime.Dispose();};
        PreviewKeyDown+=(_,e)=>
        {
            if (e.Key==Key.Escape){e.Handled=true;Close();}
            if (e.Key==Key.F5){e.Handled=true;RunAgain();}
        };
    }

    private void Dismiss(object sender,RoutedEventArgs e)=>Close();
    private void RefreshClick(object sender,RoutedEventArgs e)=>RunAgain();
    internal async void RunAgain()
    {
        if (_busy) return;
        _busy=true;
        var token=_lifetime.Token;
        _report=null;
        Refresh.IsEnabled=Export.IsEnabled=false;
        Summary.Text="Reading local counters…";
        Stamp.Text="Measuring activity for just over a second.";
        Results.ItemsSource=null;
        try
        {
            var result=await Task.Run(()=>Health.CaptureAsync(token),token);
            if (!token.IsCancellationRequested) Display(result);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) {}
        catch(Exception)
        {
            Summary.Text="Health check unavailable";
            Stamp.Text="Check access to local performance counters and try again.";
        }
        finally
        {
            _busy=false;
            if(!token.IsCancellationRequested)
            {
                Refresh.IsEnabled=true;
                MainWindow.Announce(Summary);
            }
        }
    }

    internal void Display(HealthReport report)
    {
        _report=report;
        Results.ItemsSource=report.Checks;
        Summary.Text=report.Summary;
        Stamp.Text=$"Windows {report.WindowsBuild}    ·    {report.Captured.LocalDateTime:G} local time";
        Scroller.ScrollToTop();
        Export.IsEnabled=true;
    }

    private void ExportReport(object sender,RoutedEventArgs e)
    {
        if(_report is not HealthReport report)return;
        var dialog=new SaveFileDialog { Title="Save local health readings and Windows version",
            FileName="Health-"+report.Captured.ToString("yyyyMMdd-HHmmss") + "Z",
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
