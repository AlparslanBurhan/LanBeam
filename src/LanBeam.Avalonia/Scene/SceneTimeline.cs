namespace LanBeam.Ui.Scene;

/// <summary>Işındaki tek bir hat: uzunluk, kalkıklık, kopukluk ve parlama.</summary>
public sealed class LaneTracks(SceneLane lane)
{
    public SceneLane Lane { get; internal set; } = lane;
    public Track Length { get; } = new(0);
    public Track Offset { get; } = new(0);
    public Track Opacity { get; } = new(1);
    public Track Cut { get; } = new(0);
    public Track Flare { get; } = new(0);
    internal bool IsLeaving { get; set; }
    internal IEnumerable<Track> All => [Length, Offset, Opacity, Cut, Flare];
    internal bool IsGone(double t) => IsLeaving && t >= All.Max(x => x.End);
}

/// <summary>Uzak tepedeki küçük fener.</summary>
public sealed class FarTower(ScenePeer peer, int slot)
{
    public ScenePeer Peer { get; internal set; } = peer;
    public int Slot { get; } = slot;
    public Track Rise { get; } = new(0);
    public Track On { get; } = new(0);
    /// <summary>Üstüne dosya sürükleniyor.</summary>
    public Track Boost { get; } = new(0);
    public bool IsLeaving { get; internal set; }
    internal IEnumerable<Track> All => [Rise, On, Boost];
    internal bool IsGone(double t) => IsLeaving && t >= Rise.End;
}

/// <summary>
/// Sahnenin zaman çizelgesi. <see cref="Apply"/> yeni duruma giden planı kurar; bütün değerler ms cinsinden
/// zamanın saf fonksiyonudur, bu yüzden herhangi bir an tek başına çizilebilir.
/// </summary>
public sealed class SceneTimeline(double start)
{
    private const double Turn = 4400, Rest = 5000, BusyTurns = 7, Away = -Math.PI / 2;
    private const double FlowSpeed = 0.15;

    private readonly List<LaneTracks> _lanes = [];
    private readonly List<FarTower> _far = [];
    private readonly Track _swing = new(0);
    private SceneState _state = new();
    // Sahne ararken başlar: açılışta zaten görünen cihaz da kısa bir buluşla gelir.
    private double _searchFrom = start, _searchAngle = -1.2;
    private bool _searching = true, _calm;
    /// <summary>Işının çıkabileceği an: lamba yanmadan gelen hat bilgisi ışını öne almaz.</summary>
    private double _beamAt;
    private double _phase, _phaseAt;
    private int _flow;
    private string? _dropTarget;

    /// <summary>Dönen ışığın görünürlüğü.</summary>
    public Track Sweep { get; } = new(1);
    /// <summary>Bu bilgisayarın lambası; ararken kısık.</summary>
    public Track Lamp { get; } = new(0.45);
    public Track Rise { get; } = new(0);
    public Track On { get; } = new(0);
    public Track Boost { get; } = new(0);
    public Track NameOpacity { get; } = new(0);
    public Track Sun { get; } = new(0);
    public Track FlowOpacity { get; } = new(0);
    public Track HeadOpacity { get; } = new(0);
    /// <summary>1: kamera toprağa indi, sahne görünmüyor.</summary>
    public Track Tilt { get; } = new(0);
    public Track PageOpacity { get; } = new(0);
    /// <summary>Sağdaki büyük fenerin sahibi; eski kule batmadan değişmez.</summary>
    public Step<ScenePeer?> Peer { get; } = new(null);
    public Step<SceneHead> Head { get; } = new(SceneHead.None);

    public IReadOnlyList<LaneTracks> Lanes => _lanes;
    public IReadOnlyList<FarTower> Far => _far;
    public SceneState State => _state;

