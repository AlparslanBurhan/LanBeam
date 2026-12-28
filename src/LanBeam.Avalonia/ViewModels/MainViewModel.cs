using System.Collections.ObjectModel;
using Avalonia.Threading;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui.ViewModels;

/// <summary>Cihaz ve aktarım listelerini oturum olaylarından besleyen ana model.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AvatarCacheService _avatars;
    private readonly DispatcherTimer _ticker;
    private DeviceItemViewModel? _selected;

    public MainViewModel(ILanSession session, AvatarCacheService avatars)
    {
        Session = session;
        _avatars = avatars;
        Stage = new StageViewModel(this);
        Links = new LinksViewModel(this);
        _ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Tick());
        _ticker.Stop();

        session.DeviceUpdated += d => OnUi(() => UpsertDevice(d));
        session.DeviceLost += id => OnUi(() => RemoveDevice(id));
        session.TransferAdded += t => OnUi(() => AddTransfer(t));
        session.LinksChanged += () => OnUi(() =>
        {
            Links.Refresh();
            Stage.Refresh();
        });
        session.Node.TrustedDevices.Changed += () => OnUi(RefreshTrust);
        avatars.AvatarReady += id => OnUi(() =>
        {
            if (Devices.FirstOrDefault(d => d.DeviceId == id) is { } item)
                item.AvatarImage = _avatars.TryGet(item.Device.AvatarTag);
        });
        Transfers.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasTransfers));
            OnPropertyChanged(nameof(NoTransfers));
            OnPropertyChanged(nameof(HasFinished));
        };
        Loc.LanguageChanged += RefreshTexts;
        Links.Refresh();
    }

    public ILanSession Session { get; }
    public StageViewModel Stage { get; }
    public LinksViewModel Links { get; }
    public ObservableCollection<DeviceItemViewModel> Devices { get; } = [];
    public ObservableCollection<TransferItemViewModel> Transfers { get; } = [];

    public bool NoDevices => Devices.Count == 0;
    /// <summary>Tek cihaz zaten ışının ucunda; seçim şeridi ikinciyle birlikte açılır.</summary>
    public bool HasSeveralDevices => Devices.Count > 1;
    public bool HasTransfers => Transfers.Count > 0;
    public bool NoTransfers => Transfers.Count == 0;
    public bool HasFinished => Transfers.Any(t => t.IsFinished);
    public int ActiveCount => Transfers.Count(t => t.IsActive);
    public bool HasActive => ActiveCount > 0;

    public string SelfName => Session.Node.Settings.Current.DeviceName;
    public void SelfChanged() => OnPropertyChanged(nameof(SelfName));

    public DeviceItemViewModel? SelectedDevice
    {
        get => _selected;
        set
        {
            // Liste, seçili öğe çıkarken null yazar; seçim RemoveDevice'ta yenilenir.
            if (value is null && Devices.Count > 0) return;
            if (Set(ref _selected, value)) Stage.Refresh();
        }
    }

    public PathMode PathMode
    {
        get => Session.Node.Settings.Current.PathMode;
        set
        {
            if (PathMode == value) return;
            Session.Node.Settings.Current.PathMode = value;
            Session.Node.Settings.Save();
            Links.Refresh();
            Stage.Refresh();
        }
    }

    /// <summary>Aktarımın karşı ucu; alımda Core cihaz kimliği vermediği için adres, sonra ad eşleşir.</summary>
    public DeviceItemViewModel? DeviceOf(ITransfer transfer)
    {
        if (transfer.PeerDeviceId is { } id) return Devices.FirstOrDefault(d => d.DeviceId == id);
        HashSet<string> remotes = [.. transfer.Lanes.Select(l => l.Path.RemoteAddress)];
        return Devices.FirstOrDefault(d => remotes.Contains(d.Device.Address) || d.Paths.Any(p => remotes.Contains(p.RemoteAddress)))
            ?? Devices.FirstOrDefault(d => d.Name == transfer.PeerName);
    }

    public void ClearFinished()
    {
        foreach (TransferItemViewModel item in Transfers.Where(t => t.IsFinished).ToList())
            Transfers.Remove(item);
    }

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    private void UpsertDevice(DeviceInfo device)
    {
        DeviceItemViewModel? item = Devices.FirstOrDefault(d => d.DeviceId == device.DeviceId);
        if (item is null) Devices.Add(item = new DeviceItemViewModel(device));
        else item.Update(device);
        item.IsTrusted = Session.Node.TrustedDevices.IsTrusted(device.CertFingerprint);
        item.AvatarImage = _avatars.TryGet(device.AvatarTag);
        _avatars.EnsureFetched(device);

        if (SelectedDevice is null) SelectedDevice = item;
        DevicesChanged();
    }

    private void RemoveDevice(string deviceId)
    {
        if (Devices.FirstOrDefault(d => d.DeviceId == deviceId) is not { } item) return;
        bool wasSelected = SelectedDevice == item;
        Devices.Remove(item);
        if (wasSelected) SelectedDevice = Devices.FirstOrDefault();
        DevicesChanged();
    }

    private void DevicesChanged()
    {
        OnPropertyChanged(nameof(NoDevices));
        OnPropertyChanged(nameof(HasSeveralDevices));
        Stage.Refresh();
        Links.Refresh();
    }

    /// <summary>Alıcıda yeniden bağlanan oturum, yarım kalan eski kaydın yerine geçer.</summary>
    private void AddTransfer(ITransfer transfer)
    {
        if (Transfers.FirstOrDefault(t => transfer.ContentKey is not null &&
                t.Transfer.ContentKey == transfer.ContentKey && t.IsFinished) is { } stale)
            Transfers.Remove(stale);

        var item = new TransferItemViewModel(transfer);
        Transfers.Insert(0, item);

        // İlerleme bildirimi sık gelir; arayüz yalnız durum değişiminde hemen, gerisinde yarım saniyede bir tazelenir.
        TransferState seen = transfer.State;
        transfer.Changed += () =>
        {
            TransferState state = transfer.State;
            if (state == seen) return;
            seen = state;
            OnUi(Tick);
        };
        _ticker.Start();
        // Aktarım başlayan cihaz sahneye gelsin; sahnede süren bir aktarım varsa yeri değişmesin.
        if (item.IsActive && !Transfers.Any(t => t != item && t.IsActive && DeviceOf(t.Transfer) == SelectedDevice) &&
            DeviceOf(transfer) is { } device)
            SelectedDevice = device;
        Tick();
    }

    private void Tick()
    {
        foreach (TransferItemViewModel item in Transfers) item.Tick();
        if (HasActive) _ticker.Start();
        else _ticker.Stop();
        TransfersChanged();
    }

    private void TransfersChanged()
    {
        OnPropertyChanged(nameof(HasFinished));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(HasActive));
        Stage.Refresh();
    }

    /// <summary>Görüntü üretici için: ölçümü verilen süreyle yapar.</summary>
    internal void TickAs(double seconds)
    {
        foreach (TransferItemViewModel item in Transfers)
        {
            item.Measure(seconds);
            item.Refresh();
        }
        TransfersChanged();
    }

    private void RefreshTrust()
    {
        foreach (DeviceItemViewModel d in Devices)
            d.IsTrusted = Session.Node.TrustedDevices.IsTrusted(d.Device.CertFingerprint);
    }

    private void RefreshTexts()
    {
        foreach (DeviceItemViewModel d in Devices) d.RefreshTexts();
        foreach (TransferItemViewModel t in Transfers) t.Refresh();
        Links.RefreshTexts();
        Stage.Refresh();
    }
}
