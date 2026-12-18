# Garmin Media Sync

Garmin Forerunner 165 Music 向けの Windows 11 用メディア管理アプリ。USB (MTP/WPD) で直接音声ファイルを転送・削除し、ポッドキャストのエピソードを自然順に整理する。Garmin Express の音楽管理機能を参考にしつつ、独自の UI と操作体系を持つ。Garmin アカウントや外部サービスは必須ではない。

## 機能

- **ローカルライブラリ**: 複数フォルダを登録し、MP3 / M4A / AAC / WAV / FLAC / OGG / WMA / M4B / OPUS をスキャン。TagLibSharp でタイトル・アーティスト・アルバム・ジャンル・再生時間・エピソード番号などを取得し、ファイルサイズと更新時刻による差分スキャンとキャッシュを利用する。
- **検索・並び替え・選択**: 検索（空白区切り AND）、種類フィルタ、未転送のみ表示、Shift 範囲選択、Ctrl+A 全選択、Space で選択切替、チェックボックス上をドラッグして通過した行をまとめてチェック／解除、先頭 N 件選択、再生時間または容量上限までの自動選択。端末に転送済みの項目は、ローカルライブラリでチェック済み・操作不可のチェックボックスとして表示され、転送対象の選択からは除外される。チェックボックスで選択中の項目は状態欄に「選択済み」と表示され、選択中の件数・容量・再生時間を常時表示する。ローカルライブラリの容量バーには選択分をオレンジ色の区間としてリアルタイムに表示し、凡例にも選択容量を追加する。ローカル／端末の各一覧で、画面上部の並び替えコンボからタイトル・エピソード・再生時間・容量・日付・ファイル名のキーと昇順／降順を選べる。列ヘッダーのクリックでも切り替えでき、コンボ表示と同期する。
- **エピソード順**: ポッドキャストのタイトルから `#497`、`第12回`、`EP7` などの番号を数値として抽出（`#9` → `#10` → `#100` の順）。番号不明は常に末尾。タイトルは自然順比較。
- **端末のメディア**: 接続中の Garmin (WPD/MTP) 内の音声ファイルを一覧・検索・種類/アーティスト/番組フィルタ・ソート。端末パス、容量、再生時間、状態を表示。
- **端末からの削除**: 選択した音声ファイルの削除。削除前に件数・合計容量・対象を確認し、PC 上の元ファイルには触れない。許可された `/Music`、`/Podcasts`、`/Audiobooks`、`/Audio` 配下の音声ファイルのみ削除可能で、システム領域・設定・FIT ファイル等は対象外。部分失敗した項目は「失敗分のみ再削除」で再試行。
- **空き容量管理**: 端末全体容量・空き容量・使用率を取得し、削除見込容量と転送予定容量を表示。ローカルライブラリタブ・端末タブ・ウィンドウ下部のフッターに「音楽／その他／空き」の3区分バーと凡例を表示し、接続直後・端末の再読み込み・転送完了時に更新する。転送前に「確保する空き容量」（既定 64 MB、設定で変更可能）と比較して警告。
- **転送キュー**: 複数選択をキューへ追加（ドラッグ＆ドロップ対応）、順序変更、削除、完了分クリア、失敗分のみ再試行。ファイル単位の進捗、キャンセル、結果理由を表示。同じサイズの既存ファイルはスキップ、同名の別ファイルは上書きせず失敗として表示。転送後に再列挙して端末状態を更新。
- **プレイリスト**: 転送後に端末の `Music` フォルダへ M3U8 プレイリストを生成可能。Forerunner 165 Music の既存プレイリストと同じ `0:/Music/...` 形式（1 行 1 曲、CRLF）で書き出す。端末上の既存 M3U/M3U8（`0:/...` 形式と相対パスの両方）を読み取り、存在しないファイルへの参照を検出して整理（該当参照の削除）できる。
- **設定の復元**: ライブラリフォルダ、ソート条件、転送先端末フォルダ（音楽/ポッドキャスト/オーディオブック/その他）、確保する空き容量、プレイリスト名を `%LOCALAPPDATA%\GarminMediaSync\settings.json` に保存し、次回起動時に復元。
- **バックグラウンド処理**: メタデータ読み込み、WPD 列挙、転送、削除は UI スレッドをブロックしない。転送中も一覧確認や検索、キャンセルが可能。
- **ログ**: `%LOCALAPPDATA%\GarminMediaSync\logs\log-yyyyMMdd.txt` に日次で保存。「ログを開く」ボタンからフォルダを開ける。
- **異常終了対策**: 未処理例外をログへ記録し、ダイアログで通知。設定・ライブラリキャッシュ・端末キャッシュは一時ファイル経由で原子的に保存。

## 必要環境

- Windows 11 (10 以降)
- .NET 10 SDK（ビルド時） / .NET 10 Desktop Runtime（実行時）
- USB 接続と MTP を有効にした Garmin 端末（対象: Forerunner 165 Music）
- Garmin Express やエクスプローラーが端末を占有している場合は終了してから操作する

