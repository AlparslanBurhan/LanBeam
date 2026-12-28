using Avalonia;

namespace LanBeam.Ui.Controls;

/// <summary>Satır başındaki tek hatlık küçük ışın örneği.</summary>
public sealed class SampleBeam : Avalonia.Controls.Decorator
{
    public static readonly StyledProperty<BeamLane> LaneProperty = AvaloniaProperty.Register<SampleBeam, BeamLane>(nameof(Lane));

    private readonly BeamView _beam = new() { IsSample = true, Width = 38, Height = 16 };

    public SampleBeam()
    {
        Child = _beam;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public BeamLane Lane { get => GetValue(LaneProperty); set => SetValue(LaneProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LaneProperty) _beam.Lanes = [Lane];
    }
}
