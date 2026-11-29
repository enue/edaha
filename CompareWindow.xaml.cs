using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Edaha;

/// <summary>2つのブランチ（またはタグ）の差分を見るウィンドウ。閲覧のみで、リポジトリは書き換えない。</summary>
public partial class CompareWindow : Window
{
    private const int MaxDiffLines = 20000;

    private readonly string _repo;
    private bool _settingUp = true; // コードから選択を変えている間は、選択変更イベントで比較し直さない
    private int _compareRequest;
    private int _fileRequest;

    // いま一覧に出している比較の条件（ファイルの差分を取るときに使う）
    private string _baseRef = "";
    private string _targetRef = "";
    private bool _mergeBase;

    public FrameworkElement RootElement => Root;

    public CompareWindow(string repo)
    {
        InitializeComponent();
        _repo = repo;
        Title = $"ブランチ比較 - {Path.GetFileName(repo.TrimEnd('\\', '/'))} - Edaha";
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                await RefreshAsync();
            }
        };
    }

    /// <summary>ブランチ一覧を読み込み、初期の組み合わせで比較する。名前を渡せばその組み合わせで始める。</summary>
    public async Task InitAsync(string? baseName = null, string? targetName = null)
    {
        await LoadRefsAsync(baseName, targetName);
        await CompareAsync();
    }

    private async Task LoadRefsAsync(string? baseName, string? targetName)
    {
        _settingUp = true;
        var refs = await GitService.LoadRefsAsync(_repo);
        BaseBox.ItemsSource = refs;
        TargetBox.ItemsSource = refs;

        if (refs.Count > 0)
        {
            var current = await GitService.CurrentBranchAsync(_repo);
            var target = Find(refs, targetName) ?? refs.Find(r => r.Full == current) ?? refs[0];
            // 基準の既定値: main / master → そのリモート版 → 比較側以外の最初のブランチ
            var b = Find(refs, baseName)
                    ?? refs.Find(r => r != target && r.Kind == RefKind.Branch && r.Short is "main" or "master")
                    ?? refs.Find(r => r != target && r.Kind == RefKind.Remote && (r.Short.EndsWith("/main") || r.Short.EndsWith("/master")))
                    ?? refs.Find(r => r != target)
                    ?? target;
            BaseBox.SelectedItem = b;
            TargetBox.SelectedItem = target;
        }
        _settingUp = false;
    }

    private static RefItem? Find(List<RefItem> refs, string? name) =>
        name == null ? null : refs.Find(r => r.Short == name || r.Full == name || r.Display == name);

    private async Task RefreshAsync()
    {
        // ブランチが増減しているかもしれないので一覧から読み直し、いまの組み合わせを保つ
        var b = (BaseBox.SelectedItem as RefItem)?.Full;
        var t = (TargetBox.SelectedItem as RefItem)?.Full;
        await LoadRefsAsync(b, t);
        await CompareAsync();
    }

    private async Task CompareAsync()
    {
        if (_settingUp) return;
        var request = ++_compareRequest;
        ++_fileRequest; // 前の比較のファイル差分が後から届いても捨てる

        if (BaseBox.SelectedItem is not RefItem b || TargetBox.SelectedItem is not RefItem t)
        {
            ShowMessage("比較できるブランチがありません");
            return;
        }

        _baseRef = b.Full;
        _targetRef = t.Full;
        _mergeBase = MergeBaseBox.IsChecked == true;
        StatusText.Text = "比較中...";

        var (files, error) = await GitService.LoadDiffFilesAsync(_repo, _baseRef, _targetRef, _mergeBase);
        var counts = await GitService.AheadBehindAsync(_repo, _baseRef, _targetRef);
        if (request != _compareRequest) return; // 待っている間に別の組み合わせが選ばれた

        AheadBehindText.Text = counts is { } c
            ? $"{t.Display} は {b.Display} より {c.Ahead:N0} コミット先行 / {c.Behind:N0} コミット遅れ"
            : "";

        if (error.Length > 0)
        {
            ShowMessage(error);
            return;
        }
        if (files.Count == 0)
        {
            ShowMessage(b == t ? "同じブランチを選んでいます" : "差分はありません");
            StatusText.Text = "0 ファイル";
            return;
        }

        EmptyText.Visibility = Visibility.Collapsed;
        StatusText.Text = $"{files.Count:N0} ファイル    +{files.Sum(f => f.Added ?? 0):N0}  −{files.Sum(f => f.Deleted ?? 0):N0}";

        _settingUp = true;
        FileList.ItemsSource = files;
        FileList.SelectedIndex = 0;
        _settingUp = false;
        await ShowFileAsync(files[0]);
    }

    private void ShowMessage(string message)
    {
        FileList.ItemsSource = null;
        DiffList.ItemsSource = null;
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
        StatusText.Text = message;
    }

    private async Task ShowFileAsync(DiffFile file)
    {
        var request = ++_fileRequest;
        var text = await GitService.LoadFileDiffAsync(_repo, _baseRef, _targetRef, _mergeBase, file);
        if (request != _fileRequest) return; // もう別のファイルが選ばれている

        var lines = await Task.Run(() => DiffLine.Parse(text, MaxDiffLines));
        if (request != _fileRequest) return;
        DiffList.ItemsSource = lines;
        if (lines.Count > 0) DiffList.ScrollIntoView(lines[0]);
    }

    private async void Ref_SelectionChanged(object sender, SelectionChangedEventArgs e) => await CompareAsync();

    private async void Option_Click(object sender, RoutedEventArgs e) => await CompareAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Swap_Click(object sender, RoutedEventArgs e)
    {
        _settingUp = true;
        (BaseBox.SelectedItem, TargetBox.SelectedItem) = (TargetBox.SelectedItem, BaseBox.SelectedItem);
        _settingUp = false;
        await CompareAsync();
    }

    private async void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingUp || FileList.SelectedItem is not DiffFile file) return;
        await ShowFileAsync(file);
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (FileList.SelectedItem is DiffFile file) Clipboard.SetText(file.Path);
    }

    private void DiffList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            CopySelectedLines();
            e.Handled = true;
        }
    }

    private void CopyLines_Click(object sender, RoutedEventArgs e) => CopySelectedLines();

    private void SelectAllLines_Click(object sender, RoutedEventArgs e) => DiffList.SelectAll();

    private void CopySelectedLines()
    {
        var lines = DiffList.SelectedItems.Cast<DiffLine>().OrderBy(l => l.Index).Select(l => l.Content).ToList();
        if (lines.Count > 0) Clipboard.SetText(string.Join(Environment.NewLine, lines));
    }
}
