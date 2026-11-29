using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Edaha;

public partial class MainWindow : Window
{
    private const int MaxCommits = 20000;

    private readonly ObservableCollection<RepoEntry> _repos = [];
    private string? _repo;
    private List<CommitRow> _rows = [];
    private int _detailRequest;
    private bool _syncingRepoList;
    private bool _persist = true;

    public MainWindow()
    {
        InitializeComponent();
        RepoList.ItemsSource = _repos;
        Loaded += OnLoaded;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F5) { _ = ReloadAsync(); e.Handled = true; }
            else if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
            {
                _ = OpenCompareAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 使い方: Edaha.exe [リポジトリのパス] [--compare 基準 比較] [--screenshot 出力.png]
        var args = Environment.GetCommandLineArgs().Skip(1).ToList();
        string? compareBase = null, compareTarget = null;
        var ci = args.IndexOf("--compare");
        if (ci >= 0 && ci + 2 < args.Count)
        {
            compareBase = args[ci + 1];
            compareTarget = args[ci + 2];
            args.RemoveRange(ci, 3);
        }

        string? shot = null;
        var si = args.IndexOf("--screenshot");
        if (si >= 0 && si + 1 < args.Count)
        {
            shot = args[si + 1];
            args.RemoveRange(si, 2);
            _persist = false; // 動作確認用の起動では保存済みの一覧を書き換えない
        }

        var (saved, last) = RepoStore.Load();
        foreach (var p in saved) _repos.Add(new RepoEntry(p));

        var start = args.FirstOrDefault() ?? last ?? saved.FirstOrDefault();
        if (start != null) await OpenRepoAsync(start);

        CompareWindow? compare = null;
        if (compareBase != null) compare = await OpenCompareAsync(compareBase, compareTarget);

        if (shot != null)
        {
            if (compare == null && _rows.Count > 0)
            {
                CommitList.SelectedIndex = 0;
                DetailBox.Text = await GitService.LoadDetailsAsync(_repo!, _rows[0].Hash);
            }
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            // --compare と併用したときは比較ウィンドウの方を書き出す
            SaveScreenshot(compare?.RootElement ?? Root, shot);
            Application.Current.Shutdown();
        }
    }

    // ---- ブランチ比較 ----

    /// <summary>いま開いているリポジトリのブランチ比較ウィンドウを開く。何度でも開ける。</summary>
    private async Task<CompareWindow?> OpenCompareAsync(string? baseName = null, string? targetName = null)
    {
        if (_repo == null)
        {
            StatusText.Text = "先にリポジトリを開いてください";
            return null;
        }

        var window = new CompareWindow(_repo);
        window.Show();
        await window.InitAsync(baseName, targetName);
        return window;
    }

    private async void Compare_Click(object sender, RoutedEventArgs e) => await OpenCompareAsync();

    // ---- リポジトリの切り替え ----

    /// <summary>リポジトリを開く。一覧に無ければ追加して記憶する。</summary>
    private async Task OpenRepoAsync(string path)
    {
        path = path.Trim().Trim('"');
        if (path.Length == 0) return;

        var (root, error) = await GitService.FindRepoRootAsync(path);
        if (root == null)
        {
            ShowRepoError(path, error);
            return;
        }

        var entry = _repos.FirstOrDefault(r => SamePath(r.Path, root));
        if (entry == null)
        {
            entry = new RepoEntry(root);
            _repos.Add(entry);
        }

        _repo = root;
        _syncingRepoList = true;
        RepoList.SelectedItem = entry;
        _syncingRepoList = false;
        RepoList.ScrollIntoView(entry);

        RepoTitle.Text = entry.Name;
        RepoTitle.ToolTip = root;
        Title = entry.Name + " - Edaha";
        SaveRepos();

        CommitList.SelectedItem = null;
        await ReloadAsync();
    }

    private void ShowRepoError(string path, string error)
    {
        // 一覧にあるリポジトリが開けなかった場合（移動・削除など）は、前の内容を残さず理由を表示する
        if (RepoList.SelectedItem is RepoEntry sel && SamePath(sel.Path, path))
        {
            _repo = null;
            _rows = [];
            CommitList.ItemsSource = null;
            DetailBox.Text = "";
            RepoTitle.Text = sel.Name;
            EmptyText.Text = error;
            EmptyText.Visibility = Visibility.Visible;
        }
        StatusText.Text = error;
    }