    private IEnumerable<Track> All =>
    [
        Sweep, Lamp, Rise, On, Boost, NameOpacity, Sun, FlowOpacity, HeadOpacity, _swing,
        .. _lanes.SelectMany(l => l.All), .. _far.SelectMany(f => f.All),
    ];

    /// <summary>Hareket kapalı: her olay son durumuna atlar, süreklilik gerektiren hareketler durur.</summary>
    public void SetCalm(bool calm, double now)
    {
        if (_calm == calm) return;
        double phase = Phase(now), angle = Angle(now);
        _calm = calm;
        (_phase, _phaseAt) = (phase, now);
        (_searchFrom, _searchAngle) = (now, angle);
        if (calm) Finish();
    }

    /// <summary>Akış fazı (px); işareti yönü taşır, akış durunca olduğu yerde kalır.</summary>
    public double Phase(double t) => _calm ? _phase : _phase + _flow * FlowSpeed * (t - _phaseAt);

    /// <summary>Fenerin dönüş açısı: cos > 0 karşı kıyıya, sin > 0 bize bakar.</summary>
    public double Angle(double t)
    {
        if (!_searching) return _swing[t];
        // Hareket kapalıyken ışık karşı kıyıya bakar durumda sabittir.
        if (_calm) return 0;
        double turned = _searchAngle + 2 * Math.PI * Math.Max(0, t - _searchFrom) / Turn;
        double busyEnd = BusyEnd, stop = StopAngle;
        if (t < busyEnd) return turned;
        double cycle = (t - busyEnd) % (Turn + Rest);
        return cycle < Rest ? stop : stop + 2 * Math.PI * (cycle - Rest) / Turn;
    }

    // Yoğun arama, ışık arkaya baktığı (görünmediği) anda biter; seyrek turlar oradan başlar.
    private double StopAngle => Away + 2 * Math.PI * Math.Ceiling((_searchAngle - Away) / (2 * Math.PI) + BusyTurns - 1e-6);
    private double BusyEnd => _searchFrom + (StopAngle - _searchAngle) / (2 * Math.PI) * Turn;

    /// <summary>Bu andan sonra yeni kare gerekiyorsa bekleme süresi (ms): 0 hemen, null hiç.</summary>
    public double? NextFrame(double t)
    {
        if (t < Tilt.End || t < PageOpacity.End) return 0;
        if (Tilt.Target >= 1) return null; // sahne görünmüyor
        if (_calm) return null;
        if (_flow != 0 || All.Any(x => t < x.End) || t < Peer.End || t < Head.End) return 0;
        if (!_searching) return null;
        if (t < BusyEnd) return 0;
        double cycle = (t - BusyEnd) % (Turn + Rest);
        return cycle < Rest ? Rest - cycle : 0;
    }

    public void GoToPage(bool page, bool alreadyOnPage, double now)
    {
        if (page && alreadyOnPage)
        {
            PageOpacity.Set(0);
            PageOpacity.Go(now, new Key(now, 200, 1));
        }
        else if (page)
        {
            Tilt.Go(now, new Key(now, 550, 1, Ease.InOut));
            PageOpacity.Go(now, new Key(now + 250, 350, 1));
        }
        else
        {
            PageOpacity.Go(now, new Key(now, 150, 0));
            Tilt.Go(now, new Key(now, 550, 0, Ease.InOut));
        }
        if (_calm) { Tilt.Finish(); PageOpacity.Finish(); }
    }

    /// <summary>Üstüne dosya sürüklenen fener büyüyerek belli olur.</summary>
    public void SetDropTarget(string? id, double now)
    {
        if (id == _dropTarget) return;
        _dropTarget = id;
        Boost.Go(now, new Key(now, 180, id is not null && id == Peer[now]?.Id ? 1 : 0, Ease.Out));
        foreach (FarTower f in _far) f.Boost.Go(now, new Key(now, 180, id == f.Peer.Id ? 1 : 0, Ease.Out));
        if (_calm) Finish();
    }

