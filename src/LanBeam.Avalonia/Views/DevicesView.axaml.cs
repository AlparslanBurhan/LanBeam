using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.ViewModels;

namespace LanBeam.Ui.Views;

public partial class DevicesView : UserControl
{
    public DevicesView()
    {
        InitializeComponent();
        DataContext = App.MainVm;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowDropTarget(null));
        AddHandler(DragDrop.DropEvent, OnDrop);
        // Alçak pencerede avatarlar ve başlık küçülür, düğmeler görünür kalır.
        SizeChanged += (_, e) => Classes.Set("low", e.NewSize.Height < 560);
        App.AvatarChanged += ShowSelfAvatar;
        ShowSelfAvatar();
    }

    private void ShowSelfAvatar() => AvatarPalette.ShowSelf(SelfAvatar);

    private async void SendFiles_Click(object? sender, RoutedEventArgs e)
    {
        if (App.MainVm.SelectedDevice is { } device) await AppFlows.PickFilesAndSend(this, device.Device);
    }

    private async void SendFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (App.MainVm.SelectedDevice is { } device) await AppFlows.PickFolderAndSend(this, device.Device);
    }

    private void Troubleshoot_Click(object? sender, RoutedEventArgs e) =>
        (TopLevel.GetTopLevel(this) as MainWindow)?.Show(Section.Links);

    /// <summary>
    /// Şeritteki bir cihazın üstüne bırakılırsa o cihaz, başka yere bırakılırsa ışındaki cihaz.
    /// Olayın kaynağı AllowDrop açık olan görünümün kendisi olabilir: hedef konumdan bulunur.
    /// </summary>
    private ListBoxItem? CardAt(DragEventArgs e) => this.GetVisualsAt(e.GetPosition(this))
        .Select(v => v.FindAncestorOfType<ListBoxItem>(includeSelf: true)).FirstOrDefault(c => c is not null);

    private DeviceItemViewModel? TargetOf(DragEventArgs e) =>
        CardAt(e)?.DataContext as DeviceItemViewModel ?? App.MainVm.SelectedDevice;

    private void ShowDropTarget(DeviceItemViewModel? target)
    {
        DropVeil.IsVisible = target is not null;
        if (target is not null) DropLabel.Text = Loc.Format("Str_DropHereFormat", target.Name);
        foreach (Control card in Dock.GetRealizedContainers())
            card.Classes.Set("target", target is not null && card.DataContext == target);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        DeviceItemViewModel? target = e.DataTransfer.Contains(DataFormat.File) ? TargetOf(e) : null;
        e.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Copy;
        ShowDropTarget(target);
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DeviceItemViewModel? target = TargetOf(e);
        ShowDropTarget(null);
        if (target is not null)
            AppFlows.SendPaths(target.Device, AppFlows.LocalPaths(e.DataTransfer.TryGetFiles() ?? []));
        e.Handled = true;
    }
}
