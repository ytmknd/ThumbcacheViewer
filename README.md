# Thumbcache Viewer

Windows Explorer の `thumbcache_*.db` からサムネイル画像を一覧表示し、保存する Windows 11 向けアプリです。C# / .NET 8 / Windows Forms で作成し、外部 NuGet パッケージは使っていません。

`thumbcache_idx.db` は索引ファイルのため対象外です。

## 使い方

1. `dist\ThumbcacheViewer.exe` を起動します。
2. フォルダを指定して「読み込み」を押します。初期値は `%LOCALAPPDATA%\Microsoft\Windows\Explorer` です。使用中の DB も読み取り専用で開きます。

フォルダ欄の横にある「ユーザー」から、この PC のローカルユーザープロファイルを選べます。選ぶと、そのユーザーの Explorer キャッシュフォルダのパスが入力されます。読み込みは「読み込み」ボタンを押したときに始まります。起動時はカレントユーザーが選択されています。フォルダを直接入力したり「参照...」で選んだりすることもできます。他ユーザーのフォルダでアクセスが拒否された場合は、管理者として実行してください。
3. 左側の DB 一覧で「すべて」または個別の DB を選びます。「表示」でサムネイルと詳細を切り替えられます。画像を選ぶと右側にプレビューが表示されます。
4. 「選択を保存」または「すべて保存」で保存先フォルダを選びます。「すべて保存」は現在の DB フィルタ内の画像を対象にします。右クリックメニューからも保存できます。

保存ファイル名は `{DB名}_{ハッシュ16進}.{ext}` です。同名が既にある場合は `_1` などの連番が付きます。拡張子は画像データのマジックバイトから決めます。

壊れたエントリの後は `CMMM` を走査して復帰します。空きエントリや BMP/JPEG/PNG 以外のデータは一覧に追加しません。対応バージョンは Vista、Windows 7、Windows 8、Windows 8.1、Windows 10/11 です。画像のデコードに失敗した場合も、ほかの画像の表示と保存を続けられます。

## ビルド

.NET 8 SDK または新しい SDK をインストールし、Windows 上で作業フォルダから実行します。

```powershell
dotnet build .\ThumbcacheViewer.csproj -c Release
dotnet publish .\ThumbcacheViewer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
New-Item -ItemType Directory -Force .\dist | Out-Null
Copy-Item .\bin\Release\net8.0-windows\win-x64\publish\ThumbcacheViewer.exe .\dist\ThumbcacheViewer.exe
```

## アプリアイコンの再生成

`Assets\ThumbcacheViewer.ico` は `tools\IconGenerator` で生成します。16、24、32、48、64、128、256 px の透過 PNG エントリを含む ICO です。生成後は上記の手順で Release ビルドと単一 EXE の発行をやり直してください。

```powershell
dotnet run --project .\tools\IconGenerator\IconGenerator.csproj -c Release -- .\Assets\ThumbcacheViewer.ico
```

発行した EXE のアイコンは次のコマンドで PNG に取り出して確認できます。

```powershell
dotnet run --project .\tools\IconGenerator\IconGenerator.csproj -c Release -- --verify .\dist\ThumbcacheViewer.exe .\tools\IconGenerator\extracted-icon.png
```

単一 EXE 発行設定は `.csproj` にも記載しています。WinForms と互換性のない trimming は無効です。

## 読み取りテスト

以下は指定フォルダの DB を読み取り専用で解析し、ファイルごとの画像件数を出力します。引数を省略すると Explorer のキャッシュフォルダを使います。

```powershell
dotnet run --project .\tests\ParserSmokeTest\ParserSmokeTest.csproj -c Release -- "C:\path\to\folder"
```

このテストは対象 DB を変更・削除しません。