    public void Apply(SceneState next, double now)
    {
        SceneState last = _state;
        _state = next;
        _lanes.RemoveAll(l => l.IsGone(now));
        _far.RemoveAll(f => f.IsGone(now));

        bool peerChanged = last.Peer?.Id != next.Peer?.Id, litChanged = last.IsLit != next.IsLit;
        bool found = _searching && next.Peer is not null && next.IsLit;
        double headAt = now < Head.End ? Head.End : now + 150;
        if (peerChanged || litChanged) (_beamAt, headAt) = PlanPeer(next, peerChanged, now);
        if (!peerChanged && next.Peer is not null && Peer.Target != next.Peer) Peer.Refresh(next.Peer);

        PlanLanes(last, next, peerChanged, found, now);
        PlanFar(next.Far, peerChanged && last.Peer is not null ? now + 550 : now, now);
        PlanHead(next.Head, headAt, now);

        if (next.Flow != last.Flow)
        {
            (_phase, _phaseAt, _flow) = (Phase(now), now, next.Flow);
            FlowOpacity.Go(now, new Key(now, 300, next.Flow == 0 ? 0 : 1));
        }
        if (Math.Abs(next.Sun - Sun.Target) > 1e-6)
        {
            // İlerleme yarım saniyede bir ölçülür: biraz uzun ve düz geçiş, yükselişi kesintisiz yapar.
            bool jump = Math.Abs(next.Sun - Sun[now]) > 0.12;
            Sun.Go(now, new Key(now, jump ? 900 : 700, next.Sun, jump ? Ease.InOut : Ease.Linear));
        }
        if (_calm) Finish();
    }

    private void Finish()
    {
        foreach (Track x in All) x.Finish();
        Tilt.Finish();
        PageOpacity.Finish();
        Peer.Finish();
        Head.Finish();
        _lanes.RemoveAll(l => l.IsLeaving);
        _far.RemoveAll(f => f.IsLeaving);
    }

