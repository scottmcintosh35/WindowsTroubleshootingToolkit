using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace WindowsTroubleshootingToolkit;

public partial class SettingsWindow : Window
{
    private readonly Preferences _prefs;
    private string? _logo;

    internal static System.Windows.Media.Imaging.BitmapImage? Decode(string? data)
    {
        if(string.IsNullOrEmpty(data) || data.Length>350000)return null;
        try
        {
            var bytes=Convert.FromBase64String(data);
            if(bytes.Length<24 || !bytes.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))return null;
            for(int offset=16;offset<=20;offset+=4)
                if(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset,4)) is 0 or >2048)return null;
            using var stream=new System.IO.MemoryStream(bytes);
            var image=new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=96;
            image.StreamSource=stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch(Exception){return null;}
    }

    private void Pick(object sender,RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="PNG logo|*.png"};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            using var stream=dialog.OpenFile();
            if(stream.Length>262144)throw new System.IO.InvalidDataException("Use a PNG of 256 KiB or smaller.");
            var bytes=new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            var data=Convert.ToBase64String(bytes);
            if(Decode(data)==null)throw new System.IO.InvalidDataException("Choose a valid PNG up to 2048 × 2048.");
            _logo=data;
            PickLogo.Content="Logo set";
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message);}
    }
    private void ResetLogo(object sender,RoutedEventArgs e){_logo=null;PickLogo.Content="Logo…";}
    internal SettingsWindow(Preferences prefs,List<Tool> tools)
    {
        InitializeComponent();
        _prefs=prefs;
        var data=prefs.Data;
        _logo=data.Logo;
        if(_logo!=null)PickLogo.Content="Logo set";
        Org.Text=data.Organization;
        Updates.IsChecked=data.CheckUpdates;
        Keep.IsChecked=data.Remember;
        Follow.IsChecked=data.Follow;
        Wrap.IsChecked=data.Wrap;
        SizePicker.Value=data.Size;
        History.Text=data.Recent.Count==0 ? "No saved history." :
            string.Join(Environment.NewLine,data.Recent.Select(x=>
                $"{x.When.LocalDateTime:g}    {tools.FirstOrDefault(t=>t.Id==x.Id)?.Label ?? "Unavailable tool"}    {x.Result}"));
    }

    private bool Save(Options options)
    {
        try { _prefs.Save(options);return true; }
        catch(Exception ex){MessageBox.Show(this,ex.Message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);return false;}
    }

    private void ClearHistory(object sender,RoutedEventArgs e)
    {
        if (Save(_prefs.Data with { Recent=[] })) History.Text="No saved history.";
    }

    private void SaveSettings(object sender,RoutedEventArgs e)
    {
        if (Save(_prefs.Data with { Logo=_logo, Organization=Org.Text.Trim(),CheckUpdates=Updates.IsChecked==true,Remember=Keep.IsChecked==true, Follow=Follow.IsChecked==true,
            Wrap=Wrap.IsChecked==true,Size=(int)SizePicker.Value })) DialogResult=true;
    }
}
