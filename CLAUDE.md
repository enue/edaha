# Edaha

Git のログをコミットグラフで見る、閲覧専用の Windows デスクトップアプリ（WPF / .NET 11 / C#）。
ユーザー向けの説明は [README.md](README.md) にある。

## 方針（変えてはいけない前提）

- **閲覧専用**。コミット・プッシュ・チェックアウト・ブランチ操作など、リポジトリを書き換える機能は追加しない。
  ユーザーはそれらを GitHub Desktop で行う。Edaha が実行してよい git コマンドは読み取りだけ
  （`log` / `show` / `diff` / `for-each-ref` / `rev-list` / `rev-parse` など）。
- **いちばん大事な機能は、使ったローカルリポジトリを覚えておき、簡単に切り替えられること**。
  サイドバーの一覧、保存、起動時の復元を壊したり、切り替えの手数を増やしたりしない。
- 画面の文言とコード内コメントは日本語。コミットメッセージは英語。
- コミットはユーザーに頼まれたときだけ行う。プッシュ先のリモートは未設定。

## コマンド

```powershell
# ビルド（成果物: bin\Release\net11.0-windows\Edaha.exe）
dotnet build -c Release

# 起動（引数のリポジトリを開いて一覧に追加する）
.\bin\Release\net11.0-windows\Edaha.exe [リポジトリのパス]

# アイコンの再生成（Assets\edaha.ico と edaha.png）
powershell -ExecutionPolicy Bypass -File Assets\make_icon.ps1
```

- Edaha が起動中だと exe がロックされてビルドに失敗する。先に閉じること。
- 自動テストは無い。確認は下の「画面の確認方法」で行う。

## 画面の確認方法

GUI を操作せずに描画結果を確かめるための起動オプションがある。

```powershell
.\bin\Release\net11.0-windows\Edaha.exe <リポジトリのパス> --screenshot <出力.png>
```

リポジトリを開き、先頭のコミットを選択した状態の画面を PNG に書き出して終了する。
このモードでは `repos.json` を**書き換えない**（ユーザーの一覧を汚さないため）。
パスを省略すると、保存済みの一覧と前回のリポジトリで開く。

ブランチ比較ウィンドウを確認するときは `--compare` を併用する。メイン画面ではなく比較ウィンドウが書き出される。

```powershell
.\bin\Release\net11.0-windows\Edaha.exe <リポジトリのパス> --compare <基準> <比較> --screenshot <出力.png>
```

書き出されるのは先頭のファイルの差分。見たい変更が先頭に来るよう、テスト用リポジトリのパス名で調整する。

グラフの描画を変えたときは、分岐とマージを含む小さなリポジトリを一時フォルダに作り、
`git log --graph --oneline --all` の出力と PNG を見比べる。
クリックでの切り替えや右クリックメニューなどは、このオプションでは確認できない。

## 構成

| ファイル | 役割 |
|---|---|
| `MainWindow.xaml` / `.xaml.cs` | 画面全体。サイドバー（リポジトリ一覧）、コミット一覧、詳細欄、検索、切り替えの処理 |
| `CompareWindow.xaml` / `.xaml.cs` | ブランチ比較ウィンドウ。基準と比較の選択、変更ファイル一覧、差分表示 |
| `GitService.cs` | `git` プロセスの実行と出力の解析（ログ、詳細、リポジトリのルート判定、ref ラベル、ブランチ間の差分） |
| `GitDiff.cs` | 比較用のデータ（`RefItem` / `DiffFile` / `DiffLine`）と、差分の行の分類・配色 |
| `GraphBuilder.cs` | コミット列にレーン（列）と色を割り当てる |
| `GraphCell.cs` | 1 行分のグラフを描く `FrameworkElement` |
| `CommitRow.cs` | コミット 1 件のデータと、その行のグラフ情報（`Pass` / `In` / `Out`） |
| `RepoStore.cs` | リポジトリ一覧の保存と読み込み |
| `Assets/` | アイコンと、その生成スクリプト |

| `App.xaml` | テーマと、全ウィンドウ共通の配色・行スタイル（`RowStyle`） |

MVVM にはしていない。各ウィンドウのコードビハインドで直接コントロールを操作している。

## 仕組みと、壊しやすい点

### git の呼び出し（`GitService`）

- 引数は必ず `ProcessStartInfo.ArgumentList` で渡す（文字列連結しない）。
- 出力は UTF-8 で受ける。`-c i18n.logOutputEncoding=utf-8` と `-c core.quotepath=false` を毎回付けている。
  外すと日本語のメッセージやファイル名が化ける。
- ログは `%x1f`（項目区切り）と `%x1e`（レコード区切り）で区切った独自フォーマットで取得する。
  項目を増やすときは `LoadLogAsync` のフォーマットと分解処理の両方を直す。
- ref は `--decorate=full` で取り、`refs/heads/` などの接頭辞から種類（Head / Branch / Remote / Tag）を判定する。
- `--date-order` を指定している。**子コミットが必ず親より先に並ぶ**ことを `GraphBuilder` が前提にしているので、
  この性質を持たない並び順（`--reverse` や作者日付順など）に変えるとグラフが壊れる。
- コミットが 1 件も無いリポジトリは、エラーではなく空の一覧として扱う。

### グラフ（`GraphBuilder` / `GraphCell`）