    /// <summary>Kuleyi, lambayı ve arama ışığını planlar; ışının ve başlığın başlayacağı anı döndürür.</summary>
    private (double BeamAt, double HeadAt) PlanPeer(SceneState next, bool peerChanged, double now)
    {
        ScenePeer? shown = Peer[now];
        double rise = Rise[now], ready = now;
        bool wasSearching = _searching, wasLit = On[now] > 0.05;
        bool search = next.Peer is null || !next.IsLit, sinks = false;

        // Eski kule önce batar; henüz batmadan ona geri dönülürse kaldığı yerden yükselir.
        if (shown is not null && shown.Id != next.Peer?.Id && rise > 0.02)
        {
            bool leaving = next.Peer is null;
            On.Go(now, new Key(leaving && wasLit ? now + 200 : now, leaving ? 200 : 300, 0, Ease.Out));
            NameOpacity.Go(now, new Key(leaving ? now + 200 : now, 200, 0));
            double start = !wasLit ? now : leaving ? now + 400 : now + 250;
            double length = Math.Max(120, (leaving ? 500 : 300) * Math.Min(1, rise));
            Rise.Go(now, new Key(start, length, 0, Ease.InOut));
            ready = start + length;
            Peer.Go(now, next.Peer, ready);
            rise = 0;
            sinks = true;
        }
        else
        {
            if (shown?.Id != next.Peer?.Id) Rise.Set(rise = 0);
            Peer.Go(now, next.Peer, now);
        }

        double lampAt = ready;
        double hit = wasSearching && !search ? Swing(now) : now;
        if (next.Peer is not null)
        {
            if (rise < 0.999 || Rise.Target < 1)
            {
                // Bulunan cihazda ışık kıyıya vururken kule toprağından fırlar; seçimle gelen sakin yükselir.
                bool found = wasSearching && !search;
                if (found) ready = Math.Max(ready, hit - 150);
                double length = Math.Max(150, (found ? 850 : 650) * (1 - Math.Clamp(rise, 0, 1)));
                Key up = new(ready, length, 1, found ? Ease.Back : Ease.Out);
                Plan(Rise, up);
                lampAt = ready + length * (found ? 0.94 : 0.7);
            }
            else lampAt = hit;
            Plan(NameOpacity, new Key(Math.Max(now, lampAt - 100), 200, 1));
        }

        double beamAt = lampAt;
        if (!search)
        {
            if (On[now] > 0.95 && !peerChanged) beamAt = now;
            else if (wasSearching)
            {
                // Lamba yanarken bir kez titrer.
                Plan(On, new Key(lampAt, 90, 0.6), new Key(lampAt + 130, 60, 0.1), new Key(lampAt + 230, 220, 1));
                beamAt = lampAt + 450;
            }
            else
            {
                Plan(On, new Key(lampAt, 150, 1));
                beamAt = lampAt + 150;
            }
        }
        else if (On.Target > 0) On.Go(now, new Key(now + 150, 250, 0, Ease.Out));

        if (search && !wasSearching)
        {
            double at = next.Peer is null && !wasLit ? now : now + 450;
            (_searchFrom, _searchAngle) = Sweep[now] > 0.02 ? (now, _swing[now]) : (at, Away);
            _searching = true;
            Sweep.Go(now, new Key(at, 350, 1));
            Lamp.Go(now, new Key(at, 350, 0.45));
        }
        else if (!search)
        {
            double at = wasSearching ? lampAt + 100 : now;
            _searching = false;
            Sweep.Go(now, new Key(at, 350, 0));
            Lamp.Go(now, new Key(at, 350, 1));
        }

        // Buluşta başlık ışınla birlikte değişir; seçimle geçişte yeni kule yükselirken.
        return (beamAt, search ? now + 250 : wasSearching ? beamAt : ready + 150);

        // Eski kule batıyorsa yeni adımlar onun ardına eklenir.
        void Plan(Track track, params Key[] keys)
        {
            if (sinks) track.Then(keys);
            else track.Go(now, keys);
        }
    }

    /// <summary>Dönen ışık en yakın yönden karşı kıyıya çevrilir; vardığı anı döndürür.</summary>
    private double Swing(double now)
    {
        double from = Angle(now), to = Math.Round(from / (2 * Math.PI)) * 2 * Math.PI;
        double length = 160 + 120 * Math.Abs(to - from);
        _swing.Set(from);
        _swing.Go(now, new Key(now, length, to, Ease.InOut));
        return now + length;
    }

