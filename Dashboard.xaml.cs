using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WindowsTroubleshootingToolkit;

public partial class Dashboard : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private List<InventoryRow> _rows = [];
    private string _section = "Overview";
    private DateTimeOffset _collected;
    private DateTimeOffset? _sampleTime;
    private Reading? _reading;
    private bool _refreshing, _exporting;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public Dashboard()
    {
        InitializeComponent();
        HostLabel.Text = Environment.MachineName + "   ·   Local PC";
        foreach (var name in new[] { "Overview", "Hardware", "Network", "Software" })
        {
            var button = new RadioButton { Content = name, Style = (Style)FindResource("Category") };
            button.Checked += (_, _) =>
            {
                _section = name;
                Query.Clear();
                Filter();
            };
            Sections.Children.Add(button);
            button.IsChecked = name == "Overview";
        }
        Details.SelectionChanged += (_, _) => CopyRow.IsEnabled = Details.SelectedItem is InventoryRow;
        SourceInitialized += (_, _) =>
        {
            int enabled = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref enabled, sizeof(int));
        };
        Loaded += Start;
        Closed += (_, _) => _lifetime.Cancel();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F5) { e.Handled = true; RefreshClick(this, e); }
            if (e.Key == Key.Escape && Query.Text.Length > 0) { Query.Clear(); e.Handled = true; }
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.F) { Query.Focus(); Query.SelectAll(); e.Handled = true; }
            if (e.Key == Key.C && Details.IsKeyboardFocusWithin) { CopyClick(this, e); e.Handled = true; }
        };
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        Loaded -= Start;
        await Task.WhenAll(RefreshAsync(), MonitorAsync(_lifetime.Token));
    }

    private async Task MonitorAsync(CancellationToken token)
    {
        using var counters = new LiveMetrics();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            do
            {
                var reading = await Task.Run(counters.Sample, token);
                if (token.IsCancellationRequested) break;
                Draw(reading);
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) { }
        catch (Exception) { SampleTime.Text = "Live readings unavailable"; }
    }

    private static void Plot(Polyline line, double? sample)
    {
        var points = new PointCollection();
        if (sample != null)
        {
            foreach (var old in line.Points)
                if (old.X >= 3.2) points.Add(new Point(old.X - 3.2, old.Y));
            points.Add(new Point(96, 27 - sample.Value * .26));
        }
        line.Points = points;
    }

    private void Draw(Reading reading)
    {
        bool first = _reading is null;
        _reading = reading;
        _sampleTime = DateTimeOffset.Now;
        CpuNumber.Text = Reading.Percent(reading.Cpu);
        CpuInfo.Text = first ? "Sampling…" : reading.Cpu == null ? "Unavailable" : "Processor use";
        RamNumber.Text = Reading.Percent(reading.Memory);
        RamInfo.Text = reading.Capacity;
        DiskNumber.Text = Reading.Percent(reading.Disk);
        DiskInfo.Text = first ? "Sampling…" : reading.Disk == null ? "Counter unavailable" : "All physical disks";
        UpNumber.Text = reading.Elapsed;
        SampleTime.Text = $"Live   ·   2 s intervals   ·   {_sampleTime:T}";
        Plot(CpuLine, reading.Cpu);
        Plot(RamLine, reading.Memory);
        Plot(DiskLine, reading.Disk);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_refreshing || _exporting) return;
        _refreshing = true;
        RefreshButton.IsEnabled = ExportButton.IsEnabled = false;
        Status.Text = "Reading local inventory…";
        var token = _lifetime.Token;
        try
        {
            var rows = await Task.Run(() => Inventory.ReadAsync(token), token);
            if (token.IsCancellationRequested) return;
            SetInventory(rows);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            Empty.Text = "Unable to read device information.";
            Status.Text = "Inventory refresh failed. Check local access and try again.";
        }
        finally
        {
            _refreshing = false;
            RefreshButton.IsEnabled = true;
            ExportButton.IsEnabled = _rows.Count > 0;
        }
    }

    private void SetInventory(List<InventoryRow> rows)
    {
        _rows = rows;
        _collected = DateTimeOffset.Now;
        var model = rows.Find(r => r.Name == "Make and model")?.Value;
        HostLabel.Text = Environment.MachineName + "   ·   " + (model is null or "Unavailable" ? "Local PC" : model);
        var reboot = rows.Find(r => r.Name == "Reboot status")?.Value ?? "Unknown";
        RestartHint.Text = "Reboot check   ·   " + reboot;
        RestartHint.ToolTip = RestartHint.Text;
        RestartHint.Foreground = reboot.StartsWith("Pending", StringComparison.Ordinal)
            ? (Brush)new BrushConverter().ConvertFromString("#F5CD8A")! : (Brush)FindResource("Muted");
        Filter();
    }

    private void ClearQuery(object sender, RoutedEventArgs e) { Query.Clear(); Query.Focus(); }
    private void FilterChanged(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var query = Query.Text.Trim();
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Erase.Visibility = Query.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var visible = _rows.Where(r => r.Section == _section &&
            (r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Value.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
        Details.ItemsSource = visible;
        if (visible.Count > 0) Details.ScrollIntoView(visible[0]);
        Empty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _rows.Count == 0 ? "Reading device information…" : "No matching items in this section.";
        if (!_refreshing || _rows.Count > 0)
            Status.Text = _rows.Count == 0 ? "Reading local inventory…" :
                $"{visible.Count} {(visible.Count == 1 ? "item" : "items")}   ·   Inventory collected at {_collected:T}";
        Note.Text = _section switch
        {
            "Software" => "Registered desktop apps for this PC and the toolkit account. Store and portable apps may be missing.",
            "Network" => "Adapter addresses are a snapshot. Refresh after network changes.",
            "Hardware" => "Virtual devices and some firmware may omit model, serial or media details.",
            _ => "Reboot checks cover servicing, Windows Update and pending file changes. Some readings require admin access."
        };
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (Details.SelectedItem is not InventoryRow row) return;
        try { Clipboard.SetText(row.Value); Status.Text = "Copied " + row.Name; }
        catch { Status.Text = "Clipboard busy. Try copying again."; }
    }

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (_refreshing || _exporting || _rows.Count == 0) return;
        _exporting = true;
        ExportButton.IsEnabled = RefreshButton.IsEnabled = false;
        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save all sections including accounts, serial numbers, IP addresses and software",
                FileName = $"Inventory-{Environment.MachineName}-{_collected:yyyyMMdd-HHmmss}",
                Filter = "HTML report (*.html)|*.html|CSV spreadsheet (*.csv)|*.csv",
                AddExtension = true, OverwritePrompt = true, ValidateNames = true
            };
            if (dialog.ShowDialog(this) != true) return;
            var path = dialog.FileName;
            var suffix = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (suffix is not (".html" or ".csv"))
            {
                Status.Text = "Choose an .html or .csv filename.";
                return;
            }
            var sample = _reading;
            var time = _sampleTime;
            var report = await Task.Run(() => InventoryReport.Build(_rows, sample, _collected, time, suffix == ".html"));
            await File.WriteAllTextAsync(path, report, new UTF8Encoding(true));
            Status.Text = "Saved all sections to " + path;
            Status.ToolTip = path;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save the report. " + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _exporting = false;
            ExportButton.IsEnabled = RefreshButton.IsEnabled = true;
        }
    }
}
