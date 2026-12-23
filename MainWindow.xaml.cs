using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WindowsTroubleshootingToolkit;

public sealed record ToolParameter(string Key, string Label, string? DefaultVal);

public sealed class Tool
{
    public required string Category { get; init; }
    public required string Label { get; init; }
    public required string Description { get; init; }
    public required string Command { get; init; }
    public List<ToolParameter>? Parameters { get; init; }
    private bool _adminFlag, _confirmFlag;
    public required bool NeedsAdmin { get => _adminFlag || Maintenance.Admin(Command); init => _adminFlag = value; }
    public required bool Confirm { get => _confirmFlag || Maintenance.Change(Command); init => _confirmFlag = value; }
    public bool OpenWindow { get; init; }
    public string? AddedIn { get; init; }

    [JsonIgnore] internal string Id => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        Encoding.UTF8.GetBytes(Category + "\0" + Label + "\0" + Command)));
    [JsonIgnore] internal bool Favorite { get; set; }
    [JsonIgnore] public string AccessibleLabel => Label + (NeedsAdmin ? ", administrator required" : "") + ", " + Hint;
    [JsonIgnore] public string Star => Favorite ? "\u2605" : "\u2606";
    [JsonIgnore] public string FavoriteAction => (Favorite ? "Remove from favorites: " : "Add to favorites: ") + Label;
    [JsonIgnore] public IReadOnlyList<ToolParameter> Inputs => Parameters ?? [];
    [JsonIgnore] public string Hint => OpenWindow && Inputs.Count > 0 ? "Choose target"
        : OpenWindow ? (Confirm ? "Review and open" : "Open window") : Inputs.Count switch
    {
        0 => Confirm ? "Review and run" : "Run now",
        1 => "Set 1 input",
        _ => $"Set {Inputs.Count} inputs"
    };
}

internal static class Catalog
{
    internal static readonly string Location = Path.Combine(AppContext.BaseDirectory, "tools.json");
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    internal static string Defaults()
    {
        using var stream = typeof(Catalog).Assembly.GetManifestResourceStream("Toolkit.DefaultTools.json")
            ?? throw new InvalidDataException("The built-in tool catalog is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static List<Tool> Parse(string json)
    {
        var items = JsonSerializer.Deserialize<List<Tool>>(json, Options);
        if (items is null || items.Count == 0)
            throw new InvalidDataException("Add at least one tool to the JSON array.");

        foreach (var tool in items)
        {
            if (tool is null || string.IsNullOrWhiteSpace(tool.Category) ||
                string.IsNullOrWhiteSpace(tool.Label) || string.IsNullOrWhiteSpace(tool.Description) ||
                string.IsNullOrWhiteSpace(tool.Command) || tool.Command.IndexOfAny(['\r','\n','\0']) >= 0)
                throw new InvalidDataException("Each tool needs a category, label, description and single-line command.");

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in tool.Inputs)
            {
                if (input is null || string.IsNullOrWhiteSpace(input.Label) || string.IsNullOrWhiteSpace(input.Key)
                    || !Regex.IsMatch(input.Key, @"\A[A-Za-z_][A-Za-z0-9_]*\z") || !keys.Add(input.Key))
                    throw new InvalidDataException($"{tool.Label} has an invalid or duplicate parameter.");
            }

            if (!keys.SetEquals(CommandPlan.Token.Matches(tool.Command).Select(m => m.Groups[1].Value)))
                throw new InvalidDataException($"{tool.Label} must declare exactly the named fields in its command.");
            SupportTools.CheckTool(tool);
            if (tool.OpenWindow && !SupportTools.IsWindow(tool.Command) && (tool.Inputs.Count != 0 || !WindowsShortcut.Supports(tool.Command)))
                throw new InvalidDataException($"{tool.Label} needs a supported, fixed Windows shortcut with no input fields.");
            if (ToolkitActions.IsAction(tool.Command)) ToolkitActions.CheckTemplate(tool);
        }
        return items;
    }

    internal static List<Tool> Load(string defaults, out string? notice)
    {
        notice = null;
        var stock=Parse(defaults);
        if (!File.Exists(Location)) return stock;
        var configured=Parse(File.ReadAllText(Location));
        // Never update the baseline when changing built-ins. Compare parsed values
        // so whitespace and default properties do not turn old copies into overrides.
        using var stream=typeof(Catalog).Assembly.GetManifestResourceStream("Toolkit.CatalogV4.json")!;
        using var reader=new StreamReader(stream);
        var baseline=Parse(reader.ReadToEnd());
        var unchanged=baseline.Select(x=>JsonSerializer.Serialize(x)).ToHashSet();
        var current=stock.ToArray();
        var replaced=new HashSet<int>();
        foreach(var item in configured)
        {
            if(unchanged.Contains(JsonSerializer.Serialize(item)))continue;
            int index=Array.FindIndex(current,x=>x.Category==item.Category && x.Label==item.Label);
            // A renamed item in a full legacy copy still has its original command.
            if(index<0 && configured.Count>=105 && current.Count(x=>x.Command==item.Command)==1 &&
                configured.Count(x=>x.Command==item.Command)==1)
                index=Array.FindIndex(current,x=>x.Command==item.Command);
            if(index>=0 && replaced.Add(index))stock[index]=item;
            else stock.Add(item);
        }
        notice="Applied customizations over built-in tools. Your tools.json is unchanged.";
        return stock;
    }

    internal static List<Tool> Startup(string defaults,out string? notice)
    {
        try{return Load(defaults,out notice);}
        catch(Exception ex){
            notice=$"Cannot load {Location}. Using built-in tools. Correct the file and reload. {ex.Message}";
            return Parse(defaults);
        }
    }
}

internal sealed record CommandStep(string FileName, string[] Arguments)
{
    internal IReadOnlyDictionary<string,string>? Fields { get; init; }
    internal string? Summary { get; init; }
    internal string Preview => Summary ?? string.Join(" ", new[] { FileName }.Concat(Arguments)
        .Select(arg => arg.Length == 0 || arg.Any(char.IsWhiteSpace) ? $"\"{arg}\"" : arg));
}

internal static class WindowsShortcut
{
    private const string DevicesAndPrinters = "shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}";

