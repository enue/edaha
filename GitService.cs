using System.Diagnostics;
using System.IO;
using System.Text;

namespace Edaha;

public static class GitService
{
    public record Result(int Code, string Out, string Err);

    public static async Task<Result> RunAsync(string workDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("i18n.logOutputEncoding=utf-8");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=false");
        foreach (var a in args) psi.ArgumentList.Add(a);

        try
        {
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            await Task.WhenAll(outTask, errTask);
            await p.WaitForExitAsync();
            return new Result(p.ExitCode, outTask.Result, errTask.Result);
        }
        catch (Exception ex)
        {
            return new Result(-1, "", "git を実行できませんでした: " + ex.Message);
        }
    }

    /// <summary>指定フォルダを含むリポジトリのルートを返す。リポジトリでなければ null。</summary>
    public static async Task<(string? Root, string Error)> FindRepoRootAsync(string path)
    {
        if (File.Exists(path)) path = Path.GetDirectoryName(path) ?? path;
        if (!Directory.Exists(path)) return (null, "フォルダが見つかりません: " + path);

        var r = await RunAsync(path, "rev-parse", "--show-toplevel");
        if (r.Code != 0) return (null, FirstLine(r.Err, "Git リポジトリではありません"));
        return (Path.GetFullPath(r.Out.Trim()), "");
    }

