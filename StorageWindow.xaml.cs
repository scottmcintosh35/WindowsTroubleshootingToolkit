using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WindowsTroubleshootingToolkit;

internal record Area(string Label,string Folder,string Pattern,int Days,bool Admin=false,bool Recursive=false);
internal record Candidate(Area Area,string Path,long Bytes,DateTime Written,ulong Id);
internal static class Cleaner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public uint Attributes,CreatedLow,CreatedHigh,ReadLow,ReadHigh,WriteLow,WriteHigh,Volume,High,Low,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string file,uint access,uint share,IntPtr sec,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file,out Info info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint length,uint flags);
    [DllImport("kernel32.dll")]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref int data,int size);

    public static string Size(long n)=>n>=1073741824?$"{n/1073741824d:N2} GiB":n>=1048576?$"{n/1048576d:N1} MiB":$"{n:N0} bytes";
    public static bool Local(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || new DriveInfo(Path.GetPathRoot(path)!).DriveType!=DriveType.Fixed) return false;
        return PlainAncestors(new DirectoryInfo(path),static folder=>folder.Attributes);
    }

    internal static bool PlainAncestors(DirectoryInfo? folder,Func<DirectoryInfo,FileAttributes> attributes)
    {
        for(var d=folder;d!=null;d=d.Parent)
            if(!d.Exists || attributes(d).HasFlag(FileAttributes.ReparsePoint))return false;
        return true;
    }

    // Match the actual handle path and identity before marking that same exclusive handle for deletion.
    private static Candidate? Inspect(Area area,string path,Candidate? approved=null,Dictionary<string,bool>? folders=null)
    {
        string? parent=Path.GetDirectoryName(path);
        if(parent==null)return null;
        // Only a scan passes the cache. Removal always checks every parent again.
        if(folders==null || approved!=null)
        {
            if(!Local(parent))return null;
        }
        else
        {
            if(!folders.TryGetValue(parent,out bool plain))folders[parent]=plain=Local(parent);
            if(!plain)return null;
        }
        string relative=Path.GetRelativePath(area.Folder,path);
        if(Path.IsPathRooted(relative) || relative.StartsWith(@"..\",StringComparison.Ordinal) ||
            (!area.Recursive && !string.Equals(parent,area.Folder,StringComparison.OrdinalIgnoreCase)) ||
            !System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(area.Pattern,Path.GetFileName(path),true))return null;
        using var h=CreateFileW(path,approved==null?0x80u:0x10080u,0,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
        if(h.IsInvalid || !GetFileInformationByHandle(h,out var i) || i.Links!=1 ||
           ((FileAttributes)i.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.System|
               FileAttributes.ReadOnly|FileAttributes.Offline|FileAttributes.Encrypted))!=0)return null;
        var resolved=new StringBuilder(32768);
        if(GetFinalPathNameByHandleW(h,resolved,32768,0)==0 ||
            !string.Equals(resolved.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase))return null;
        var cutoff=DateTime.UtcNow.AddDays(-area.Days);
        var stamp=DateTime.FromFileTimeUtc(((long)i.WriteHigh<<32)|i.WriteLow);
        if(stamp>cutoff || DateTime.FromFileTimeUtc(((long)i.CreatedHigh<<32)|i.CreatedLow)>cutoff)return null;
        var found=new Candidate(area,path,((long)i.High<<32)|i.Low,stamp,((ulong)i.IndexHigh<<32)|i.IndexLow);
        if(approved==null)return found;
        int delete=1;
        return approved==found && Local(parent) && SetFileInformationByHandle(h,4,ref delete,4)?found:null;
    }

    public static List<Candidate> Scan(Area area,CancellationToken token)
    {
        List<Candidate> list=[];
        if(!Local(area.Folder))throw new IOException("Missing or redirected folder");
        var options=new EnumerationOptions {
            RecurseSubdirectories=area.Recursive,IgnoreInaccessible=true,
            AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Offline
        };
        var cutoff=DateTime.UtcNow.AddDays(-area.Days);
        var folders=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in new DirectoryInfo(area.Folder).EnumerateFiles(area.Pattern,options))
        {
            token.ThrowIfCancellationRequested();
            // Listing dates are already loaded. Inspect confirms them from the open file.
            if(file.LastWriteTimeUtc>cutoff || file.CreationTimeUtc>cutoff)continue;
            if(Inspect(area,file.FullName,null,folders) is Candidate c)list.Add(c);
        }
        return list;
    }

    public static bool Remove(Candidate item)
    {
        try {return Local(item.Area.Folder) && Inspect(item.Area,item.Path,item)!=null;}
        catch(Exception){return false;}
    }

    public static string Analyze(string root,long minimum,bool duplicates,CancellationToken token)
    {
        if(!Local(root))throw new IOException("Choose a local fixed folder without links.");
        var opt=new EnumerationOptions { RecurseSubdirectories=true, IgnoreInaccessible=true,
            AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System };
        var files=new List<(string Path,long Size)>();
        var groups=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        int count=0;
        foreach(var f in new DirectoryInfo(root).EnumerateFiles("*",opt))
        {
            token.ThrowIfCancellationRequested();
            if(++count>250000)break;
            long length=f.Length;
            string[] parts=Path.GetRelativePath(root,f.FullName).Split('\\');
            string key=parts.Length==1?"(top level)":parts[0];
            groups[key]=groups.GetValueOrDefault(key)+length;
            if(length>=minimum)files.Add((f.FullName,length));
        }
        var log=new StringBuilder("Read only • Skips inaccessible, system, linked and offline entries.\r\n");
        if(count>250000)log.AppendLine("Partial results • limit of 250,000 files reached.");
        log.AppendLine("Largest folders • includes descendants");
        foreach(var g in groups.OrderByDescending(x=>x.Value).Take(50))log.AppendLine($"{Size(g.Value),16}   {g.Key}");
        log.AppendLine($"\r\n{files.Count} files over or at the limit • largest 200 shown");
        foreach(var f in files.OrderByDescending(x=>x.Size).Take(200))log.AppendLine($"{Size(f.Size),16}   {f.Path}");
        if(duplicates)
        {
            log.AppendLine("\r\nPossible duplicates • same size and SHA-256 • review only");
            int hits=0,failed=0;
            foreach(var same in files.GroupBy(x=>x.Size).Where(g=>g.Count()>1))
            {
                var seen=new Dictionary<string,string>();
                foreach(var f in same)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var stream=File.OpenRead(f.Path);
                        string hash=Convert.ToHexString(SHA256.HashDataAsync(stream,token).AsTask().GetAwaiter().GetResult());
                        if(!seen.TryAdd(hash,f.Path) && ++hits<=200)log.AppendLine($"{seen[hash]}\r\n  = {f.Path}");
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){failed++;}
                }
            }
            log.AppendLine($"{hits} matches • first 200 shown • {failed} unreadable");
        }
        return log.ToString();
    }
}