    internal static bool IsDevicesAndPrinters(string command) =>
        command.Trim().Equals(DevicesAndPrinters, StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "compmgmt.msc", "devmgmt.msc", "diskmgmt.msc", "services.msc", "eventvwr.msc",
        "taskschd.msc", "msconfig", "msinfo32", "gpedit.msc", "lusrmgr.msc", "certlm.msc",
        "certmgr.msc", "wf.msc", "secpol.msc", "resmon", "perfmon", "perfmon /rel", "mdsched",
        "fsmgmt.msc", "odbcad32", "control", "printmanagement.msc", "ncpa.cpl", "mmsys.cpl",
        "appwiz.cpl", "sysdm.cpl", "powercfg.cpl", DevicesAndPrinters,
        "printui /s /t2", "printui /s", "SystemPropertiesAdvanced",
        "rundll32.exe sysdm.cpl,EditEnvironmentVariables", "netplwiz", "control /name Microsoft.CredentialManager",
        "inetcpl.cpl", "control folders", "main.cpl", "timedate.cpl", "intl.cpl", "optionalfeatures",
        "regedit", "rstrui", "dxdiag", "charmap", "osk", "mstsc"
    };

    internal static bool Supports(string command) => Allowed.Contains(command.Trim());

    internal static CommandStep Resolve(string command)
    {
        if (!Supports(command)) throw new InvalidDataException("Unknown Windows shortcut.");
        if (IsDevicesAndPrinters(command))
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return new(Path.Combine(windows, "explorer.exe"), [DevicesAndPrinters]);
        }
        string key = command.Trim().ToLowerInvariant();
        string SystemFile(string file) => Path.Combine(Environment.SystemDirectory, file);
        switch (key)
        {
            case "printui /s /t2": return new(SystemFile("printui.exe"), ["/s", "/t2"]);
            case "printui /s": return new(SystemFile("printui.exe"), ["/s"]);
            case "rundll32.exe sysdm.cpl,editenvironmentvariables":
                return new(SystemFile("rundll32.exe"), ["sysdm.cpl,EditEnvironmentVariables"]);
            case "control /name microsoft.credentialmanager":
                return new(SystemFile("control.exe"), ["/name", "Microsoft.CredentialManager"]);
            case "control folders": return new(SystemFile("control.exe"), ["folders"]);
            case "regedit": return new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"), []);
        }
        if (key.EndsWith(".msc", StringComparison.Ordinal))
            return new(SystemFile("mmc.exe"), [SystemFile(key)]);
        if (key.EndsWith(".cpl", StringComparison.Ordinal))
            return new(SystemFile("control.exe"), [SystemFile(key)]);
        if (key == "perfmon /rel") return new(SystemFile("perfmon.exe"), ["/rel"]);
        return new(SystemFile(key + ".exe"), []);
    }

    internal static ProcessStartInfo StartInfo(Tool tool, CommandStep? resolved = null)
    {
        var step = resolved ?? Resolve(tool.Command);
        if (tool.Command.Trim().Equals("odbcad32", StringComparison.OrdinalIgnoreCase) && !Environment.Is64BitProcess)
            throw new InvalidOperationException("Use the 64-bit toolkit to manage 64-bit ODBC data sources.");
        foreach (var path in step.Arguments.Prepend(step.FileName).Where(p =>
            Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\", StringComparison.Ordinal)))
        {
            if (!File.Exists(path) && tool.Command is "dsa.msc" or "gpmc.msc")
            {
                string feature = tool.Command == "dsa.msc" ? "RSAT: Active Directory Domain Services and Lightweight Directory Services Tools"
                    : "RSAT: Group Policy Management Tools";
                throw new FileNotFoundException($"This PC is missing {feature}. Check Windows Optional Features, or use Server Manager on Windows Server.");
            }
            if (!File.Exists(path))
                throw new FileNotFoundException($"{tool.Label} is unavailable on this PC. Check your Windows edition and installed features. Missing file: {Path.GetFileName(path)}");
        }
        var info = new ProcessStartInfo
        {
            FileName = step.FileName,
            WorkingDirectory = Environment.SystemDirectory,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Normal
        };
        foreach (var argument in step.Arguments) info.ArgumentList.Add(argument);
        return info;
    }

    internal static void Open(Tool tool, CommandStep step)
    {
        // Windows owns the new window. Disposing the process handle leaves that window open.
        using var launched = Process.Start(StartInfo(tool, step));
    }
}

internal static class CommandPlan
{
    internal static readonly Regex Token = new(@"\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.CultureInvariant);

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr pointer);

    private static string[] Split(string commandLine)
    {
        var buffer = CommandLineToArgvW(commandLine, out int count);
        if (buffer == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var args = new string[count];
            for (int i = 0; i < count; i++)
                args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, i * IntPtr.Size))!;
            return args;
        }
        finally { LocalFree(buffer); }
    }

