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
            Check(stock.Count==167 && stock.Take(105).All(t=>t.AddedIn!="1.6"),"catalog");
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
            Check(!File.Exists(Catalog.Location) && Catalog.Load(defaults,out _).Count==167 && !File.Exists(Catalog.Location),"first launch without catalog write");
            File.WriteAllText(Catalog.Location,defaults);
            Check(Catalog.Load(defaults.Replace("Ping a device","Updated ping"),out _)[0].Label=="Updated ping","old full copy inherits update");
            File.WriteAllText(Catalog.Location,"{");
            Check(Catalog.Startup(defaults,out var warning).Count==167 && warning!.Contains("Cannot load") && File.ReadAllText(Catalog.Location)=="{","invalid catalog preserved");
            try
            {
                File.WriteAllText(Catalog.Location,old);
                var upgraded=Catalog.Load(defaults,out var notice);
                Check(upgraded.Count==167 && upgraded[0].Label=="Custom ping" && notice!=null &&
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
            Check(Catalog.Parse(defaults).Select(t=>t.Id).Distinct().Count()==167,"unique stock IDs");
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
                var plan=CommandPlan.Build(card,card.Inputs.ToDictionary(x=>x.Key,x=>x.Key=="target"?"PC-01":x.DefaultVal!));
                Check(plan.Count>0 && plan.All(x=>x.FileName.StartsWith(Environment.SystemDirectory)),card.Label+" plan");
                if(card.Confirm)
                {
                    try { FieldActions.Validate(new Tool{Label=card.Label,Description="test",Category="test",Command=card.Command,Confirm=false,NeedsAdmin=true});
                        throw new Exception("Confirmation bypass"); } catch(InvalidDataException){}
                }
            }
            var trace=stock.Single(t=>t.Label=="Trace route");
            Check(Catalog.Parse(new StreamReader(typeof(Catalog).Assembly.GetManifestResourceStream("Toolkit.CatalogV4.json")!).ReadToEnd())
                .Single(t=>t.Label=="Trace route").Id==trace.Id,"trace favorites survive upgrade");
            var hop=CommandPlan.Build(trace,new System.Collections.Generic.Dictionary<string,string>{["host"]="example.test"}).Single();
            Check(hop.Fields!["host"]=="example.test" && !hop.Arguments.Any(x=>x.Contains("example.test")) && hop.Preview.Contains("example.test"),"trace input stays out of script");
            try{CommandPlan.Build(trace,new System.Collections.Generic.Dictionary<string,string>{["host"]="a;b"});throw new Exception("Bad trace host");}catch(ArgumentException){}
            var lookup=stock.Single(t=>t.Label=="Advanced DNS lookup");
            string Field(string key,string text)=>CommandPlan.Validate(lookup.Inputs.Single(x=>x.Key==key),text);
            Check(Field("dnsname","_dmarc.example.com")=="_dmarc.example.com" && Field("dnsname","_ldap._tcp.dc._msdcs.example.com").Length>0 &&
                Field("dnsname","2001:db8::1").Length>0 && Field("recordtype"," mx ")=="MX" && Field("dnsserver"," ")=="" && Field("dnsserver","8.8.8.8")=="8.8.8.8","DNS lookup inputs");
            foreach(var (key,text) in new[]{("dnsname",""),("dnsname","-type=any"),("dnsname","a b"),("dnsname","a;b"),("recordtype","ANYTHING"),("recordtype",""),("dnsserver","/x"),("dnsserver","1.1.1.1;b")})
                try{Field(key,text);throw new Exception("Accepted "+key+" "+text);}catch(ArgumentException){}
            Check(true,"unsafe DNS inputs refused");
            var ping=stock.Single(t=>t.Label=="PathPing packet loss").Inputs[1];
            Check(CommandPlan.Validate(ping," 5 ")=="5" && CommandPlan.Validate(ping,"100")=="100","PathPing samples");
            foreach(var text in new[]{"4","101","-n","5 1",""})
                try{CommandPlan.Validate(ping,text);throw new Exception("Accepted samples "+text);}catch(ArgumentException){}
            foreach(var card in additions.Where(t=>t.AddedIn is "4.1" or "4.2"))
                Check(CommandPlan.Build(card,card.Inputs.ToDictionary(x=>x.Key,x=>x.Key=="target"?"PC-01":x.DefaultVal!)).Single().Arguments.Sum(x=>x.Length+x.Count(c=>c=='"'))<30000,card.Label+" fits the Windows command line");
            var sequence=CommandPlan.Build(stock.Single(t=>t.Command=="toolkit:guided-repair"),new System.Collections.Generic.Dictionary<string,string>());
            Check(sequence.Count==2 && sequence[0].FileName.EndsWith("dism.exe") && sequence[1].FileName.EndsWith("sfc.exe"),"repair order");
            w.ConsoleBox.Clear();
            w.ApplyWorkspace();
            w.Navigate("Home");
            w.Machine.Text="WORKSTATION   /   Windows";
            w.MachineInfo.Text="Storage and uptime available on this PC";
            w.Append("Loaded 167 tools. Select a card to begin.");
            Render(w,1220,820,"home");
            w.Navigate("Network");
            Check(w.Cards.Items.OfType<Tool>().Any(t=>t.Command.StartsWith("toolkit:subnet")),"network navigation");
            w.Navigate("Home");
            w.ToggleMode(w,new RoutedEventArgs());
            Check(w.Cards.Items.OfType<Tool>().All(t=>!t.NeedsAdmin && !t.Confirm),"standard view");
            w.ToggleMode(w,new RoutedEventArgs());
            Check(w.Cards.Items.Count==167,"technician view");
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
            CleanupChecks(sandbox);
            RemoteChecks(stock,snap);
            TimelineChecks(stock);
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

    // Local child processes stand in for the other PC. No network target is contacted.
    private static void RemoteChecks(System.Collections.Generic.IEnumerable<Tool> stock,HealthReport local)
    {
        var card=stock.Single(t=>t.Label=="Remote health check");
        foreach(var name in new[]{"localhost",Environment.MachineName,"127.0.0.1","a b","-x","pc;calc",@"\\pc",""})
            try{CommandPlan.Validate(card.Inputs[0],name);throw new Exception("Accepted target "+name);}catch(ArgumentException){}
        var step=CommandPlan.Build(card,new System.Collections.Generic.Dictionary<string,string>{["target"]="PC-01"}).Single();
        Check(step.Fields!["target"]=="PC-01" && !step.Arguments.Any(a=>a.Contains("PC-01")) && !card.Confirm && !card.NeedsAdmin,"remote target stays out of the script");
        var info=ToolkitActions.Child("RemoteHealth","Invoke-RemoteHealth -Json",new(){["target"]="PC-01"});
        Check(info.Environment["WTK_target"]=="PC-01" && !info.Environment.ContainsKey("PSModulePath") && info.ArgumentList.Sum(a=>a.Length+a.Count(c=>c=='"'))<30000,"remote check child process");

        System.Collections.Generic.List<Finding> seen=[];
        HealthReport Run(string script,int seconds=30,System.Threading.CancellationToken token=default)
        {
            seen.Clear();
            var child=ToolkitActions.Child("RemoteHealth","exit 0",[]);
            child.ArgumentList[^1]=script;
            return System.Threading.Tasks.Task.Run(()=>RemoteHealth.ReadAsync(child,"PC-01",TimeSpan.FromSeconds(seconds),f=>{lock(seen)seen.Add(f);},token)).GetAwaiter().GetResult();
        }
        const string row="'{\"Name\":\"Memory\",\"Status\":\"OK\",\"Value\":\"40%\",\"Guidance\":\"Fine\"}'\n";
        var done=Run(row+"'noise'\n'{\"Done\":true,\"Build\":\"26200\"}'");
        Check(done.Checks.Count==1 && done.WindowsBuild=="26200" && done.Target=="PC-01" && seen.Count==1,"remote readings");
        var dropped=Run(row);
        Check(dropped.Checks.Count==2 && dropped.Checks[1].Status=="Unknown","dropped connection keeps earlier readings");
        var slow=Run(row+"[Console]::Out.Flush();Start-Sleep 30",6);
        Check(slow.Checks.Count==2 && slow.Checks[1].Guidance.Contains("too long"),"slow PC keeps earlier readings");
        foreach(var (script,text) in new[]{("'{\"Error\":\"Access denied. Test.\"}'\nexit 1","Access denied"),("exit 1","No readings")})
            try{Run(script);throw new Exception("Accepted a failed check");}catch(IOException e){Check(e.Message.Contains(text),"remote failure: "+text);}
        using(var cancel=new System.Threading.CancellationTokenSource(500))
            try{Run("Start-Sleep 30",30,cancel.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){Check(true,"remote check cancellation");}

        var remote=local with{Target="PC-01",Checks=[new("Computer","Info","PC-01","Test"),new("Memory","OK","40%","Fine"),new("Drive space","Review","C: 2%","Free space")]};
        Check(remote.Export(true).Contains("Remote health check of PC-01") && remote.Export(false).Contains("\"Target\"") &&
            local.Export(true).Contains("<h1>Local health check</h1>") && !local.Export(false).Contains("Target"),"report names only a remote PC");
        Check((remote with{Target="<b>"}).Export(true).Contains("&lt;b&gt;"),"remote name encoded in HTML");
        var window=new HealthWindow(true);
        window.TargetBox.Text="localhost";
        window.RunAsync().GetAwaiter().GetResult();
        Check(window.Summary.Text=="Check the PC name" && window.CheckButton.IsEnabled && !window.Export.IsEnabled,"remote window refuses this PC");
        window.Display(remote);
        Check(window.Results.Items.Cast<Finding>().Select(f=>f.Name).SequenceEqual(["Computer","Drive space","Memory"]) && window.TargetPanel.Visibility==Visibility.Visible,"items to review come first");
        Render(window,785,700,"health-remote");
        var plain=new HealthWindow();
        Check(plain.TargetPanel.Visibility==Visibility.Collapsed && plain.RemoteButton.Visibility==Visibility.Visible,"local health window unchanged");
    }

    private static void TimelineChecks(System.Collections.Generic.IEnumerable<Tool> stock)
    {
        var card=stock.Single(t=>t.Label=="What changed recently");
        foreach(var days in new[]{"0","366","-1","7;calc","1.5",""})
            try{CommandPlan.Validate(card.Inputs[0],days);throw new Exception("Accepted days "+days);}catch(ArgumentException){}
        var step=CommandPlan.Build(card,new System.Collections.Generic.Dictionary<string,string>{["timelinedays"]="30"}).Single();
        Check(step.Fields!["timelinedays"]=="30" && !card.Confirm && !card.NeedsAdmin,"timeline card input");
        Check(ToolkitActions.Child("Timeline","Invoke-Timeline -Json",[]).ArgumentList.Sum(a=>a.Length+a.Count(c=>c=='"'))<30000,"timeline fits the Windows command line");

        TimelineReport Run(string script,int seconds=30,System.Threading.CancellationToken token=default)
        {
            var child=ToolkitActions.Child("Timeline","exit 0",[]);
            child.ArgumentList[^1]=script;
            return System.Threading.Tasks.Task.Run(()=>Timeline.ReadAsync(child,14,TimeSpan.FromSeconds(seconds),token)).GetAwaiter().GetResult();
        }
        string today=DateTime.Today.ToString("s"),yesterday=DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");
        string Row(string when,string kind,string title,bool routine=false,bool dayOnly=false)=>
            $"'{{\"When\":\"{when}\",\"Kind\":\"{kind}\",\"Title\":\"{title}\",\"Detail\":\"d\",\"Routine\":{(routine?"true":"false")},\"DayOnly\":{(dayOnly?"true":"false")}}}'\n";
        string rows=Row(yesterday+"T00:00:00","Program","Date only",dayOnly:true)+Row(yesterday+"T08:00:00","Update","=Early <b>")+
            Row(yesterday+"T19:00:00","Crash","Late")+Row(today,"Update","Definitions",true)+Row(today,"Other","Unknown kind")+"'noise'\n";
        var report=Run(rows+$"'{{\"Missing\":\"Drivers\"}}'\n'{{\"Log\":\"System\",\"Oldest\":\"{yesterday}T00:00:00\"}}'\n'{{\"Log\":\"Application\",\"Oldest\":\"2001-01-01T00:00:00\"}}'\n'{{\"Done\":true}}'");
        Check(report.Changes.Select(c=>c.Title).SequenceEqual(["Definitions","Late","=Early <b>","Date only"]),"timeline order and known kinds only");
        Check(report.Notes.Count==2 && report.Notes[0].StartsWith("Drivers") && report.Notes[1].Contains("only go back"),"timeline reports missing history");
        var partial=Run(rows+"[Console]::Out.Flush();Start-Sleep 30",6);
        Check(partial.Changes.Count==4 && partial.Notes[0].Contains("incomplete"),"slow logs keep earlier changes");
        try{Run("exit 1");throw new Exception("Accepted no records");}catch(IOException e){Check(e.Message.Contains("no records"),"timeline failure is reported");}
        using(var cancel=new System.Threading.CancellationTokenSource(500))
            try{Run("Start-Sleep 30",30,cancel.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){Check(true,"timeline cancellation");}

        string page=report.Export(true),csv=report.Export(false);
        Check(page.Contains("=Early &lt;b&gt;") && page.Contains("Drivers could not be read") && csv.Contains("\"'=Early <b>\"") && csv.Split("\r\n").Length==6,"timeline exports are encoded");
        var window=new TimelineWindow();
        window.Display(report);
        int Shown()=>window.Results.Items.OfType<Change>().Count();
        Check(Shown()==3 && window.Results.Items.OfType<DayHeading>().Count()==1 && window.Stamp.Text.StartsWith("1 routine item hidden") && window.Export.IsEnabled,"routine changes start hidden");
        window.ShowRoutine.IsChecked=true;window.Display(report);
        Check(Shown()==4,"routine changes can be shown");
        window.KindFilters.Children.OfType<System.Windows.Controls.RadioButton>().Last().IsChecked=true;
        Check(Shown()==1,"filter by kind");
        window.KindFilters.Children.OfType<System.Windows.Controls.RadioButton>().First().IsChecked=true;
        window.SearchBox.Text="EARLY";
        Check(Shown()==1,"search changes");
        window.SearchBox.Text="zzz";
        Check(Shown()==0 && !window.Export.IsEnabled && window.Summary.Text=="Nothing matches","empty search");
        window.SearchBox.Text="";
        Render(window,850,740,"timeline");
        Render(window,530,520,"timeline-narrow");
    }

    // Uses made-up app folders under the test folder. Real browser, Teams and Windows files are never touched.
    private static void CleanupChecks(string sandbox)
    {
        var root=Directory.CreateDirectory(Path.Combine(sandbox,"pc")).FullName;
        string user=Path.Combine(root,"local"),roaming=Path.Combine(root,"roaming"),win=Path.Combine(root,"win"),shared=Path.Combine(root,"shared");
        var old=DateTime.UtcNow.AddDays(-40);
        string Put(string folder,string path,bool aged=false,int size=10)
        {
            var file=Path.Combine(folder,path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file,new byte[size]);
            if(aged){File.SetCreationTimeUtc(file,old);File.SetLastWriteTimeUtc(file,old);}
            return file;
        }
        const string chrome=@"Google\Chrome\User Data\",teams=@"Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\EBWebView\";
        string[] keep=[Put(user,chrome+@"Default\Network\Cookies"),Put(user,chrome+@"Default\History"),Put(user,chrome+@"Default\Login Data"),
            Put(user,chrome+@"Default\Bookmarks"),Put(user,chrome+@"Default\Service Worker\CacheStorage\x"),Put(user,chrome+@"System Profile\Cache\x"),
            Put(user,@"Mozilla\Firefox\Profiles\a.default\places.sqlite"),Put(user,teams+@"WV2Profile_tfw\Network\Cookies"),
            Put(roaming,@"Microsoft\Teams\Cookies"),Put(win,@"Logs\CBS\CBS.log",true),Put(win,@"Logs\CBS\CbsPersist_new.log"),
            Put(win,@"SoftwareDistribution\Download\new.cab"),Put(win,@"SoftwareDistribution\DataStore\DataStore.edb",true),Put(user,@"Microsoft\Windows\WER\ReportQueue\a\new.wer")];
        string[] chromeFiles=[Put(user,chrome+@"Default\Cache\Cache_Data\f_1"),Put(user,chrome+@"Profile 1\Code Cache\js\x"),Put(user,chrome+@"Default\GPUCache\data_0")];
        var remove=new System.Collections.Generic.Dictionary<string,string[]>{
            ["Chrome cache"]=chromeFiles,
            ["Firefox cache"]=[Put(user,@"Mozilla\Firefox\Profiles\a.default\cache2\entries\A")],
            ["Teams cache"]=[Put(user,teams+@"WV2Profile_tfw\Cache\Cache_Data\f"),Put(roaming,@"Microsoft\Teams\Cache\f")],
            ["Windows Update downloads (14+ days)"]=[Put(win,@"SoftwareDistribution\Download\a\old.cab",true)],
            ["Old servicing logs (7+ days)"]=[Put(win,@"Logs\CBS\CbsPersist_old.cab",true)],
            ["My error reports (30+ days)"]=[Put(user,@"Microsoft\Windows\WER\ReportArchive\a\Report.wer",true)],
            ["Windows error reports (30+ days)"]=[Put(shared,@"Microsoft\Windows\WER\ReportQueue\a\Report.wer",true)]};
        var options=CleanupPlan.Options(user,roaming,win,shared);
        CleanupOption Option(string label)=>options.Single(o=>o.Label==label);
        Check(options.Length==14 && options.Select(o=>o.Label).Distinct().Count()==14,"cleanup options");
        var (running,restart)=(CleanupPlan.Running,CleanupPlan.RestartPending);
        try
        {
            CleanupPlan.Running=_=>false;CleanupPlan.RestartPending=()=>false;
            foreach(var (label,files) in remove)
                Check(CleanupPlan.Scan(Option(label),default)!.Select(f=>f.Path).Order().SequenceEqual(files.Order()),label+" finds only its own files");
            Check(CleanupPlan.Scan(Option("Edge cache"),default)==null,"missing app is not found");
            Check(CleanupPlan.Estimate(Option("Chrome cache"),default)==30,"cache estimate");

            CleanupPlan.Running=name=>name=="chrome";
            Check(CleanupPlan.Blocker(Option("Chrome cache"))=="close Chrome first" && CleanupPlan.Blocker(Option("Firefox cache"))==null,"open app blocks only its cache");
            var approved=CleanupPlan.Scan(Option("Chrome cache"),default)!;
            var blocked=CleanupPlan.Remove(Option("Chrome cache"),approved);
            Check(blocked.Done.Count==0 && blocked.Stopped=="close Chrome first" && chromeFiles.All(File.Exists),"app opened after the scan stops removal");
            var many=Enumerable.Range(0,150).Select(i=>Put(user,$@"Mozilla\Firefox\Profiles\b.default\cache2\entries\{i}")).ToArray();
            int asked=0;
            CleanupPlan.Running=_=>++asked>1;
            var partial=CleanupPlan.Remove(Option("Firefox cache"),[..CleanupPlan.Scan(Option("Firefox cache"),default)!]);
            Check(partial.Done.Count==100 && partial.Stopped=="close Firefox first" && many.Count(File.Exists) is 50 or 51,"app opened partway through stops removal");

            CleanupPlan.Running=name=>name=="TiWorker";
            Check(CleanupPlan.Blocker(Option("Windows Update downloads (14+ days)"))=="Windows is installing updates","update in progress blocks downloads");
            CleanupPlan.Running=_=>false;CleanupPlan.RestartPending=()=>true;
            Check(CleanupPlan.Blocker(Option("Windows Update downloads (14+ days)"))=="restart the PC first" && CleanupPlan.Blocker(Option("Chrome cache"))==null,"pending restart blocks update downloads");
            CleanupPlan.RestartPending=()=>false;

            using(File.Open(chromeFiles[0],FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                string report=StorageWindow.RemoveAll([..approved.Select(f=>(Option("Chrome cache"),f))]);
                Check(report.Contains("Chrome cache  2 removed • 1 skipped") && File.Exists(chromeFiles[0]),"file in use is skipped and reported");
            }
            foreach(var label in remove.Keys)
                CleanupPlan.Remove(Option(label),CleanupPlan.Scan(Option(label),default)!);
            Check(remove.Values.SelectMany(x=>x).All(f=>!File.Exists(f)) && keep.All(File.Exists),"approved files removed and personal data kept");
        }
        finally{(CleanupPlan.Running,CleanupPlan.RestartPending)=(running,restart);}

        var look=Directory.CreateDirectory(Path.Combine(root,"look")).FullName;
        Put(look,"top.bin",true,3000);Put(look,@"a\one.bin",true,5000);Put(look,@"a\b\two.bin",false,4000);
        Put(look,@"c\d\e\f\deep.bin",true,6000);Put(look,@"c\small.bin",true,5);
        string[] Names(System.Collections.Generic.IEnumerable<FileRow> rows)=>[..rows.Select(r=>Path.GetFileName(r.Path))];
        Check(Names(CleanupPlan.Largest(look,1000,3,default)).SequenceEqual(["deep.bin","one.bin","two.bin"]) &&
            CleanupPlan.Largest(look,1000,50,default).Count==4,"largest files at every depth");
        foreach(var folder in Directory.GetDirectories(look,"*",SearchOption.AllDirectories)){Directory.SetCreationTimeUtc(folder,old);Directory.SetLastWriteTimeUtc(folder,old);}
        Check(Names(CleanupPlan.OldItems(look,30,default)).SequenceEqual(["c","top.bin"]) && Directory.GetFiles(look,"*",SearchOption.AllDirectories).Length==5,"old downloads skip folders with newer files");
        using(var cancel=new System.Threading.CancellationTokenSource()){
            cancel.Cancel();
            try{CleanupPlan.Largest(look,1,5,cancel.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){Check(true,"largest files cancellation");}
        }
        var stamp=new DateTime(2026,4,23,12,0,0,DateTimeKind.Utc).ToFileTimeUtc();
        Check(CleanupPlan.LoadTime((int)(stamp>>32),unchecked((int)stamp))==DateTime.FromFileTimeUtc(stamp).ToLocalTime().ToString("d") && CleanupPlan.LoadTime(0,0)=="unknown","profile load time");
        Check(CleanupPlan.HibernationCommand(false).ArgumentList.SequenceEqual(["/hibernate","off"]) && CleanupPlan.HibernationCommand(true).ArgumentList.SequenceEqual(["/hibernate","on"]) &&
            CleanupPlan.HibernationCommand(true).FileName.Equals(Path.Combine(Environment.SystemDirectory,"powercfg.exe"),StringComparison.OrdinalIgnoreCase),"hibernation command");
        StorageWindow.Checks();
    }
}

public partial class StorageWindow
{
    internal static void Checks()
    {
        foreach(bool admin in new[]{false,true})
        {
            var w=new StorageWindow(admin);
            MainWindow.Check(w._options.Count==14 && w._options.All(o=>o.Key.IsChecked==false && o.Key.IsEnabled==(admin||!o.Value.Admin)),"nothing preselected, admin "+admin);
        }
        var window=new StorageWindow(false);
        var (box,option)=window._options.First(o=>o.Value.Label=="Thumbnail cache");
        var file=new Candidate(option.Areas()[0],@"C:\fixture\thumbcache_1.db",2048,DateTime.UtcNow,1);
        void Select(){window._scan[option]=[file];box.IsChecked=true;window.Preview();}
        Select();
        MainWindow.Check(window.Clean.IsEnabled && window.Files.Items.Count==1 && window.Log.Visibility==Visibility.Collapsed,"selection preview");
        window.FindTab.IsChecked=true;
        MainWindow.Check(window.Clean.Visibility==Visibility.Collapsed && window.FindView.Visibility==Visibility.Visible,"remove is only on the cleanup tab");
        // The test has no message loop, so read without leaving this thread.
        window.ResetOptions();
        window.ShowFiles([new FileRow("1 GiB","today",@"C:\fixture\large.bin")]);
        window.CleanTab.IsChecked=true;
        MainWindow.Check(!window.Clean.IsEnabled && window._scan.Count==0 && box.IsChecked==false && window.Selected().Length==0,"review lists cannot be removed");
        window.SystemTab.IsChecked=true;
        MainWindow.Check(!window.HibernateButton.IsEnabled && window.HibernateText.Text.Length>0,"hibernation needs administrator");
        MainWindow.Render(window,900,740,"cleanup-system");
        window.FindTab.IsChecked=true;
        MainWindow.Render(window,900,740,"cleanup-find");
        var preview=new StorageWindow(true,true);
        preview._scan[option]=[file];
        preview.SystemTab.IsChecked=true;
        preview.ShowFiles([new FileRow("1 GiB","today",@"C:\fixture\large.bin")]);
        preview.Files.SelectedIndex=0;
        MainWindow.Check(!preview.HibernateButton.IsEnabled && !preview.OldButton.IsEnabled && !preview.ShowButton.IsEnabled && !preview.Clean.IsEnabled,"preview mode blocks new actions");
    }
}
