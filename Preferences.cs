using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WindowsTroubleshootingToolkit;

internal record Entry(string Id, DateTimeOffset When, string Result);
internal sealed record Options
{
    public string? Logo { get; init; }
    public string Organization { get; init; }="";
    public bool Standard { get; init; }
    public Department? SavedDepartment { get; init; }
    public bool CheckUpdates { get; init; }
    public Dictionary<string,string[]> Profiles { get; init; }=new();
    public bool Remember { get; init; }
    public bool Wrap { get; init; }
    public bool Follow { get; init; } = true;
    public int Size { get; init; } = 14;
    public HashSet<string> Favorites { get; init; } = [];
    public List<Entry> Recent { get; init; } = [];
}

internal sealed class Preferences
{
    private readonly string _file;
    private string? _snapshot;
    internal Options Data { get; private set; } = new();
    internal string? Error { get; private set; }

    internal Preferences(string? file=null)
    {
        _file=file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsTroubleshootingToolkit","preferences.json");
        try
        {
            if (!File.Exists(_file)) return;
            _snapshot=File.ReadAllText(_file);
            var value=JsonSerializer.Deserialize<Options>(_snapshot);
            if (value?.Favorites==null || value.Profiles==null || value.Organization==null || value.Profiles.Values.Any(ids=>ids==null || ids.Any(string.IsNullOrWhiteSpace)) || value.Recent==null || value.Recent.Any(x=>x==null || x.Id==null))
                throw new InvalidDataException("Invalid preferences.");
            value.SavedDepartment?.Validate();
            Data=value with { Size=Math.Clamp(value.Size,12,24),
                Recent=value.Remember ? value.Recent.Take(50).ToList() : [] };
        }
        catch (Exception ex) { Error="Settings unavailable. History is off. " + ex.Message; }
    }

    internal void Save(Options value)
    {
        if (Error!=null) throw new IOException(Error);
        if (!value.Remember) value=value with { Recent=[] };
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        // Refuse stale writes, including history writes after another window cleared it.
        using var guard=new FileStream(_file+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        if ((File.Exists(_file) ? File.ReadAllText(_file) : null)!=_snapshot)
            throw new IOException("Settings changed in another window. Reopen the toolkit to reload them.");
        var next=JsonSerializer.Serialize(value);
        string tmp=_file+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp,next);
            File.Move(tmp,_file,true);
            _snapshot=next;
            Data=value;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    internal void Record(Tool tool,string result)
    {
        if (Data.Remember)
            Save(Data with { Recent=Data.Recent.Prepend(new Entry(tool.Id,DateTimeOffset.UtcNow,result)).Take(50).ToList() });
    }
}

public partial class MainWindow
{
    private readonly Preferences _prefs;
    private const string FavoritesFilter="\0favorites";

    private void FavoriteClick(object sender,RoutedEventArgs e)
    {
        e.Handled=true;
        if (sender is not Button { DataContext: Tool t }) return;
        try
        {
            var set=new HashSet<string>(_prefs.Data.Favorites);
            if(!set.Add(t.Id)) set.Remove(t.Id);
            _prefs.Save(_prefs.Data with { Favorites=set });
            var offset=CardScroll.VerticalOffset;
            Filter();
            CardScroll.ScrollToVerticalOffset(offset);
        }
        catch(Exception ex){Warn("Could not save favorite. "+ex.Message);}
    }

    private void Record(Tool tool,string result)
    {
        _last=result;
        try { _prefs.Record(tool,result); }
        catch(Exception ex){ Append("History was not saved. "+ex.Message); }
    }

    private void ApplyConsole()
    {
        ConsoleBox.FontSize=_prefs.Data.Size;
        ConsoleBox.TextWrapping=_prefs.Data.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        ConsoleBox.HorizontalScrollBarVisibility=_prefs.Data.Wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    private void ShowSettings(object sender,RoutedEventArgs e)
    {
        new SettingsWindow(_prefs,_tools){Owner=this}.ShowDialog();
        ApplyConsole();
        ApplyWorkspace();
    }

    private void SaveText(object sender,RoutedEventArgs e)
    {
        if(ConsoleBox.Text.Length==0){Warn("The console is empty.");return;}
        var save=new SaveFileDialog { Title="Save full console output • Review sensitive details before sharing",
            FileName="Console-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),DefaultExt=".txt",Filter="Plain text|*.txt" };
        try { if(save.ShowDialog(this)==true) File.WriteAllText(save.FileName,ConsoleBox.Text); }
        catch(Exception ex){Warn("Could not save console. "+ex.Message);}
    }
}
