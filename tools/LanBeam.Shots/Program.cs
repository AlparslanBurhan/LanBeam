// Ekran görüntüsü üretici: dotnet run --project tools/LanBeam.Shots -- <çıktı klasörü> [ad süzgeci]
// Uygulama simgesi:         dotnet run --project tools/LanBeam.Shots -- --icon src/LanBeam.Avalonia/Assets
// Zaman sabittir: sahne her karede verilen ana çizilir, bu yüzden aynı komut aynı görüntüyü üretir.
using Avalonia;
using Avalonia.Headless;
using LanBeam.Core.Transfer;
using LanBeam.Shots;
using LanBeam.Ui;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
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
    return 0;
}

var studio = new Studio(Path.GetFullPath(args.Length > 0 ? args[0] : "shots"), args.Length > 1 ? args[1] : null);
Checks.DiagnosticTexts(studio);

// 1. Her sayfa: iki dil, iki tema, iki boyut.
foreach (string language in new[] { "tr", "en" })
    foreach (bool day in new[] { false, true })
        foreach (bool small in new[] { false, true })
        {
            string suffix = $"{(small ? "-kucuk" : "")}{(day ? "-gun" : "")}-{language}";
            void Page(string name, string scenario, double seconds, Action<Take>? then = null)
            {
                if (studio.Skips(name + suffix)) return;
                using Take take = studio.Open(scenario, language, day, small ? new Size(760, 500) : new Size(1000, 660));
                take.Run(seconds);
                then?.Invoke(take);
                take.Save(name + suffix);
            }

            Page("ana-bos", "empty", 1);
            Page("ana-hazir", "find", 8);
            Page("ana-cihazlar", "devices", 5);
            Page("ana-liste", "devices", 5, t => t.OpenList());
            Page("ana-aktarim", "transfer", 11);
            Page("ana-bitti", "transfer", 22);
            void State(string name, string scenario, TransferState state, TransferFailure? failure = null) =>
                Page($"durum-{name}", scenario, 5, t => { t.Demo.SetTransfer(state, failure); t.Run(2); });
            State("baglaniyor", "drop", TransferState.Connecting);
            State("kod", "drop", TransferState.Pairing);
            State("onay", "drop", TransferState.WaitingApproval);
            State("duraklatildi", "drop", TransferState.Paused);
            State("duraklatildi-neden", "drop", TransferState.Paused, new(TransferFailureCode.PeerNotResponding));
            State("gonderen-duraklatti", "receive", TransferState.Paused, new(TransferFailureCode.PausedByPeer));
            State("yeniden-baglaniyor", "drop", TransferState.Reconnecting, new(TransferFailureCode.ConnectionLost));
            State("reddedildi", "drop", TransferState.Rejected, new(TransferFailureCode.RejectedByPeer));
            State("hata-uzun", "drop", TransferState.Failed, new(TransferFailureCode.PeerIdentityChanged, language == "en" ? "Studio" : "Stüdyo"));
            Page("ana-kopan", "drop", 6);
            Page("ana-alma", "receive", 5);
            Page("ana-disk", "receive", 5, t => { t.Demo.WaitForDisk(); t.Run(1); });
            Page("ana-yanitsiz", "silent", 8);
            Page("ana-uzun", "stress", 5);
            Page("ana-uzun-liste", "stress", 5, t => t.OpenList());
            Page("aktarimlar", "several", 5, t => t.Go(Section.Transfers));
            Page("aktarimlar-bos", "devices", 5, t => t.Go(Section.Transfers));
            Page("aktarimlar-uzun", "stress", 5, t => t.Go(Section.Transfers));
            Page("baglantilar", "devices", 5, t => t.Go(Section.Links));
            Page("baglantilar-uzun", "stress", 5, t => t.Go(Section.Links));
            Page("ayarlar", "devices", 5, t => t.Go(Section.Settings));
            if (small) continue;
            Page("ayarlar-tamami", "devices", 5, t => { t.Go(Section.Settings); t.FitPage(); });
            // Yalnız sistemde animasyonlar kapalıyken görünen satır.
            if (SystemMotion.IsReduced)
                Page("ayarlar-hareketsiz", "devices", 5, t => { t.Go(Section.Settings); t.FollowSystemMotion(); t.FitPage(); });
            Page("sorun-gider", "silent", 8, t => { t.Go(Section.Links); t.Troubleshoot(); t.FitPage(); });
            if (!day) Page("sorun-gider-hepsi", "stress", 5, t => { t.Go(Section.Links); t.Troubleshoot(); t.FitPage(); });

            void Dialog(string name, Func<Avalonia.Controls.Window> create)
            {
                if (!studio.Skips(name + suffix)) studio.Dialog(name + suffix, language, day, create);
            }
            Dialog("teklif", () => new IncomingOfferWindow(DemoSession.SampleOffer()));
            Dialog("pin-goster", () => new PairingPinWindow(DemoSession.SamplePrompt()));
            Dialog("pin-kimlik-degisti", () => new PairingPinWindow(DemoSession.SamplePrompt(changed: true)));
            Dialog("pin-gir", () => new PinEntryWindow(language == "en" ? "Living room" : "Salon", 2));
            Dialog("gonder-sec", () => new SendPickerWindow([@"D:\Video\cekim-01.mov", @"D:\Video\cekim-02.mov"]));
            Dialog("lisanslar", () => new LicensesWindow());
            Dialog("ileti", () => new MessageWindow(Loc.Get("Str_FirewallTitle"), Loc.Get("Str_FirewallPrompt"),
                Loc.Get("Str_FirewallAdd"), Loc.Get("Str_NotNow")));
        }

