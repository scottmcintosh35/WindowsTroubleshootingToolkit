using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace WindowsTroubleshootingToolkit;

public partial class MainWindow
{
    private DiagnosticsWindow? _diagnostics;
    private Department _department=new();
    private void DiagnoseClick(object sender,RoutedEventArgs e)=>OpenDiagnostics(true);
    private void NetworkClick(object sender,RoutedEventArgs e)
    {
        OpenDiagnostics(false);
        _diagnostics?.StartPlan(RoutePlan.All[1]);
    }
    private void OpenDiagnostics(bool start)
    {
        if(_diagnostics==null)
        {
            var window=new DiagnosticsWindow(_department,_prefs.Data.SavedDepartment!=null){Owner=this};
            _diagnostics=window;
            window.Closed+=(_,_)=>_diagnostics=null;
            window.ProfileChanged+=(d,remember)=>{
                if(remember || _prefs.Data.SavedDepartment!=null)
                    _prefs.Save(_prefs.Data with {SavedDepartment=remember?d:null});
                _department=d;
            };
            window.Locate+=name=>{
                window.Hide();
                Activate();
                if(name=="Cleanup"){Navigate("Cleanup");return;}
                Navigate("Home");
                Search.Text=name;
                Search.Focus();
                if(Cards.Items.Count==0)
                    MessageBox.Show(this,"The selected tool is hidden by your mode or missing from the current catalog. Check your settings and tool list.",name);
            };
            
        }
        if(!_diagnostics.IsVisible)_diagnostics.Show();
        if(_diagnostics.WindowState==WindowState.Minimized)_diagnostics.WindowState=WindowState.Normal;
        _diagnostics.Activate();
        if(start)_diagnostics.StartPlan(RoutePlan.All[0]);
    }
}

public partial class DiagnosticsWindow : Window
{
    private Department _profile;
    private RoutePlan _plan=RoutePlan.All[0];
    private DiagnosticReport? _report;
    private CancellationTokenSource? _run;
    private readonly List<int?> _points=[];
    internal event Action<string>? Locate;
    private bool _remember;
    internal event Action<Department,bool>? ProfileChanged;