    internal static readonly string[] RecordTypes = ["A", "AAAA", "CNAME", "MX", "NS", "PTR", "SOA", "SRV", "TXT"];

    private static bool HostIsValid(string value)
    {
        if (IPAddress.TryParse(value, out _)) return !value.Contains('%');
        string[] labels = value.TrimEnd('.').Split('.');
        return value.Length <= 253 && labels.All(part => Regex.IsMatch(part,
            @"\A[A-Za-z0-9](?:[A-Za-z0-9_-]{0,61}[A-Za-z0-9])?\z"));
    }

    internal static string Validate(ToolParameter input, string raw)
    {
        string value = raw.Trim();
        // A blank DNS server means the default for this PC.
        if (value.Length == 0 && input.Key.Equals("dnsserver", StringComparison.OrdinalIgnoreCase)) return value;
        if (value.Length == 0) throw new ArgumentException($"Enter a value for {input.Label.TrimEnd(':')}.");
        if (value.Length > 255 || value.Any(char.IsControl))
            throw new ArgumentException($"{input.Label} must fit on one line and be at most 255 characters.");
        switch (input.Key.ToLowerInvariant())
        {
            case "target": return SupportTools.Target(value);
            case "adminshare": return SupportTools.AdministrativeShare(value);
            case "mac": return SupportTools.Mac(value);
            case "port":
            case "interval":
                int ceiling = input.Key.Equals("port", StringComparison.OrdinalIgnoreCase) ? 65535 : 60;
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > ceiling)
                    throw new ArgumentException($"{input.Label} must be a whole number between 1 and {ceiling}.");
                return n.ToString(CultureInfo.InvariantCulture);
            case "share":
                if (value is "." or ".." || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    value.StartsWith('-') || value.EndsWith('.'))
                    throw new ArgumentException("Enter the printer share name only. Enter the server in its own field.");
                break;
            case "printer":
            case "adapter":
                if (value.StartsWith('-') || value.StartsWith('/') || value.IndexOfAny(['*','?','"']) >= 0)
                    throw new ArgumentException("Choose one exact device name without wildcards.");
                break;
            case "dnsname":
                // Service records such as _dmarc and _ldap._tcp start with an underscore.
                if (!IPAddress.TryParse(value, out _) && !(value.Length <= 253 && value.TrimEnd('.').Split('.').All(part =>
                    Regex.IsMatch(part, @"\A[A-Za-z0-9_](?:[A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?\z"))))
                    throw new ArgumentException("Enter a DNS name or IP address without spaces, slashes or switches.");
                break;
            case "recordtype":
                value = value.ToUpperInvariant();
                if (!RecordTypes.Contains(value))
                    throw new ArgumentException("Choose a record type: " + string.Join(", ", RecordTypes) + ".");
                break;
            case "pathsamples":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int samples) || samples < 5 || samples > 100)
                    throw new ArgumentException("Enter 5 to 100 samples per host.");
                return samples.ToString(CultureInfo.InvariantCulture);
            case "timelinedays":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int days) || days < 1 || days > 365)
                    throw new ArgumentException("Enter 1 to 365 days.");
                return days.ToString(CultureInfo.InvariantCulture);
            case "dnsserver":
            case "host":
            case "computer":
                if (!HostIsValid(value))
                    throw new ArgumentException("Enter a device name or IP address without spaces, slashes or switches.");
                break;
            case "count":
            case "seconds":
                bool count = input.Key.Equals("count", StringComparison.OrdinalIgnoreCase);
                int min = count ? 1 : 0, max = count ? 10000 : 315360000;
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
                    number < min || number > max)
                    throw new ArgumentException($"{input.Label.TrimEnd(':')} must be a whole number from {min:N0} to {max:N0}.");
                return number.ToString(CultureInfo.InvariantCulture);
            case "drive":
                if (!Regex.IsMatch(value, @"\A[A-Za-z]:?\z"))
                    throw new ArgumentException("Enter a single drive letter such as C:.");
                return char.ToUpperInvariant(value[0]) + ":";
            case "process":
                if (!Regex.IsMatch(value, @"\A[\p{L}\p{N}_][\p{L}\p{N} ._()-]*\.exe\z",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    throw new ArgumentException("Enter a specific image name ending in .exe, without a path or wildcard.");
                break;
            default:
                if (!Regex.IsMatch(value, @"\A[\p{L}\p{N}_][\p{L}\p{N} ._:@-]*\z"))
                    throw new ArgumentException($"{input.Label} contains an unsupported character or begins with a switch.");
                break;
        }
        return value;
    }

    private static string Resolve(string file)
    {
        if (Path.IsPathFullyQualified(file) && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(file);
        if (!Regex.IsMatch(file, @"\A[a-zA-Z0-9_-]+(?:\.[eE][xX][eE])?\z"))
            throw new InvalidDataException("Use a Windows utility name or an absolute .exe path.");
        string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        return name switch
        {
            "powershell" => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "winget" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                     @"Microsoft\WindowsApps\winget.exe"),
            _ => Path.Combine(Environment.SystemDirectory, name + ".exe")
        };
    }

    internal static List<CommandStep> Build(Tool tool, IReadOnlyDictionary<string, string> values)
    {
        if (tool.Command=="toolkit:guided-repair")
        {
            ToolkitActions.CheckTemplate(tool);
            return [new(Path.Combine(Environment.SystemDirectory,"dism.exe"),["/Online","/Cleanup-Image","/RestoreHealth","/NoRestart"]),
                new(Path.Combine(Environment.SystemDirectory,"sfc.exe"),["/scannow"])];
        }
        if (tool.Command == ToolkitActions.TraceRoute) return [ToolkitActions.Trace(tool, values)];
        if (tool.Command == SupportTools.Restart)
            return [new(Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
                ["/m", @"\\" + SupportTools.Target(values["computer"]), "/r", "/t", values["seconds"]])];
        if (ToolkitActions.IsAction(tool.Command)) return [ToolkitActions.Create(tool, values)];
        // Parse the administrator's template before substitution. Each input stays inside one argument.
        var steps = new List<CommandStep>();
        foreach (string part in tool.Command.Split("&&", StringSplitOptions.TrimEntries))
        {
            if (part.Length == 0) throw new InvalidDataException("An empty command was found next to &&.");
            string[] words = Split(part);
            string file = Resolve(words[0]);
            if (tool.Inputs.Count > 0 && Path.GetFileNameWithoutExtension(file).ToLowerInvariant()
                is "cmd" or "powershell" or "pwsh" or "wscript" or "cscript" or "mshta")
                throw new InvalidDataException("Use a native utility for dynamic fields. Script hosts require fixed commands.");
            string[] args = words.Skip(1).Select(arg => Token.Replace(arg, m => values[m.Groups[1].Value])).ToArray();
            steps.Add(new(file, args));
        }
        return steps;
    }
}

