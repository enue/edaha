using System.Windows.Media;

namespace Edaha;

/// <summary>比較の対象にできる ref（ブランチ・リモートブランチ・タグ）。</summary>
public record RefItem(string Full, string Short, RefKind Kind)
{
    public string Display => Kind == RefKind.Tag ? "tag: " + Short : Short;
    public override string ToString() => Display;
}

/// <summary>2つの ref の間で変更されたファイル1件。</summary>
public record DiffFile(string Path, string? OldPath, string Status, int? Added, int? Deleted)
{
    /// <summary>A=追加 D=削除 M=変更 R=名前変更 C=コピー など、先頭1文字。</summary>
    public string StatusLetter => Status.Length > 0 ? Status[..1] : "?";

    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    public string Dir => Path.LastIndexOf('/') is var i and > 0 ? Path[..i] : "";
    public string AddedText => Added is > 0 and var n ? "+" + n : "";
    public string DeletedText => Deleted is > 0 and var n ? "−" + n : "";
    public bool IsBinary => Added == null && Deleted == null;

    public string ToolTip => StatusLetter switch
    {
        "A" => "追加: " + Path,
        "D" => "削除: " + Path,
        "R" => $"名前変更: {OldPath} → {Path}",
        "C" => $"コピー: {OldPath} → {Path}",
        _ => "変更: " + Path,
    } + (IsBinary ? "（バイナリ）" : "");
}

public enum DiffKind { Header, Hunk, Add, Del, Context, Note }

/// <summary>差分表示の1行。色は種類で決まる。</summary>
public class DiffLine
{
    private static readonly Brush None = Brushes.Transparent;
    private static readonly Brush AddBg = Frozen(0x1F, 0x3A, 0x27);
    private static readonly Brush DelBg = Frozen(0x45, 0x21, 0x24);
    private static readonly Brush HunkBg = Frozen(0x23, 0x2E, 0x45);
    private static readonly Brush Text = Frozen(0xDC, 0xDD, 0xDE);
    private static readonly Brush Dim = Frozen(0x8B, 0x8F, 0x97);
    private static readonly Brush HunkFg = Frozen(0x7F, 0xB2, 0xFF);
    private static readonly Brush AddFg = Frozen(0xB5, 0xF0, 0xBD);
    private static readonly Brush DelFg = Frozen(0xFF, 0xB8, 0xB8);

    public int Index { get; init; }
    public string Content { get; init; } = "";
    public DiffKind Kind { get; init; }

    public Brush Background => Kind switch
    {
        DiffKind.Add => AddBg,
        DiffKind.Del => DelBg,
        DiffKind.Hunk => HunkBg,
        _ => None,
    };

    public Brush Foreground => Kind switch
    {
        DiffKind.Add => AddFg,
        DiffKind.Del => DelFg,
        DiffKind.Hunk => HunkFg,
        DiffKind.Header or DiffKind.Note => Dim,
        _ => Text,
    };

    /// <summary>git diff の出力を行ごとに分類する。maxLines を超えた分は省略する。</summary>
    public static List<DiffLine> Parse(string diff, int maxLines)
    {
        var raw = diff.Split('\n');
        var count = raw.Length;
        if (count > 0 && raw[^1].Length == 0) count--;

        var lines = new List<DiffLine>(Math.Min(count, maxLines) + 1);
        var inHunk = false; // 最初の @@ より前はすべてヘッダー
        for (var i = 0; i < count && i < maxLines; i++)
        {
            var s = raw[i].TrimEnd('\r');
            DiffKind kind;
            if (s.StartsWith("diff --git ")) { inHunk = false; kind = DiffKind.Header; }
            else if (s.StartsWith("@@")) { inHunk = true; kind = DiffKind.Hunk; }
            else if (!inHunk) kind = DiffKind.Header;
            else if (s.StartsWith('+')) kind = DiffKind.Add;
            else if (s.StartsWith('-')) kind = DiffKind.Del;
            else if (s.StartsWith('\\')) kind = DiffKind.Note;
            else kind = DiffKind.Context;

            lines.Add(new DiffLine { Index = i, Content = s, Kind = kind });
        }

        if (count > maxLines)
        {
            lines.Add(new DiffLine
            {
                Index = maxLines,
                Kind = DiffKind.Note,
                Content = $"（長いため以降を省略しました。全 {count:N0} 行中 {maxLines:N0} 行を表示）",
            });
        }
        return lines;
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