    public static async Task<(List<CommitRow> Rows, string Error)> LoadLogAsync(string repo, bool allBranches, int max)
    {
        const string format = "%H%x1f%P%x1f%an%x1f%ad%x1f%D%x1f%s%x1e";
        var args = new List<string>
        {
            "log", "--date-order", "--decorate=full", "--no-color",
            "--date=format:%Y-%m-%d %H:%M",
            "--pretty=format:" + format,
            "-n", max.ToString(),
        };
        if (allBranches) args.Add("--all");

        var r = await RunAsync(repo, args.ToArray());
        var rows = new List<CommitRow>();
        if (r.Code != 0)
        {
            // コミットがまだ無いリポジトリはエラーではなく空として扱う
            if (r.Err.Contains("does not have any commits yet")) return (rows, "");
            return (rows, FirstLine(r.Err, "git log に失敗しました"));
        }

        foreach (var rec in r.Out.Split('\x1e'))
        {
            var f = rec.TrimStart('\r', '\n').Split('\x1f');
            if (f.Length < 6) continue;
            rows.Add(new CommitRow
            {
                Hash = f[0],
                Parents = f[1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Author = f[2],
                Date = f[3],
                Refs = ParseRefs(f[4]),
                Subject = f[5],
            });
        }
        return (rows, "");
    }

    public static async Task<string> LoadDetailsAsync(string repo, string hash)
    {
        var r = await RunAsync(repo, "show", "--no-color", "--stat=160", "-m", "--first-parent", "--date=iso",
            "--format=commit  %H%nparents %p%nAuthor  %an <%ae>%nDate    %ad%nCommit  %cn <%ce>%n%n%B", hash);
        return r.Code == 0 ? r.Out.TrimEnd() : r.Err.Trim();
    }

    // ---- ブランチ同士の比較（すべて読み取りだけのコマンド） ----

    /// <summary>ローカルブランチ、リモートブランチ、タグの順に列挙する。</summary>
    public static async Task<List<RefItem>> LoadRefsAsync(string repo)
    {
        var r = await RunAsync(repo, "for-each-ref", "--format=%(refname)", "refs/heads", "refs/remotes", "refs/tags");
        var list = new List<RefItem>();
        if (r.Code != 0) return list;

        foreach (var name in r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (name.StartsWith("refs/heads/")) list.Add(new RefItem(name, name[11..], RefKind.Branch));
            else if (name.StartsWith("refs/remotes/"))
            {
                if (!name.EndsWith("/HEAD")) list.Add(new RefItem(name, name[13..], RefKind.Remote));
            }
            else if (name.StartsWith("refs/tags/")) list.Add(new RefItem(name, name[10..], RefKind.Tag));
        }
        return list;
    }

    /// <summary>現在のブランチの完全な ref 名（refs/heads/...）。detached HEAD なら null。</summary>
    public static async Task<string?> CurrentBranchAsync(string repo)
    {
        var r = await RunAsync(repo, "symbolic-ref", "-q", "HEAD");
        return r.Code == 0 ? r.Out.Trim() : null;
    }

    // mergeBase=true なら「分岐点から target までの変更」(base...target)、false なら2点の直接比較
    private static string[] Range(string baseRef, string targetRef, bool mergeBase) =>
        mergeBase ? [$"{baseRef}...{targetRef}"] : [baseRef, targetRef];

    public static async Task<(List<DiffFile> Files, string Error)> LoadDiffFilesAsync(
        string repo, string baseRef, string targetRef, bool mergeBase)
    {
        var range = Range(baseRef, targetRef, mergeBase);
        var status = await RunAsync(repo, ["diff", "--no-color", "--no-ext-diff", "-M", "--name-status", "-z", .. range, "--"]);
        if (status.Code != 0) return ([], FirstLine(status.Err, "git diff に失敗しました"));
        var stat = await RunAsync(repo, ["diff", "--no-color", "--no-ext-diff", "-M", "--numstat", "-z", .. range, "--"]);

        // --numstat -z: "追加\t削除\tパス\0"。名前変更は "追加\t削除\t\0旧パス\0新パス\0"
        var counts = new Dictionary<string, (int? Added, int? Deleted)>();
        var t = stat.Out.Split('\0');
        for (var i = 0; i < t.Length; i++)
        {
            var p = t[i].Split('\t', 3);
            if (p.Length < 3) continue;
            var path = p[2];
            if (path.Length == 0 && i + 2 < t.Length)
            {
                path = t[i + 2];
                i += 2;
            }
            counts[path] = (int.TryParse(p[0], out var a) ? a : null, int.TryParse(p[1], out var d) ? d : null);
        }

        // --name-status -z: "M\0パス\0"。名前変更・コピーは "R100\0旧パス\0新パス\0"
        var files = new List<DiffFile>();
        t = status.Out.Split('\0');
        for (var i = 0; i + 1 < t.Length;)
        {
            var st = t[i];
            if (st.Length == 0) break;
            string path;
            string? oldPath = null;
            if ((st[0] == 'R' || st[0] == 'C') && i + 2 < t.Length)
            {
                oldPath = t[i + 1];
                path = t[i + 2];
                i += 3;
            }
            else
            {
                path = t[i + 1];
                i += 2;
            }
            counts.TryGetValue(path, out var c);
            files.Add(new DiffFile(path, oldPath, st, c.Added, c.Deleted));
        }
        return (files, "");
    }

    public static async Task<string> LoadFileDiffAsync(
        string repo, string baseRef, string targetRef, bool mergeBase, DiffFile file)
    {
        string[] paths = file.OldPath != null ? [file.OldPath, file.Path] : [file.Path];
        var r = await RunAsync(repo,
            ["diff", "--no-color", "--no-ext-diff", "-M", .. Range(baseRef, targetRef, mergeBase), "--", .. paths]);
        return r.Code == 0 ? r.Out : r.Err.Trim();
    }

    /// <summary>target だけにあるコミット数 (Ahead) と、base だけにあるコミット数 (Behind)。</summary>
    public static async Task<(int Ahead, int Behind)?> AheadBehindAsync(string repo, string baseRef, string targetRef)
    {
        var r = await RunAsync(repo, "rev-list", "--left-right", "--count", $"{baseRef}...{targetRef}");
        var p = r.Out.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (r.Code != 0 || p.Length != 2 || !int.TryParse(p[0], out var behind) || !int.TryParse(p[1], out var ahead))
            return null;
        return (ahead, behind);
    }

    // "HEAD -> refs/heads/main, refs/remotes/origin/main, tag: refs/tags/v1.0"
    private static List<RefLabel> ParseRefs(string s)
    {
        var list = new List<RefLabel>();
        foreach (var raw in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = raw;
            var isHead = false;
            if (name.StartsWith("HEAD -> ")) { isHead = true; name = name[8..]; }
            if (name.StartsWith("tag: ")) name = name[5..];

            if (name == "HEAD") list.Add(new RefLabel("HEAD", RefKind.Head));
            else if (name.StartsWith("refs/heads/"))
                list.Add(new RefLabel(name[11..], isHead ? RefKind.Head : RefKind.Branch));
            else if (name.StartsWith("refs/remotes/"))
            {
                if (!name.EndsWith("/HEAD")) list.Add(new RefLabel(name[13..], RefKind.Remote));
            }
            else if (name.StartsWith("refs/tags/")) list.Add(new RefLabel(name[10..], RefKind.Tag));
            else if (name.StartsWith("refs/")) list.Add(new RefLabel(name[5..], RefKind.Remote));
            else list.Add(new RefLabel(name, RefKind.Branch));
        }
        return list;
    }

    private static string FirstLine(string s, string fallback)
    {
        var line = s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrEmpty(line) ? fallback : line;
    }
}
