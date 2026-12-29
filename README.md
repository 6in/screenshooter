# Screenshooter

画面のキャプチャと、その場での注釈・加工ができる Windows アプリです。できることは、[画像付きの使い方ガイド](docs/guide.md)にまとめています。仕様は [docs/spec.md](docs/spec.md) を参照してください。

![編集画面。左でプロジェクトと画像を選び、右で矩形・矢印・連番・モザイクなどを書き込む](docs/images/editor.png)

## インストール

Windows 10 / 11（x64）で動きます。

1. [.NET 10 デスクトップ ランタイム (x64)](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) を入れます（[直接ダウンロード](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe)）。
2. [Releases](https://github.com/6in/screenshooter/releases/latest) から `Screenshooter-x.y.z-setup.exe` をダウンロードして実行します。

コード署名をしていないため、実行時に Windows の警告が出ることがあります。

## 開発

.NET 10 SDK が必要です。

```powershell
dotnet run --project src/Screenshooter                              # 実行
dotnet run --project tests/Screenshooter.Tests                      # テスト
dotnet publish src/Screenshooter -c Release -o publish              # publish\Screenshooter.exe を作成
dotnet run --project tests/Screenshooter.Tests -- --readme-shot docs/images/editor.png   # 上の画像を撮り直す
dotnet run --project tests/Screenshooter.Tests -- --guide-shots docs/images/guide         # 使い方ガイドの画像を撮り直す
```

`--tray` を付けて起動すると、編集画面を開かずトレイに常駐します。`--mcp` は、AI エージェントが標準入出力でつなぐときに使います。

## キー操作

| キー | 操作 |
|---|---|
| PrintScreen / Ctrl+PrintScreen / Shift+PrintScreen | 矩形 / ウィンドウ / 画面全体をキャプチャ |
| V R E A H T N P M C | 選択、矩形、楕円、矢印、蛍光ペン、テキスト、連番、カーソル、モザイク、トリミング |
| 画像の外側をクリック | 選択を解除し、選択ツールに戻る |
| Ctrl+C / Ctrl+S | 画像をコピー / 画像として保存 |
| Ctrl+V | クリップボードの画像を、表示中の画像の中に貼り付け |
| Ctrl+Shift+D / Ctrl+D | 画像を複製 / 図形を複製 |
| Ctrl+Z / Ctrl+Y | 元に戻す / やり直し |
| Ctrl+ホイール、Ctrl+0、Ctrl+1 | 拡大縮小、全体表示、等倍 |
| F5 / Shift+F5 | すべてのタブを順に表示 / このタブと次のタブを交互に表示 |

「タイマー」ボタンかトレイメニューから、範囲やウィンドウを選んでから3・5・10秒後に撮影することもできます。開いたメニューなど、操作すると消える表示を撮るときに便利です。

同じメニューの「一定間隔で撮影…」では、選んだ範囲を2～10秒ごとに撮り続け、終わってから必要な画像だけをプロジェクトに追加できます。直前と変わらない画像は、自動でチェックが外れます（[使い方](docs/guide.md#一定の間隔で撮り続ける)）。

すでにある画像ファイルは、画面にドロップするか、エクスプローラーの右クリックの「プログラムから開く」や「送る」で追加できます。右クリックのほうは、設定でオンにして使います（[使い方](docs/guide.md#画像ファイルを追加する)）。

設定の「マウスカーソルを画像に含める」をオンにすると、カーソルも写ります（初期状態はオフ）。編集画面の「カーソル」ツールなら、後からいくつでも置けます。

矢印は、選択すると中央に出る丸いハンドルをドラッグして曲げられます。まっすぐに近づけると直線に戻ります。

「次のタブと比較」（`F6`）で、2枚の画像の違いを赤く示した画像を作れます。更新の前後の確認やテストの記録に使えます（[使い方](docs/guide.md#2枚の違いを画像にする)）。

「プロジェクトを出力…」で、プロジェクトの画像をまとめて書き出し、手順書（HTML / Markdown）、スライドショー、アニメ GIF を作れます。画像ごとに説明文を付け、順番も変えられます（[操作の手順](docs/guide.md#手順書やアニメ-gif-を作る)）。

テストのエビデンス用に、撮影した日時とユーザー名の帯を、コピーや保存、出力をする画像の上か下に付けられます（[撮影情報を付ける](docs/guide.md#撮影情報を付ける)）。

「社外秘」や「Confidential」などの透かしを、コピーや保存、出力をする画像の全体に薄く並べることもできます。文言、色、濃さは設定で変えられます（[透かしを入れる](docs/guide.md#透かしを入れる)）。

Claude Code などの AI エージェントに、画像を見て説明や矢印を書き込んでもらうこともできます（MCP）。初期状態はオフで、公開したプロジェクトだけが対象です（[つなぎ方](docs/guide.md#ai-に書き込んでもらう)）。許可すれば、ほかの手段で撮った画像の追加も頼めます。

キャプチャのキーは設定で変更できます。`Ctrl+Alt+S` のほか、Windows が使っている `Win+Shift+S` も選べます。
Win キーを含む組み合わせを選んだときだけ、キー入力を監視して判定します（記録や送信はしません）。管理者権限で動くアプリが前面にある間は効きません。

## リリース

`v0.1.0` のようなタグを送ると、GitHub Actions がテスト、セットアップ EXE の作成、インストールの検証を行い、Releases に公開します。

```powershell
git tag v0.1.0
git push origin v0.1.0
```

## ライセンス

[MIT License](LICENSE)
