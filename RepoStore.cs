using System.IO;
using System.Text.Json;

namespace GitTreeView;

public record RepoEntry(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Path;
}

/// <summary>使ったリポジトリの一覧と、最後に開いていたものを %AppData%\GitTreeView\repos.json に保存する。</summary>
public static class RepoStore
{
    private class Data
    {
        public List<string> Repos { get; set; } = [];
        public string? Last { get; set; }
    }

    private static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GitTreeView", "repos.json");

    public static (List<string> Repos, string? Last) Load()
    {
        try
        {
            var d = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) ?? new Data();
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
