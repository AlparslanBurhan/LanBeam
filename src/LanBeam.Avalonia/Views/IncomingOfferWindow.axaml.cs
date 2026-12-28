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

    public IncomingOfferWindow() : this(DemoSession.SampleOffer()) { }

    public IncomingOfferWindow(IncomingOffer offer)
    {
        InitializeComponent();
        _offer = offer;

        SenderText.Text = Loc.Format("Str_WantsToSendFormat", offer.SenderName);
        NameText.Text = offer.Offer.DisplayName;
        DetailText.Text = Loc.Format("Str_OfferDetailFormat", Format.Bytes(offer.Offer.TotalBytes), offer.Offer.FileCount);

        var s = App.Node.Settings.Current;
        DestinationText.Text = s.AlwaysAskDestination
            ? Loc.Get("Str_WillAskFolder") : Loc.Format("Str_SaveToFormat", s.DownloadFolder);

        DeviceItemViewModel? device = App.MainVm.Devices.FirstOrDefault(d => d.DeviceId == offer.SenderDeviceId);
        (Avatar.Glyph, Avatar.Fill) = AvatarPalette.ForDevice(device?.Device.AvatarTag, offer.SenderDeviceId);
        Avatar.Image = device?.AvatarImage;

        offer.Revoked += () => Dispatcher.UIThread.Post(() => { _decided = true; Close(); });
        Closed += (_, _) => { if (!_decided) _offer.Reject(); };
        Attention.Play();
    }

    private async void Accept_Click(object? sender, RoutedEventArgs e)
    {
        var s = App.Node.Settings.Current;
        string destination = s.DownloadFolder;
        if (s.AlwaysAskDestination)
        {
            // Seçim iptal: pencere açık kalsın, kullanıcı tekrar denesin ya da reddetsin.
            if (await AppFlows.PickFolder(this, Loc.Get("Str_ChooseSaveFolder"), s.DownloadFolder) is not { } picked) return;
            destination = picked;
        }
        if (_decided) return; // klasör seçilirken gönderen vazgeçti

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
        App.Instance.ShowMainWindow(Section.Transfers);
        Close();
    }

    private void Reject_Click(object? sender, RoutedEventArgs e) => Close();
}
