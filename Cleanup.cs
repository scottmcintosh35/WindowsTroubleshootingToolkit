using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WindowsTroubleshootingToolkit;

// One cleanup check box. Folders are listed at scan time because app profiles can change.
internal record CleanupOption(string Group,string Label,Func<Area[]> Areas,bool Admin=false,string Note="",
    string App="",string[]? Processes=null,bool Updates=false);

internal record FileRow(string Size,string Date,string Path)
{
    public override string ToString()=>$"{Size}, {Date}, {Path}";
}

internal static class CleanupPlan
{
    // Tests replace these two checks. Everything else reads the real state.
    internal static Func<string,bool> Running=ProcessRunning;
    internal static Func<bool> RestartPending=PendingRestart;
    private static readonly string[] BrowserCaches=["Cache","Code Cache","GPUCache"];
    private const string CacheNote="Passwords, history, cookies and bookmarks are kept. Pages may load slower the first time.";

    public static CleanupOption[] Options()
    {
        var user=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return Options(user,Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),win,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
    }

    internal static CleanupOption[] Options(string user,string roaming,string win,string shared)
    {
        static Func<Area[]> One(string label,string folder,string pattern,int days,bool admin=false,bool recursive=false)=>
            ()=>[new(label,folder,pattern,days,admin,recursive)];
        CleanupOption Cache(string app,string[] processes,Func<IEnumerable<string>> folders)=>
            new("App caches",app+" cache",()=>[..folders().Select(f=>new Area(app+" cache",f,"*",0,Recursive:true))],
                Note:app=="Teams"?"Teams keeps you signed in. It may start slower the first time.":CacheNote,App:app,Processes:processes);
        const string temp="Temporary files",windows="Windows leftovers";
        return [
            new(temp,"User temporary files",One("User temporary files",Path.Combine(user,"Temp"),"*.tmp",7)),
            new(temp,"User Temp including subfolders (all types, 7+ days)",One("User Temp",Path.Combine(user,"Temp"),"*",7,recursive:true)),
            new(temp,"Windows temporary files",One("Windows temporary files",Path.Combine(win,"Temp"),"*.tmp",7,true),true),
            new(temp,"Thumbnail cache",One("Thumbnail cache",Path.Combine(user,@"Microsoft\Windows\Explorer"),"thumbcache_*.db",7)),
            new(temp,"Application crash dumps",One("Application crash dumps",Path.Combine(user,"CrashDumps"),"*.dmp",30)),
            new(temp,"Windows minidumps",One("Windows minidumps",Path.Combine(win,"Minidump"),"*.dmp",30,true),true),
            Cache("Chrome",["chrome"],()=>Profiles(Path.Combine(user,@"Google\Chrome\User Data"),BrowserCaches,"Default","Profile *","Guest Profile")),
            Cache("Edge",["msedge"],()=>Profiles(Path.Combine(user,@"Microsoft\Edge\User Data"),BrowserCaches,"Default","Profile *","Guest Profile")),
            Cache("Firefox",["firefox"],()=>Profiles(Path.Combine(user,@"Mozilla\Firefox\Profiles"),["cache2"],"*")),
            Cache("Teams",["ms-teams","Teams"],()=>
                Profiles(Path.Combine(user,@"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView"),BrowserCaches,"Default","WV2Profile_*")
                .Concat(Profiles(Path.Combine(roaming,"Microsoft"),BrowserCaches,"Teams"))),
            new(windows,"Windows Update downloads (14+ days)",One("Windows Update downloads",Path.Combine(win,@"SoftwareDistribution\Download"),"*",14,true,true),true,
                "Windows downloads an update again if it still needs it.",Updates:true),
            new(windows,"Old servicing logs (7+ days)",One("Old servicing logs",Path.Combine(win,@"Logs\CBS"),"CbsPersist_*",7,true),true,
                "The current CBS.log is kept. Keep the old logs if you are still investigating a failed update."),
            new(windows,"My error reports (30+ days)",()=>Reports(Path.Combine(user,@"Microsoft\Windows\WER"),false)),
            new(windows,"Windows error reports (30+ days)",()=>Reports(Path.Combine(shared,@"Microsoft\Windows\WER"),true),true)
        ];
    }

    private static Area[] Reports(string root,bool admin)=>
        [..new[]{"ReportArchive","ReportQueue"}.Select(f=>new Area("Error reports",Path.Combine(root,f),"*",30,admin,true))];

    // Only named cache folders inside recognized profiles. Never the profile itself.
    private static IEnumerable<string> Profiles(string root,string[] caches,params string[] names)
    {
        if(!Directory.Exists(root))return [];
        var options=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
        return names.SelectMany(name=>Directory.EnumerateDirectories(root,name,options))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(profile=>caches.Select(cache=>Path.Combine(profile,cache))).Where(Directory.Exists).ToArray();
    }