    private void PlanLanes(SceneState last, SceneState next, bool peerChanged, bool found, double now)
    {
        double beamAt = Math.Max(now, _beamAt);
        IReadOnlyList<SceneLane> wanted = next.IsLit ? next.Lanes : [];
        foreach (LaneTracks l in _lanes.Where(l => !l.IsLeaving && wanted.All(w => w.Id != l.Lane.Id)))
        {
            l.IsLeaving = true;
            if (peerChanged || !next.IsLit) l.Length.Go(now, new Key(now, 300, 0, Ease.Out));
            else
            {
                // Aktarım bitti: ikinci hat ilkine kavuşarak söner.
                l.Offset.Go(now, new Key(now, 350, 0, Ease.InOut));
                l.Opacity.Go(now, new Key(now + 100, 250, 0));
            }
        }

        bool fresh = !_lanes.Any(l => !l.IsLeaving);
        for (int i = 0; i < wanted.Count; i++)
        {
            SceneLane lane = wanted[i];
            double offset = wanted.Count == 1 ? 0 : -9 + 26 * (i - (wanted.Count - 2) / 2.0);
            LaneTracks? l = _lanes.FirstOrDefault(x => x.Lane.Id == lane.Id);
            if (l is null)
            {
                _lanes.Add(l = new LaneTracks(lane));
                if (fresh) l.Offset.Set(offset);
                if (lane.IsBroken) l.Cut.Set(1);
                l.Length.Go(now, new Key(beamAt, fresh ? 420 : 500, 1, Ease.Out));
                if (fresh && found)
                    l.Flare.Go(now, new Key(beamAt, 350, 0.9), new Key(beamAt + 350, 500, 0, Ease.Out));
            }
            else
            {
                if (l.IsLeaving || peerChanged)
                {
                    l.IsLeaving = false;
                    l.Length.Go(now, new Key(beamAt, 420, 1, Ease.Out));
                    l.Opacity.Go(now, new Key(now, 200, 1));
                }
                if (lane.IsBroken && !l.Lane.IsBroken) l.Cut.Go(now, new Key(now, 260, 1, Ease.Out));
                else if (!lane.IsBroken && l.Lane.IsBroken)
                {
                    l.Cut.Go(now, new Key(now, 300, 0));
                    l.Flare.Go(now, new Key(now + 300, 150, 0.8), new Key(now + 450, 600, 0));
                }
                l.Lane = lane;
            }
            if (l.Offset.Target != offset) l.Offset.Go(now, new Key(now, 500, offset, Ease.InOut));
            if (i == 0 && next.Done is not null && !Equals(next.Done, last.Done))
                l.Flare.Go(now, new Key(now, 250, 0.8), new Key(now + 250, 900, 0));
        }
    }

    private void PlanFar(IReadOnlyList<ScenePeer> wanted, double start, double now)
    {
        foreach (FarTower f in _far.Where(f => !f.IsLeaving && wanted.All(w => w.Id != f.Peer.Id)))
        {
            f.IsLeaving = true;
            f.On.Go(now, new Key(now, 150, 0));
            f.Rise.Go(now, new Key(now + 150, 350, 0, Ease.InOut));
        }

        int added = 0;
        foreach (ScenePeer peer in wanted)
        {
            if (_far.FirstOrDefault(f => f.Peer.Id == peer.Id) is { } known)
            {
                known.Peer = peer;
                if (!known.IsLeaving) continue;
                known.IsLeaving = false;
                known.Rise.Go(now, new Key(now, 400, 1, Ease.Out));
                known.On.Go(now, new Key(now + 300, 200, 1));
                continue;
            }

            // Boş yer yoksa batmakta olanın yeri beklenir.
            int slot = Enumerable.Range(0, 3).FirstOrDefault(s => _far.All(f => f.Slot != s), -1);
            double at = start + 120 * added++;
            if (slot < 0)
            {
                FarTower? leaving = _far.Where(f => f.IsLeaving && _far.Count(o => o.Slot == f.Slot) == 1).MinBy(f => f.Rise.End);
                if (leaving is null) continue;
                (slot, at) = (leaving.Slot, Math.Max(at, leaving.Rise.End));
            }
            var tower = new FarTower(peer, slot);
            tower.Rise.Go(now, new Key(at, 650, 1, Ease.Out));
            tower.On.Go(now, new Key(at + 450, 200, 1));
            _far.Add(tower);
        }
    }

    private void PlanHead(SceneHead next, double at, double now)
    {
        if (Head.Target.Key == next.Key)
        {
            Head.Refresh(next);
            return;
        }
        if (Head[now].Key.Length == 0)
        {
            HeadOpacity.Go(now, new Key(at, 300, 1));
            Head.Go(now, next, at);
            return;
        }
        if (Head[now].Key == next.Key)
        {
            // Değişim daha görünmeden geri alındı.
            Head.Go(now, next, now);
            HeadOpacity.Go(now, new Key(now, 200, 1));
            return;
        }
        at = Math.Max(at, now + 120);
        double fade = Math.Min(200, at - now);
        HeadOpacity.Go(now, new Key(at - fade, fade, 0), new Key(at, 300, 1));
        Head.Go(now, next, at);
    }
}
