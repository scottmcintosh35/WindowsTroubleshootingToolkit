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
    private readonly Dictionary<CheckBox,Area> _areas=[];
    private readonly Dictionary<Area,List<Candidate>> _scan=[];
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
        var user=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach(var area in new Area[]{
            new("User temporary files",Path.Combine(user,"Temp"),"*.tmp",7),
            new("User Temp including subfolders (all types, 7+ days)",Path.Combine(user,"Temp"),"*",7,Recursive:true),
            new("Windows temporary files",Path.Combine(win,"Temp"),"*.tmp",7,true),
            new("Thumbnail cache",Path.Combine(user,@"Microsoft\Windows\Explorer"),"thumbcache_*.db",7),
            new("Application crash dumps",Path.Combine(user,"CrashDumps"),"*.dmp",30),
            new("Windows minidumps",Path.Combine(win,"Minidump"),"*.dmp",30,true)})
        {
            var box=new CheckBox {IsChecked=false,Content=area.Label+(area.Admin?" • Admin":""),Foreground=Foreground,
                IsEnabled=admin||!area.Admin,ToolTip=$"{area.Folder} • {area.Pattern} • {area.Days}+ days",
                Margin=new Thickness(0,6,20,6)};
            box.Click+=(_,_)=>Preview();
            _areas.Add(box,area);
            OptionsPanel.Children.Add(box);
        }
        Closing+=(_,e)=>{if(_deleting)e.Cancel=true;else _job?.Cancel();};
    }

    private Candidate[] Selected()=>_areas.Where(a=>a.Key.IsChecked==true && _scan.ContainsKey(a.Value))
        .SelectMany(a=>_scan[a.Value]).DistinctBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).ToArray();
    private void Preview()
    {
        var files=Selected();
        Clean.IsEnabled=!_preview && files.Length>0;
        Summary.Text=$"{files.Length:N0} selected files • estimated {Cleaner.Size(files.Sum(f=>f.Bytes))}";
        Log.Text=string.Join(Environment.NewLine,files.Select(x=>$"{Cleaner.Size(x.Bytes)}   {x.Path}"));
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
        catch(OperationCanceledException){_scan.Clear();Summary.Text="Scan canceled. Scan again to continue.";}
        catch(Exception ex){Summary.Text="Operation incomplete.";Log.Text=ex.Message;}
        finally{_job=null;Commands.IsEnabled=true;Cancel.IsEnabled=false;_deleting=false;}
    }
    private void CancelJob(object sender,RoutedEventArgs e)=>_job?.Cancel();
    private async void ScanClick(object sender,RoutedEventArgs e)
    {
        await Busy(async token=>{
            _scan.Clear();
            foreach(var (check,a) in _areas){check.IsChecked=false;check.Content=a.Label+(a.Admin?" • Admin":"");}
            Log.Clear();Summary.Text="Checking eligible files…";
            foreach(var (box,area) in _areas)
            {
                box.IsChecked=false;
                if(area.Admin && !_admin)continue;
                try
                {
                    var files=await Task.Run(()=>Cleaner.Scan(area,token),token);
                    _scan[area]=files;
                    box.Content=$"{area.Label} • {files.Count} / {Cleaner.Size(files.Sum(f=>f.Bytes))}";
                }
                catch(Exception ex) when(ex is not OperationCanceledException){box.Content=area.Label+" • unavailable";}
            }
            Summary.Text=$"Eligible • {Cleaner.Size(_scan.Values.SelectMany(x=>x).DistinctBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).Sum(x=>x.Bytes))}. Select categories to review.";
        });
    }
    private async void CleanClick(object sender,RoutedEventArgs e)
    {
        var files=Selected();
        if(_preview || files.Length==0 || MessageBox.Show(this,$"Permanently remove the {files.Length} listed files ({Cleaner.Size(files.Sum(f=>f.Bytes))})?\n\nThis bypasses the Recycle Bin. You cannot undo this action.",
            "Confirm cleanup",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        _deleting=true;
        await Busy(async _=>{
            Summary.Text="Rechecking files and removing approved items…";
            Report=await Task.Run(()=>{
                var sb=new StringBuilder("Cleanup results • logical file sizes and observed free space\r\n");
                foreach(var group in files.GroupBy(f=>Path.GetPathRoot(f.Path)!))
                {
                    var drive=new DriveInfo(group.Key);
                    long before=drive.AvailableFreeSpace;
                    var done=group.Where(Cleaner.Remove).ToArray();
                    long after=drive.AvailableFreeSpace;
                    sb.AppendLine($"{group.Key}  {done.Length} removed • {group.Count()-done.Length} skipped • {Cleaner.Size(done.Sum(x=>x.Bytes))} removed");
                    sb.AppendLine($"Free before {Cleaner.Size(before)} • after {Cleaner.Size(after)} • change {Cleaner.Size(after-before)}");
                }
                return sb.ToString();
            });
            _scan.Clear();
            foreach(var (box,a) in _areas){box.IsChecked=false;box.Content=a.Label;}
            Log.Text=Report;Summary.Text="Finished • scan again before another cleanup.";
        });
    }
    private async void AnalyzeClick(object sender,RoutedEventArgs e)
    {
        if(!int.TryParse(Limit.Text,out int mb)||mb<1||mb>1000000){Summary.Text="Enter 1 to 1,000,000 MiB.";return;}
        var dialog=new OpenFolderDialog { Title="Choose a local folder for read-only analysis" };
        if(dialog.ShowDialog(this)!=true)return;
        var root=dialog.FolderName;
        bool hash=Duplicates.IsChecked==true;
        await Busy(async token=>{
            _scan.Clear();
            foreach(var (box,a) in _areas){box.IsChecked=false;box.Content=a.Label;}
            Summary.Text="Analyzing • no files will be removed.";
            Log.Clear();
            Log.Text=await Task.Run(()=>Cleaner.Analyze(root,(long)mb<<20,hash,token),token);
            Summary.Text="Folder analysis • "+root;
        });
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
                "cache"=>new ProcessStartInfo("ms-settings:storagesense"),
                _=>new ProcessStartInfo("ms-settings:storagepolicies")
            };
            info.UseShellExecute=true;
            Process.Start(info)?.Dispose();
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,Title);}
    }
}
