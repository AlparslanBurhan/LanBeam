using Avalonia.Controls;
using Avalonia.Interactivity;
using LanBeam.Ui.Localization;

namespace LanBeam.Ui.Views;

public partial class PinEntryWindow : DialogWindow
{
    private readonly TaskCompletionSource<string?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Girilen kod; pencere kapatılırsa null.</summary>
    public Task<string?> PinResult => _tcs.Task;

    public PinEntryWindow() : this("?", 3) { }

    public PinEntryWindow(string peerDeviceName, int attemptsLeft)
    {
        InitializeComponent();
        InfoText.Text = Loc.Format("Str_EnterPinFormat", peerDeviceName);
        AttemptsText.Text = Loc.Format("Str_AttemptsLeftFormat", attemptsLeft);
        AttemptsText.IsVisible = attemptsLeft < 3;
        Opened += (_, _) => PinBox.Focus();
        Closed += (_, _) => _tcs.TrySetResult(null);
    }

    private void Pin_TextChanged(object? sender, TextChangedEventArgs e) =>
        OkButton.IsEnabled = PinBox.Text is { Length: 6 } text && text.All(char.IsAsciiDigit);

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        _tcs.TrySetResult(PinBox.Text);
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
