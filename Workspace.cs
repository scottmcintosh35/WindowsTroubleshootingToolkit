using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowsTroubleshootingToolkit;

public partial class MainWindow
{
    private string? _section;
    private string _last="",_cleanup="",_comparison="";
    private bool _batch,_collapsed,_checking;
    private readonly Dictionary<string,Button> _navButtons=[];

    private static readonly (string Name,string Icon)[] Sections=[
        ("Home","E80F"),("Diagnostics","E9D9"),("Health check","E95E"),("What changed","E81C"),("Cleanup","EDA2"),("Repairs","E90F"),
        ("Network","E968"),("Hardware","E7F4"),("Software","E71D"),("Users","E77B"),
        ("Help desk","E897"),("Remote support","E8AF"),("Performance","E9D9"),("Favorites","E734"),
        ("Profiles","E8FD"),("Reports","E9F9"),("Settings","E713"),("Check updates","E895")];

    private void SetupWorkspace()
    {
        foreach(var (name,icon) in Sections)
        {
            var line=new StackPanel {Orientation=Orientation.Horizontal};
            line.Children.Add(new TextBlock {Text=((char)Convert.ToInt32(icon,16)).ToString(),
                FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=16,Width=28,VerticalAlignment=VerticalAlignment.Center});
            line.Children.Add(new TextBlock {Text=name,FontSize=13});
            var b=new Button { Content=line,HorizontalContentAlignment=HorizontalAlignment.Left,
                Padding=new Thickness(10,8,6,8),Margin=new Thickness(0,name is "Repairs" or "Profiles"?10:0,0,3),
                BorderThickness=new Thickness(1),Background=Brushes.Transparent,BorderBrush=Brushes.Transparent };
            AutomationProperties.SetName(b,name);
            b.Click+=(_,_)=>Navigate(name);
            Nav.Children.Add(b);
            _navButtons[name]=b;
        }
        FrameGrid.SizeChanged+=(_,_)=>UpdateLayoutWidth();
        PreviewOnly.Click+=(_,_)=>{
            HideFields();
            Append(PreviewOnly.IsChecked==true?"Preview on. Catalog commands will only be displayed.":"Preview off. Tool buttons can now execute commands.");
        };
        RefreshHome();
    }

    private void RefreshHome()
    {
        Machine.Text=Environment.MachineName+"   /   Windows "+Environment.OSVersion.Version.Build;
        try
        {
            var disk=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            MachineInfo.Text=$"{Cleaner.Size(disk.AvailableFreeSpace)} free on {disk.Name}   ·   Uptime {TimeSpan.FromMilliseconds(Environment.TickCount64).TotalHours:N1} h";
        }
        catch { MachineInfo.Text="Storage unavailable"; }
    }

    private void ApplyWorkspace()
    {
        Brand.Text=string.IsNullOrWhiteSpace(_prefs.Data.Organization)?"Toolkit "+BuildInfo.Version:_prefs.Data.Organization;
        Brand.ToolTip=Brand.Text;
        HeaderIcon.Source=SettingsWindow.Decode(_prefs.Data.Logo) is {} logo ? logo :
            Icon is System.Windows.Media.Imaging.BitmapFrame { Decoder: { } decoder }
            ? decoder.Frames.MaxBy(frame=>frame.PixelWidth) : Icon;
        ModeButton.Content=_prefs.Data.Standard?"Standard":"Technician";
        UpdateLayoutWidth();
        Filter();
    }

    private void UpdateLayoutWidth()
    {
        Side.Visibility=_collapsed ? Visibility.Collapsed : Visibility.Visible;
        bool compact=FrameGrid.ActualWidth>0 && FrameGrid.ActualWidth<1000;
        bool narrow=compact && !_collapsed;
        AppName.Text=compact?"Windows Toolkit":"Windows Troubleshooting Toolkit";
        DiagnoseNetworkButton.Content=compact?"Network test":"Diagnose network";
        SettingsButton.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        Side.Width=narrow?64:186;
        Side.Padding=new Thickness(narrow?6:12,18,narrow?5:10,10);
        ((StackPanel)Brand.Parent).Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        foreach(var (name,b) in _navButtons)
        {
            b.ToolTip=name;
            b.Padding=narrow?new Thickness(4,8,2,8):new Thickness(10,8,6,8);
            ((TextBlock)((StackPanel)b.Content).Children[0]).Width=narrow?18:28;
            ((StackPanel)b.Content).Children[1].Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        }
    }

