using Avalonia.Media;
using Avalonia.Media.Imaging;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Security;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;

namespace LanBeam.Ui.ViewModels;

public sealed class DeviceItemViewModel(DeviceInfo device) : ObservableObject
{
    private bool _isTrusted, _isSelected, _isOnline = true;
    private Bitmap? _avatarImage;

    /// <summary>Eşleşmiş ama şu an ağda görünmeyen cihaz.</summary>
    public static DeviceItemViewModel Absent(TrustedDevice device) => new(new DeviceInfo
    {
        DeviceId = device.DeviceId, Name = device.Name, Address = "", Port = 0, CertFingerprint = device.CertFingerprint,
    }) { _isTrusted = true, _isOnline = false };

    public DeviceInfo Device { get; private set; } = device;

    public string DeviceId => Device.DeviceId;
    public string Name => Device.Name;
    public IReadOnlyList<DevicePath> Paths => IsOnline ? Device.Paths : [];
    public LinkKind BestKind => Paths.Count > 0 ? Paths[0].Local.Kind : LinkKind.Unknown;
    /// <summary>"USB4 ve Ethernet · Eşleşti"</summary>
    public string Detail => string.Join(" · ", new[]
    {
        Format.List([.. Paths.Select(p => Format.LinkShort(p.Local.Kind)).Distinct()]),
        Loc.Get(IsTrusted ? "Str_Paired" : "Str_NotPaired"),
    }.Where(s => s.Length > 0));

    public bool IsTrusted
    {
        get => _isTrusted;
        set { if (Set(ref _isTrusted, value)) OnPropertyChanged(nameof(Detail)); }
    }

    public bool IsOnline { get => _isOnline; set { if (Set(ref _isOnline, value)) RaiseAll(); } }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Özel fotoğraf (indirildiyse); yoksa hazır simge gösterilir.</summary>
    public Bitmap? AvatarImage { get => _avatarImage; set => Set(ref _avatarImage, value); }
    public Geometry PresetIcon => AvatarPalette.ForDevice(Device.AvatarTag, Device.DeviceId).Icon;
    public IBrush PresetBrush => AvatarPalette.ForDevice(Device.AvatarTag, Device.DeviceId).Brush;

    public void Update(DeviceInfo device)
    {
        DeviceInfo old = Device;
        Device = device;
        if (old.Name != device.Name || old.AvatarTag != device.AvatarTag ||
            !old.Paths.Select(p => p.Local.Kind).SequenceEqual(device.Paths.Select(p => p.Local.Kind)))
            RaiseAll();
    }

    public void RefreshTexts() => RaiseAll();
}
