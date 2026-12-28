using Avalonia.Controls;
using Avalonia.Input;

namespace LanBeam.Ui.Views;

/// <summary>Küçük pencerelerin ortak kabuğu: sabit genişlik, içerik kadar yükseklik, hep üstte.</summary>
public abstract class DialogWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);

    /// <summary>Karşı cihazın açtırdığı pencereler kendiliğinden öne gelir: başka yerde basılan Esc isteği reddetmesin.</summary>
    protected virtual bool ClosesOnEscape => false;

    protected DialogWindow()
    {
        Title = "LanBeam";
        Icon = App.LoadIcon();
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ExtendClientAreaToDecorationsHint = true;
        Opened += (_, _) => Activate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (ClosesOnEscape && !e.Handled && e.Key == Key.Escape) Close();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.Handled && e.GetPosition(this).Y < 44) BeginMoveDrag(e);
    }
}