    private void ToggleNav(object sender,RoutedEventArgs e){_collapsed=!_collapsed;UpdateLayoutWidth();}
    private void ToggleFilters(object sender,RoutedEventArgs e)
    {
        CategoryDrawer.Visibility=CategoryDrawer.IsVisible?Visibility.Collapsed:Visibility.Visible;
    }
    private void ToggleMode(object sender,RoutedEventArgs e)
    {
        if(_batch || _running)return;
        try
        {
            _prefs.Save(_prefs.Data with {Standard=!_prefs.Data.Standard});
            Navigate("Home");
            ApplyWorkspace();
            Append(_prefs.Data.Standard?"Standard view • selected built-in diagnostics and shortcuts.":"Technician view • all configured tools.");
        }
        catch(Exception ex){Warn(ex.Message);}
    }

    private bool InView(Tool t)
    {
        var c=t.Category;
        if(_prefs.Data.Standard && (t.NeedsAdmin || t.Confirm || c=="Remote Support" ||
            !_builtIns.Contains(JsonSerializer.Serialize(t))))return false;
        return _section switch{
            "Repairs"=>c is "Repair & Maintenance" or "Advanced Repair" || Maintenance.Legacy(t.Command),
            "Network"=>c.Contains("Network") || c=="Network Technician",
            "Hardware"=>c is "Disk & Power" or "System & Hardware Management" or "Printer Troubleshooting" ||
                t.Command is "toolkit:thermal" or "toolkit:usb-info" or "toolkit:storage-health" or "toolkit:service-tag",
            "Software"=>c=="System" || t.Command is "appwiz.cpl" or "optionalfeatures" or "toolkit:startup-panel" or "toolkit:office-manage" or "toolkit:apps-find" or "toolkit:license-state",
            "Users"=>c is "Security, Users & Policy" or "Active Directory & Policy" ||
                t.Command is "toolkit:expiry" or "toolkit:local-state" or "toolkit:users-panel" or "netplwiz",
            "Remote support"=>c=="Remote Support" || t.Command==SupportTools.Restart,
            "Help desk"=>c=="Help Desk" || c=="Printer Troubleshooting",
            "Performance"=>c.Contains("Performance") || t.Command is "powercfg /batteryreport" or "resmon" or "taskmgr",
            "Favorites"=>t.Favorite,
            _=>true
        };
    }

