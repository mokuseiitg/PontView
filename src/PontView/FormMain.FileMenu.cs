using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// メニュー「ファイル」の組み立て（F27・F31）。Visual Studio のテンプレートの項目（新規作成・保存など）をやめ、
    /// Leeyes のファイルメニューのうち採用した項目（開く・関連付け・エクスプローラ・アプリケーションから開く・ファイル操作・終了）にする。
    /// </summary>
    public partial class FormMain
    {
        private ToolStripMenuItem _fileRenameItem, _fileDeleteItem, _filePropertiesItem, _fileAssocItem, _fileExplorerItem, _fileCreateFolderItem;
        private ToolStripMenuItem _fileAddToShelfItem, _fileCleanShelfItem;   // 本棚（F32）
        private ToolStripMenuItem _fileExportShelfItem, _fileImportShelfItem, _fileShelfFromTextItem;   // 本棚のテキスト（F39）

        /// <summary>メニュー「ファイル」を作り直す。InitMenu の後に呼ぶ。</summary>
        private void InitFileMenu()
        {
            ToolStripItemCollection items = ファイルFToolStripMenuItem.DropDownItems;
            items.Clear();

            var open = new ToolStripMenuItem("開く(&O)...") { ShortcutKeys = Keys.Control | Keys.O };
            open.Click += (s, e) => CmdOpenFileDialog();
            var openFolder = new ToolStripMenuItem("フォルダを開く(&F)...");
            openFolder.Click += (s, e) => CmdOpenFolderDialog();
            items.Add(open);
            items.Add(openFolder);
            items.Add(CreateRecentPlacesMenu());   // 最近開いた場所（F79、FormMain.RecentMenu.cs）
            items.Add(new ToolStripSeparator());

            _fileAssocItem = new ToolStripMenuItem("関連付けで開く(&Q)");
            _fileAssocItem.Click += (s, e) => CmdOpenWithAssociation();
            _fileExplorerItem = new ToolStripMenuItem("エクスプローラで開く(&L)");
            _fileExplorerItem.Click += (s, e) => CmdShowInExplorer();
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)");
            SetupOpenWithMenu(openWith, SelectedListItems);
            items.Add(_fileAssocItem);
            items.Add(_fileExplorerItem);
            items.Add(openWith);
            _fileAddToShelfItem = new ToolStripMenuItem("本棚に追加(&H)");
            _fileAddToShelfItem.DropDownItems.Add(new ToolStripMenuItem("..."));   // 開くたびに、本棚の一覧で作り直す
            items.Add(_fileAddToShelfItem);
            items.Add(new ToolStripSeparator());

            _fileDeleteItem = new ToolStripMenuItem("削除(&D)") { ShortcutKeyDisplayString = DeleteKeyLabel };   // Delete キーを切っていれば出さない（F51）
            _fileDeleteItem.Click += (s, e) => CmdDelete();
            _fileRenameItem = new ToolStripMenuItem("名前の変更(&M)") { ShortcutKeyDisplayString = "F2" };
            _fileRenameItem.Click += (s, e) => CmdRename();
            _filePropertiesItem = new ToolStripMenuItem("プロパティ(&R)");
            _filePropertiesItem.Click += (s, e) => CmdProperties();
            _fileCreateFolderItem = new ToolStripMenuItem("フォルダの作成(&N)");
            _fileCreateFolderItem.Click += (s, e) => CmdCreateFolder();
            items.Add(_fileDeleteItem);
            items.Add(_fileRenameItem);
            items.Add(_filePropertiesItem);
            items.Add(_fileCreateFolderItem);
            _fileCleanShelfItem = new ToolStripMenuItem("存在しない項目の削除(&E)");   // Leeyes と同じ名前。本棚表示のときだけ
            _fileCleanShelfItem.Click += async (s, e) => await CmdCleanShelfAsync(_shelfTree.SelectedShelf);
            items.Add(_fileCleanShelfItem);
            _fileExportShelfItem = new ToolStripMenuItem("本棚を書き出す(&X)...");   // F39。本棚表示のときだけ
            _fileExportShelfItem.Click += (s, e) => CmdExportShelf(_shelfTree.SelectedShelf);
            _fileImportShelfItem = new ToolStripMenuItem("本棚に取り込む(&I)...");
            _fileImportShelfItem.Click += (s, e) => CmdImportShelf(_shelfTree.SelectedShelf);
            items.Add(_fileExportShelfItem);
            items.Add(_fileImportShelfItem);
            _fileShelfFromTextItem = new ToolStripMenuItem("テキストから新しい本棚を作る(&T)...");
            _fileShelfFromTextItem.Click += (s, e) => CmdNewShelfFromText();
            items.Add(_fileShelfFromTextItem);
            items.Add(new ToolStripSeparator());
            items.Add(終了XToolStripMenuItem);

            // 開くたびに、選択中の項目に合わせて、使える項目を決める
            ファイルFToolStripMenuItem.DropDownOpening += (s, e) =>
            {
                bool real = RealSelectedPaths() != null;
                bool single = listView1.SelectedIndices.Count == 1;
                bool anySelected = listView1.SelectedIndices.Count > 0;
                _fileAssocItem.Enabled = anySelected && !_searchView;   // 検索の結果（F38）には、ファイルの操作をしない
                _fileExplorerItem.Enabled = true;
                _fileDeleteItem.Enabled = real && !_tileMode;   // タイル表示の間は一覧から消さない（F90）
                _fileRenameItem.Enabled = real && single;
                _filePropertiesItem.Enabled = real && single;
                _fileCreateFolderItem.Enabled = _location != null && _location.Kind == ViewItemKind.Folder;

                // 本棚に追加: 一覧で選んでいるフォルダ・書庫、無ければ今の場所。整理: 本棚表示で本棚を選んでいるとき（F32）
                List<string> shelfTargets = FileMenuShelfTargets();
                _fileAddToShelfItem.Enabled = shelfTargets != null;
                FillAddToShelfMenu(_fileAddToShelfItem, shelfTargets ?? new List<string>());
                _fileCleanShelfItem.Enabled = _shelfView && !_cleaning && _shelfTree.SelectedShelf != null;
                _fileExportShelfItem.Enabled = _shelfView && _shelfTree.SelectedShelf != null;
                _fileImportShelfItem.Enabled = _shelfView;
                _fileShelfFromTextItem.Enabled = _shelfView;
            };
        }

        /// <summary>ダイアログでファイル（画像・動画・書庫）を選んで開く。</summary>
        private void CmdOpenFileDialog()
        {
            string images = string.Join(";", AppSettings.Instance.ViewExtentions.Concat(AppSettings.Instance.VideoExtentions).Select(e => "*" + e));
            string archives = string.Join(";", AppSettings.Instance.ArchveExtentions.Select(e => "*" + e));
            using (var dialog = new OpenFileDialog
            {
                Title = "開く",
                Filter = $"画像・動画・書庫|{images};{archives}|画像・動画|{images}|書庫|{archives}|すべてのファイル|*.*"
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    OpenDroppedPath(dialog.FileName);   // ドロップと同じ処理（フォルダ・書庫・画像）
                }
            }
        }

        /// <summary>ダイアログでフォルダを選んで開く。</summary>
        private void CmdOpenFolderDialog()
        {
            using (var dialog = new FolderBrowserDialog { Description = "開くフォルダを選択してください", UseDescriptionForTitle = true })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    OpenDroppedPath(dialog.SelectedPath);
                }
            }
        }
    }
}