    private async void RepoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingRepoList || RepoList.SelectedItem is not RepoEntry entry) return;
        await OpenRepoAsync(entry.Path);
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Git リポジトリのフォルダを選択", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var folder in dlg.FolderNames) await OpenRepoAsync(folder);
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        foreach (var p in paths) await OpenRepoAsync(p);
    }

    private void RepoOpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (RepoList.SelectedItem is RepoEntry entry && Directory.Exists(entry.Path))
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { entry.Path } });
    }

    private void RepoMoveUp_Click(object sender, RoutedEventArgs e) => MoveRepo(-1);

    private void RepoMoveDown_Click(object sender, RoutedEventArgs e) => MoveRepo(1);

    private void MoveRepo(int delta)
    {
        var i = RepoList.SelectedIndex;
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _repos.Count) return;
        _syncingRepoList = true;
        _repos.Move(i, j);
        RepoList.SelectedIndex = j;
        _syncingRepoList = false;
        SaveRepos();
    }

    private void RepoRemove_Click(object sender, RoutedEventArgs e)
    {
        if (RepoList.SelectedItem is not RepoEntry entry) return;
        _syncingRepoList = true;
        _repos.Remove(entry);
        _syncingRepoList = false;

        _repo = null;
        _rows = [];
        CommitList.ItemsSource = null;
        DetailBox.Text = "";
        RepoTitle.Text = "";
        Title = "Edaha";
        EmptyText.Text = "左の一覧からリポジトリを選んでください";
        EmptyText.Visibility = Visibility.Visible;
        StatusText.Text = $"{entry.Name} を一覧から外しました";
        SaveRepos();
    }

    private void SaveRepos()
    {
        if (_persist) RepoStore.Save(_repos.Select(r => r.Path), _repo);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    // ---- ログ表示 ----

    private async Task ReloadAsync()
    {
        if (_repo == null) return;
        var repo = _repo;
        var keepHash = (CommitList.SelectedItem as CommitRow)?.Hash;
        StatusText.Text = "読み込み中...";

        var all = AllBox.IsChecked == true;
        var (rows, error) = await GitService.LoadLogAsync(repo, all, MaxCommits);
        await Task.Run(() => GraphBuilder.Build(rows));
        if (repo != _repo) return; // 読み込み中に別のリポジトリへ切り替えられた

        _rows = rows;
        CommitList.ItemsSource = rows;
        DetailBox.Text = "";

        if (error.Length > 0)
        {
            EmptyText.Text = error;
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Text = error;
            return;
        }

        EmptyText.Text = "このリポジトリにはまだコミットがありません";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = (rows.Count >= MaxCommits
            ? $"{rows.Count:N0} コミット（新しい順に {MaxCommits:N0} 件まで表示）"
            : $"{rows.Count:N0} コミット") + "    " + repo;

        if (keepHash != null && rows.Find(r => r.Hash == keepHash) is { } keep)
        {
            CommitList.SelectedItem = keep;
            CommitList.ScrollIntoView(keep);
        }
        else if (rows.Count > 0)
        {
            CommitList.ScrollIntoView(rows[0]);
        }
    }

    private async void CommitList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var request = ++_detailRequest;
        if (_repo == null || CommitList.SelectedItem is not CommitRow row) return;
        var text = await GitService.LoadDetailsAsync(_repo, row.Hash);
        if (request != _detailRequest) return; // もう別の行が選ばれている
        DetailBox.Text = text;
        DetailBox.ScrollToHome();
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var q = SearchBox.Text.Trim();
        if (q.Length == 0 || _rows.Count == 0) return;

        var step = Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1;
        var n = _rows.Count;
        var from = CommitList.SelectedIndex;
        if (from < 0) from = step > 0 ? -1 : 0;

        for (var k = 1; k <= n; k++)
        {
            var i = ((from + step * k) % n + n) % n;
            if (!Matches(_rows[i], q)) continue;
            CommitList.SelectedIndex = i;
            CommitList.ScrollIntoView(_rows[i]);
            StatusText.Text = $"「{q}」: {i + 1:N0} 行目";
            return;
        }
        StatusText.Text = $"「{q}」は見つかりませんでした";
    }

    private static bool Matches(CommitRow r, string q)
    {
        const StringComparison ic = StringComparison.OrdinalIgnoreCase;
        return r.Subject.Contains(q, ic) || r.Author.Contains(q, ic) || r.Hash.StartsWith(q, ic)
               || r.Refs.Exists(x => x.Name.Contains(q, ic));
    }

    private void CopyHash_Click(object sender, RoutedEventArgs e)
    {
        if (CommitList.SelectedItem is CommitRow row) Clipboard.SetText(row.Hash);
    }

    private void CopySubject_Click(object sender, RoutedEventArgs e)
    {
        if (CommitList.SelectedItem is CommitRow row) Clipboard.SetText(row.Subject);
    }

    private static void SaveScreenshot(FrameworkElement element, string file)
    {
        var bmp = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(element);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }
}
