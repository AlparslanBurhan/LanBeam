using LanBeam.Core.Network;

namespace LanBeam.Ui.Scene;

public sealed record ScenePeer(string Id, string Name);

/// <param name="Id">Yolun kimliği; hat değişse de aynı yol aynı ışınla eşleşsin diye sıra yerine bu kullanılır.</param>
public sealed record SceneLane(string Id, LinkKind Kind, bool IsBroken = false);

/// <param name="Key">Aynı kaldıkça metin yerinde tazelenir; değişince eskisi söner, yenisi belirir.</param>
public sealed record SceneHead(string Key, string Big, string Unit, string Sub, bool IsNumber)
{
    public static readonly SceneHead None = new("", "", "", "", false);
}

/// <summary>Sahnenin varması gereken durum. Nasıl varılacağını <see cref="SceneTimeline"/> planlar.</summary>
public sealed record SceneState
{
    public ScenePeer? Peer { get; init; }
    /// <summary>false: seçili cihaz görünmüyor, feneri sönük.</summary>
    public bool IsLit { get; init; }
    public IReadOnlyList<SceneLane> Lanes { get; init; } = [];
    /// <summary>1: veri gidiyor, -1: geliyor, 0: akış yok.</summary>
    public int Flow { get; init; }
    /// <summary>Aktarımın ilerlemesi (0-1): güneş bununla yükselir.</summary>
    public double Sun { get; init; }
    /// <summary>Yeni biten aktarım; değişince ışın bir kez parlar.</summary>
    public object? Done { get; init; }
    /// <summary>Uzak tepelerdeki diğer cihazlar, en çok üç.</summary>
    public IReadOnlyList<ScenePeer> Far { get; init; } = [];
    public SceneHead Head { get; init; } = SceneHead.None;
}
