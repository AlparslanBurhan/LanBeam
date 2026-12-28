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
    /// <summary>Seçimi kullanıcı yaptı: cihaz kısa süre kaybolsa da başkasına geçilmez.</summary>
    private bool _picked;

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
            Stage.Refresh();
            OnPropertyChanged(nameof(NoTransfers));
            OnPropertyChanged(nameof(HasFinished));
        };
        Loc.LanguageChanged += RefreshTexts;
        Look.Changed += Stage.Refresh;
        RefreshAbsent();
        Links.Refresh();
    }

    public ILanSession Session { get; }
    public StageViewModel Stage { get; }
    public LinksViewModel Links { get; }
    public ObservableCollection<DeviceItemViewModel> Devices { get; } = [];
    public ObservableCollection<TransferItemViewModel> Transfers { get; } = [];

    /// <summary>Eşleşmiş ama şu an görünmeyen cihazlar.</summary>
    public ObservableCollection<DeviceItemViewModel> Absent { get; } = [];

    public bool NoDevices => Devices.Count == 0;
    public bool HasAbsent => Absent.Count > 0;
    public bool NoTransfers => Transfers.Count == 0;
    public bool HasFinished => Transfers.Any(t => t.IsFinished);
    public int ActiveCount => Transfers.Count(t => t.IsActive);
    public bool HasActive => ActiveCount > 0;

    public string SelfName => Session.Node.Settings.Current.DeviceName;
    public void SelfChanged() => OnPropertyChanged(nameof(SelfName));

    /// <summary>Sağdaki büyük fener. Aktarım sürerken kendiliğinden değişmez.</summary>
    public DeviceItemViewModel? SelectedDevice
    {
        get => _selected;
        private set
        {
            if (_selected == value) return;
            if (_selected is not null) _selected.IsSelected = false;
            if (value is not null) value.IsSelected = true;
            _selected = value;
            OnPropertyChanged();
            Stage.Refresh();
        }
    }

    /// <summary>Kullanıcının seçimi (uzak fener, liste, gönderim).</summary>
    public void Pick(DeviceItemViewModel device)
    {
        _picked = true;
        SelectedDevice = device;
        RefreshAbsent();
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

    private bool HasLiveTransfer(DeviceItemViewModel device) =>
        Transfers.Any(t => t.IsActive && t.Transfer.PeerDeviceId == device.DeviceId);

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
        if (item is null)
        {
            // Sönük duran seçili cihaz geri geldiyse aynı fener yeniden yanar.
            item = SelectedDevice?.DeviceId == device.DeviceId ? SelectedDevice : new DeviceItemViewModel(device);
            item.Update(device);
            item.IsOnline = true;
            Devices.Add(item);
        }
        else item.Update(device);
        item.IsTrusted = Session.Node.TrustedDevices.IsTrusted(device.CertFingerprint);
        item.AvatarImage = _avatars.TryGet(device.AvatarTag);
        _avatars.EnsureFetched(device);
        DevicesChanged();
    }

    private void RemoveDevice(string deviceId)
    {
        if (Devices.FirstOrDefault(d => d.DeviceId == deviceId) is not { } item) return;
        Devices.Remove(item);
        item.IsOnline = false;
        DevicesChanged();
    }

    private void DevicesChanged()
    {
        EnsureSelection();
        RefreshAbsent();
        OnPropertyChanged(nameof(NoDevices));
        Stage.Refresh();
        Links.Refresh();
    }

    /// <summary>
    /// Seçili cihaz kaybolunca: aktarımı sürüyorsa ya da kullanıcı onu seçtiyse feneri sönük kalır; değilse
    /// görünen başka bir cihaza geçilir. Görünen yoksa eşleşmiş cihaz sönük bekler, eşleşmemiş olan gider.
    /// </summary>
    private void EnsureSelection()
    {
        if (SelectedDevice is { } s &&
            (s.IsOnline || HasLiveTransfer(s) || (s.IsTrusted && (_picked || Devices.Count == 0)))) return;
        _picked = false;
        SelectedDevice = Devices.FirstOrDefault();
    }

    private void RefreshAbsent()
    {
        DeviceItemViewModel[] absent = [.. Session.Node.TrustedDevices.All()
            .Where(t => Devices.All(d => d.DeviceId != t.DeviceId))
            .OrderBy(t => t.Name, StringComparer.Create(Loc.Culture, true))
            .Select(t => SelectedDevice?.DeviceId == t.DeviceId ? SelectedDevice
                : Absent.FirstOrDefault(a => a.DeviceId == t.DeviceId) ?? DeviceItemViewModel.Absent(t))];
        Absent.ReplaceWith(absent);
        OnPropertyChanged(nameof(HasAbsent));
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
        if (item.IsActive) BringToStage(transfer.PeerDeviceId, item);
        Tick();
    }

    /// <summary>Görünen cihazı karşı kıyıya getirir; sahnede süren bir aktarım varsa dokunmaz.</summary>
    /// <param name="starting">Yeni başlayan aktarımın kendisi: engel sayılmaz.</param>
    public void BringToStage(string deviceId, TransferItemViewModel? starting = null)
    {
        if (SelectedDevice is { } s && Transfers.Any(t => t != starting && t.IsActive && t.Transfer.PeerDeviceId == s.DeviceId)) return;
        if (Devices.FirstOrDefault(d => d.DeviceId == deviceId) is not { } device) return;
        _picked |= starting?.IsSend == true;
        SelectedDevice = device;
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
        EnsureSelection();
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
        if (SelectedDevice is { IsOnline: false } s)
            s.IsTrusted = Session.Node.TrustedDevices.IsTrusted(s.Device.CertFingerprint);
        DevicesChanged();
    }

    private void RefreshTexts()
    {
        foreach (DeviceItemViewModel d in Devices.Concat(Absent)) d.RefreshTexts();
        foreach (TransferItemViewModel t in Transfers) t.Refresh();
        Links.RefreshTexts();
        Stage.Refresh();
    }
}
