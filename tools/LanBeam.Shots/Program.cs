// Ekran görüntüsü üretici: dotnet run --project tools/LanBeam.Shots -- <çıktı klasörü>
// Uygulama simgesi:         dotnet run --project tools/LanBeam.Shots -- --icon src/LanBeam.Avalonia/Assets
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanBeam.Core.Network;
using LanBeam.Ui;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Session;
using LanBeam.Ui.Views;

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

if (args is ["--icon", ..])
{
    AppIcon.Write(Path.GetFullPath(args[1]));
    return;
}

BeamView.FixedPhase = 0.35;
CheckDiagnosticTexts();

string output = Path.GetFullPath(args.Length > 0 ? args[0] : "shots");
Directory.CreateDirectory(output);

foreach (string language in new[] { "tr", "en" })
{
    foreach (string scenario in DemoSession.Scenarios)
        Main(language, scenario, Section.Devices, $"ana-{scenario}");
    Main(language, "dual", Section.Transfers, "aktarimlar");
    Main(language, "dropped", Section.Transfers, "aktarimlar-kopan");
    Main(language, "usb4", Section.Transfers, "aktarimlar-bos");
    Main(language, "dual", Section.Links, "baglantilar");
    Main(language, "wifi", Section.Links, "baglantilar-sorun", tall: true);
    Main(language, "dropped", Section.Links, "tani-hepsi", tall: true);
    Main(language, "usb4", Section.Settings, "ayarlar", tall: true);
    foreach ((string scenario, Section section, string name) in new[]
    {
        ("stress", Section.Devices, "ana-uzun"), ("stress", Section.Transfers, "aktarimlar-uzun"), ("stress", Section.Links, "baglantilar-uzun"),
        ("dual", Section.Devices, "ana-dual"), ("dropped", Section.Devices, "ana-dropped"), ("empty", Section.Devices, "ana-empty"),
        ("dropped", Section.Transfers, "aktarimlar"), ("dual", Section.Links, "baglantilar"), ("usb4", Section.Settings, "ayarlar"),
    })
        Main(language, scenario, section, $"kucuk-{name}", small: true);

    Dialog(language, "teklif", () => new IncomingOfferWindow(DemoSession.SampleOffer()));
    Dialog(language, "pin-goster", () => new PairingPinWindow(DemoSession.SamplePrompt()));
    Dialog(language, "pin-kimlik-degisti", () => new PairingPinWindow(DemoSession.SamplePrompt(changed: true)));
    Dialog(language, "pin-gir", () => new PinEntryWindow(language == "en" ? "Studio" : "Stüdyo", 2));
    Dialog(language, "gonder-sec", () => new SendPickerWindow([@"D:\Video\cekim-01.mov", @"D:\Video\cekim-02.mov"]));
    Dialog(language, "ileti", () => new MessageWindow(Loc.Get("Str_FirewallTitle"), Loc.Get("Str_FirewallPrompt"),
        Loc.Get("Str_FirewallAdd"), Loc.Get("Str_NotNow")));
}
CheckDrop();
CheckDockScroll();
Console.WriteLine($"Tamam: {output}");
return;

DemoSession Attach(string language, string scenario)
{
    var demo = new DemoSession(scenario, language) { Instant = true };
    App.Attach(demo);
    demo.Start();
    // Birkaç saniyelik akış: hızlar ölçülmüş görünsün.
    for (int i = 0; i < 8; i++)
    {
        App.MainVm.TickAs(0.5);
        demo.Advance(0.5);
    }
    App.MainVm.TickAs(0.5);
    return demo;
}

void Main(string language, string scenario, Section section, string name, bool small = false, bool tall = false)
{
    using DemoSession demo = Attach(language, scenario);
    var window = new MainWindow();
    if (small) (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
    window.Show();
    window.Show(section);
    Settle();
    if (tall && window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Classes.Contains("page") && s.IsEffectivelyVisible) is { } page)
    {
        window.Height = page.Extent.Height + 48;
        Settle();
    }
    Save(window, $"{name}-{language}");
    ReportClipping(window, $"{name}-{language}");
    App.Node.Settings.Current.MinimizeToTray = true;
    window.Hide();
}

void Dialog(string language, string name, Func<Window> create)
{
    using DemoSession demo = Attach(language, "usb4");
    Window window = create();
    window.Show();
    Settle();
    Save(window, $"{name}-{language}");
    ReportClipping(window, $"{name}-{language}");
    window.Hide();
}

