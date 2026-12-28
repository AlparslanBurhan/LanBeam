using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using LanBeam.Core.Network;
using LanBeam.Ui;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Scene;
using LanBeam.Ui.Views;

namespace LanBeam.Shots;

internal static class Checks
{
    /// <summary>Her tanı kodunun iki dilde de başlığı ve gövdesi olmalı.</summary>
    public static void DiagnosticTexts(Studio studio)
    {
        foreach (var field in typeof(DiagnosticCodes).GetFields())
            foreach (string part in new[] { "Title", "Body" })
                if (!Loc.Has($"Str_Diag_{field.GetValue(null)}_{part}"))
                    studio.Report($"eksik metin: {field.Name} {part}");
    }

    private static readonly LinkKind[] Kinds = [LinkKind.Usb4, LinkKind.Ethernet, LinkKind.WiFi, LinkKind.UsbNetwork];

    /// <summary>
    /// Rastgele anlarda gelen olaylarda hiçbir değer sıçramamalı ve plan birikmemeli: 1 ms arayla iki kare
    /// arasındaki fark küçük, son olaydan 4 sn sonra her şey hedefinde.
    /// </summary>
    public static void Continuity(Studio studio)
    {
        var random = new Random(7);
        double worst = 0;
        string where = "";
        for (int run = 0; run < 300; run++)
        {
            var timeline = new SceneTimeline(0);
            double now = 0;
            SceneState state = new() { Head = new SceneHead("search", "", "", "", false) };
            timeline.Apply(state, now);
            for (int e = 0; e < 12; e++)
            {
                double wait = random.NextDouble() < 0.7 ? random.Next(5, 900) : random.Next(900, 9000);
                now += wait;
                Dictionary<string, double> before = Sample(timeline, now);
                state = Next(random, state);
                timeline.Apply(state, now);
                if (random.NextDouble() < 0.2) timeline.GoToPage(random.Next(2) == 0, timeline.Tilt.Target >= 1 && timeline.PageOpacity.Target >= 1, now);
                foreach ((string key, double value) in Sample(timeline, now + 1))
                {
                    double jump = Math.Abs(value - (before.TryGetValue(key, out double old) ? old : 0));
                    if (jump > worst) (worst, where) = (jump, $"{key} (deneme {run}, olay {e})");
                }
            }
            if (timeline.NextFrame(now + 4000) == 0 && state.Flow == 0 && state is { Peer: not null, IsLit: true })
                studio.Report($"plan birikti: deneme {run}");
            double rise = timeline.Rise[now + 4000], on = timeline.On[now + 4000];
            if (Math.Abs(rise - (state.Peer is null ? 0 : 1)) > 1e-6 || Math.Abs(on - (state.IsLit ? 1 : 0)) > 1e-6 ||
                timeline.Peer[now + 4000] != state.Peer || timeline.Head[now + 4000] != state.Head)
                studio.Report($"hedefe varmadı: deneme {run}, kule {rise:0.00}, lamba {on:0.00}, {timeline.Peer[now + 4000]} / {state.Peer}");
            if (state.IsLit && timeline.Lanes.Where(l => !l.IsLeaving).Any(l => l.Length[now + 4000] < 1)) studio.Report($"ışın ulaşmadı: deneme {run}");
        }
        Console.WriteLine($"süreklilik: 300 deneme, 3600 olay; 1 ms'deki en büyük değişim {worst:0.000} ({where})");
        if (worst > 0.05) studio.Report("sahne değeri sıçradı");
    }

    private static Dictionary<string, double> Sample(SceneTimeline t, double at)
    {
        var values = new Dictionary<string, double>
        {
            ["kule"] = t.Rise[at], ["lamba"] = t.On[at], ["bizim lamba"] = t.Lamp[at], ["arama"] = t.Sweep[at],
            // Işığın yönü yalnız görünürken önemlidir.
            ["açı"] = t.Sweep[at] * (Math.Cos(t.Angle(at)) + 1) / 2,
            ["güneş"] = t.Sun[at], ["eğim"] = t.Tilt[at], ["başlık"] = t.HeadOpacity[at], ["ad"] = t.NameOpacity[at],
            ["akış"] = t.FlowOpacity[at], ["faz"] = t.Phase(at) / 160,
        };
        foreach (LaneTracks l in t.Lanes)
        {
            values[$"boy {l.Lane.Id}"] = l.Length[at] * l.Opacity[at];
            values[$"kopma {l.Lane.Id}"] = l.Cut[at] * l.Length[at] * l.Opacity[at];
            values[$"yer {l.Lane.Id}"] = l.Offset[at] / 50 * l.Length[at] * l.Opacity[at];
        }
        foreach (FarTower f in t.Far) values[$"uzak {f.Peer.Id}"] = f.Rise[at];
        return values;
    }

