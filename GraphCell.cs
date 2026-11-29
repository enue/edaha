using System.Windows;
using System.Windows.Media;

namespace GitTreeView;

/// <summary>1行分のコミットグラフを描く要素。上下の行と線がつながるよう、行の上端・下端まで描く。</summary>
public class GraphCell : FrameworkElement
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x4F, 0xC1, 0xFF), Color.FromRgb(0xFF, 0xB8, 0x4D), Color.FromRgb(0x7E, 0xE7, 0x87),
        Color.FromRgb(0xFF, 0x7B, 0x9C), Color.FromRgb(0xC5, 0x9B, 0xFF), Color.FromRgb(0xF2, 0xE0, 0x5A),
        Color.FromRgb(0x4D, 0xE0, 0xC8), Color.FromRgb(0xFF, 0x8F, 0x5A),
    ];

    private static readonly Brush[] Brushes = Palette.Select(c => Freeze(new SolidColorBrush(c))).ToArray();
    private static readonly Pen[] Pens = Brushes.Select(b => Freeze(new Pen(b, 2))).ToArray();
    private static readonly Pen NodeOutline = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x1E, 0x1F, 0x22)), 1.5));

    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row), typeof(CommitRow), typeof(GraphCell),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public CommitRow? Row
    {
        get => (CommitRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public GraphCell()
    {
        ClipToBounds = true;
    }

    private static double X(int lane) => GraphBuilder.LaneWidth * (lane + 0.5) + 2;

    protected override void OnRender(DrawingContext dc)
    {
        var row = Row;
        if (row == null) return;

        var h = ActualHeight;
        var mid = h / 2;
        var cx = X(row.NodeLane);

        foreach (var s in row.Pass)
            dc.DrawLine(Pens[s.Color % Pens.Length], new Point(X(s.Lane), 0), new Point(X(s.Lane), h));

        foreach (var s in row.In)
            DrawLink(dc, Pens[s.Color % Pens.Length], new Point(X(s.Lane), 0), new Point(cx, mid));

        foreach (var s in row.Out)
            DrawLink(dc, Pens[s.Color % Pens.Length], new Point(X(s.Lane), h), new Point(cx, mid));

        var brush = Brushes[row.NodeColor % Brushes.Length];
        if (row.IsMerge)
        {
            // マージコミットは中抜きの丸
            dc.DrawEllipse(NodeOutline.Brush, Pens[row.NodeColor % Pens.Length], new Point(cx, mid), 4, 4);
        }
        else
        {
            dc.DrawEllipse(brush, NodeOutline, new Point(cx, mid), 4.5, 4.5);
        }
    }

    /// <summary>行の端 (edge) とノード (node) を結ぶ。レーンが違う場合は端で垂直になる曲線にする。</summary>
    private static void DrawLink(DrawingContext dc, Pen pen, Point edge, Point node)
    {
        if (Math.Abs(edge.X - node.X) < 0.5)
        {
            dc.DrawLine(pen, edge, node);
            return;
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(edge, false, false);
            ctx.QuadraticBezierTo(new Point(edge.X, node.Y), node, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