public partial class MainWindow
{
    private void OpenStorage(object sender,RoutedEventArgs e)
    {
        if(_running){Warn("Wait for the current command to finish.");return;}
        var window=new StorageWindow(_admin,PreviewOnly.IsChecked==true){Owner=this};
        window.ShowDialog();
        if(window.Report!=null){Append(window.Report);_cleanup=window.Report;}
    }
}

public partial class StorageWindow : Window
{
    private readonly Dictionary<CheckBox,CleanupOption> _options=[];
    private readonly Dictionary<CleanupOption,List<Candidate>> _scan=[];
    private CancellationTokenSource? _job;
    private bool _deleting;
    private readonly bool _admin;
    internal string? Report;
    private readonly bool _preview;
    public StorageWindow(bool admin,bool preview=false)
    {
        InitializeComponent();
        _admin=admin;
        _preview=preview;
        if(_preview){Clean.Content="Preview only";Summary.Text="Preview mode • removal disabled.";}
        CleanNote.Text=$"Scan first, then select categories. Nothing is selected for you. Locked files are skipped, and app caches need the app closed. "+
            $"User items are for the Windows account {Environment.UserName}.";
        LargestButton.Content="Largest files on "+CleanupPlan.SystemDrive.TrimEnd('\\');
        foreach(var group in CleanupPlan.Options().GroupBy(o=>o.Group))
        {
            OptionsPanel.Children.Add(new TextBlock{Text=group.Key,Style=(Style)FindResource("Heading"),Margin=new Thickness(0,8,0,0)});
            var row=new WrapPanel();
            OptionsPanel.Children.Add(row);
            foreach(var option in group)
            {
                var box=new CheckBox{Foreground=Foreground,ToolTip=Describe(option),Margin=new Thickness(0,6,20,2)};
                box.Click+=(_,_)=>Preview();
                _options.Add(box,option);
                row.Children.Add(box);
            }
        }
        ResetOptions();
        Closing+=(_,e)=>{if(_deleting)e.Cancel=true;else _job?.Cancel();};
    }

