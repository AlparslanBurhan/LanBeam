using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LanBeam.Core.Models;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Views;

namespace LanBeam.Ui.Services;

/// <summary>Gönderim sırasında kod gerektiğinde kod girişi penceresini açar.</summary>
public sealed class UiSendInteraction : ISendInteraction
{
    public async Task<string?> RequestPinAsync(string peerDeviceName, int attemptsLeft, CancellationToken ct) =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var window = new PinEntryWindow(peerDeviceName, attemptsLeft);
            // Aktarım satırından iptal edilirse kod penceresi açık kalmasın.
            CancellationTokenRegistration onCancel = ct.Register(() => Dispatcher.UIThread.Post(window.Close));
            window.Closed += (_, _) => onCancel.Dispose();
            window.Show();
            return window.PinResult;
        });
}

public static class AppFlows
{
    public static void SendPaths(DeviceInfo device, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        App.Session.Send(device, paths);
        // Sağ tıkla gönderimde pencere gizli: ilerleme ve Duraklat düğmesi görünsün.
        ShowTransferWith(device.DeviceId);
    }

    /// <summary>Aktarım sahnedeki cihazlaysa Gönder ekranı, başka cihazlaysa Aktarımlar açılır.</summary>
    public static void ShowTransferWith(string deviceId) => App.Instance.ShowMainWindow(
        App.MainVm.SelectedDevice?.DeviceId == deviceId ? Section.Send : Section.Transfers);

    public static string[] LocalPaths(IEnumerable<IStorageItem> items) =>
        [.. items.Select(i => i.TryGetLocalPath()).OfType<string>().Where(p => p.Length > 0)];

    public static async Task PickFilesAndSend(Visual owner, DeviceInfo device)
    {
        if (TopLevel.GetTopLevel(owner) is not { } top) return;
        SendPaths(device, LocalPaths(await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            Title = Loc.Format("Str_PickFilesTitleFormat", device.Name),
        })));
    }

    public static async Task PickFolderAndSend(Visual owner, DeviceInfo device)
    {
        if (await PickFolder(owner, Loc.Format("Str_PickFolderTitleFormat", device.Name)) is { } path)
            SendPaths(device, [path]);
    }

    public static async Task<string?> PickFolder(Visual owner, string title, string? startAt = null)
    {
        if (TopLevel.GetTopLevel(owner) is not { } top) return null;
        IStorageFolder? start = Directory.Exists(startAt) ? await top.StorageProvider.TryGetFolderFromPathAsync(startAt) : null;
        return LocalPaths(await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = start,
        })).FirstOrDefault();
    }
}
