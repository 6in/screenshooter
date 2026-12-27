# Screenshooter

画面のキャプチャと、その場での注釈・加工ができる Windows アプリです。仕様は [docs/spec.md](docs/spec.md) を参照してください。

必要なもの: Windows 10 / 11、.NET 10 SDK（実行だけなら .NET 10 デスクトップ ランタイム）

```powershell
dotnet run --project src/Screenshooter                              # 実行
dotnet run --project tests/Screenshooter.Tests                      # テスト
dotnet publish src/Screenshooter -c Release -o publish              # publish\Screenshooter.exe を作成
```

`--tray` を付けて起動すると、編集画面を開かずトレイに常駐します。

| キー | 操作 |
|---|---|
| PrintScreen / Ctrl+PrintScreen | 矩形 / ウィンドウをキャプチャ |
| V R E A T N M C | 選択、矩形、楕円、矢印、テキスト、連番、モザイク、トリミング |
| 画像の外側をクリック | 選択を解除し、選択ツールに戻る |
| Ctrl+C / Ctrl+S | 画像をコピー / 画像として保存 |
| Ctrl+Shift+D / Ctrl+D | 画像を複製 / 図形を複製 |
| Ctrl+Z / Ctrl+Y | 元に戻す / やり直し |
| Ctrl+ホイール、Ctrl+0、Ctrl+1 | 拡大縮小、全体表示、等倍 |

## ライセンス

[MIT License](LICENSE)