- 各レーンは「次にそこへ現れるはずのコミットのハッシュ」を 1 つ持つ。
  レーンの位置はノードを通るとき以外動かないので、素通りする線は常にまっすぐ。
- 第 1 親はノードと同じレーンを同じ色で引き継ぐ。それ以外の親は空きレーンに新しい色で入る。
- 1 行は「素通りする線 `Pass`」「上端からノードへ入る線 `In`」「ノードから下端へ出る線 `Out`」で表す。
  `GraphCell` は行の上端から下端まで描き、上下の行と線をつなげている。
- そのため **行の高さは 24px 固定、`ListBoxItem` は余白ゼロの独自テンプレート（`RowStyle`）** にしている。
  Fluent テーマ標準の `ListBoxItem` に戻したり余白を付けたりすると、行の間で線が途切れる。
- グラフ列の幅はリポジトリ全体の最大レーン数で決まり、全行で同じ（上限 `MaxVisibleLanes` = 40）。
- 色は `GraphCell.Palette` の 8 色を順に使う。アイコンの青と緑もここから取っている。

### リポジトリの切り替え（`MainWindow`）

- `OpenRepoAsync` が唯一の入口。ルートを判定し、一覧に無ければ追加し、選択を合わせて保存し、ログを読み込む。
- コードから `RepoList` の選択を変えるときは `_syncingRepoList` を立て、`SelectionChanged` での再入を防ぐ。
- 読み込みは非同期。完了時に `repo != _repo` なら、途中で切り替えられたとみなして結果を捨てる。
  詳細欄も同様に `_detailRequest` の番号で古い結果を捨てる。
- 一覧の並び順はユーザーが決める。開いたときに先頭へ移動するような並べ替えはしない。

### ブランチ比較（`CompareWindow` / `GitDiff`）

- メイン画面の「ブランチ比較...」または Ctrl+D で開く。`MainWindow.OpenCompareAsync` が入口。
  開いた時点のリポジトリに固定され、メイン画面でリポジトリを切り替えても追従しない（タイトルにリポジトリ名を出している）。
- ref は必ず完全な名前（`refs/heads/...`）で git に渡す。同名のブランチとタグの取り違えや、
  `-` で始まる名前がオプションと解釈されるのを防ぐため。
- 「分岐点からの変更だけ」がオンなら `基準...比較`（3 点）、オフなら `基準 比較`（2 点）で `git diff` を呼ぶ。
  組み立ては `GitService.Range` に集めてある。
- ファイル一覧は `--name-status -z` と `--numstat -z` の 2 回の呼び出しを突き合わせて作る。
  名前変更のときだけ項目の並びが変わる（旧パスと新パスが続く）ので、`-z` の解析を直すときは両方を確認する。
- 差分はファイルを選んだときに、そのファイルの分だけ取得する。行は `DiffLine.Parse` で分類し、
  仮想化した `ListBox` に 1 行 1 項目で表示する（`RichTextBox` は大きな差分で遅いので使わない）。
- メイン画面と同じく、待っている間に選択が変わったら結果を捨てる（`_compareRequest` / `_fileRequest`）。
  コードからコンボボックスやファイル一覧の選択を変えるときは `_settingUp` を立てる。
- `App.xaml` で `ShutdownMode="OnMainWindowClose"` にしている。比較ウィンドウが残っていても、
  メイン画面を閉じればアプリが終了する。

### 設定（`RepoStore`）

- 保存先は `%AppData%\Edaha\repos.json`（`Repos`: パスの配列、`Last`: 最後に開いたパス）。
- 旧名 GitTreeView の頃のファイル（`%AppData%\GitTreeView\repos.json`）は、新しいファイルが無いときだけ読む。
  既存ユーザーの一覧を引き継ぐための処理なので、消さない。
- 読み書きの失敗は握りつぶす（閲覧には支障がないため）。

### テーマ

- `App.xaml` の `ThemeMode="Dark"`（WPF の Fluent テーマ）を使っている。
  実験的 API 扱いの警告 `WPF0001` は csproj の `NoWarn` で抑えている。
- 配色は `App.xaml` の `Bg` / `PanelBg` / `Fg` / `Dim` に集めてあり、全ウィンドウで共有する。
- `App.xaml` の `Application.Resources` は `ResourceDictionary` 要素で包まずに直接書く。
  包むと Fluent テーマが入れた辞書を置き換えてしまい、コントロールの見た目が崩れる。

### アイコン（`Assets/make_icon.ps1`）

- **このスクリプトは ASCII のみで書く**。Windows PowerShell 5.1 は BOM なしのスクリプトを ANSI として読むため、
  日本語コメントがあると直後の行が巻き込まれて消え、原因の分かりにくいエラーになる。
- 256px だけ PNG、それより小さいサイズは 32bit DIB で書き出している（古いアイコン読み込み処理との互換のため）。
- `edaha.ico` は csproj の `ApplicationIcon`（exe のアイコン）と `Resource`（ウィンドウのアイコン）の両方で参照している。

## 名前を変えるときに直す場所

アプリ名は次の場所に入っている: `Edaha.csproj`（ファイル名、`AssemblyName`、`RootNamespace`）、
各ファイルの `namespace`、XAML の `x:Class` と `clr-namespace`、ウィンドウタイトル、`RepoStore` の保存フォルダ名。