    private static string Describe(CleanupOption option)
    {
        var folders=option.Areas().Select(a=>$"{a.Folder} • {a.Pattern}"+(a.Days>0?$" • {a.Days}+ days":""));
        return string.Join("\n",folders.Append(option.Note).Where(x=>x.Length>0).DefaultIfEmpty("Not found on this PC"));
    }

    // Clears the last scan so nothing stays selected from an older result.
    private void ResetOptions()
    {
        _scan.Clear();
        Clean.IsEnabled=false;
        foreach(var (box,option) in _options)
        {
            box.IsChecked=false;
            box.IsEnabled=_admin || !option.Admin;
            box.Content=option.Label+(option.Admin?" • Admin":"");
        }
    }

    private (CleanupOption Option,Candidate File)[] Selected()=>_options.Where(o=>o.Key.IsChecked==true && _scan.ContainsKey(o.Value))
        .SelectMany(o=>_scan[o.Value].Select(f=>(Option:o.Value,File:f))).DistinctBy(x=>x.File.Path,StringComparer.OrdinalIgnoreCase).ToArray();
    private void Preview()
    {
        var files=Selected();
        Clean.IsEnabled=!_preview && files.Length>0;
        Summary.Text=$"{files.Length:N0} selected files • estimated {Cleaner.Size(files.Sum(f=>f.File.Bytes))}";
        ShowFiles([..files.OrderByDescending(f=>f.File.Bytes).Select(f=>new FileRow(Cleaner.Size(f.File.Bytes),f.File.Written.ToLocalTime().ToString("d"),f.File.Path))]);
    }

