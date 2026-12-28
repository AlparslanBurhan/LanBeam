using Avalonia.Media;
using Avalonia.Media.Imaging;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;

namespace LanBeam.Ui.ViewModels;

public sealed class DeviceItemViewModel(DeviceInfo device) : ObservableObject
{
    private bool _isTrusted;
    private Bitmap? _avatarImage;

    public DeviceInfo Device { get; private set; } = device;

    public string DeviceId => Device.DeviceId;
    public string Name => Device.Name;
    public IReadOnlyList<DevicePath> Paths => Device.Paths;
    public LinkKind BestKind => Paths.Count > 0 ? Paths[0].Local.Kind : LinkKind.Unknown;
    public string BestLinkText => Format.LinkName(BestKind);
    public IReadOnlyList<BeamLane> BestLane => [new BeamLane(BestKind)];
    public string TrustText => Loc.Get(IsTrusted ? "Str_Paired" : "Str_NotPaired");

    public bool IsTrusted
    {
        get => _isTrusted;
        set { if (Set(ref _isTrusted, value)) OnPropertyChanged(nameof(TrustText)); }
    }

    /// <summary>Özel fotoğraf (indirildiyse); yoksa hazır simge gösterilir.</summary>
    public Bitmap? AvatarImage { get => _avatarImage; set => Set(ref _avatarImage, value); }
    public Geometry PresetIcon => AvatarPalette.ForDevice(Device.AvatarTag, Device.DeviceId).Icon;
    public IBrush PresetBrush => AvatarPalette.ForDevice(Device.AvatarTag, Device.DeviceId).Brush;

    public void Update(DeviceInfo device)
    {
        DeviceInfo old = Device;
        Device = device;
        if (old.Name != device.Name || old.AvatarTag != device.AvatarTag ||
            old.Paths.FirstOrDefault()?.Local.Kind != device.Paths.FirstOrDefault()?.Local.Kind)
            RaiseAll();
    }

    public void RefreshTexts() => RaiseAll();
}
