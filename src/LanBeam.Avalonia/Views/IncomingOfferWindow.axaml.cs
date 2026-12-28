using Avalonia.Interactivity;
using Avalonia.Threading;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;
using LanBeam.Ui.ViewModels;

namespace LanBeam.Ui.Views;

public partial class IncomingOfferWindow : DialogWindow
{
    private readonly IncomingOffer _offer;
    private bool _decided;
    /// <summary>Bu aktarımın klasörü; null ise kabul edince sorulur.</summary>
    private string? _destination;

    public IncomingOfferWindow() : this(DemoSession.SampleOffer()) { }

    public IncomingOfferWindow(IncomingOffer offer)
    {
        InitializeComponent();
        _offer = offer;

        SenderText.Text = Loc.Format("Str_WantsToSendFormat", offer.SenderName);
        NameText.Text = offer.Offer.DisplayName;
        DetailText.Text = Loc.Format("Str_OfferDetailFormat", Format.Bytes(offer.Offer.TotalBytes), offer.Offer.FileCount);

        var s = App.Node.Settings.Current;
        _destination = s.AlwaysAskDestination ? null : s.DownloadFolder;
        ShowDestination();

        DeviceItemViewModel? device = App.MainVm.Devices.FirstOrDefault(d => d.DeviceId == offer.SenderDeviceId);
        (Avatar.Glyph, Avatar.Fill) = AvatarPalette.ForDevice(device?.Device.AvatarTag, offer.SenderDeviceId);
        Avatar.Image = device?.AvatarImage;

        offer.Revoked += () => Dispatcher.UIThread.Post(() => { _decided = true; Close(); });
        Closed += (_, _) => { if (!_decided) _offer.Reject(); };
        Attention.Play();
    }

    private void ShowDestination()
    {
        DestinationText.Text = _destination ?? Loc.Get("Str_AskOnAccept");
        Avalonia.Controls.ToolTip.SetTip(DestinationText, _destination);
    }

    /// <summary>Yalnız bu aktarımın klasörünü değiştirir; ayardaki klasör aynı kalır.</summary>
    private async Task<bool> PickDestinationAsync()
    {
        string start = _destination ?? App.Node.Settings.Current.DownloadFolder;
        if (await AppFlows.PickFolder(this, Loc.Get("Str_ChooseSaveFolder"), start) is not { } picked) return false;
        _destination = picked;
        ShowDestination();
        return true;
    }

    private async void Change_Click(object? sender, RoutedEventArgs e) => await PickDestinationAsync();

    private async void Accept_Click(object? sender, RoutedEventArgs e)
    {
        // Seçim iptal: pencere açık kalsın, kullanıcı tekrar denesin ya da reddetsin.
        if (_destination is null && !await PickDestinationAsync()) return;
        if (_decided || _destination is not { } destination) return; // klasör seçilirken gönderen vazgeçti

        if (!App.Session.IsDemo)
        {
            try { Directory.CreateDirectory(destination); }
            catch (Exception ex)
            {
                await MessageWindow.ShowAsync("LanBeam", Loc.Format("Str_FolderCreateFailedFormat", ex.Message));
                return;
            }
        }

        _decided = true;
        _offer.Accept(destination);
        App.MainVm.BringToStage(_offer.SenderDeviceId);
        AppFlows.ShowTransferWith(_offer.SenderDeviceId);
        Close();
    }

    private void Reject_Click(object? sender, RoutedEventArgs e) => Close();
}