    private void ShowFiles(List<FileRow> rows)
    {
        Files.ItemsSource=rows;
        Files.Visibility=Visibility.Visible;
        Log.Visibility=Visibility.Collapsed;
        Log.Clear();
        CopyButton.IsEnabled=rows.Count>0;
    }
    private void ShowText(string text)
    {
        Files.ItemsSource=null;
        Files.Visibility=Visibility.Collapsed;
        Log.Visibility=Visibility.Visible;
        Log.Text=text;
        CopyButton.IsEnabled=text.Length>0;
    }
    private void FileSelected(object sender,SelectionChangedEventArgs e)=>ShowButton.IsEnabled=!_preview && Files.SelectedItems.Count==1;
    private void CopyList(object sender,RoutedEventArgs e)
    {
        var rows=Files.SelectedItems.Count>0?Files.SelectedItems.Cast<FileRow>():Files.Items.Cast<FileRow>();
        try
        {
            Clipboard.SetText(Files.Visibility==Visibility.Visible?string.Join(Environment.NewLine,rows.Select(r=>$"{r.Size}\t{r.Date}\t{r.Path}")):Log.Text);
            Summary.Text="Copied. The list can contain user and file names.";
        }
        catch(ExternalException){Summary.Text="The clipboard is busy. Try again.";}
    }
    private void FileOpened(object sender,MouseButtonEventArgs e)
    {
        // Ignore double-clicks on the scroll bars.
        if(e.OriginalSource is FrameworkElement {DataContext:FileRow})ShowInFolder(sender,e);
    }
    private void ShowInFolder(object sender,RoutedEventArgs e)
    {
        if(_preview || Files.SelectedItem is not FileRow row || Files.SelectedItems.Count!=1)return;
        // A file name cannot contain a quote, so the path stays one argument.
        if(!File.Exists(row.Path) && !Directory.Exists(row.Path)){Summary.Text="That item is no longer there.";return;}
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
            $"/select,\"{row.Path}\""){UseShellExecute=false})?.Dispose();
    }

    private async void ViewChanged(object sender,RoutedEventArgs e)
    {
        if(SystemView==null || Clean==null || CleanTab==null || FindTab==null || SystemTab==null)return;
        static Visibility If(bool? on)=>on==true?Visibility.Visible:Visibility.Collapsed;
        CleanView.Visibility=ScanButton.Visibility=Clean.Visibility=If(CleanTab.IsChecked);
        FindView.Visibility=If(FindTab.IsChecked);
        SystemView.Visibility=If(SystemTab.IsChecked);
        if(SystemTab.IsChecked==true)await ReadWindows();
    }

    private async Task ReadWindows()
    {
        try
        {
            var (on,bytes)=CleanupPlan.Hibernation();
            HibernateText.Text=on
                ?$"On. The hibernation file uses {Cleaner.Size(bytes)}. Turning it off frees that space, but also turns off Hibernate and Fast Startup."
                :"Off. Turning it on brings back Hibernate and Fast Startup, and uses several GiB on the system drive.";
            HibernateButton.Tag=!on;
            HibernateButton.Content=(on?"Turn off hibernation…":"Turn on hibernation…")+(_admin?"":" • Admin");
            HibernateButton.IsEnabled=_admin && !_preview;
            var old=new DirectoryInfo(CleanupPlan.OldWindows);
            OldButton.Visibility=old.Exists?Visibility.Visible:Visibility.Collapsed;
            OldButton.IsEnabled=_admin && !_preview;
            if(!old.Exists){OldText.Text="None found on this PC.";return;}
            OldText.Text=$"{old.FullName} from {old.CreationTime:d}. Measuring…";
            long size=await Task.Run(()=>CleanupPlan.Measure(old.FullName,default));
            OldText.Text=$"{old.FullName} from {old.CreationTime:d} uses at least {Cleaner.Size(size)}. Windows normally removes it by itself after about 10 days."+
                (_admin?"":" Removing it needs administrator rights.");
        }
        catch(Exception ex){HibernateText.Text="Could not read Windows storage details. "+ex.Message;}
    }

    private async Task Busy(Func<CancellationToken,Task> action)
    {
        if(_job!=null)return;
        using var token=new CancellationTokenSource();
        _job=token;
        Commands.IsEnabled=false;
        Cancel.IsEnabled=!_deleting;
        Clean.IsEnabled=false;
        try { await action(token.Token); }
        catch(OperationCanceledException){ResetOptions();ShowText("");Summary.Text="Canceled. Nothing was removed.";}
        catch(Exception ex){Summary.Text="Operation incomplete.";ShowText(ex.Message);}
        finally{_job=null;Commands.IsEnabled=true;Cancel.IsEnabled=false;_deleting=false;}
    }
    private void CancelJob(object sender,RoutedEventArgs e)=>_job?.Cancel();
    private async void ScanClick(object sender,RoutedEventArgs e)=>await ScanAll();
    internal Task ScanAll()=>Busy(async token=>{
        ResetOptions();
        ShowText("");
        foreach(var (box,option) in _options)
        {
            if(option.Admin && !_admin)continue;
            Summary.Text="Checking "+option.Label+"…";
            try
            {
                if(await Task.Run(()=>CleanupPlan.Blocker(option),token) is string reason)
                {
                    long size=await Task.Run(()=>CleanupPlan.Estimate(option,token),token);
                    box.Content=$"{option.Label} • {(size>0?$"up to {Cleaner.Size(size)} • ":"")}{reason}";
                    box.IsEnabled=false;
                    continue;
                }
                var files=await Task.Run(()=>CleanupPlan.Scan(option,token),token);
                if(files==null){box.Content=option.Label+" • not found";box.IsEnabled=false;continue;}
                _scan[option]=files;
                box.Content=$"{option.Label} • {files.Count:N0} / {Cleaner.Size(files.Sum(f=>f.Bytes))}";
            }
            catch(Exception ex) when(ex is not OperationCanceledException){box.Content=option.Label+" • unavailable";box.IsEnabled=false;}
        }
        Summary.Text=$"Eligible • {Cleaner.Size(_scan.Values.SelectMany(x=>x).DistinctBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).Sum(x=>x.Bytes))}. Select categories to review.";
    });

    private async void CleanClick(object sender,RoutedEventArgs e)
    {
        var files=Selected();
        string notes=string.Join("\n",files.Select(f=>f.Option).Distinct().Where(o=>o.Note.Length>0).Select(o=>$"{o.Label}: {o.Note}"));
        if(_preview || files.Length==0 || MessageBox.Show(this,$"Permanently remove the {files.Length:N0} listed files ({Cleaner.Size(files.Sum(f=>f.File.Bytes))})?\n\n"+
            (notes.Length>0?notes+"\n\n":"")+"This bypasses the Recycle Bin. You cannot undo this action.",
            "Confirm cleanup",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        _deleting=true;
        await Busy(async _=>{
            Summary.Text="Rechecking files and removing approved items…";
            Report=await Task.Run(()=>RemoveAll(files));
            ResetOptions();
            ShowText(Report);Summary.Text="Finished • scan again before another cleanup.";
        });
    }

    internal static string RemoveAll((CleanupOption Option,Candidate File)[] files)
    {
        var sb=new StringBuilder("Cleanup results • logical file sizes and observed free space\r\n");
        var drives=files.Select(f=>Path.GetPathRoot(f.File.Path)!).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(d=>(Name:d,Before:new DriveInfo(d).AvailableFreeSpace)).ToArray();
        foreach(var group in files.GroupBy(f=>f.Option))
        {
            var items=group.Select(f=>f.File).ToArray();
            var (done,stopped)=CleanupPlan.Remove(group.Key,items);
            sb.AppendLine($"{group.Key.Label}  {done.Count:N0} removed • {items.Length-done.Count:N0} skipped • {Cleaner.Size(done.Sum(x=>x.Bytes))} removed"+
                (stopped==null?"":$" • stopped: {stopped}"));
        }
        foreach(var (name,before) in drives)
        {
            long after=new DriveInfo(name).AvailableFreeSpace;
            sb.AppendLine($"{name}  Free before {Cleaner.Size(before)} • after {Cleaner.Size(after)} • change {Cleaner.Size(after-before)}");
        }
        return sb.ToString();
    }

    private bool ReadLimit(out long bytes)
    {
        bool valid=int.TryParse(Limit.Text,out int mb) && mb is >=1 and <=1000000;
        bytes=(long)mb<<20;
        if(!valid)Summary.Text="Enter 1 to 1,000,000 MiB.";
        return valid;
    }
    // Shows a review list. These rows are never offered for removal.
    internal Task Review(string busy,Func<CancellationToken,List<FileRow>> read,Func<List<FileRow>,string> summary)=>Busy(async token=>{
        ResetOptions();
        ShowText("");
        Summary.Text=busy;
        var rows=await Task.Run(()=>read(token),token);
        ShowFiles(rows);
        Summary.Text=summary(rows);
    });
    private async void LargestClick(object sender,RoutedEventArgs e)
    {
        if(!ReadLimit(out long bytes))return;
        await Review("Finding the largest files • read only • this can take a minute…",t=>CleanupPlan.Largest(CleanupPlan.SystemDrive,bytes,200,t),
            r=>$"{r.Count} largest files{(r.Count==200?" (first 200)":"")} • review only"+(_admin?"":" • folders you cannot open are skipped"));
    }
    private async void DownloadsClick(object sender,RoutedEventArgs e)=>
        await Review("Checking Downloads • read only…",t=>CleanupPlan.OldItems(CleanupPlan.Downloads(),90,t),
            r=>$"{r.Count} old items in Downloads for {Environment.UserName} • review only");
    private async void ProfilesClick(object sender,RoutedEventArgs e)=>
        await Review("Measuring user profiles • read only…",t=>CleanupPlan.Users(_admin,t),r=>$"{r.Count} user profiles • size, last loaded, folder • review only");

    private async void AnalyzeClick(object sender,RoutedEventArgs e)
    {
        if(!ReadLimit(out long bytes))return;
        var dialog=new OpenFolderDialog { Title="Choose a local folder for read-only analysis" };
        if(dialog.ShowDialog(this)!=true)return;
        var root=dialog.FolderName;
        bool hash=Duplicates.IsChecked==true;
        await Busy(async token=>{
            ResetOptions();
            Summary.Text="Analyzing • no files will be removed.";
            ShowText("");
            ShowText(await Task.Run(()=>Cleaner.Analyze(root,bytes,hash,token),token));
            Summary.Text="Folder analysis • "+root;
        });
    }

    private async void HibernateClick(object sender,RoutedEventArgs e)
    {
        bool on=HibernateButton.Tag is true;
        if(_preview || !_admin || MessageBox.Show(this,on?"Turn on hibernation? Windows will create its hibernation file again."
            :"Turn off hibernation?\n\nThis also turns off Fast Startup, so starting this PC may take longer. A sleeping laptop whose battery runs out will lose unsaved work.\n\nYou can turn it back on here.",
            "Hibernation",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        await Busy(async _=>{
            Cancel.IsEnabled=false;
            await Task.Run(()=>CleanupPlan.SetHibernation(on));
            string result=$"Hibernation turned {(on?"on":"off")}.";
            Report=(Report==null?"":Report+"\r\n")+result;
            Summary.Text=result;
        });
        await ReadWindows();
    }

    // Windows owns these files, so its own cleanup removes them. The user makes the final choice there.
    private void OldWindowsClick(object sender,RoutedEventArgs e)
    {
        if(_preview || !_admin || MessageBox.Show(this,"After the previous Windows version is removed, this PC cannot go back to it. Any personal files left in Windows.old are removed too.\n\n"+
            "Disk Cleanup will open. Select \"Previous Windows installation(s)\", review the other choices, then select OK.\n\nOpen Disk Cleanup?",
            "Previous Windows version",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cleanmgr.exe"),"/d "+CleanupPlan.SystemDrive.TrimEnd('\\')){UseShellExecute=true})?.Dispose();}
        catch(Exception ex){MessageBox.Show(this,ex.Message,Title);}
    }
    private void OpenNative(object sender,RoutedEventArgs e)
    {
        try
        {
            if(_preview){Summary.Text="Preview mode • Windows tools are disabled.";return;}
            string tag=(string)((Button)sender).Tag;
            var info=tag switch{
                "bin"=>new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"shell:RecycleBinFolder"),
                "opt"=>new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"dfrgui.exe")),
                "cleanup"=>new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cleanmgr.exe")),
                "profiles"=>new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"SystemPropertiesAdvanced.exe")),
                "cache"=>new ProcessStartInfo("ms-settings:storagesense"),
                _=>new ProcessStartInfo("ms-settings:storagepolicies")
            };
            info.UseShellExecute=true;
            Process.Start(info)?.Dispose();
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,Title);}
    }
}