    internal DiagnosticsWindow(Department profile,bool remember=false)
    {
        InitializeComponent();
        _profile=profile;
        _remember=remember;
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        foreach(var plan in RoutePlan.All)
        {
            if(plan==RoutePlan.All[5])
                Plans.Children.Add(new TextBlock{Text="SYMPTOMS",Foreground=Brushes.LightSkyBlue,
                    FontWeight=FontWeights.Bold,FontSize=12,Margin=new Thickness(9,17,0,7)});
            var choice=new Button{Content=new TextBlock{Text=plan.Label,TextWrapping=TextWrapping.Wrap},
                Tag=plan,FontSize=13,Padding=new Thickness(9,7,5,7),Margin=new Thickness(0,0,4,1),
                HorizontalContentAlignment=HorizontalAlignment.Left};
            AutomationProperties.SetName(choice,plan.Label);
            choice.Click+=(_,_)=>SelectPlan(plan);
            Plans.Children.Add(choice);
        }
        Closed+=(_,_)=>_run?.Cancel();
        Query.TextChanged+=(_,_)=>Filter();
        Alerts.Checked+=(_,_)=>Filter();
        Alerts.Unchecked+=(_,_)=>Filter();
        Graph.SizeChanged+=(_,_)=>Draw();
        SelectPlan(_plan);
    }
    internal void SelectPlan(RoutePlan plan)
    {
        if(_run!=null)return;
        _plan=plan;
        PlanName.Text=plan.Label;
        ProfileLabel.Text=$"{_profile.Name}   /   {_profile.Services.Length} local services   /   {_profile.Endpoints.Length} endpoints";
        foreach(var b in Plans.Children.OfType<Button>())
        {
            bool selected=Equals(b.Tag,plan);
            b.Foreground=selected?Brushes.LightSkyBlue:Brushes.AliceBlue;
            b.Background=selected?new SolidColorBrush(Color.FromRgb(28,59,82)):Brushes.Transparent;
            b.BorderBrush=Brushes.Transparent;
            AutomationProperties.SetHelpText(b,selected?"Selected":"Choose this plan");
        }
        Live.IsChecked=plan.Network;
        Deep.IsChecked=false;
        Joined.IsChecked=plan.Domain;
        Joined.Visibility=(plan.Domain || plan==RoutePlan.All[0])?Visibility.Visible:Visibility.Collapsed;
        Targets.IsChecked=false;
        Targets.IsEnabled=_profile.Endpoints.Length>0;
        Reset();
        Headline.Text="Ready for read-only checks";
        Guidance.Text=plan.FollowUp;
        Empty.Text="Choose Run checks to collect findings. Live tests ask before connecting. Add specific services and destinations in Department profile.";
    }
    private void Reset()
    {
        _report=null;
        _points.Clear();
        GraphBox.Visibility=Visibility.Collapsed;
        Results.ItemsSource=null;
        Query.Clear();
        Alerts.IsChecked=false;
        FilterPanel.IsEnabled=SaveReport.IsEnabled=Diff.IsEnabled=Desk.IsEnabled=false;
        Scroll.ScrollToHome();
    }
    internal void StartPlan(RoutePlan plan)
    {
        if(_run!=null)return;
        SelectPlan(plan);
        StartClick(this,new RoutedEventArgs());
    }
    private async void StartClick(object sender,RoutedEventArgs e)
    {
        if(_run!=null){_run.Cancel();RunButton.IsEnabled=false;return;}
        var req=new Request(_plan,_profile,Live.IsChecked==true,Joined.IsChecked==true,
            Live.IsChecked==true && Deep.IsChecked==true,Targets.IsChecked==true);
        var notice=_profile.Consent(req);
        if(notice.Length>0 && !Confirm("Allow these network checks?",notice+"\n\nContinue only on a network you are authorized to test."))return;
        using var cts=new CancellationTokenSource();
        _run=cts;
        Reset();
        RunButton.Content="Cancel";
        Plans.IsEnabled=Options.IsEnabled=DeptButton.IsEnabled=Footer.IsEnabled=false;
        Busy.Visibility=Visibility.Visible;
        Headline.Text="Checking this computer";
        Guidance.Text="Starting…";
        Empty.Text="Wait for the findings or cancel at any time. Some Windows providers can take a minute.";
        try
        {
            var progress=new Progress<string>(s=>{if(_run==cts)Guidance.Text=s;});
            var chart=new Progress<Pulse>(point=>{
                if(_run!=cts)return;
                _points.Add(point.Milliseconds);
                GraphBox.Visibility=Visibility.Visible;
                Draw();
            });
            var report=await Task.Run(()=>DiagnosticEngine.Run(req,progress,chart,cts.Token),cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            Display(report);
        }
        catch(OperationCanceledException){Reset();Headline.Text="Checks canceled";Guidance.Text="No report was saved.";Empty.Text="Choose Run checks to try again.";}
        catch(Exception ex){Reset();Headline.Text="Checks interrupted";Guidance.Text=ex.Message;Empty.Text="Try a narrower plan or review your department settings.";}
        finally
        {
            _run=null;
            Busy.Visibility=Visibility.Collapsed;
            RunButton.Content="Run checks";
            RunButton.IsEnabled=Plans.IsEnabled=Options.IsEnabled=DeptButton.IsEnabled=Footer.IsEnabled=true;
            MainWindow.Announce(Headline);
        }
    }
    internal void Display(DiagnosticReport report)
    {
        _report=report;
        Headline.Text=report.Summary;
        Guidance.Text=report.Conclusion;
        _points.Clear();
        _points.AddRange(report.Latency);
        GraphBox.Visibility=_points.Count>0?Visibility.Visible:Visibility.Collapsed;
        Draw();
        FilterPanel.IsEnabled=SaveReport.IsEnabled=Diff.IsEnabled=Desk.IsEnabled=true;
        Filter();
    }
    private void Draw()
    {
        Graph.Children.Clear();
        if(_points.Count==0)return;
        PlotLabel.Text=$"Latency  /  {_points.Count} samples\nLatest  {(_points.Last() is int v?v+" ms":"no reply")}";
        AutomationProperties.SetName(Graph,"Latency in milliseconds. "+string.Join(", ",_points.Select(x=>x?.ToString()??"no reply")));
        double step=Math.Max(0,Graph.ActualWidth-10)/Math.Max(11,_points.Count-1);
        double max=Math.Max(1,_points.Max()??0);
        Point? prev=null;
        for(int i=0;i<_points.Count;i++)
        {
            int? ms=_points[i];
            var pt=new Point(5+i*step,42-37*(ms??0)/max);
            if(prev is Point last && ms!=null)
                Graph.Children.Add(new Line{X1=last.X,Y1=last.Y,X2=pt.X,Y2=pt.Y,Stroke=Brushes.Turquoise,StrokeThickness=2});
            var dot=new Ellipse{Width=7,Height=7,Fill=ms==null?Brushes.Salmon:Brushes.Turquoise,
                ToolTip=ms==null?"No reply":ms+" ms"};
            Canvas.SetLeft(dot,pt.X-3.5);Canvas.SetTop(dot,pt.Y-3.5);
            Graph.Children.Add(dot);
            prev=ms==null?null:pt;
        }
    }
    private void Filter()
    {
        if(_report==null)return;
        var q=Query.Text.Trim();
        var found=_report.Checks.Where(x=>(Alerts.IsChecked!=true||x.Actionable) &&
            string.Join(" ",x.Id,x.Name,x.Evidence,x.Next,x.Status).Contains(q,StringComparison.OrdinalIgnoreCase)).ToList();
        Results.ItemsSource=found;
        Empty.Text=found.Count==0?"No matching findings. Clear the filter or turn off Needs review.":"";
        Scroll.ScrollToHome();
    }
    private void FindTool(object sender,RoutedEventArgs e)
    {
        if(sender is Button{DataContext:Observation row} && row.Tool.Length>0)Locate?.Invoke(row.Tool);
    }
    private void Verify(object sender,RoutedEventArgs e)=>Locate?.Invoke("Verify protected files");
    private void Dell(object sender,RoutedEventArgs e)=>Attempt(this,()=>Process.Start(new ProcessStartInfo("https://www.dell.com/support/home/en-us"){UseShellExecute=true}));
    private bool Confirm(string title,string body)=>MessageBox.Show(this,body,title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    private static void Attempt(Window owner,Action action)
    {
        try{action();}catch(Exception ex){MessageBox.Show(owner,ex.Message,"Unable to complete the action",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private void ExportReport(object sender,RoutedEventArgs e)
    {
        if(_report is not {} r || !Confirm("Export all findings?","Exports include unfiltered results and may contain names, serial numbers, addresses, ticket metadata, share paths and log messages. Save privately and review before sharing."))return;
        Attempt(this,()=>{
            var save=new SaveFileDialog{Filter="Support bundle|*.zip|Web report|*.html|Snapshot|*.json",FileName="Diagnostics-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),AddExtension=true};
            if(save.ShowDialog(this)!=true)return;
            if(save.FilterIndex==1){using var file=File.Create(save.FileName);SupportBundle.Package(file,r);}
            else File.WriteAllText(save.FileName,save.FilterIndex==2?SupportBundle.Html(r):SupportBundle.Export(r));
        });
    }
    private void Compare(object sender,RoutedEventArgs e)=>Attempt(this,()=>{
        var open=new OpenFileDialog{Filter="Diagnostic snapshot|*.json"};
        if(_report!=null && open.ShowDialog(this)==true)
            TextDialog("Compare snapshot","Check the device, plan and time on both snapshots. Changing counters are normal.",
                SupportBundle.Compare(SupportBundle.Load(open.FileName),_report),true);
    });
    private void CopyDesk(object sender,RoutedEventArgs e)
    {
        if(_report!=null)TextDialog("Zoho Desk draft","Edit before copying. Nothing is submitted to Zoho Desk.",SupportBundle.Ticket(_report,_plan.Label),false);
    }
    private (Window win,DockPanel root,WrapPanel bar) Dialog(string title,string help,int height)
    {
        var root=new DockPanel{Margin=new Thickness(20)};
        var win=new Window{Title=title,Owner=this,Width=660,Height=Math.Min(SystemParameters.WorkArea.Height,height),
            MinWidth=470,MinHeight=Math.Min(height,400),Icon=Icon,Background=Background,Foreground=Foreground,FontSize=14,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=root};
        win.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/Theme.xaml")});
        var bar=new WrapPanel{Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        DockTop(root,new TextBlock{Text=title,FontSize=21,FontWeight=FontWeights.SemiBold});
        DockTop(root,new TextBlock{Text=help,TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSteelBlue,Margin=new Thickness(0,7,0,14)});
        return (win,root,bar);
    }
    private static void DockTop(DockPanel root,UIElement item){DockPanel.SetDock(item,Dock.Top);root.Children.Add(item);}
    private static TextBox EditBox(string label,string text,bool multiline=true)
    {
        var edit=new TextBox{Text=text,AcceptsReturn=multiline,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,
            VerticalContentAlignment=VerticalAlignment.Top,Padding=new Thickness(10),FontFamily=new FontFamily("Consolas")};
        AutomationProperties.SetName(edit,label);
        return edit;
    }
    private static void Add(Window win,WrapPanel bar,string text,Action click)
    {
        var button=new Button{Content=text,Margin=new Thickness(0,2,7,0)};
        button.Click+=(_,_)=>Attempt(win,click);
        bar.Children.Add(button);
    }
    private void TextDialog(string title,string help,string body,bool readOnly)
    {
        var (win,root,bar)=Dialog(title,help,580);
        var edit=EditBox(title,body);
        edit.IsReadOnly=readOnly;
        root.Children.Add(edit);
        Add(win,bar,"Copy text",()=>{Clipboard.SetText(edit.Text);win.Close();});
        Add(win,bar,"Close",win.Close);
        win.ShowDialog();
    }
    private void Lookup(object sender,RoutedEventArgs e)
    {
        var (win,root,bar)=Dialog("Error code lookup","Enter a decimal Win32 error or hexadecimal HRESULT. Applications can use different meanings for the same code.",330);
        var code=EditBox("Error code","0x80070005",false);
        DockTop(root,code);
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,14,0,0),Text=DiagnosticEngine.Explain(code.Text)};
        root.Children.Add(message);
        code.TextChanged+=(_,_)=>message.Text=DiagnosticEngine.Explain(code.Text);
        Add(win,bar,"Close",win.Close);
        win.Loaded+=(_,_)=>{code.Focus();code.SelectAll();};
        win.ShowDialog();
    }
    private void ProfileClick(object sender,RoutedEventArgs e)
    {
        var (win,root,bar)=Dialog("Department profile","Edit this session’s JSON or open a saved profile. Use service names and individual authorized hosts. Expected matches a text fragment in a finding by ID. Save as writes a separate file. Apply saves a profile only if requested. Uncheck and apply to forget it.",640);
        string Format(Department d)=>JsonSerializer.Serialize(d,Department.Json);
        var remember=new CheckBox{Content="Remember this profile in local preferences (plain text)",IsChecked=_remember,Foreground=Foreground,Margin=new Thickness(0,0,0,10)};
        DockTop(root,remember);
        var box=EditBox("Profile JSON",Format(_profile));
        root.Children.Add(box);
        Add(win,bar,"Open",()=>{
            var open=new OpenFileDialog{Filter="Department profile|*.json"};
            if(open.ShowDialog(win)==true){
                if(new FileInfo(open.FileName).Length>131072)throw new InvalidDataException("Profile is too large.");
                box.Text=Format(Department.Parse(File.ReadAllText(open.FileName)));
            }
        });
        Add(win,bar,"Example",()=>box.Text=Format(new Department{Name="Help desk",Services=["Spooler"],Endpoints=[new("printer.example",9100)],Expected=new(){{"svc.Spooler","Running"}}}));
        Add(win,bar,"Reset",()=>box.Text=Format(new Department()));
        Add(win,bar,"Save as…",()=>{
            var data=Format(Department.Parse(box.Text));
            var save=new SaveFileDialog{Filter="Department profile|*.json",FileName="Department.json"};
            if(save.ShowDialog(win)==true)File.WriteAllText(save.FileName,data);
        });
        Add(win,bar,"Apply",()=>{
            var next=Department.Parse(box.Text);
            ProfileChanged?.Invoke(next,remember.IsChecked==true);
            _remember=remember.IsChecked==true;
            _profile=next;
            SelectPlan(_plan);win.Close();
        });
        Add(win,bar,"Cancel",win.Close);
        win.ShowDialog();
    }
    private void QrClick(object sender,RoutedEventArgs e)
    {
        var (win,root,bar)=Dialog("Asset QR code","Enter a non-sensitive asset ID or inventory URL. The code is generated locally and can be read by anyone who sees it. Use 1–78 printable ASCII characters.",610);
        var box=EditBox("Asset ID or URL",_profile.Asset.Length>0?_profile.Asset:Environment.MachineName,false);
        box.MaxLength=78;
        DockTop(root,box);
        var image=new Image{Margin=new Thickness(0,12,0,0),Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
        root.Children.Add(image);
        void Preview(){try{image.Source=AssetCode.Image(box.Text);}catch(ArgumentException){image.Source=null;}}
        box.TextChanged+=(_,_)=>Preview();
        Preview();
        Add(win,bar,"Save PNG",()=>{
            var bitmap=AssetCode.Image(box.Text);
            var save=new SaveFileDialog{Filter="PNG image|*.png",FileName="Asset.png"};
            if(save.ShowDialog(win)==true){
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var output=File.Create(save.FileName);png.Save(output);
            }
        });
        Add(win,bar,"Close",win.Close);
        win.ShowDialog();
    }
}