    // Explains why this option cannot be cleaned right now, or returns null.
    public static string? Blocker(CleanupOption option)
    {
        if(option.Processes?.Any(Running)==true)return $"close {option.App} first";
        if(!option.Updates)return null;
        if(RestartPending())return "restart the PC first";
        return Running("TiWorker")?"Windows is installing updates":null;
    }

    private static bool ProcessRunning(string name)
    {
        using var self=Process.GetCurrentProcess();
        var found=Process.GetProcessesByName(name);
        try
        {
            // Servicing runs in session 0. Other users' apps do not use this user's cache.
            return found.Any(p=>name=="TiWorker" || p.SessionId==self.SessionId);
        }
        finally{foreach(var p in found)p.Dispose();}
    }

    private static bool PendingRestart()
    {
        foreach(var key in new[]{@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"})
        {
            using var found=Registry.LocalMachine.OpenSubKey(key);
            if(found!=null)return true;
        }
        return false;
    }

    public static List<Candidate>? Scan(CleanupOption option,CancellationToken token)
    {
        var areas=option.Areas().Where(a=>Directory.Exists(a.Folder)).ToArray();
        return areas.Length==0?null:[..areas.SelectMany(a=>Cleaner.Scan(a,token))];
    }

    public static long Estimate(CleanupOption option,CancellationToken token)=>
        option.Areas().Where(a=>Directory.Exists(a.Folder)).Sum(a=>Measure(a.Folder,token));

    // Checks again as it goes, so opening the app partway through stops its cleanup.
    public static (List<Candidate> Done,string? Stopped) Remove(CleanupOption option,IReadOnlyList<Candidate> files)
    {
        List<Candidate> done=[];
        for(int i=0;i<files.Count;i++)
        {
            if(i%100==0 && Blocker(option) is string reason)return (done,reason);
            if(Cleaner.Remove(files[i]))done.Add(files[i]);
        }
        return (done,null);
    }

    // Cloud-only files take no local space. The two extra bits mark OneDrive placeholders.
    private const FileAttributes NotLocal=FileAttributes.Offline|(FileAttributes)0x40000|(FileAttributes)0x400000;
    private static EnumerationOptions Walk()=>new(){RecurseSubdirectories=true,IgnoreInaccessible=true,
        AttributesToSkip=FileAttributes.ReparsePoint};

    public static long Measure(string folder,CancellationToken token)
    {
        long total=0;
        foreach(long size in new FileSystemEnumerable<long>(folder,static (ref FileSystemEntry e)=>e.Length,Walk()){
            ShouldIncludePredicate=static (ref FileSystemEntry e)=>!e.IsDirectory && (e.Attributes&NotLocal)==0})
        {
            token.ThrowIfCancellationRequested();
            total+=size;
        }
        return total;
    }

    public static List<FileRow> Largest(string root,long minimum,int top,CancellationToken token)
    {
        // Split the drive two folders deep and search a few branches at once.
        var shallow=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
        List<(string Folder,bool Deep)> work=[(root,false)];
        foreach(var first in Directory.EnumerateDirectories(root,"*",shallow))
        {
            work.Add((first,false));
            foreach(var second in Directory.EnumerateDirectories(first,"*",shallow))
            {
                work.Add((second,false));
                foreach(var third in Directory.EnumerateDirectories(second,"*",shallow))work.Add((third,true));
            }
        }
        var heap=new PriorityQueue<(long Size,DateTime Date,string Path),long>();
        var parallel=new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,4),CancellationToken=token};
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(work,System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering),parallel,item=>
        {
            var files=new FileSystemEnumerable<(long Size,DateTime Date,string Path)?>(item.Folder,
                (ref FileSystemEntry e)=>e.Length>=minimum?(e.Length,e.LastWriteTimeUtc.LocalDateTime,e.ToFullPath()):null,item.Deep?Walk():shallow){
                ShouldIncludePredicate=static (ref FileSystemEntry e)=>!e.IsDirectory && (e.Attributes&(NotLocal|FileAttributes.System))==0};
            foreach(var file in files)
            {
                token.ThrowIfCancellationRequested();
                if(file is not {} f)continue;
                lock(heap)
                {
                    heap.Enqueue(f,f.Size);
                    if(heap.Count>top)heap.Dequeue();
                }
            }
        });
        return [..heap.UnorderedItems.Select(x=>x.Element).OrderByDescending(x=>x.Size).ThenBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).Select(x=>Row(x.Size,x.Date,x.Path))];
    }

    private static FileRow Row(long size,DateTime date,string path)=>new(Cleaner.Size(size),date.ToString("d"),path);

    // Lists top-level items. A folder counts as old only when nothing inside it is newer.
    public static List<FileRow> OldItems(string folder,int days,CancellationToken token)
    {
        var cutoff=DateTime.UtcNow.AddDays(-days);
        var rows=new List<(long Size,DateTime Date,string Path)>();
        var top=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System};
        foreach(var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*",top))
        {
            token.ThrowIfCancellationRequested();
            var newest=Newest(item);
            long size=0;
            if(item is FileInfo file){if((file.Attributes&NotLocal)!=0)continue;size=file.Length;}
            else if(newest<=cutoff)
                foreach(var child in ((DirectoryInfo)item).EnumerateFiles("*",Walk()))
                {
                    token.ThrowIfCancellationRequested();
                    if(Newest(child)>newest)newest=Newest(child);
                    if((child.Attributes&NotLocal)==0)size+=child.Length;
                }
            if(newest<=cutoff)rows.Add((size,newest.ToLocalTime(),item.FullName));
        }
        return [..rows.OrderByDescending(x=>x.Size).Select(x=>Row(x.Size,x.Date,x.Path))];
        static DateTime Newest(FileSystemInfo i)=>i.LastWriteTimeUtc>i.CreationTimeUtc?i.LastWriteTimeUtc:i.CreationTimeUtc;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    private static extern string SHGetKnownFolderPath(in Guid id,uint flags,IntPtr token);
    public static string Downloads()=>SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"),0,IntPtr.Zero);

    public static List<FileRow> Users(bool admin,CancellationToken token)
    {
        var rows=new List<(long Size,FileRow Row)>();
        var mine=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        using var list=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        foreach(var sid in list?.GetSubKeyNames()??[])
        {
            // Local and domain accounts, then Microsoft Entra accounts. Skips services and app pools.
            if(!sid.StartsWith("S-1-5-21-",StringComparison.Ordinal) && !sid.StartsWith("S-1-12-1-",StringComparison.Ordinal))continue;
            using var key=list!.OpenSubKey(sid);
            if(key?.GetValue("ProfileImagePath") is not string path)continue;
            using var loaded=Registry.Users.OpenSubKey(sid);
            string used=loaded!=null?"signed in now":key.GetValue("LocalProfileLoadTimeHigh") is int high && key.GetValue("LocalProfileLoadTimeLow") is int low
                ?LoadTime(high,low):"unknown";
            if(!Directory.Exists(path)){rows.Add((-1,new("folder missing",used,path)));continue;}
            if(!admin && !path.Equals(mine,StringComparison.OrdinalIgnoreCase)){rows.Add((-1,new("needs admin",used,path)));continue;}
            long size=Measure(path,token);
            rows.Add((size,new(Cleaner.Size(size),used,path)));
        }
        return [..rows.OrderByDescending(x=>x.Size).Select(x=>x.Row)];
    }

    internal static string LoadTime(int high,int low)
    {
        long ticks=((long)high<<32)|(uint)low;
        return ticks<=0?"unknown":DateTime.FromFileTimeUtc(ticks).ToLocalTime().ToString("d");
    }

    private static readonly string Drive=Path.GetPathRoot(Environment.SystemDirectory)!;
    public static string SystemDrive=>Drive;
    public static string OldWindows=>Path.Combine(Drive,"Windows.old");

    public static (bool On,long Bytes) Hibernation()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        bool on=(key?.GetValue("HibernateEnabled")??key?.GetValue("HibernateEnabledDefault")) is int value && value!=0;
        // The file is locked, so read its size from the folder listing.
        long size=new DirectoryInfo(Drive).EnumerateFiles("hiberfil.sys").Select(f=>f.Length).FirstOrDefault();
        return (on,size);
    }

    public static ProcessStartInfo HibernationCommand(bool on)=>new(Path.Combine(Environment.SystemDirectory,"powercfg.exe"))
        {ArgumentList={"/hibernate",on?"on":"off"},UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};

    public static void SetHibernation(bool on)
    {
        using var process=Process.Start(HibernationCommand(on))??throw new Win32Exception("powercfg did not start.");
        var error=process.StandardError.ReadToEndAsync();
        var output=process.StandardOutput.ReadToEndAsync();
        if(!process.WaitForExit(30000)){process.Kill();throw new TimeoutException("powercfg did not finish.");}
        if(process.ExitCode!=0)throw new IOException($"powercfg failed with exit code {process.ExitCode}. {(error.Result+output.Result).Trim()}");
    }
}
