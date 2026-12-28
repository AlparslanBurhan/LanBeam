using Avalonia.Controls;
using Avalonia.Interactivity;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.ViewModels;

namespace LanBeam.Ui.Views;

/// <summary>Sağ tık menüsünden gelen dosyalar için hedef cihaz seçimi.</summary>
public partial class SendPickerWindow : DialogWindow
{
    protected override bool ClosesOnEscape => true;

    private string[] _paths = [];

    public SendPickerWindow() : this([]) { }

    public SendPickerWindow(string[] paths)
    {
        InitializeComponent();
        DataContext = App.MainVm;
        AddPaths(paths);
    }

    public void AddPaths(string[] paths)
    {
        _paths = [.. _paths.Union(paths)];
        PathsText.Text = Loc.Format("Str_ToSendFormat", string.Join(", ", _paths.Select(p => Path.GetFileName(p.TrimEnd('\\', '/')))));
    }

    private void Send_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not DeviceItemViewModel device) return;
        AppFlows.SendPaths(device.Device, _paths);
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
