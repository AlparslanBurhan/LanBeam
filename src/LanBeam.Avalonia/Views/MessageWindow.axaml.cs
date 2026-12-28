using Avalonia.Interactivity;
using LanBeam.Ui.Localization;

namespace LanBeam.Ui.Views;

public partial class MessageWindow : DialogWindow
{
    protected override bool ClosesOnEscape => true;

    private readonly TaskCompletionSource<bool> _answer = new();

    public MessageWindow() : this("", "", null, null) { }

    public MessageWindow(string title, string body, string? yes, string? no)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;
        YesButton.Content = yes ?? Loc.Get("Str_Ok");
        NoButton.Content = no;
        NoButton.IsVisible = no is not null;
        Closed += (_, _) => _answer.TrySetResult(false);
    }

    /// <summary>true: birinci düğme. Kapatma ve ikinci düğme false döner.</summary>
    public static Task<bool> ShowAsync(string title, string body, string? yes = null, string? no = null)
    {
        var window = new MessageWindow(title, body, yes, no);
        window.Show();
        return window._answer.Task;
    }

    private void Yes_Click(object? sender, RoutedEventArgs e)
    {
        _answer.TrySetResult(true);
        Close();
    }

    private void No_Click(object? sender, RoutedEventArgs e) => Close();
}