public partial class MainWindow : Window
{
    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(
        nameof(CardWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(320d));

    public double CardWidth
    {
        get => (double)GetValue(CardWidthProperty);
        private set => SetValue(CardWidthProperty, value);
    }

    private readonly bool _admin;
    private readonly List<(ToolParameter Input, TextBox Box)> _fields = [];
    private readonly HashSet<string> _builtIns = new(StringComparer.Ordinal);
    private List<Tool> _tools = [];
    private string? _category;
    private Tool? _selected;
    private Process? _current;
    private bool _running, _stopRequested, _closeAfterStop;
    private Task? _killTask;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public MainWindow() : this(new Preferences()) { }

    internal MainWindow(Preferences prefs)
    {
        _prefs = prefs;
        InitializeComponent();
        Title+=" "+BuildInfo.Version;
        _department=prefs.Data.SavedDepartment ?? new Department();
        // WPF can pick a small frame from a multi-size icon when it is used as a regular image.
        HeaderIcon.Source = Icon is BitmapFrame { Decoder: { } decoder }
            ? decoder.Frames.MaxBy(frame => frame.PixelWidth) : Icon;
        ConsoleDivider.MouseDoubleClick += (_, e) =>
        {
            ResetConsoleSize();
            e.Handled = true;
        };
        ConsoleDivider.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Home) return;
            ResetConsoleSize();
            e.Handled = true;
        };
        using var identity = WindowsIdentity.GetCurrent();
        _admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        RoleText.Text = _admin ? "Administrator" : "Standard user";
        if (_admin)
        {
            ElevateButton.Visibility = Visibility.Collapsed;
            RoleBadge.Background = BrushFrom("#173D34");
            RoleText.Foreground = BrushFrom("#81EDC7");
        }

