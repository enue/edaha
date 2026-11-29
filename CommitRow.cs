namespace GitTreeView;

public enum RefKind { Head, Branch, Remote, Tag }

public record RefLabel(string Name, RefKind Kind);

/// <summary>グラフ上の1本の線（レーン番号と色番号）。</summary>
public readonly record struct LaneSeg(int Lane, int Color);

/// <summary>コミット1件 = 一覧の1行。グラフ描画に必要な情報も持つ。</summary>
public class CommitRow
{
    public string Hash { get; init; } = "";
    public string ShortHash => Hash.Length > 8 ? Hash[..8] : Hash;
    public string[] Parents { get; init; } = [];
    public string Author { get; init; } = "";
    public string Date { get; init; } = "";
    public string Subject { get; init; } = "";
    public List<RefLabel> Refs { get; init; } = [];

    // --- グラフ ---
    public int NodeLane { get; set; }
    public int NodeColor { get; set; }
    /// <summary>この行を上から下へ素通りする線。</summary>
    public LaneSeg[] Pass { get; set; } = [];
    /// <summary>行の上端からノードへ入ってくる線。</summary>
    public LaneSeg[] In { get; set; } = [];
    /// <summary>ノードから行の下端（親コミット側）へ出ていく線。</summary>
    public LaneSeg[] Out { get; set; } = [];
    public double GraphWidth { get; set; }

    public bool IsMerge => Parents.Length > 1;
}