    private static SceneState Next(Random random, SceneState last)
    {
        string[] ids = ["a", "b", "c"];
        string? id = random.Next(4) == 0 ? null : random.Next(2) == 0 && last.Peer is not null ? last.Peer.Id : ids[random.Next(3)];
        bool lit = id is not null && random.Next(5) > 0;
        int lanes = 1 + random.Next(3), flow = lit ? random.Next(-1, 2) : 0;
        return new SceneState
        {
            Peer = id is null ? null : new ScenePeer(id, id.ToUpperInvariant()),
            IsLit = lit,
            Lanes = lit ? [.. Kinds.Take(lanes).Select((k, i) => new SceneLane(id + i, k, random.Next(5) == 0))] : [],
            Flow = flow,
            Sun = flow == 0 ? 0 : random.NextDouble(),
            Done = random.Next(6) == 0 ? new object() : null,
            Far = [.. ids.Where(i => i != id && random.Next(3) > 0).Select(i => new ScenePeer(i, i))],
            Head = new SceneHead($"{id}{lit}{random.Next(2)}", "", "", "", false),
        };
    }

    /// <summary>Dosya uzak fenerin üstüne bırakılırsa ona, başka yere bırakılırsa karşı kıyıdakine gitmeli.</summary>
    public static void Drop(Studio studio)
    {
        foreach ((string where, Point at, string? expected) in new (string, Point, string?)[]
            { ("uzak fener", new Point(640, 372), "demo-laptop"), ("gökyüzü", new Point(400, 120), "demo-studio"), ("altlık", new Point(300, 580), "demo-studio") })
        {
            using Take take = studio.Open("devices", "tr", false, new Size(1000, 660));
            take.Run(5);
            DataTransfer data = File(take.Window);
            take.Window.DragDrop(at, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
            take.Window.DragDrop(at, RawDragEventType.DragOver, data, DragDropEffects.Copy, RawInputModifiers.None);
            take.Run(0.3);
            if (where != "altlık") take.Save(where == "gökyüzü" ? "surukle-secili-tr" : "surukle-uzak-tr");
            take.Window.DragDrop(at, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
            take.Run(0.1);
            Expect(studio, $"bırakma, {where}", App.MainVm.Transfers.FirstOrDefault()?.Transfer.PeerDeviceId, expected);
        }

        using Take silent = studio.Open("silent", "tr", false, new Size(1000, 660));
        silent.Run(6);
        DataTransfer file = File(silent.Window);
        silent.Window.DragDrop(new Point(400, 120), RawDragEventType.DragEnter, file, DragDropEffects.Copy, RawInputModifiers.None);
        silent.Window.DragDrop(new Point(400, 120), RawDragEventType.Drop, file, DragDropEffects.Copy, RawInputModifiers.None);
        Expect(studio, "bırakma, görünmeyen cihaz", App.MainVm.Transfers.Count.ToString(), "0");
    }

    private static DataTransfer File(Window window)
    {
        IStorageFile file = window.StorageProvider.TryGetFileFromPathAsync(typeof(App).Assembly.Location).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("Deneme dosyası açılamadı.");
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(file));
        return data;
    }

    /// <summary>Uzak fener fareyle, cihaz listesi klavyeyle seçilebilmeli; düğmeler animasyonu beklememeli.</summary>
    public static void Keyboard(Studio studio)
    {
        using Take take = studio.Open("devices", "tr", false, new Size(1000, 660));
        take.Run(5);
        take.Window.MouseDown(new Point(640, 385), MouseButton.Left);
        take.Window.MouseUp(new Point(640, 385), MouseButton.Left);
        Expect(studio, "uzak fenere tıklama", App.MainVm.SelectedDevice?.DeviceId, "demo-laptop");
        take.Run(3);

        take.Window.Stage.PeerButton.Focus(NavigationMethod.Tab);
        Press(take, PhysicalKey.Enter);
        take.Run(0.1);
        Press(take, PhysicalKey.ArrowDown);
        Press(take, PhysicalKey.Enter);
        take.Run(0.1);
        Expect(studio, "listeden klavyeyle seçim", App.MainVm.SelectedDevice?.DeviceId, "demo-mini");
        Expect(studio, "seçimden sonra liste", take.Window.Stage.ListLayer.IsVisible ? "açık" : "kapalı", "kapalı");

        using Take find = studio.Open("find", "tr", false, new Size(1000, 660));
        find.Run(3.05);
        Expect(studio, "cihaz görülünce düğmeler", App.MainVm.Stage.IsReady ? "hazır" : "bekliyor", "hazır");
    }

    private static void Press(Take take, PhysicalKey key)
    {
        take.Window.KeyPressQwerty(key, RawInputModifiers.None);
        take.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Studio.Settle();
    }

    /// <summary>Aktarım sürerken seçim değişmez; seçili cihaz kaybolunca kural neyse o olur.</summary>
    public static void Selection(Studio studio)
    {
        using (Take take = studio.Open("several", "tr", false, new Size(1000, 660)))
        {
            take.Run(3);
            take.Demo.Lose("demo-studio");
            take.Run(1);
            Expect(studio, "aktarımı süren cihaz kaybolunca", App.MainVm.SelectedDevice?.DeviceId, "demo-studio");
            foreach (var t in App.MainVm.Transfers) t.Transfer.Cancel();
            take.Run(1);
        }
        using (Take take = studio.Open("devices", "tr", false, new Size(1000, 660)))
        {
            take.Run(3);
            take.Demo.Lose("demo-studio");
            take.Run(1);
            Expect(studio, "kendiliğinden seçilen kaybolunca", App.MainVm.SelectedDevice?.DeviceId, "demo-laptop");
            App.MainVm.Pick(App.MainVm.SelectedDevice!);
            take.Demo.Lose("demo-laptop");
            take.Run(2);
            Expect(studio, "kullanıcının seçtiği kaybolunca", $"{App.MainVm.SelectedDevice?.DeviceId} {take.Timeline.State.IsLit}", "demo-laptop False");
        }
        using (Take take = studio.Open("drop", "tr", false, new Size(1000, 660)))
        {
            take.Run(10);
            Expect(studio, "kablo dönünce süren aktarımın yolları", string.Join(" ", App.MainVm.Transfers[0].Transfer.Lanes.Select(l => $"{l.Path.Local.Kind}:{l.IsUp}")), "Usb4:False Ethernet:True");
            App.MainVm.Transfers[0].Transfer.Cancel();
            take.Run(1);
            Expect(studio, "aktarımdan sonra hazır durumdaki yol", $"{App.MainVm.Stage.IsReady} {App.MainVm.SelectedDevice?.BestKind}", "True Usb4");
        }
        using (Take take = studio.Open("lost", "tr", false, new Size(1000, 660)))
        {
            take.Run(5);
            Expect(studio, "eşleşmemiş tek cihaz gidince", App.MainVm.SelectedDevice?.DeviceId, null);
        }
    }

    /// <summary>Uzun metin sonuna kadar kaydırılabilmeli, yalnız görünen satırlar kurulmalı.</summary>
    public static void Licenses(Studio studio)
    {
        using var demo = Studio.Attach("devices", "tr", false);
        var window = new LicensesWindow();
        window.Show();
        for (int i = 0; i < 20; i++)
        {
            window.Page.ScrollToEnd();
            Studio.Settle();
        }
        Control[] rows = [.. window.Lines.GetRealizedContainers()];
        Expect(studio, "lisansların sonu", $"{rows.Any(r => window.Lines.IndexFromContainer(r) == window.Lines.ItemCount - 1)} {rows.Length < 200}", "True True");
        window.Hide();
    }

    /// <summary>Explorer çoklu seçimi yolları tek tek gönderir; aynı yol iki kez eklenmemeli.</summary>
    public static void Picker(Studio studio)
    {
        using var demo = Studio.Attach("devices", "tr", false);
        var window = new SendPickerWindow([@"D:\a.mov"]);
        window.AddPaths([@"D:\b.mov"]);
        window.AddPaths([@"D:\a.mov"]);
        Expect(studio, "seçicide biriken yollar", window.PathsText.Text, "Gönderilecek: a.mov, b.mov");
    }

    private static void Expect(Studio studio, string what, string? got, string? expected)
    {
        if (got == expected) Console.WriteLine($"tamam: {what}");
        else studio.Report($"{what}: {got ?? "yok"}, beklenen {expected ?? "yok"}");
    }
}