        SourceInitialized += (_, _) =>
        {
            int dark = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
        };
        ApplyConsole();
        SetupWorkspace();
        Loaded += (_, _) => { LoadCatalog(); ApplyWorkspace(); if (_prefs.Data.CheckUpdates) CheckRelease(); if (_prefs.Error != null) Append(_prefs.Error); };
        Closing += OnClosingRequested;
        ReloadButton.Click += (_, _) => LoadCatalog();
        ElevateButton.Click += Elevate;
        Search.TextChanged += (_, _) => Filter();
        ClearSearch.Click += (_, _) => { Search.Clear(); Search.Focus(); };
        Cards.SizeChanged += (_, _) =>
        {
            double width = Cards.ActualWidth;
            int columns = Math.Max(1, (int)(width / 310));
            CardWidth = Math.Max(1, Math.Floor(width / columns) - 12);
        };
        Cards.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnCardClick));
        RunButton.Click += async (_, _) => await RunSelectedAsync();
        CancelButton.Click += (_, _) => HideFields();
        StopButton.Click += async (_, _) => await StopAsync();
        ClearButton.Click += (_, _) => { lock (_outputLock) _pending.Clear(); ConsoleBox.Clear(); };
        CopyButton.Click += (_, _) =>
        {
            try
            {
                if (ConsoleBox.Text.Length > 0) Clipboard.SetText(ConsoleBox.SelectionLength > 0 ? ConsoleBox.SelectedText : ConsoleBox.Text);
                else Warn("The console is empty.");
            }
            catch (Exception ex) { Warn("Could not copy the output. " + ex.Message); }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.Control)
            { e.Handled=true; ShowHealth(this,e); return; }
            if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
            { e.Handled = true; ShowSettings(this,e); return; }
            if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; OpenDashboard(this, e); return; }
            if (e.Key == Key.Escape && !_running) HideFields();
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                Navigate("Home");
                Search.Focus();
                Search.SelectAll();
            }
        };
    }

    private Dashboard? _dashboard;

    private void OpenDashboard(object? sender, RoutedEventArgs e)
    {
        if (_dashboard is null)
        {
            _dashboard = new Dashboard { Owner = this };
            _dashboard.Closed += (_, _) => _dashboard = null;
            _dashboard.Show();
        }
        if (_dashboard.WindowState == WindowState.Minimized)
            _dashboard.WindowState = WindowState.Normal;
        _dashboard.Activate();
    }

    private void ResetConsoleSize()
    {
        ToolsRow.Height = new GridLength(3, GridUnitType.Star);
        ConsoleRow.Height = new GridLength(2, GridUnitType.Star);
    }

    private static Brush BrushFrom(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;

    private void Warn(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void LoadCatalog()
    {
        if (_running || _batch) return;
        try
        {
            string defaults = Catalog.Defaults();
            var tools = _tools.Count==0 ? Catalog.Startup(defaults,out string? notice) : Catalog.Load(defaults,out notice);
            _builtIns.Clear();
            foreach (var item in Catalog.Parse(defaults)) _builtIns.Add(JsonSerializer.Serialize(item));
            _tools = tools;
            HideFields();
            _category = null;
            Categories.Children.Clear();
            AddCategory(null);
            AddCategory(FavoritesFilter);
            foreach (string category in _tools.Select(t => t.Category).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(c=>c=="Repair & Maintenance"))
                AddCategory(category);
            Search.Clear();
            Filter();
            SetStatus("Ready", "#6DE4B0");
            Append($"Loaded {_tools.Count} tools. Select a card to begin.");
            if (notice != null) Append(notice);
            if (notice?.StartsWith("Cannot load")==true) SetStatus("Catalog error - using built-ins", "#FFCF87");
        }
        catch (Exception ex)
        {
            string reason = $"Could not load {Catalog.Location}\n{ex.Message}";
            Append(reason);
            Filter();
            SetStatus("Catalog error", "#FFA6AD");
            Warn(reason + "\n\nCorrect the file and select Reload tools. Any previously loaded tools remain available.");
        }
    }

    private void AddCategory(string? category)
    {
        var button = new RadioButton
        {
            Style = (Style)FindResource("Category"),
            Content = category == FavoritesFilter ? "Favorites" : category ?? "All tools",
            IsChecked = category is null,
            GroupName = "ToolCategory"
        };
        button.Checked += (_, _) => { _section=null;_category = category; Filter(); };
        Categories.Children.Add(button);
    }

    private void Filter()
    {
        string query = Search.Text.Trim();
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearch.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach(var item in _tools) item.Favorite = _prefs.Data.Favorites.Contains(item.Id);
        var matches = _tools.Where(t => InView(t) && (_category is null || (_category == FavoritesFilter && t.Favorite) || t.Category.Equals(_category, StringComparison.OrdinalIgnoreCase)
            || (_category == "Repair & Maintenance" && Maintenance.Legacy(t.Command))
            || (_category == "Remote Support" && t.Command == SupportTools.Restart))
            && (t.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
             || t.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
             || t.Command.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
        if (_category=="Repair & Maintenance" || _section=="Repairs") matches=matches.OrderBy(t=>t.Confirm).ToList();
        ResultCount.Text = matches.Count == 1 ? "1 tool" : $"{matches.Count} tools";
        if(_section==null && _category==null && query.Length==0)
            matches=matches.OrderByDescending(t=>t.Favorite).ToList();
        Cards.ItemsSource=matches;
        Highlight();
        SectionTitle.Text=(_section??(_category==FavoritesFilter?"Favorites":_category)??"Home")+"   /   "+ResultCount.Text;
        HomeStrip.Visibility=_section==null && _category==null && query.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Text = _tools.Count == 0 ? "Check tools.json and reload the catalog." : _category == FavoritesFilter && query.Length == 0
            ? "Select a star beside a tool to add it here." : "No matches. Try another search or category.";
        CardScroll.ScrollToTop();
        if (!_running && _selected is not null && !matches.Contains(_selected)) HideFields();
    }

    private bool CanRun(Tool tool)
    {
        if (_running) return false;
        if (PreviewOnly.IsChecked==true || !tool.NeedsAdmin || _admin) return true;
        Warn($"{tool.Label} needs administrator rights.\n\nChoose Restart as Admin, approve the Windows prompt and try again.");
        return false;
    }

    private async void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { DataContext: Tool tool } || !CanRun(tool)) return;
        HideFields();
        _selected = tool;
        if (tool.Inputs.Count == 0)
        {
            await RunSelectedAsync();
            return;
        }

        ParameterTitle.Text = tool.Label;
        RunButton.Content = tool.OpenWindow ? "Open Window" : "Run Command";
        foreach (var input in tool.Inputs)
        {
            bool device = input.Key is "adapter" or "printer" or "recordtype" && ToolkitActions.IsAction(tool.Command);
            var row = new StackPanel { Width = device && input.Key != "recordtype" ? 395 : 224, Margin = new Thickness(0, 2, 12, 2) };
            var box = new TextBox { Text = input.DefaultVal ?? "", Height = 38 };
            AutomationProperties.SetName(box, input.Label);
            box.KeyDown += async (_, key) =>
            {
                if (key.Key != Key.Enter) return;
                key.Handled = true;
                if (!key.IsRepeat) await RunSelectedAsync();
            };
            row.Children.Add(new TextBlock
            {
                Text = input.Label, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4), Foreground = (Brush)FindResource("Ink")
            });
            if (device)
            {
                var line = new DockPanel();
                var choose = new Button { Content = "Choose…", Height = 38, Margin = new Thickness(8,0,0,0) };
                DockPanel.SetDock(choose, Dock.Right);
                choose.Click += async (_,_) => await ShowDevicesAsync(tool, input.Key, box, choose);
                line.Children.Add(choose);
                line.Children.Add(box);
                row.Children.Add(line);
            }
            else row.Children.Add(box);
            _fields.Add((input, box));
            Fields.Children.Add(row);
        }
        ParameterBar.Visibility = Visibility.Visible;
        ToolsRow.MinHeight = 192;
        var first = _fields[0].Box;
        await Dispatcher.InvokeAsync(() => { first.Focus(); first.SelectAll(); }, DispatcherPriority.Input);
    }

    private void HideFields()
    {
        _selected = null;
        ParameterBar.Visibility = Visibility.Collapsed;
        ToolsRow.MinHeight = 96;
        Fields.Children.Clear();
        _fields.Clear();
    }

    private async Task ShowDevicesAsync(Tool tool, string key, TextBox box, Button choose)
    {
        choose.IsEnabled = false;
        choose.Content = "Loading…";
        try
        {
            string[] names = key == "recordtype" ? CommandPlan.RecordTypes : await ToolkitActions.DevicesAsync(key, tool.Command == "toolkit:clear-queue {printer}");
            if (!choose.IsVisible || _selected != tool || _running) return;
            if (names.Length == 0)
            {
                Warn("No matching devices were found. Check that the device is installed and available.");
                return;
            }
            var menu = new ContextMenu
            {
                PlacementTarget = box, Placement = PlacementMode.Bottom, MaxHeight = 300,
                MinWidth = box.ActualWidth, Background = BrushFrom("#192430"),
                Foreground = BrushFrom("#F3F6FA"), BorderBrush = BrushFrom("#466381")
            };
            foreach (var name in names)
            {
                var choice = new MenuItem { Header = new TextBlock { Text = name }, Padding = new Thickness(8,5,12,5) };
                choice.Click += (_,_) => { box.Text = name; box.Focus(); box.SelectAll(); };
                menu.Items.Add(choice);
            }
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            if (choose.IsVisible && _selected == tool)
                Warn("Could not list devices. You can type the exact name instead.\n\n" + ex.Message);
        }
        finally { choose.Content = "Choose…"; choose.IsEnabled = true; }
    }

    private bool _restartRequired;
    private string WithRestart(string text)=>_restartRequired?text+" (restart required)":text;

    private async Task<int> RunSteps(IEnumerable<CommandStep> steps,Func<CommandStep,Task<int>> run)
    {
        foreach(var step in steps)
        {
            if(_stopRequested)break;
            Append("> "+step.Preview);
            int exit=await run(step);
            if(!ContinueStep(step,exit))return exit;
        }
        return 0;
    }

    private bool ContinueStep(CommandStep step,int exit)
    {
        if(exit==0)return true;
        if(exit!=3010 || Path.GetFileNameWithoutExtension(step.FileName).ToLowerInvariant() is not ("dism" or "sfc"))return false;
        _restartRequired=true;
        Append("Windows requested a restart. Save your work and restart when convenient.");
        return true;
    }

    private bool CustomConfirmation(Tool tool,bool elevated)=>elevated && !_builtIns.Contains(JsonSerializer.Serialize(tool));

    private async Task RunSelectedAsync()
    {
        if(!_batch)_restartRequired=false;
        _last="Not run";
        if (_selected is not Tool tool || !CanRun(tool)) return;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (input, box) in _fields)
        {
            try { values.Add(input.Key, CommandPlan.Validate(input, box.Text)); }
            catch (ArgumentException ex)
            {
                Warn(ex.Message);
                box.Focus();
                box.SelectAll();
                return;
            }
        }

        List<CommandStep> steps;
        try
        {
            steps = tool.OpenWindow
                ? [SupportTools.IsWindow(tool.Command) ? SupportTools.Window(tool, values) : WindowsShortcut.Resolve(tool.Command)]
                : CommandPlan.Build(tool, values);
        }
        catch (Exception ex) { Warn($"Check the command in tools.json.\n\n{ex.Message}"); return; }

        bool customAdmin = CustomConfirmation(tool,_admin);
        string preview = string.Join(" &&\n", steps.Select(step => step.Preview));
        if(PreviewOnly.IsChecked==true)
        {
            Append($"\nPREVIEW ONLY   /   {tool.Label}\n{tool.Description}\n{preview}");
            foreach(var step in steps.Where(s=>s.Fields!=null))Append(step.Arguments.Last());
            SetStatus("Preview only", "#FFCF87");
            _last="Preview";
            return;
        }
        if (!_admin && steps.Any(s => Maintenance.Admin(s)))
        {
            Warn("Restart as Admin to use this maintenance utility.");
            return;
        }
        bool servicing = steps.Any(s => Maintenance.Change(s));
        if (servicing || tool.Confirm || customAdmin)
        {
            string caution = customAdmin ? "This custom tool will run as administrator. Check the command carefully.\n\n" : "";
            if (tool.Command is SupportTools.Restart or SupportTools.PowerOff or SupportTools.Cancel)
            {
                string host = values[tool.Command == SupportTools.Restart ? "computer" : "target"];
                string timing = tool.Command == SupportTools.Cancel ? "Cancel the pending power action" :
                    (tool.Command == SupportTools.Restart ? "Restart" : "Shut down") + $" in {values["seconds"]} seconds";
                caution += $"Target PC: {host}\n{timing}\n\n";
            }
            if (tool.Command == "toolkit:trust-repair")
                caution += $"This computer: {Environment.MachineName}\nAccount: {Environment.UserDomainName}\\{Environment.UserName}\n\n";
            if (servicing) caution += $"Changes on {Environment.MachineName}. Allow the operation to finish. Stopping cannot undo changes.\n\n";
            if(FieldActions.Items.ContainsKey(tool.Command)) caution += $"Local PC: {Environment.MachineName}\nRunning as: {Environment.UserName}\n\n";
            string question = tool.OpenWindow ? "Open this Windows tool?" : "Run this command?";
            if (MessageBox.Show(this, $"{caution}{tool.Description}\n\n{preview}\n\n{question}",
                tool.Label, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
        }

        if (tool.OpenWindow)
        {
            HideFields();
            await OpenShortcutAsync(tool, steps.Single());
            return;
        }

        _stopRequested = false;
        SetRunning(true);
        SetStatus(tool.Label, "#87D3FF");
        Append($"\n[{DateTime.Now:T}]  {tool.Label}");
        try
        {
            int exit = await RunSteps(steps,RunProcessAsync);
            if (_stopRequested)
            {
                Record(tool,"Stopped");
                Append("Stopped. Changes already made are not reversed.");
                SetStatus("Stopped", "#FFCF87");
            }
            else
            {
                Record(tool,$"Exit {exit}");
                Append($"[{DateTime.Now:T}]  Exit code {exit}");
                SetStatus(WithRestart(exit == 0 ? "Finished" : $"Exit code {exit}"), exit == 0 ? "#6DE4B0" : "#FFCF87");
            }
        }
        catch (Exception ex)
        {
            Record(tool,"Error");
            Append("Error: " + ex.Message);
            if (steps.Any(s => Path.GetFileName(s.FileName).Equals("winget.exe", StringComparison.OrdinalIgnoreCase)))
                Append("Check that App Installer is installed and the WinGet execution alias is enabled for this account.");
            SetStatus("Command error", "#FFA6AD");
        }
        finally
        {
            SetRunning(false);
            if (_closeAfterStop && !_batch) FinishClose(Close);
            else if (tool.Inputs.Count == 0 || !Cards.Items.Contains(tool)) HideFields();
        }
    }

    private async Task OpenShortcutAsync(Tool tool, CommandStep step)
    {
        SetStatus("Opening " + tool.Label, "#87D3FF");
        Append($"\n[{DateTime.Now:T}]  {tool.Label}  ·  {tool.Command}");
        Cards.IsEnabled = ReloadButton.IsEnabled = ElevateButton.IsEnabled = false;
        try
        {
            if (tool.Inputs.Count > 0) Append("> " + step.Preview);
            await Task.Run(() => WindowsShortcut.Open(tool, step));
            if (tool.Inputs.Count > 0) Append("Check the destination shown in the new window before making changes.");
            if (tool.Command == SupportTools.QuickAssist) Append("If Quick Assist does not open, check that Microsoft Quick Assist is installed.");
            Record(tool,"Opened");
            Append("Launch request sent to Windows. Close the separate window when finished.");
            SetStatus("Ready", "#6DE4B0");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Append("Windows canceled the launch.");
            SetStatus("Canceled", "#FFCF87");
        }
        catch (Exception ex)
        {
            Record(tool,"Launch failed");
            Append("Could not open " + tool.Label + ". " + ex.Message);
            SetStatus("Launch failed", "#FFA6AD");
            if (IsVisible) Warn(ex.Message);
        }
        finally
        {
            Cards.IsEnabled = ReloadButton.IsEnabled = ElevateButton.IsEnabled = true;
        }
    }

    private void SetStatus(string text, string color)
    {
        StatusText.Text = text;
        Announce(StatusText);
        StatusDot.Fill = BrushFrom(color);
    }

    private void SetRunning(bool running)
    {
        _running = running;
        StopButton.IsEnabled = running;
        Cards.IsEnabled = ParameterBar.IsEnabled = ReloadButton.IsEnabled = ElevateButton.IsEnabled = !running;
    }

    private static Encoding OutputEncoding(string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return name switch
        {
            "sfc" => Encoding.Unicode,
            "winget" => new UTF8Encoding(false),
            _ => Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
        };
    }

    private async Task<int> RunProcessAsync(CommandStep step)
    {
        string name = Path.GetFileNameWithoutExtension(step.FileName).ToLowerInvariant();
        string directory = Environment.SystemDirectory;
        bool policyReport = SupportTools.IsPolicyReport(step);
        if (policyReport || (name == "powercfg" && step.Arguments.Contains("/batteryreport", StringComparer.OrdinalIgnoreCase)))
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents)) throw new IOException("Windows could not locate your Documents folder.");
            directory = Path.Combine(documents,
                "Troubleshooting Reports", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
            await Task.Run(() => Directory.CreateDirectory(directory));
            Append("Report folder: " + directory);
        }
        var info = new ProcessStartInfo
        {
            FileName = step.FileName,
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = step.Fields is null ? OutputEncoding(name) : new UTF8Encoding(false),
            StandardErrorEncoding = step.Fields is null ? OutputEncoding(name) : new UTF8Encoding(false)
        };
        ToolkitActions.PrepareChild(info);
        if (step.Fields is not null)
            foreach (var (key, value) in step.Fields) info.Environment["WTK_" + key] = value;
        foreach (var arg in step.Arguments) info.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => { if (e.Data is string line) QueueLine(line); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is string line) QueueLine("[stderr] " + line); };
        if (_stopRequested) return -1;
        try
        {
            await Task.Run(() =>
            {
                if (!process.Start()) throw new InvalidOperationException("Windows could not start the command.");
                try
                {
                    process.StandardInput.Close();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                }
                catch
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    throw;
                }
            });
            _current = process;
            if (_stopRequested) await StopAsync();
            await process.WaitForExitAsync();
            if (policyReport && process.ExitCode == 0 && !_stopRequested)
            {
                FlushOutput();
                string path = SupportTools.ReportPath(directory);
                Append("Group Policy report: " + path);
                try { await Task.Run(() => SupportTools.OpenReport(path)); }
                catch (Exception ex) { Append("Could not open the report: " + ex.Message); }
            }
            return process.ExitCode;
        }
        finally
        {
            _current = null;
            if (_killTask is not null) await _killTask;
            _killTask = null;
            FlushOutput();
        }
    }

    private async Task StopAsync()
    {
        if (!_running || _killTask is not null) return;
        _stopRequested = true;
        StopButton.IsEnabled = false;
        SetStatus("Stopping…", "#FFCF87");
        if (_current is not Process process) return;
        _killTask = KillTreeAsync(process);
        await _killTask;
    }

    private async Task KillTreeAsync(Process process)
    {
        try
        {
            await Task.Run(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
            });
        }
        catch (Exception ex)
        {
            StopFailed(ex);
        }
    }

    private void StopFailed(Exception ex)
    {
        // A failed kill must not authorize the next command. Wait for natural
        // completion or let the user retry Stop, then honor a confirmed exit.
        Append("Could not stop the whole process tree: " + ex.Message);
        _killTask=null;
        StopButton.IsEnabled=true;
        SetStatus("Stop failed - waiting for command to end", "#FFA6AD");
    }

    private void FinishClose(Action close)
    {
        _closeAfterStop=false;
        close();
    }

    private async void OnClosingRequested(object? sender, CancelEventArgs e)
    {
        if (!_running && !_batch) return;
        e.Cancel = true;
        if (_closeAfterStop) return;
        if (MessageBox.Show(this, "A command is still running. Stopping a repair can leave it incomplete.\n\nStop the process tree and exit?",
            Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _closeAfterStop = true;
        if (!_running && !_batch) { await Dispatcher.InvokeAsync(()=>FinishClose(Close)); return; }
        await StopAsync();
    }

    private const int MaxOutput = 500_000;
    private readonly object _outputLock = new();
    private readonly StringBuilder _pending = new();
    private bool _flushScheduled;

    private void QueueLine(string line)
    {
        lock (_outputLock)
        {
            _pending.AppendLine(line);
            if (_pending.Length > MaxOutput) _pending.Remove(0, _pending.Length - MaxOutput * 3 / 4);
            if (_flushScheduled) return;
            _flushScheduled = true;
        }
        _ = Dispatcher.InvokeAsync(FlushOutput, DispatcherPriority.Background);
    }

    private void FlushOutput()
    {
        string batch;
        lock (_outputLock)
        {
            batch = _pending.ToString();
            _pending.Clear();
            _flushScheduled = false;
        }
        if (batch.Length != 0) AppendBlock(batch);
    }

    private void Append(string message) => AppendBlock(message + Environment.NewLine);

    private void AppendBlock(string text)
    {
        bool follow = ConsoleBox.ExtentHeight - ConsoleBox.ViewportHeight - ConsoleBox.VerticalOffset < 4;
        ConsoleBox.AppendText(text);
        if (ConsoleBox.Text.Length > MaxOutput)
        {
            string output = ConsoleBox.Text;
            int start = output.Length - MaxOutput * 3 / 4;
            int next = output.IndexOf('\n', start);
            if (next >= start && next < output.Length - 1) start = next + 1;
            ConsoleBox.Text = "[Earlier output removed]\r\n" + output[start..];
        }
        if (_prefs.Data.Follow && follow) ConsoleBox.ScrollToEnd();
    }

    private void Elevate(object sender, RoutedEventArgs e)
    {
        if (_admin || _running) return;
        try
        {
            string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the executable.");
            var info = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };
            if (Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "WindowsTroubleshootingToolkit.dll"));
            using var elevated = Process.Start(info);
            if (elevated != null) Close();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Append("Elevation canceled. You are still running as a standard user.");
        }
        catch (Exception ex) { Warn("Could not restart as administrator.\n\n" + ex.Message); }
    }
}