// 2. Farklı en-boy oranları.
foreach ((string name, Size size) in new[] { ("genis", new Size(1920, 1040)), ("yuksek", new Size(800, 1000)), ("yayvan", new Size(1700, 600)) })
    foreach (string scenario in new[] { "devices", "drop" })
        if (!studio.Skips($"boyut-{name}-{scenario}"))
        {
            using Take take = studio.Open(scenario, "tr", false, size);
            take.Run(5.5);
            take.Save($"boyut-{name}-{scenario}");
        }

// 3. Hareketlerin ara kareleri; ad, olaydan sonra geçen ms.
void Motion(string name, string scenario, double eventAt, int[] frames, Action<Take>? cue = null)
{
    foreach (bool day in new[] { false, true })
        if (!studio.Skips($"hareket-{name}"))
        {
            using Take take = studio.Open(scenario, "tr", day, new Size(1000, 660));
            take.Run(eventAt);
            cue?.Invoke(take);
            double at = 0;
            foreach (int ms in frames)
            {
                take.Run((ms - at) / 1000);
                at = ms;
                take.Save($"hareket-{name}{(day ? "-gun" : "")}-{ms:0000}", check: false);
            }
        }
}
Motion("arama", "empty", 0, [0, 500, 1000, 1500, 2100, 3000, 4000, 5000]);
Motion("bulundu", "find", 3, [100, 300, 500, 700, 1000, 1300, 1420, 1500, 1800, 1900, 2050, 2300, 2800]);
Motion("acilis", "devices", 0, [100, 600, 1000, 1500, 2000, 2600]);
Motion("kayboldu", "lost", 3, [100, 250, 450, 700, 900, 1400]);
Motion("sondu", "silent", 3, [100, 250, 450, 900, 1800]);
Motion("degistir", "switch", 3, [150, 350, 550, 800, 1000, 1200, 1300, 1900]);
Motion("aktarim", "transfer", 3, [100, 300, 500, 700, 1200, 1900, 2100, 2300, 2700, 4000, 7000, 10600, 10800, 11000, 11300, 12000]);
Motion("kopma", "drop", 4, [50, 150, 300, 1400, 6000]);
Motion("alma", "receive", 3, [0, 200, 400]);
Motion("sayfa", "devices", 4, [100, 200, 300, 400, 550, 650], t => t.Go(Section.Links, settle: false));
Motion("donus", "drop", 2, [600, 700, 800, 900, 1000, 1200], t => { t.Go(Section.Links); t.Go(Section.Send, settle: false); });
if (!studio.Skips("durgun"))
    foreach (string scenario in new[] { "empty", "devices", "drop", "silent" })
    {
        using Take take = studio.Open(scenario, "tr", false, new Size(1000, 660), motion: false);
        take.Run(6);
        take.Save($"durgun-{scenario}");
    }

// 4. Davranış denetimleri.
if (args.Length < 2 || args[1] == "denetim")
{
    Checks.Continuity(studio);
    Checks.Drop(studio);
    Checks.Keyboard(studio);
    Checks.Selection(studio);
    Checks.Licenses(studio);
    Checks.Picker(studio);
}
Console.WriteLine($"{(studio.Problems == 0 ? "Tamam" : $"{studio.Problems} SORUN")}: {studio.Folder}");
return studio.Problems == 0 ? 0 : 1;