void Settle()
{
    for (int i = 0; i < 4; i++)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}

void Save(Window window, string name)
{
    using WriteableBitmap? frame = window.CaptureRenderedFrame();
    frame?.Save(Path.Combine(output, name + ".png"));
}

// Bırakılan dosya imlecin altındaki karta, kart yoksa ışındaki cihaza gitmeli.
void CheckDrop()
{
    using DemoSession demo = Attach("tr", "usb4");
    var window = new MainWindow();
    window.Show();
    Settle();
    var stage = window.GetVisualDescendants().OfType<DevicesView>().Single();
    var dock = stage.GetVisualDescendants().OfType<ListBox>().Single();
    var data = new DataTransfer();
    IStorageFile file = window.StorageProvider.TryGetFileFromPathAsync(typeof(App).Assembly.Location).GetAwaiter().GetResult()
        ?? throw new InvalidOperationException("Deneme dosyası açılamadı.");
    data.Add(DataTransferItem.CreateFile(file));

    Point card = dock.ContainerFromIndex(1)!.TranslatePoint(new Point(40, 20), window)!.Value;
    Point strip = dock.TranslatePoint(new Point(dock.Bounds.Width - 20, 20), window)!.Value;
    foreach ((string where, Point at, string expected) in new[]
        { ("kart", card, "demo-laptop"), ("sahne", new Point(500, 120), "demo-studio"), ("şerit boşluğu", strip, "demo-studio") })
    {
        window.Show(Section.Devices);
        App.MainVm.SelectedDevice = App.MainVm.Devices[0];
        Settle();
        window.DragDrop(at, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
        window.DragDrop(at, RawDragEventType.DragOver, data, DragDropEffects.Copy, RawInputModifiers.None);
        Settle();
        if (where == "kart") Save(window, "surukle-tr");
        int before = App.MainVm.Transfers.Count;
        window.DragDrop(at, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
        Settle();
        string? got = App.MainVm.Transfers.Count > before ? App.MainVm.Transfers[0].Transfer.PeerDeviceId : null;
        Console.WriteLine($"{(got == expected ? "TAMAM" : "HATA")} bırakma, {where}: {got ?? "gönderilmedi"}");
    }
    window.Hide();
}

// Şeride sığmayan cihaza kaydırarak ulaşılabilmeli.
void CheckDockScroll()
{
    using DemoSession demo = Attach("tr", "stress");
    var window = new MainWindow { Width = 760, Height = 500 };
    window.Show();
    Settle();
    var dock = window.GetVisualDescendants().OfType<DevicesView>().Single().GetVisualDescendants().OfType<ListBox>().Single();
    var scroll = dock.GetVisualDescendants().OfType<ScrollViewer>().First();
    scroll.Offset = new Vector(scroll.Extent.Width, 0);
    Settle();
    Control last = dock.ContainerFromIndex(2)!;
    double right = last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X;
    bool ok = scroll.Extent.Width > scroll.Viewport.Width && right <= window.Width;
    Console.WriteLine($"{(ok ? "TAMAM" : "HATA")} şerit kaydırma: içerik {scroll.Extent.Width:0}, görünen {scroll.Viewport.Width:0}, son kartın sağı {right:0}");
    Save(window, "kucuk-serit-kaydirildi-tr");
    window.Hide();
}

// Metin kendi alanından büyükse ya da pencere dışına taşıyorsa bildir.
void ReportClipping(Window window, string name)
{
    foreach (TextBlock text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
    {
        bool cut = text.TextLayout.Height > text.Bounds.Height + 1 || text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 6;
        Point? at = text.TranslatePoint(default, window);
        bool scrolls = text.FindAncestorOfType<ScrollViewer>() is not null;
        bool outside = at is { } p && (p.X < 0 || p.X + text.Bounds.Width > window.Bounds.Width + 1 ||
                                       (!scrolls && (p.Y < 0 || p.Y + text.Bounds.Height > window.Bounds.Height + 1)));
        if (cut || outside) Console.WriteLine($"TAŞMA {name}: \"{text.Text}\" {text.Bounds} yer {at}");
    }
}

// Her tanı kodunun iki dilde de başlığı ve gövdesi olmalı.
static void CheckDiagnosticTexts()
{
    foreach (var field in typeof(DiagnosticCodes).GetFields())
        foreach (string part in new[] { "Title", "Body" })
            if (!Loc.Has($"Str_Diag_{field.GetValue(null)}_{part}"))
                Console.WriteLine($"EKSİK METİN: {field.Name} {part}");
}
