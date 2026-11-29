namespace GitTreeView;

/// <summary>
/// コミット列（子が親より先に並んでいる前提）にレーンを割り当てる。
/// 各レーンは「次にそこへ現れるはずのコミット」を1つ持ち、レーンの位置はノードを通るとき以外動かない。
/// </summary>
public static class GraphBuilder
{
    public const double LaneWidth = 14;
    public const int MaxVisibleLanes = 40;

    public static void Build(List<CommitRow> rows)
    {
        var lanes = new List<string?>();
        var colors = new List<int>();
        var nextColor = 0;
        var maxLanes = 1;

        int Alloc()
        {
            var i = lanes.IndexOf(null);
            if (i >= 0) return i;
            lanes.Add(null);
            colors.Add(0);
            return lanes.Count - 1;
        }

        foreach (var row in rows)
        {
            var col = lanes.IndexOf(row.Hash);
            var isTip = col < 0; // どの子からも参照されていない = ブランチの先端
            if (isTip)
            {
                col = Alloc();
                colors[col] = nextColor++;
            }

            var ins = new List<LaneSeg>();
            var pass = new List<LaneSeg>();
            for (var i = 0; i < lanes.Count; i++)
            {
                if (lanes[i] == row.Hash)
                {
                    ins.Add(new LaneSeg(i, colors[i]));
                    lanes[i] = null; // このコミットに合流して空く
                }
                else if (lanes[i] != null)
                {
                    pass.Add(new LaneSeg(i, colors[i]));
                }
            }

            var nodeColor = colors[col];
            var outs = new List<LaneSeg>();
            for (var k = 0; k < row.Parents.Length; k++)
            {
                var parent = row.Parents[k];
                var j = lanes.IndexOf(parent);
                if (j < 0)
                {
                    if (k == 0 && lanes[col] == null)
                    {
                        j = col; // 第1親はそのまま真下へ
                        colors[j] = nodeColor;
                    }
                    else
                    {
                        j = Alloc();
                        colors[j] = nextColor++;
                    }
                    lanes[j] = parent;
                }
                if (!outs.Exists(o => o.Lane == j)) outs.Add(new LaneSeg(j, colors[j]));
            }

            maxLanes = Math.Max(maxLanes, lanes.Count);

            row.NodeLane = col;
            row.NodeColor = nodeColor;
            row.In = ins.ToArray();
            row.Pass = pass.ToArray();
            row.Out = outs.ToArray();

            while (lanes.Count > 0 && lanes[^1] == null)
            {
                lanes.RemoveAt(lanes.Count - 1);
                colors.RemoveAt(colors.Count - 1);
            }
        }

        var width = (Math.Min(maxLanes, MaxVisibleLanes) + 1) * LaneWidth;
        foreach (var row in rows) row.GraphWidth = width;
    }
}
