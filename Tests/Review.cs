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
            Check(File.ReadAllText(Catalog.Location)==defaults,"isolated test catalog");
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
            Check(ReleaseMessage("v3.1.0").Contains("available") && ReleaseMessage("v3.0.0").Contains("No newer"),"offline version comparisons");
            Check(Ticket(snap,"Test Org",true).Contains(Environment.MachineName) && Ticket(snap,"Test Org",true).Contains("Test Org"),"ticket preview");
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
            png.Frames.Add(BitmapFrame.Create((BitmapSource)w.HeaderIcon.Source));
            using(var memory=new MemoryStream()){
                png.Save(memory);
                Check(SettingsWindow.Decode(Convert.ToBase64String(memory.ToArray()))!=null,"PNG brand decoding");
            }
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