    private void Navigate(string name)
    {
        switch(name)
        {
            case "Diagnostics":OpenDiagnostics(false);return;
            case "Health check":ShowHealth(this,new RoutedEventArgs());return;
            case "What changed":ShowTimeline();return;
            case "Cleanup":OpenStorage(this,new RoutedEventArgs());return;
            case "Profiles":ProfilesClick(this,new RoutedEventArgs());return;
            case "Settings":ShowSettings(this,new RoutedEventArgs());return;
            case "Reports":ShowReports();return;
            case "Check updates":
                if(MessageBox.Show(this,"Contact api.github.com to read the latest public release tag?","Check for updates",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)CheckRelease();
                return;
        }
        if(Categories.Children.Count>0)((RadioButton)Categories.Children[0]).IsChecked=true;
        _category=null;
        _section=name=="Home"?null:name;
        if(name=="Home")RefreshHome();
        CategoryDrawer.Visibility=Visibility.Collapsed;
        Search.Clear();
        Filter();
    }

    private void Highlight()
    {
        foreach(var (key,b) in _navButtons)
        {
            var active=key==(_section??(_category==FavoritesFilter?"Favorites":_category==null?"Home":""));
            b.Background=active?BrushFrom("#20405B"):Brushes.Transparent;
            b.Foreground=BrushFrom(active?"#B6E8FF":"#C1CFE0");
        }
    }

    internal static string ReleaseMessage(string? tag)
    {
        if(!Version.TryParse(tag?.TrimStart('v','V'),out var v))return "Release tag was not recognized.";
        return v>Version.Parse(BuildInfo.Version)?$"Version {v} available on GitHub. Review it before installing.":$"Latest public tag {v}. No newer stable build found.";
    }

    private async void CheckRelease()
    {
        if(_checking)return;
        _checking=true;
        try
        {
            using var client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false})
                {Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=1048576};
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildInfo.Agent);
            var data=await client.GetStringAsync("https://api.github.com/repos/scottmcintosh35/WindowsTroubleshootingToolkit/releases/latest");
            using var doc=JsonDocument.Parse(data);
            Append(ReleaseMessage(doc.RootElement.GetProperty("tag_name").GetString()));
        }
        catch(Exception){Append("Could not read GitHub release. Check connectivity or try again later.");}
        finally{_checking=false;}
    }

    internal static string Ticket(HealthReport report,string brand,bool identify)
    {
        var s=new StringBuilder();
        if(!string.IsNullOrWhiteSpace(brand))s.AppendLine(brand);
        s.AppendLine("Windows support • "+report.Captured.ToString("u"));
        if(identify)s.AppendLine("PC: "+Environment.MachineName);
        s.AppendLine("Windows "+report.WindowsBuild+" • "+report.Summary);
        foreach(var c in report.Checks)s.AppendLine($"{c.Name} [{c.Status}]  {c.Value}");
        return s.ToString();
    }

    private async void CopyTicket(object sender,RoutedEventArgs e)
    {
        var button=(Button)sender;
        button.IsEnabled=false;
        try
        {
            var sample=await Task.Run(()=>Health.CaptureAsync(default));
            var text=Ticket(sample,_prefs.Data.Organization,true);
            if(IsVisible && MessageBox.Show(this,text+"\nCopy this summary to the clipboard?","Review ticket details",MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes){Clipboard.SetText(text);Append("Support summary copied.");}
        }
        catch(Exception ex){if(IsVisible)Warn(ex.Message);}
        finally{button.IsEnabled=true;}
    }

    private void ShowReports()
    {
        var dlg=new Window {Owner=this,Title="Reports",Width=680,Height=510,MinWidth=510,MinHeight=350,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,Icon=Icon};
        dlg.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)});
        var root=new DockPanel{Margin=new Thickness(20)};
        var actions=new WrapPanel{Margin=new Thickness(0,0,0,14)};
        DockPanel.SetDock(actions,Dock.Top);
        root.Children.Add(actions);
        var output=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=string.Join("\r\n",new[]{_comparison,_cleanup}.Where(x=>x.Length>0))};
        AutomationProperties.SetName(output,"Session summary");
        void Link(string name,Action action)
        {
            var b=new Button{Content=name,Margin=new Thickness(0,0,6,6)};
            b.Click+=(_,_)=>action();
            actions.Children.Add(b);
        }
        Link("Health report",()=>{dlg.Close();Navigate("Health check");});
        Link("What changed",()=>{dlg.Close();Navigate("What changed");});
        Link("Inventory report",()=>{dlg.Close();OpenDashboard(this,new RoutedEventArgs());});
        if(output.Text.Length==0)output.Text="Run a maintenance profile or cleanup to see the latest session results here. Health and inventory reports have their own Export buttons.";
        else Link("Save summary",()=>{
            var file=new SaveFileDialog{Filter="Text|*.txt",FileName="Maintenance-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")};
            try{if(file.ShowDialog(dlg)==true)File.WriteAllText(file.FileName,output.Text);}
            catch(Exception ex){MessageBox.Show(dlg,ex.Message);}
        });
        root.Children.Add(output);
        dlg.Content=root;
        dlg.ShowDialog();
    }
}