## ビルドと起動

```powershell
# 依存関係の復元とビルド
dotnet build GarminMediaSync.slnx

# アプリの起動
dotnet run --project src/GarminMediaSync.App
```

ビルド成果物は `src/GarminMediaSync.App/bin/Debug/net10.0-windows/GarminMediaSync.exe`。

配布用にビルドする場合は、通常の（Low 整合性ラベルやサンドボックス ACL が付いていない）ディレクトリへ publish して実行する。

```powershell
dotnet publish src/GarminMediaSync.App -c Release -r win-x64 --self-contained false -o publish
```

## Windows へのインストール（スタートメニュー検索）

スタートメニューから「Garmin Media Sync」で検索して起動できるようにインストールする。管理者権限は不要。

```powershell
$appName = "GarminMediaSync"
$displayName = "Garmin Media Sync"
$installDir = "$env:LOCALAPPDATA\Programs\$appName"
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

# 単一 exe として publish（.NET ランタイム同梱）
dotnet publish src/GarminMediaSync.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
Copy-Item "publish\$appName.exe" "$installDir\$appName.exe" -Force

# スタートメニューのショートカット
$lnk = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\$displayName.lnk"
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($lnk)
$sc.TargetPath = "$installDir\$appName.exe"
$sc.WorkingDirectory = $installDir
$sc.Description = "Garmin Media Sync - Garmin music and podcast manager"
$sc.IconLocation = "$installDir\$appName.exe,0"
$sc.Save()

# ユーザー PATH に追加（重複チェック付き）
$userPath = [Environment]::GetEnvironmentVariable("PATH", "User")
if ($userPath -notlike "*$installDir*") {
  [Environment]::SetEnvironmentVariable("PATH", "$installDir;$userPath", "User")
}
```

インストール後はスタートメニュー（Windows 検索）で「Garmin Media Sync」を検索して起動できる。検索結果に出るまで数分かかることがある。

### アンインストール

次の3つを削除する。

```powershell
$appName = "GarminMediaSync"
$installDir = "$env:LOCALAPPDATA\Programs\$appName"
Remove-Item -Recurse -Force $installDir
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Garmin Media Sync.lnk" -ErrorAction SilentlyContinue
$userPath = [Environment]::GetEnvironmentVariable("PATH", "User")
$newPath = ($userPath -split ';' | Where-Object { $_ -ne $installDir }) -join ';'
[Environment]::SetEnvironmentVariable("PATH", $newPath, "User")
```

設定・キャッシュ・ログは `%LOCALAPPDATA%\GarminMediaSync` に残る。不要なら同フォルダも削除する。

## 使い方

1. アプリを起動する。Garmin 未接続でもローカルライブラリは閲覧できる。
2. 「ローカルライブラリ」タブで「フォルダを追加」から音楽フォルダを登録する。初回スキャン後、次回以降は差分スキャンになる。
3. 検索・種類フィルタ・未転送のみを使って項目を絞り込み、並び替えコンボ（キーと昇順／降順）または列ヘッダーで並べ替え、チェックボックスで選択する。チェックボックス上をドラッグすると通過した行をまとめてチェック／解除できる。端末に転送済みの項目はチェック済み・操作不可で表示される。Shift+クリック/Shift+↑↓ で範囲選択、Ctrl+A で全選択、Space で選択切替。
4. 「選択を転送キューへ追加」または一覧から転送キューへドラッグ＆ドロップする。
5. 「転送キュー」タブで順序を確認し、「転送開始」を押す。進捗と失敗理由が表示され、キャンセルも可能。
6. 端末内のファイルは「端末のメディア」タブで確認・検索・削除できる。端末の空き容量は「ローカルライブラリ」タブと「端末のメディア」タブの上部、およびウィンドウ下部に、音楽・その他・空きの内訳バー付きで表示される。「ローカルライブラリ」タブのバーでは、チェックで選択した分がオレンジ色の区間としてリアルタイムに増減する。削除前に対象と容量の確認ダイアログが出る。
7. 「設定」から転送先フォルダ、確保する空き容量、プレイリスト名を変更できる。

キーボード操作: 一覧で `Ctrl+A` 全選択、`Space` 選択切替、`Shift+↑/↓` 範囲選択、`Delete` は転送キューで選択項目を削除（端末ファイル削除ではありません）。

## 実機検証手順（Forerunner 165 Music）

> Forerunner 165 Music 実機で、接続・`Music`/`Podcasts`/`Audiobooks` の列挙、1 曲のアップロード/ダウンロード/削除、M3U8 の生成と読み戻し、端末の空き容量・音楽／その他／空きの内訳表示、ローカル／端末一覧の並び替え（昇順・降順）を確認済み（2026-12-18）。端末画面での再生順・表示名の反映、転送・削除操作の直後における容量表示の変化は未確認。

