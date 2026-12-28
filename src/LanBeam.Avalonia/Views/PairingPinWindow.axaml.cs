using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui.Views;

public partial class PairingPinWindow : DialogWindow
{
    private readonly PairingPrompt _prompt;
    private bool _finished;

    public PairingPinWindow() : this(DemoSession.SamplePrompt()) { }

    public PairingPinWindow(PairingPrompt prompt)
    {
        InitializeComponent();
        _prompt = prompt;
        InfoText.Text = Loc.Format("Str_PairingInfoFormat", prompt.PeerName);
        Digits.ItemsSource = prompt.Pin.Select(c => c.ToString()).ToArray();
        ChangedPanel.IsVisible = prompt.FingerprintChanged;

        _ = WatchAsync();
        Closed += (_, _) => { if (!_finished) _prompt.Cancel(); };
        Attention.Play();
    }

    private async Task WatchAsync()
    {
        bool success;
        try { success = await _prompt.Completion.ConfigureAwait(false); }
        catch (Exception) { success = false; }

        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            _finished = true;
            var brush = (IBrush)this.FindResource(success ? "Good" : "Problem")!;
            ResultIcon.Data = (Geometry)this.FindResource(success ? "IconCheck" : "IconClose")!;
            ResultIcon.Stroke = brush;
            ResultText.Foreground = brush;
            ResultText.Text = Loc.Get(success ? "Str_PairingSuccess" : "Str_PairingFailure");
            WaitText.IsVisible = false;
            ResultPanel.IsVisible = true;
            await Task.Delay(1800);
            Close();
        });
    }
}
