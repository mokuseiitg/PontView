# PontView.FolderView

フォルダのツリーと一覧の部品（WinForms のコントロール ライブラリ）。PontView の本体の型（設定・本棚・一覧の行など）に依存しないので、ほかのソフトでもファイラとして使い回せる。T16（ExpTreeLib の置き換え）で作った。

## 中身

| フォルダ | 内容 |
| --- | --- |
| `Tree/` | `FolderTree`: 仮想化したフォルダのツリー。Win32 の TreeView を使わず、仮想モードの ListView で木を描くので、数万件の子でも展開が速い。子は展開したときに背景で読む。使う側は `FolderTreeHooks` を継承して、見た目・開いてよいか・名前の変更・ドラッグ＆ドロップを差し替えられる |
| `List/` | `FolderList`: 仮想モードの汎用の一覧（名前・サイズ・種類・更新日時・作成日時、列見出しの並べ替え、F2 の名前の変更、右クリック、ドラッグ＆ドロップ） |
| `Shell/` | エクスプローラと同じ右クリックメニュー（`ShellMenuHost`）・シェルのドロップ先への中継（`ShellDropHelper`）・ドライブの出し入れの検知（`DriveChangeMonitor`） |
| `Native/` | ListView とラベルの編集の Win32 の宣言 |
| `SortGlyph.cs` | 一覧の列見出しの並べ替えの印 |

項目はすべて `PontView.Items` の閲覧項目（`ViewItem`。フォルダ・書庫・書庫の中・シェルの最上位）。設定はプロパティで受け取る。

## 動く環境

.NET 10（`net10.0-windows`）・x64・Windows 10 以降。

## ライセンス

この部品は MIT（リポジトリの `LICENSE.txt`）。使っているライブラリ:

| ライブラリ | 使う所 | ライセンス |
| --- | --- | --- |
| Vanara（`Vanara.Windows.Shell` 5.0.8 と、その依存の `Vanara.Core`・`Vanara.PInvoke.*`） | `PontView.Items` 経由。シェルの仮想フォルダの列挙・プロパティ・アイコン・右クリックメニュー・ドロップ | MIT |
| SevenZipSharp（`Squid-Box.SevenZipSharp`）と 7-Zip の `7z.dll` | `PontView.Items` → `PontView.Archive` 経由。書庫の目録と取り出し | LGPL（7-Zip は unRAR の制限つき）。配布物での表示は T8 で整える |