1. Garmin Express とエクスプローラーを終了する。
2. 端末を USB 接続し、ロックを解除する（MTP モード）。
3. アプリ起動後、ヘッダーに端末名と接続状態が出ることを確認する。出ない場合は「端末を再検索」を押す。
4. 「ローカルライブラリ」タブと「端末のメディア」タブで端末の空き容量が表示されること、「端末のメディア」タブで既存の音楽・ポッドキャストが一覧表示されることを確認する。
5. 数曲（例: `#9`、`#10`、`#100` のファイル名を持つエピソード）をローカルから転送し、進捗・完了状態を確認する。
6. 端末を安全に取り外して再生一覧を確認し、曲が再生できること、ポッドキャストの表示順が期待どおりか確認する。
7. 再度接続し、「転送済みのみ/未転送のみ」の表示と、同じファイルの再転送がスキップされることを確認する。
8. 端末内のファイルを 1 件削除し、確認ダイアログの件数・容量・対象が正しいこと、削除後に再生一覧から消え、空き容量が更新されることを確認する。PC 上の元ファイルが残っていることも確認する。
9. 転送中に USB を抜く、端末を占有する、容量不足にするなどの異常系で、UI が固まらず理由が表示されることを確認する。
10. プレイリストが必要な場合は M3U8 を生成し、端末が対応しているか・再生順が保たれるかを確認する。未対応の場合は既知の制約として記録する。

## Garmin Express との機能比較

| 機能 | Garmin Media Sync | Garmin Express |
| --- | --- | --- |
| ローカル音楽ライブラリの管理 | 複数フォルダ登録、差分スキャン、検索・自然順ソート | 音楽フォルダ登録・同期 |
| ポッドキャストのエピソード順 | 番号抽出による数値順、番号不明は末尾 | 番組一覧はあるがエピソード順が不定（問題として提起） |
| USB 直接転送 | MTP/WPD で直接転送、ファイル単位進捗・キャンセル・再試行 | 同期ベース |
| 端末内メディアの削除 | 一覧から複数選択・確認付き削除、失敗分再試行 | マイデバイスから選択削除 |
| 空き容量管理 | 実測空き容量と確保容量を比較して事前警告 | 表示あり |
| 転送キュー | 順序変更・ドラッグ＆ドロップ・失敗分のみ再試行 | 同期キュー |
| プレイリスト | M3U8 生成、切れ参照の検出・整理 | プレイリスト機能あり（端末依存） |
| UI | 独自 UI、3 タブ、キーボード操作・D&D 対応 | 独自 UI（本アプリは外観・資産を複製しない） |
| アカウント・外部サービス | 不要 | Garmin アカウントが必要な機能あり |
| ログ | ローカル日次ログ | あり |

## 既知の制約

- **端末画面での確認**: Forerunner 165 Music 実機では接続・フォルダ列挙・転送（アップロード/ダウンロード）・削除・プレイリストの生成と読み戻し・空き容量の内訳表示・並び替えまで確認済み。端末画面での再生・表示順、転送・削除直後の空き容量表示の変化は未確認。端末の実際のフォルダ構成（`/Music`、`/Podcasts`、`/Audiobooks` 等）や対応拡張子は機種・ファームウェアにより異なる可能性がある。設定の転送先フォルダを実機に合わせて調整すること。
- **プレイリスト再生順**: 転送順だけでは再生順を保証しない。Forerunner 165 Music 向けに `Music` フォルダへ `0:/Music/...` 形式の M3U8 を生成するが、端末画面での順序どおりの再生は未確認。非対応の場合は端末側の仕様に従う。
- **WPD/MTP の制約**: 一度に 1 台の Garmin 端末を対象とする。複数接続時は列挙順の先頭を利用。Garmin Express やエクスプローラー等が端末を占有していると検出・接続できない。その場合はそれらを終了して「端末を再検索」を押す。
- **対応形式**: メタデータ取得は TagLibSharp に依存。DRM 付きファイルや破損ファイルは読めない場合があり、その場合はファイル名ベースの情報で表示する。
- **削除対象**: `/Music`、`/Podcasts`、`/Audiobooks`、`/Audio` 配下の音声ファイルのみ。システム領域、FIT、設定、ファームウェア、プレイリスト以外のファイルは削除できない。
- **転送の上書き**: 同名の別サイズファイルは上書きせず失敗として扱う。同じサイズのファイルはスキップする。
- **大量ファイル**: 数百〜数千ファイルでの動作は設計上バックグラウンド実行だが、実測でのスケール検証は未実施。
- **実行環境の注意**: 一部のサンドボックス環境ではリポジトリ配下の実行ファイルに Low 整合性ラベルが付き、`%LOCALAPPDATA%` へのログ書き込みが拒否される。通常のユーザー環境や publish 先では発生しない。その場合は Medium 整合性のディレクトリへコピーして実行する。

## テスト

```powershell
dotnet test tests/GarminMediaSync.Tests
```

テストはコアロジック（エピソード番号抽出、自然順、ソート、選択範囲、自動選択、分類、キャッシュ、転送、削除許可、プレイリスト、設定保存）を WPD に依存しないフェイクデバイスで検証する。実機不要。

## ライセンス

[MIT](LICENSE)
