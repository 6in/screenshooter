画面のキャプチャと、その場での注釈・加工ができる Windows アプリです。

## インストール

1. **.NET 10 デスクトップ ランタイム (x64)** を入れます。すでに入っていれば不要です。
   - ダウンロードページ: https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0 （「.NET デスクトップ ランタイム」の x64）
   - 直接ダウンロード: https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe
2. 下の `Screenshooter-@VERSION@-setup.exe` をダウンロードして実行します。管理者権限は不要です。

対応環境: Windows 10 / 11（x64）

## 注意

- コード署名をしていないため、実行時に「Windows によって PC が保護されました」と表示されることがあります。
- アンインストールしても、キャプチャした画像（既定では `%USERPROFILE%\Screenshooter`）は削除されません。
- ダウンロードしたファイルは、`SHA256SUMS.txt` の値と照合できます。