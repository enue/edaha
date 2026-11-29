using System.IO;
using System.Text.Json;

namespace Edaha;

public record RepoEntry(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Path;
}

/// <summary>使ったリポジトリの一覧と、最後に開いていたものを %AppData%\Edaha\repos.json に保存する。</summary>
public static class RepoStore
{
    private class Data
    {
        public List<string> Repos { get; set; } = [];
        public string? Last { get; set; }
    }

    private static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Edaha", "repos.json");

    private static readonly string LegacyFilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitTreeView", "repos.json");

    public static (List<string> Repos, string? Last) Load()
    {
        try
        {
            // 旧名 (GitTreeView) の頃に保存した一覧があれば引き継ぐ
            var path = File.Exists(FilePath) ? FilePath : LegacyFilePath;
            var d = JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data();
            return (d.Repos, d.Last);
        }
        catch
        {
            return ([], null);
        }
    }

    public static void Save(IEnumerable<string> repos, string? last)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            var json = JsonSerializer.Serialize(new Data { Repos = repos.ToList(), Last = last },
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // 保存できなくても閲覧には支障がない
        }
    }
}
