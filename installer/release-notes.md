画面のキャプチャと、その場での注釈・加工ができる Windows アプリです。

## 0.1.8 の変更点

- **設定画面**: 項目を「撮影」「保存とコピー」「AI 連携」の3つのタブに分け、並べ直しました。設定の内容は変わりません。
  - 入力に誤りがあると、その欄のあるタブが開き、理由が出ます。

使い方は、ガイドの「設定」にあります。 https://github.com/6in/screenshooter/blob/main/docs/guide.md

以前の版からは、そのまま上書きでインストールできます。画像と設定は引き継がれます。更新した後は、AI のアプリで Screenshooter に接続し直してください。

## インストール

1. **.NET 10 デスクトップ ランタイム (x64)** を入れます。すでに入っていれば不要です。
   - ダウンロードページ: https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0 （「.NET デスクトップ ランタイム」の x64）
   - 直接ダウンロード: https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe
2. 下の `Screenshooter-@VERSION@-setup.exe` をダウンロードして実行します。管理者権限は不要です。

対応環境: Windows 10 / 11（x64）

## 注意

- コード署名をしていないため、実行時に「Windows によって PC が保護されました」と表示されることがあります。
- アンインストールしても、キャプチャした画像（既定では `%USERPROFILE%\Screenshooter`）、受け取り用フォルダの画像、追加も破棄もしていないインターバル撮影の画像（`%LOCALAPPDATA%\Screenshooter\Interval`）は削除されません。
- ダウンロードしたファイルは、`SHA256SUMS.txt` の値と照合できます。