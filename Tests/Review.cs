using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsTroubleshootingToolkit;

// Compile only in a disposable working copy. Never launch a catalog command.
public partial class MainWindow
{
    internal static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Render(Window w, int width, int height, string file)
    {
        var g=(Grid)w.Content;
        g.Background=w.Background;
        g.Measure(new Size(width,height));
        g.Arrange(new Rect(0,0,width,height));
        g.UpdateLayout();
        var b=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        b.Render(g);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(b));
        using var stream=File.Create(file+".png");
        encoder.Save(stream);
    }

    [STAThread] public static int Main()
    {
        try
        {
            var app=new App { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var defaults=Catalog.Defaults();
            var stock=Catalog.Parse(defaults);
            Check(stock.Count==162 && stock.Take(105).All(t=>t.AddedIn!="1.6"),"catalog");
            foreach(var t in stock.Skip(105).Take(9))
            {
                var step=CommandPlan.Build(t,new System.Collections.Generic.Dictionary<string,string>()).Single();
                Check(t.NeedsAdmin && Maintenance.Admin(step) &&
                    t.Confirm==Maintenance.Change(step) && step.FileName.StartsWith(Environment.SystemDirectory),
                    t.Label);
            }
            Check(stock[7].Confirm && stock[8].Confirm && stock[4].Confirm,"legacy repairs prompt");
            Check(Maintenance.Change(new CommandStep("DISM.exe",["/Online","/Cleanup-Image","/RestoreHealth"])),"resolved policy");
            Check(stock.Where(t=>t.Command.StartsWith("shutdown")).All(t=>t.Confirm && t.NeedsAdmin),"remote guards");
            var old=JsonSerializer.Serialize(stock.Take(105)).Replace("Ping a device","Custom ping");
            Check(!File.Exists(Catalog.Location) && Catalog.Load(defaults,out _).Count==162 && !File.Exists(Catalog.Location),"first launch without catalog write");
            File.WriteAllText(Catalog.Location,defaults);
            Check(Catalog.Load(defaults.Replace("Ping a device","Updated ping"),out _)[0].Label=="Updated ping","old full copy inherits update");
            File.WriteAllText(Catalog.Location,"{");
            Check(Catalog.Startup(defaults,out var warning).Count==162 && warning!.Contains("Cannot load") && File.ReadAllText(Catalog.Location)=="{","invalid catalog preserved");
            try
            {
                File.WriteAllText(Catalog.Location,old);
                var upgraded=Catalog.Load(defaults,out var notice);
                Check(upgraded.Count==162 && upgraded[0].Label=="Custom ping" && notice!=null &&
                    File.ReadAllText(Catalog.Location)==old,"non-destructive upgrade");
            }
            finally { File.WriteAllText(Catalog.Location,defaults); }
            var path=Path.Combine(AppContext.BaseDirectory,Guid.NewGuid().ToString("N")+".json");
            var prefs=new Preferences(path);
            prefs.Record(stock[0],"Exit 0");
            Check(!File.Exists(path),"history off by default");
            var w=new MainWindow(prefs);
            w.LoadCatalog();
            w._category="Repair & Maintenance";
            w.Filter();
            Check(w.Cards.Items.Count==12,"repair category");
            Render(w,1120,780,"repair");
            Check(w.ConsoleDivider.Focusable && w.HeaderIcon.Source!=null,"resizable console and icon");
            w.ResetConsoleSize();
            var d=new Dashboard();
            Check(d.Content!=null,"dashboard loads");
            var click=new RoutedEventArgs(Button.ClickEvent);
            w.FavoriteClick(new Button { DataContext=w._tools[0] },click);
            w._category=FavoritesFilter;
            w.Filter();
            Check(click.Handled && w.Cards.Items.Count==1 && !w._running && w._selected==null &&
                new Preferences(path).Data.Favorites.Contains(stock[0].Id),"favorite persists without execution");
            prefs.Save(prefs.Data with { Remember=true,Wrap=true,Size=19,Follow=false });
            w.ApplyConsole();
            Check(w.ConsoleBox.FontSize==19 && w.ConsoleBox.TextWrapping==TextWrapping.Wrap,"console preferences");
            for(int i=0;i<52;i++) prefs.Record(stock[0],"Exit "+i);
            var other=new Preferences(path);
            var disk=File.ReadAllText(path);
            Check(other.Data.Recent.Count==50 && other.Data.Recent.First().Result=="Exit 51" &&
                !disk.Contains("Ping") && !disk.Contains("127.0.0.1") && !disk.Contains("{host}"),"history cap and privacy");
            var settings=new SettingsWindow(prefs,stock);
            Render(settings,598,570,"settings");
            Check(settings.History.Text.Contains(stock[0].Label),"resolve names from local catalog");
            prefs.Save(prefs.Data with { Recent=[] });
            Check(new Preferences(path).Data.Recent.Count==0,"clear persists");
            try { other.Record(stock[0],"Exit 0");throw new Exception("Stale history"); } catch(IOException){}
            prefs.Record(stock[0],"Exit 0");
            prefs.Save(prefs.Data with { Remember=false });
            Check(new Preferences(path).Data.Recent.Count==0,"disable removes history");
            w._category=null;w.Filter();
            Render(w,770,596,"compact");
            var fake=new Reading(90,89,null,100,11,TimeSpan.FromHours(9));
            var snap=Health.Evaluate(fake,9,12L<<30,"Pending <test>",DateTimeOffset.UtcNow);
            Check(snap.Checks.Count==6 && snap.Checks.Count(c=>c.Status=="Review")==3 &&
                snap.Checks.Count(c=>c.Status=="Unknown")==1,"thresholds and missing counters");
            Check(snap.Export(true).Contains("&lt;test&gt;") && !snap.Export(true).Contains("<test>"),"HTML escaping");
            var edge=Health.Evaluate(fake,10,5L<<30,"Unknown",DateTimeOffset.UtcNow);
            Check(edge.Checks[0].Status=="OK" && edge.Checks[1].Status=="Unknown","free space boundary and inaccessible flags");
            var unavailable=Health.Evaluate(fake,null,null,"Unknown",DateTimeOffset.UtcNow);
            Check(unavailable.Checks[0].Status=="Unknown","unavailable volume");
            var canceled=new System.Threading.CancellationToken(true);
            try { Health.CaptureAsync(canceled).GetAwaiter().GetResult();throw new Exception("Cancellation ignored"); }
            catch(OperationCanceledException){Check(true,"cancel safely");}
            var live=System.Threading.Tasks.Task.Run(()=>Health.CaptureAsync(default)).GetAwaiter().GetResult();
            Check(live.Checks.Count==6 && live.Checks.Any(x=>x.Status=="OK" || x.Status=="Review"),"live read-only sample");
            Check(JsonDocument.Parse(live.Export(false)).RootElement.GetProperty("Checks").GetArrayLength()==6,"diagnostic JSON");
            Check(!live.Export(false).Contains(Environment.MachineName,StringComparison.OrdinalIgnoreCase)
                && !live.Export(true).Contains(Environment.MachineName,StringComparison.OrdinalIgnoreCase),"hostname omitted");
            File.WriteAllText("mock.html",snap.Export(true));
            File.WriteAllText("mock.json",snap.Export(false));
            var health=new HealthWindow();
            Check(!health.Export.IsEnabled,"no export before result");
            health.Display(snap);
            Render(health,785,700,"health");
            Check(health.Export.IsEnabled && health.Results.Items.Count==6,"report ready");
            Render(health,524,396,"health-small");
            Check(health.Scroller.ScrollableHeight>0,"compact health scrolling");
            Check(stock[7].AccessibleLabel.Contains("administrator required") && w.HealthButton.Focusable,"keyboard and safety labels");
            w.ConsoleBox.Clear();
            w.AppendBlock(new string('x',550000));
            Check(w.ConsoleBox.Text.Length<=500000,"bounded console");
            Check(InventoryReport.Build([new InventoryRow("Test","Input","=1+2")],null,DateTimeOffset.UtcNow,null,false)
                .Contains("'=1+2"),"inventory CSV formula guard");
            Check(Catalog.Parse(defaults).Select(t=>t.Id).Distinct().Count()==162,"unique stock IDs");
            var storage=new StorageWindow(false);
            Render(storage,840,670,"cleanup");
            Check(!storage.Clean.IsEnabled,"cleanup starts locked");
            var sandbox=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,Guid.NewGuid().ToString("N"))).FullName;
            var area=new Area("Fixture",sandbox,"*.tmp",0);
            var temp=Path.Combine(sandbox,"fixture.tmp");
            File.WriteAllText(temp,"dummy");
            File.WriteAllText(Path.Combine(sandbox,"keep.txt"),"dummy");
            Check(Cleaner.Scan(area with {Days=7},default).Count==0,"recent files protected");
            var fixture=Cleaner.Scan(area,default).Single();
            Check(Cleaner.Analyze(sandbox,1,true,default).Contains("1 matches"),"duplicate detection");
            using(var locked=File.Open(temp,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                Check(!Cleaner.Remove(fixture),"locked file protected");
            File.AppendAllText(temp,"changed");
            Check(!Cleaner.Remove(fixture),"changed file protected");
            Check(Cleaner.Remove(Cleaner.Scan(area,default).Single()) && !File.Exists(temp)
                && File.Exists(Path.Combine(sandbox,"keep.txt")),"only disposable eligible fixture removed");
            var modern=JsonSerializer.Serialize(stock.Take(114));
            File.WriteAllText(Catalog.Location,modern);
            try
            {
                var merged=Catalog.Load(defaults,out _);
                Check(merged.Count==stock.Count && File.ReadAllText(Catalog.Location)==modern,"unchanged 2.0 catalog");
            } finally { File.WriteAllText(Catalog.Location,defaults); }
            var additions=stock.Skip(114).ToArray();
            Check(additions.Length==FieldActions.Items.Count,"every extension has a recipe");
            foreach(var card in additions)
            {
                var plan=CommandPlan.Build(card,card.Inputs.ToDictionary(x=>x.Key,x=>x.DefaultVal!));
                Check(plan.Count>0 && plan.All(x=>x.FileName.StartsWith(Environment.SystemDirectory)),card.Label+" plan");
                if(card.Confirm)
                {
                    try { FieldActions.Validate(new Tool{Label=card.Label,Description="test",Category="test",Command=card.Command,Confirm=false,NeedsAdmin=true});
                        throw new Exception("Confirmation bypass"); } catch(InvalidDataException){}
                }
            }
            var sequence=CommandPlan.Build(stock.Single(t=>t.Command=="toolkit:guided-repair"),new System.Collections.Generic.Dictionary<string,string>());
            Check(sequence.Count==2 && sequence[0].FileName.EndsWith("dism.exe") && sequence[1].FileName.EndsWith("sfc.exe"),"repair order");
            w.ConsoleBox.Clear();
            w.ApplyWorkspace();
            w.Navigate("Home");
            w.Machine.Text="WORKSTATION   /   Windows";
            w.MachineInfo.Text="Storage and uptime available on this PC";
            w.Append("Loaded 162 tools. Select a card to begin.");
            Render(w,1220,820,"home");
            w.Navigate("Network");
            Check(w.Cards.Items.OfType<Tool>().Any(t=>t.Command.StartsWith("toolkit:subnet")),"network navigation");
            w.Navigate("Home");
            w.ToggleMode(w,new RoutedEventArgs());
            Check(w.Cards.Items.OfType<Tool>().All(t=>!t.NeedsAdmin && !t.Confirm),"standard view");
            w.ToggleMode(w,new RoutedEventArgs());
            Check(w.Cards.Items.Count==162,"technician view");
            Check(ReleaseMessage("v"+(Version.Parse(BuildInfo.Version).Major+1)+".0.0").Contains("available") && ReleaseMessage("v"+BuildInfo.Version).Contains("No newer"),"offline version comparisons");
            Check(Ticket(snap,"Test Org",true).Contains(Environment.MachineName) && Ticket(snap,"Test Org",true).Contains("Test Org"),"ticket preview");
            var custom=Catalog.Parse(old)[0];
            Check(w.CustomConfirmation(custom,true) && !w.CustomConfirmation(custom,false),"elevated custom prompt");
            var offered=w._tools.Where(Eligible).ToList();
            Check(offered.All(t=>!t.OpenWindow && t.Inputs.Count==0 && !t.Command.Contains("shutdown")),"profile restrictions");
            var pro=new ProfilesWindow(prefs,offered,true);
            Render(pro,824,590,"profiles");
            w.PreviewOnly.IsChecked=true;
            w.ConsoleBox.Clear();
            var safe=w._tools.Where(t=>t.Command is "toolkit:top-ram" or "toolkit:top-cpu").ToList();
            Check(safe.Count==2,"profile fixture");
            prefs.Save(prefs.Data with { Remember=true,Profiles=new(){["Fixture"]=safe.Select(t=>t.Id).ToArray()} });
            w.RunProfile(safe).GetAwaiter().GetResult();
            Check(w.ConsoleBox.Text.Split("PREVIEW ONLY").Length==3 && prefs.Data.Recent.Count==0 && !w._running && !w._batch,"preview skips execution and history");
            Check(new Preferences(path).Data.Profiles["Fixture"].SequenceEqual(safe.Select(t=>t.Id)),"profile persists in order");
            w.Navigate("Repairs");
            w.ConsoleBox.Clear();
            w.UpdateLayoutWidth();
            Render(w,776,596,"narrow");
            Check(w.Side.Width<100,"compact sidebar");
            Check(w.SettingsButton.Visibility==Visibility.Collapsed,"narrow search space");
            Check(w._navButtons.Values.All(b=>b.Padding.Left<=4),"icon padding");
            var previewWindow=new StorageWindow(false,true);
            Check(!previewWindow.Clean.IsEnabled && (string)previewWindow.Clean.Content=="Preview only","cleanup protected in preview");
            Check(SettingsWindow.Decode("invalid")==null,"invalid logo rejected");
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create((BitmapSource)w.HeaderIcon.Source!));
            using(var memory=new MemoryStream()){
                png.Save(memory);
                Check(SettingsWindow.Decode(Convert.ToBase64String(memory.ToArray()))!=null,"PNG brand decoding");
            }
            var matrix=AssetCode.Matrix("ASSET-2042");
            Check(string.Concat(matrix.Cast<bool>().Select(x=>x?"1":"0"))=="111111100010001000100010001111111100000100100010001000100001000001101110101001000100010001001011101101110100100110011001100101011101101110100100110011001100101011101100000100011101110111011101000001111111101010101010101010101111111000000001001000100010001000000000111011111000100010001000111000100110011010101110111011101110010000001011100011101110111011101000111111101011110111011101110100011000001100100011001100110011001110011011000001111001100110011000100110001001100100010001000100010111111001110010111000100010001011101001001110111010100010001000110011001011110011111110111011101110011000010000100111101110111011101000011101100011100111011101110100011001101100101111001100110011001111001010010010101001100110011000101000101111111010010001000100010110111010011001001000100010001011101000100011110000100010001000111111001000000001111110111011101100010010111111101001101110111010101010111100000101010111011101110100011011101110101111001100110011111111000101110100011001100110011101101010101110101000010001000101001100001100000101111000100010000010111010111111101010100010001000111100111","independent QR vector");
            var links=RoutePlan.All.Select(plan=>plan.Tool).Concat(liveToolNames());
            static System.Collections.Generic.IEnumerable<string> liveToolNames(){
                foreach(var part in new[]{"Pc","Domain","Lan","Hardware","Apps","Active","Joined"})
                foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(DiagnosticEngine.Script(part),@"(?m)^Probe .* '([^']*)' \{"))
                    yield return m.Groups[1].Value;
            }
            Check(links.All(label=>label is "" or "Cleanup" || stock.Any(t=>t.Label==label)),"diagnostic links exist in catalog");
            Check(RoutePlan.All.Length==19,"five broad plans and fourteen symptoms");
            Check(NetworkProbe.Address(["169.254.0.1"]).Status=="Review" && NetworkProbe.Address(["192.0.2.1"]).Status=="OK","APIPA rules");
            Check(NetworkProbe.Stats([10,null,12,16]).Evidence.Contains("25%"),"packet loss");
            Check(DiagnosticEngine.Explain("0x80070005").Contains("2147942405"),"HRESULT lookup");
            var profile=Department.Parse("""{"Name":"Fixture","Asset":"ASSET-2042","Expected":{"tpm":"Ready"}}""");
            try{Department.Parse("""{"Endpoints":[{"Host":"192.0.2.1/24","Port":22}]}""");throw new Exception("Unsafe target");}catch(InvalidDataException){}
            try{Department.Parse("""{"Script":"whoami"}""");throw new Exception("Unknown profile property");}catch(JsonException){}
            var request=new Request(RoutePlan.All[0],profile,false,false,false,false);
            Check(request.Profile.Consent(request)=="","no outbound checks selected");
            Check(Department.ServiceState("EventLog").Length>0,"local service query");
            var diag=new DiagnosticReport(DateTimeOffset.UtcNow,"Test","Desk","Test",[
              new("external","Direct","OK","connected",""),
              new("dns","DNS","Review","<script>","Check resolver","DNS lookup")],[10,null,25]);
            Check(diag.Conclusion.Contains("name resolution"),"DNS isolation");
            Check(!SupportBundle.Html(diag).Contains("<script>"),"escape diagnostic reports");
            using(var blob=new MemoryStream()){
                SupportBundle.Package(blob,diag);blob.Position=0;
                using var pack=new System.IO.Compression.ZipArchive(blob);
                Check(pack.Entries.Count==3,"offline support ZIP");
            }
            var changes=diag with {Checks=[new("dns","DNS","OK","resolved","")]};
            Check(SupportBundle.Compare(diag,changes).Contains("Review → OK"),"snapshot comparison");
            profile.Compare(changes.Checks);
            Check(changes.Checks.Last().Status=="Unknown","missing baseline data");
            Check(SupportBundle.Ticket(diag,"example").Contains("Reported problem: example"),"ticket summary");
            var cts=new System.Threading.CancellationToken(true);
            try{DiagnosticEngine.RunGroup("Pc",request,cts).GetAwaiter().GetResult();throw new Exception("No cancellation");}catch(OperationCanceledException){}
            foreach(var name in new[]{"Joined","Active"}){
                try{DiagnosticEngine.RunGroup(name,request,default).GetAwaiter().GetResult();throw new Exception("Live checks started");}catch(InvalidOperationException){}
            }
            foreach(var part in new[]{"Common","Pc","Domain","Lan","Hardware","Apps","Active","Joined"})
                Check(DiagnosticEngine.Script(part).Length>50,part+" resource");
            var liveDx=System.Threading.Tasks.Task.Run(()=>DiagnosticEngine.Run(request with{Profile=new Department()},new Progress<string>(),new Progress<Pulse>(),default)).GetAwaiter().GetResult();
            foreach(var x in liveDx.Checks)Console.WriteLine("Probe "+x.Id.Split('.')[0]+" "+x.Status);
            Check(liveDx.Checks.Count>=40 && liveDx.Checks.Any(x=>x.Id=="dump" && x.Status=="Info") && liveDx.Checks.Any(x=>x.Id=="bios" && (x.Status=="Info" || (x.Status=="Unknown" && x.Evidence.StartsWith("Unavailable - ")))),"live local diagnosis");
            Check(liveDx.Checks.All(x=>x.Id is not ("dns" or "dc" or "trust" or "route")),"offline plan skips active probes");
            var dw=new DiagnosticsWindow(new Department());
            Check(!dw.Desk.IsEnabled && dw.Live.IsChecked==false && dw.Joined.IsChecked==false,"local defaults");
            foreach(var plan in RoutePlan.All) {
                dw.SelectPlan(plan);
                Check(dw.PlanName.Text==plan.Label && dw.Live.IsChecked==plan.Network && dw.Joined.IsChecked==plan.Domain,"select "+plan.Label);
            }
            dw.SelectPlan(RoutePlan.All[1]);
            var example=diag with {Checks=[
              new("dns","System name resolution","Review","The configured name did not resolve.","Verify the name and configured DNS servers.","DNS lookup"),
              new("latency","Latency and packet loss","Info","12/12 replies. Average latency 18 ms.","Repeat the test while the issue is happening.","Continuous connection monitor"),
              new("external","Direct IP connection","OK","Connection accepted.","A single successful connection does not confirm access to all sites.")],Latency=[18,17,18,19,21,16,17,19,18,17,21,17]};
            dw.Display(example);
            Render(dw,1080,755,"diagnose");
            Check(dw.Results.Items.Count==3 && dw.Diff.IsEnabled && dw.Graph.Children.Count==23,"findings and plot");
            dw.Alerts.IsChecked=true;
            Check(dw.Results.Items.Count==1,"alerts filter");
            dw.Query.Text="nonsense";
            Check(dw.Results.Items.Count==0,"search filter");
            dw.SelectPlan(RoutePlan.All[0]);
            Check(!dw.SaveReport.IsEnabled && dw.Results.Items.Count==0,"no stale diagnostic export");
            Check(AssetCode.Image("EXAMPLE").PixelWidth==410,"QR bitmap");
            var jsonPath=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
            try{
                File.WriteAllText(jsonPath,SupportBundle.Export(example));
                Check(SupportBundle.Load(jsonPath).Checks.SequenceEqual(example.Checks),"snapshot roundtrip");
            }finally{File.Delete(jsonPath);}
            Check(Environment.Version.Major>=10,".NET 10 runtime");
            foreach(var phase in new[]{"baseline","step","failed stop","final"})
            {
                int reads=0,runs=0,closed=0;
                void StopAt(string at){
                    if(at!=phase)return;
                    w._closeAfterStop=true;
                    w.StopAsync().GetAwaiter().GetResult();
                }
                w.ProfileCore(safe,false,()=>{
                    StopAt(++reads==1?"baseline":"final");
                    return System.Threading.Tasks.Task.FromResult(snap);
                },()=>{
                    w.SetRunning(true);runs++;StopAt("step");
                    if(phase=="failed stop"){
                        StopAt(phase);
                        w.StopFailed(new InvalidOperationException("fixture"));
                        Check(w._stopRequested && w._closeAfterStop,"failed stop keeps exit intent");
                    }
                    w.SetRunning(false);
                    w._last="Exit 0";
                    return System.Threading.Tasks.Task.CompletedTask;
                },()=>{
                    if(!w._batch && !w._running && !w._closeAfterStop)closed++;
                }).GetAwaiter().GetResult();
                Check(closed==1 && runs==(phase=="baseline"?0:phase=="final"?2:1),"profile close during "+phase);
            }
            Check(w.ContinueStep(sequence[0],3010) && w.ContinueStep(sequence[1],0) &&
                w.WithRestart("Finished").Contains("restart required") &&
                !w.ContinueStep(sequence[0],5) && !w.ContinueStep(new CommandStep("other.exe",[]),3010),"servicing restart and failure handling");
            foreach(int code in new[]{3010,87}){
                w._stopRequested=false;
                int calls=0;
                int result=w.RunSteps(sequence,_=>System.Threading.Tasks.Task.FromResult(calls++==0?code:0)).GetAwaiter().GetResult();
                Check(code==3010 ? calls==2 && result==0 : calls==1 && result==87,"mock DISM to SFC "+code);
            }
            int completed=0;
            w.ProfileCore(safe,false,()=>System.Threading.Tasks.Task.FromResult(snap),()=>{
                w._last=w.ContinueStep(sequence[completed],completed++==0?3010:0)?"Exit 0":"Error";
                return System.Threading.Tasks.Task.CompletedTask;
            },()=>{}).GetAwaiter().GetResult();
            Check(completed==2 && w.StatusText.Text.Contains("restart required"),"profile retains restart");
            foreach(var reason in new[]{"Windows Update","Windows servicing","pending file changes"}){
                var flag=Inventory.FormatRestart([reason],false);
                Check(Health.Evaluate(fake,60,30L<<30,flag,DateTimeOffset.UtcNow).Checks[1].Status==
                    (reason=="pending file changes"?"Info":"Review"),"restart "+reason);
            }
            string linkedRoot=Path.GetFullPath("fixtures");
            var redirect=Path.Combine(linkedRoot,"redirect");
            bool junction=Directory.Exists(redirect);
            if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                Check(junction,"hosted runner created real junction");
            if(junction){
                Check(File.GetAttributes(redirect).HasFlag(FileAttributes.ReparsePoint),"fixture is a real reparse point");
                var linkedArea=new Area("Junction",linkedRoot,"*",0,Recursive:true);
                string linkedFile=Path.Combine(linkedRoot,"redirect","keep.bin");
                var original=Cleaner.Scan(linkedArea with{Folder=Path.GetFullPath("target")},default).Single();
                Check(Cleaner.Scan(linkedArea,default).Count==0 &&
                    !Cleaner.Remove(original with{Area=linkedArea,Path=linkedFile}) && File.Exists(linkedFile),"junction parent refused");
            }
            var nested=Directory.CreateDirectory(Path.Combine(sandbox,"nested")).FullName;
            // Validate both a linked parent and a linked ancestor even on restricted Windows accounts.
            var deep=Directory.CreateDirectory(Path.Combine(nested,"deep"));
            Check(Cleaner.PlainAncestors(deep,d=>d.Attributes),"plain fixture ancestors accepted");
            foreach(string blocked in new[]{deep.FullName,nested,sandbox})
                Check(!Cleaner.PlainAncestors(deep,d=>d.FullName==blocked
                    ? d.Attributes|FileAttributes.ReparsePoint : d.Attributes),"mock reparse ancestor rejected");
            var archive=Path.Combine(nested,"old.bin");
            File.WriteAllText(archive,"fixture");
            var recursive=area with{Pattern="*",Days=7,Recursive=true};
            var aged=DateTime.UtcNow.AddDays(-9);
            File.SetLastWriteTimeUtc(archive,aged);
            Check(Cleaner.Scan(recursive,default).Count==0,"new creation protected");
            File.SetCreationTimeUtc(archive,aged);
            var oldFile=Cleaner.Scan(recursive,default).Single();
            Check(!Cleaner.Remove(oldFile with{Area=recursive with{Folder=Path.Combine(sandbox,"other")}}),"outside root refused");
            File.SetLastWriteTimeUtc(archive,DateTime.UtcNow);
            Check(!Cleaner.Remove(oldFile),"recursive cleanup rechecks age");
            File.SetLastWriteTimeUtc(archive,aged);
            Check(Cleaner.Remove(Cleaner.Scan(recursive,default).Single()) && Directory.Exists(nested),"recursive fixture only");
            for(int i=0;i<2000;i++)
            {
                var folder=Directory.CreateDirectory(Path.Combine(nested,"many",(i%20).ToString())).FullName;
                var many=Path.Combine(folder,i+".bin");
                File.WriteAllText(many,"fixture");
                if(i%2==0){File.SetCreationTimeUtc(many,aged);File.SetLastWriteTimeUtc(many,aged);}
            }
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var found=Cleaner.Scan(recursive,default);
            Console.WriteLine($"Scan of 2,000 fixture files took {clock.ElapsedMilliseconds} ms");
            Check(found.Count==1000 && found.All(x=>int.Parse(Path.GetFileNameWithoutExtension(x.Path))%2==0),"large scan finds only old files");
            var moved=Path.GetDirectoryName(found[0].Path)!;
            Directory.Move(moved,moved+"-moved");
            Check(!Cleaner.Remove(found[0]) && Cleaner.Remove(found.First(x=>Path.GetDirectoryName(x.Path)!=moved)),"removal rechecks folders after scan");
            int active=0,peak=0;
            object gate=new();
            var local=DiagnosticEngine.RunLocalGroups(RoutePlan.All[0],default,async (group,key,ct)=>{
                lock(gate)peak=Math.Max(peak,++active);
                try{
                    if(key=="office"){
                        var child=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
                            RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true,
                            ArgumentList={"-NoProfile","-NonInteractive","-Command","Start-Sleep -Seconds 15"}};
                        ToolkitActions.PrepareChild(child);
                        return await DiagnosticEngine.ReadChild(child,group,new(){{key,"Office"}},TimeSpan.FromMilliseconds(500),ct);
                    }
                    await System.Threading.Tasks.Task.Delay(50,ct);
                    return [new(key??group,group,"Info","sample","")];
                }finally{lock(gate)active--;}
            }).GetAwaiter().GetResult();
            Check(peak is >=1 and <=3 && local.Count==7 && local.Single(x=>x.Id=="office").Evidence.StartsWith("Timed out")
                && local.Count(x=>x.Status=="Info")==6,"isolated timeout preserves six other groups within concurrency limit");
            using(var cancel=new System.Threading.CancellationTokenSource()){
                try{
                    DiagnosticEngine.RunLocalGroups(RoutePlan.All[2],cancel.Token,async (group,key,ct)=>{
                        cancel.Cancel();
                        await System.Threading.Tasks.Task.Delay(1000,ct);
                        return [];
                    }).GetAwaiter().GetResult();
                    throw new Exception("Cancellation ignored");
                }catch(OperationCanceledException){Check(true,"local provider cancellation");}
            }
            foreach(string slow in new[]{"usb","office"})
                Check(!DiagnosticEngine.InPartition(slow,null) && DiagnosticEngine.InPartition(slow,slow)
                    && !DiagnosticEngine.InPartition("bios",slow) && DiagnosticEngine.InPartition("bios",null),"isolated "+slow);
            var shell=new System.Diagnostics.ProcessStartInfo("PowerShell.exe"){UseShellExecute=false};
            shell.Environment["PSModulePath"]="PS7";
            shell.Environment["WTK_host"]="example.test";
            ToolkitActions.PrepareChild(shell);
            Check(!shell.Environment.ContainsKey("PSModulePath") && shell.Environment["WTK_host"]=="example.test","clean Windows PowerShell environment");
            Check(w.Title.EndsWith(BuildInfo.Version) && BuildInfo.Agent.EndsWith(BuildInfo.Version) &&
                snap.Export(true).Contains(BuildInfo.Version) && SupportBundle.Html(diag).Contains(BuildInfo.Version),"assembly version in UI and reports");
            Check(prefs.Data.SavedDepartment==null,"department opt-in default");
            prefs.Save(prefs.Data with{SavedDepartment=profile});
            Check(new MainWindow(new Preferences(path))._department.Asset==profile.Asset,"department restored");
            prefs.Save(prefs.Data with{SavedDepartment=null});
            Check(new Preferences(path).Data.SavedDepartment==null && !File.ReadAllText(path).Contains(profile.Asset),"department forgotten");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
