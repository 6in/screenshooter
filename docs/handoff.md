# 引き継ぎ書（AI 向け）

このリポジトリの作業を引き継ぐ AI エージェントのための文書。2026-12-28、v0.1.3 公開直後の状態を記す。

- 何を作るか（仕様）は [spec.md](spec.md)、使い方は [guide.md](guide.md) と [README](../README.md) にある。ここには、それらやコードを読んだだけでは分かりにくいこと（設計の理由、落とし穴、未確認の点、進め方）を書く。
- この文書とコードが食い違っていたら、コードを正とし、この文書を直す。

## 1. 現在の状態

- Windows 用のキャプチャ＋注釈アプリ。C# / .NET 10 / WPF（トレイアイコンと色選択だけ WinForms）。外部パッケージは使っていない。
- 最新の公開版は [v0.1.3](https://github.com/6in/screenshooter/releases/tag/v0.1.3)。仕様書の機能はすべて実装済みで、着手中の作業や、依頼されて残っている作業はない。
- テストは手元と GitHub Actions の両方で成功している。

## 2. 作業を始める

必要なもの: Windows 10 / 11（x64）、.NET 10 SDK、Git。リリースを扱うなら GitHub CLI。

```powershell
dotnet run --project tests/Screenshooter.Tests      # まずこれが全件成功することを確認する
dotnet run --project src/Screenshooter              # 実行
```

動作確認で利用者の本物の設定に触れないよう、環境変数で設定の置き場所を分ける。

```powershell
$env:SCREENSHOOTER_SETTINGS_DIR = "$env:TEMP\screenshooter-dev"
```

- 設定の場所が違えば、起動中のアプリとは別に二重起動できる。ただし**画像の保存先は設定ファイルの `rootFolder` で決まり、既定では利用者の本物のフォルダ（`%USERPROFILE%\Screenshooter`）になる**。先に `settings.json` を作り、`rootFolder` に一時フォルダを指定しておく。
- 起動中の `publish\Screenshooter.exe` はロックされる。アプリを動かしたまま検証するときは、`dotnet build` に `--artifacts-path <一時フォルダ>` を付けて出力先を分ける。

## 3. コードの地図

| 場所 | 役割 |
|---|---|
| `src/Screenshooter/App.xaml.cs` | 単一起動、`--tray`、インストーラー用の目印（`Screenshooter-Running`） |
| `Capture/ScreenSnapshot.cs` | 全モニターの静止画とウィンドウ一覧。隠れたウィンドウは `PrintWindow` で取得 |
| `Capture/CaptureOverlay.cs` | 範囲・ウィンドウの選択画面 |
| `Capture/CountdownWindow.cs`, `AreaFrame.cs` | タイマーの残り秒数と、撮影範囲の枠 |
| `Capture/ScreenCursor.cs` | 撮影時のカーソルの種類・位置・大きさ |
| `Capture/HotkeyService.cs`, `KeyboardHook.cs` | ホットキー。通常は `RegisterHotKey`、Win キーを含むものだけフック |
| `Editing/EditorSession.cs` | タブ1つ分の状態。編集、Undo/Redo、保存 |
| `Editing/EditorCanvas.cs` | 描画とマウス操作 |
| `Editing/EditorView.cs` | スクロール、拡大縮小、文字入力 |
| `Models/CaptureDocument.cs` | `document.json` の内容。図形は `ShapeItem` 1クラスで全種類を表す |
| `Models/AppSettings.cs` | 設定 |
| `Services/ImageProcessor.cs` | 画素の処理。貼り付け画像、白黒化、モザイク等を焼き込む |
| `Services/DocumentRenderer.cs` | 図形の描画と当たり判定。画面表示と画像出力で共通 |
| `Services/CursorArt.cs` | カーソルの絵。撮影時の描き込みとカーソル図形で共通 |
| `Services/ColorEmoji.cs` | テキストの絵文字をカラーで描く |
| `Services/ProjectStore.cs`, `ExportService.cs` | フォルダの読み書き / 画像出力とクリップボード |
| `Services/ProjectExporter.cs`, `Slideshow.cs`, `AnimatedGif.cs` | プロジェクトの出力。HTML と Markdown / スライドショー / GIF |
| `Views/ExportDialog.cs`, `ListReorder.cs` | 出力画面 / 一覧の並べ替え |
| `Views/MainWindow.xaml(.cs)`, `Dialogs.cs`, `ColorButton.cs` | 画面 |
| `tests/Screenshooter.Tests/` | 自作のコンソールテスト。`UiTest.cs` は本物の画面部品を操作する |
| `installer/`, `.github/workflows/release.yml` | Inno Setup とリリースの自動化 |
| `tools/make-icon.ps1` | アプリのアイコンの作成 |

## 4. 守るべき設計

1. **`original.png` は書き換えない。** 編集内容はすべて `document.json` に持つ。
2. **座標は2種類。** 撮影側は仮想スクリーンの物理ピクセル、図形は元画像のピクセル。WPF の論理単位と混ぜない。混ぜると、拡大率の異なるモニターでずれる。
3. **描く順番は固定。** 元画像 → 貼り付けた画像 → 白黒化 → モザイク等 → そのほかの図形。モザイクが貼り付けた画像を確実に隠すための順番なので、貼り付けた画像を通常の図形と同じ層に移さない。
4. **モザイク等は出力前に画素へ焼き込む。** 少しでも掛かった画素は隠す。元の画素が残らないことをテストしている。
5. **変更は `EditorSession.Edit` か、`BeginGesture` / `CommitGesture` を通す。** 通さないと、Undo と自動保存の対象にならない。
6. **Undo は文書全体の JSON を戻す。** 戻すと `Doc` と `ShapeItem` は別のインスタンスになるため、参照を持ち続けず `Id` で探す。画像のような大きいデータは JSON に入れず、ファイル名だけを持つ。
7. **フックは必要なときだけ。** Win キーを含むホットキーを設定したときと、設定画面のホットキー欄を選んでいる間だけ有効にする。入力は記録しない。
8. **ファイルは `AtomicFile` で書く。** 途中で落ちても元のファイルを壊さないため。

### 保存形式を変えるとき

- 項目の追加は、既定値で古いデータを読めればよい。古い版は知らない項目を無視する（曲げた矢印は、v0.1.1 では直線で表示され、そこで編集して保存すると曲がりが消える）。
- `ShapeKind` に種類を足すと、それを使ったデータは古い版で開けなくなる（カーソルと画像の追加では、`CurrentVersion` を 1 のままにし、リリース文で知らせた）。
- 既存の項目の意味を変えるなら、`CurrentVersion` を上げ、古い版からの読み込みを用意する。
- enum は名前で保存される。既存の名前を変えない。画面のコンボボックスは enum の順番に依存している。

### 図形の種類を追加するとき

`ShapeKind` と `Tool`（`EditorCanvas.cs`）→ `DocumentRenderer` の描画・`Bounds`・`HitTest` → `EditorCanvas` の `Handles` と `PointerDown` → `MainWindow.xaml` のツールボタン（名前は `Tool` + enum 名）と設定欄 → `MainWindow.xaml.cs` の `UpdateProperties` と `PlainKey` → テスト、README のキー表、spec.md。

## 5. 踏みやすい落とし穴

- **`Win+Shift+S` は `RegisterHotKey` では登録できない**（Windows が使用中でエラー 1409）。そのためフックを使っている。`Win+L` は Windows が必ず処理するので使えない。
- **カーソルの実物の絵は粗い。** 取得できるのは標準サイズだけで、ポインターサイズを大きくしていると引き伸ばされる。一度実装して見た目の指摘を受け、専用の絵を描く方式に変えた。元に戻さない。
- **フックのコールバックは専用スレッドで動く。** 画面の処理は `Dispatcher.BeginInvoke` で渡し、すぐに戻る。遅れると PC 全体のキー入力が遅くなる。
- **`TemplateBinding` は文字列を `Geometry` に変換しない。** ツールボタンのアイコンが消えるので、`Tag` は `{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}` で渡す。
- **WPF の文字描画は絵文字を単色にする。** `ColorEmoji` が、絵文字フォントの COLR / CPAL 表（色ごとの輪郭と色）を読んで重ねている。文字の組み合わせの解決は WPF に任せている。入力中の `TextBox` は単色のまま。
- **WPF の `GifBitmapEncoder` は表示時間と繰り返しを書けない。** そのため `AnimatedGif` で自作している。WPF の減色をそのまま使うと単色の背景がざらつき、容量も数倍になる。
- **並べ替えの後に画像を開かないよう、`EntryList_MouseUp` は XAML ではなくコードで、`ListReorder` の後に登録する。**
- **`CaptureMode` は WPF にも同名の型がある。** using の別名で区別している。
- **pack URI には `/Screenshooter;component/` を付ける。** 省くとテストから読めない。
- **`installer/Screenshooter.iss` は BOM 付き UTF-8。** BOM がないと日本語が化ける。`AppId` は変えない（変えると別のアプリとして入り、上書きできなくなる）。
- **csproj の XML コメントに `--` を書かない。** ビルドエラーになる。

## 6. テスト

`Program.cs` が順に実行し、失敗があれば終了コード 1 を返す。追加は `Test("名前", メソッド)` を1行足す。プロジェクトの出力は `ExportTests.cs` にある。

`--part core`（画面を使わない）と `--part screen`（画面やキー入力を使う）に分けて、同時に実行することもできる。画面を使うテストには `Test` の3番目の引数に `true` を渡す。

- **UI テストで `new App()` を使わない。** 本物の起動処理が走り、利用者の保存先に触れる。`new Application { ... }` を使う。
- **手元で実行すると、画面の左上に小さな窓が一瞬出て、`Win+Shift+S` のキー入力が実際に送られる。** 実行中はキーボードに触らない。
- 本物のクリップボードを使う確認は、利用者の内容を消さないよう GitHub Actions 上だけで行う。
- 差し替え口: `MainWindow` の `SelectArea`、`ReadCursor`、`ReadClipboard`、`WriteClipboard`。マウス操作は `EditorCanvas` の `PointerDown` / `PointerMove` / `PointerUp` を直接呼ぶ。
- 環境変数 `SCREENSHOOTER_UI_SHOT` にフォルダを指定すると、画面の画像が残る。**見た目を変えたら、必ず画像を開いて確かめる。** テストが通っても、アイコンの欠けや粗さは見つからない。
- README の画像は `--readme-shot`、使い方ガイドの画像は `--guide-shots`（`GuideShot.cs`）で撮り直す（出力した HTML の画面には Edge を使う）。画面の見た目を変えたら、両方とも撮り直す。タイマーの画像だけは、メニューと枠を絵で再現している。写っているのは架空のデータだけで、実際の画面やキャプチャは載せない。

## 7. リリース

1. `Screenshooter.csproj` と `installer/Screenshooter.iss` の版番号を上げる。
2. `installer/release-notes.md` の変更点を書き直す（`@VERSION@` は自動で置き換わる）。
3. main にプッシュし、`gh workflow run release.yml --ref main` で確認する。手動実行では公開されない。
4. `git tag vX.Y.Z` を付けてプッシュすると、テスト、作成、インストール・起動・アンインストールと、公開済みの版からの上書きの検証を経て公開される。
5. Releases からダウンロードし、`SHA256SUMS.txt` と照合する。

公開は取り消しにくいので、**タグを送る前に利用者の了承を得る。**

## 8. 確認できていないこと

自動テストで確かめたのは部品の動きまでで、次は人の手での確認が済んでいない。不具合の報告があれば、まず疑う。

- 実際のマウスで範囲を選び、撮影が終わるまでの通し操作
- タイマーで、開いたメニューを撮ること
- 複数モニター、特に拡大率が異なる場合
- 撮影時のカーソルの大きさが、画面での見た目と一致するか
- トレイメニューと右クリックメニューの見た目
- 実際のマウスでの一覧の並べ替え（テストは `ListReorder` を直接呼んでいる）
- 出力した HTML の印刷
- ランタイムがない PC での、インストーラーの案内

既知の制限:

- 管理者権限のアプリが前面にある間は、Win キーを含むホットキーが効かない。
- 4K 全体のような大きな画像を貼り付けると、ドラッグ中の更新に1回あたり約 0.1 秒かかる。時間の大半は拡大縮小の描画で、画素を重ねる処理の並列化では改善しなかった。
- エクスプローラーでコピーした画像ファイルは貼り付けられない。画像を1枚も開いていないときも貼り付けられない。
- コード署名をしていないため、インストール時に Windows の警告が出る。

## 9. 決定済みのこと

利用者が選んだ、または了承した内容。変えるときは先に確認する。

- .NET 10 を使い、ランタイムは同梱せず、導入先の URL を案内する。
- 1プロジェクト = 1フォルダ、その直下に画像フォルダを置く2階層。タブを閉じてもフォルダは残す。
- 画像の外側をクリックしたら、選択ツールに戻る。
- タイマーは、先に範囲を選び、その数秒後に撮影する（逆の順番で作り、変更した）。
- ライセンスは MIT。
- スクロールキャプチャ、録画、クラウド共有、OCR は対象外。

## 10. 進め方

- 利用者とのやり取り、画面の文言、コメント、コミット文は日本語。短く具体的に書く。
- 仕様の判断が必要なときは、選択肢を示して尋ねる。妥当な既定値があるものは決めて進め、結果を伝える。
- **リポジトリは公開されている。** 個人のメールアドレス、実際の画面、利用者のファイルの内容を含めない。コミットの作成者には GitHub の noreply アドレスを使う（新しく clone したら `git config user.email` を確認する）。
- 利用者の保存先（既定は `%USERPROFILE%\Screenshooter`）と設定（`%LOCALAPPDATA%\Screenshooter`）を、テストや検証で変更しない。
- 機能を変えたら、テスト、`README.md`、`docs/guide.md`、`docs/spec.md` を同じコミットで更新する。
- 確かめていないことは、確かめていないと伝える。
