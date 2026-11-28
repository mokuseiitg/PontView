using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// ツリーの右クリックメニューとキー操作（F27 の残り・B28。T16 で新しいツリー FolderTree に合わせた）。Leeyes と同じ自前のメニュー。
    /// 右クリックしたノードに対して操作する。書庫内のノードには、メニューを出さない。Enter（開閉）・F2（名前の変更）はツリーの部品が行う。
    /// </summary>
    public partial class FormMain
    {
        private ContextMenuStrip _treeMenu;

        /// <summary>ツリーのメニューとキー操作を登録する（InitFolderTree から呼ぶ）。</summary>
        private void InitTreeMenu()
        {
            _treeMenu = new ContextMenuStrip();
            _folderTree.ContextMenuRequested += OnTreeContextMenuRequested;
            _folderTree.KeyDown += OnTreeKeyDown;
        }

        /// <summary>Delete・Ctrl+C・Ctrl+X（ツリーの部品が使わないキー）。</summary>
        private void OnTreeKeyDown(object sender, KeyEventArgs e)
        {
            ViewItem item = _folderTree.SelectedItem;
            if (item == null)
            {
                return;
            }
            if (e.KeyCode == Keys.Delete && DeleteKeyDeletes)   // 設定で切れる（F51）
            {
                e.Handled = true;
                TreeDelete(item);
            }
            else if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.X))
            {
                e.Handled = true;
                TreeCopy(item, e.KeyCode == Keys.X);
            }
        }

        /// <summary>右クリック: シェルのメニューの代わりに、自前のメニューを出す。</summary>
        private void OnTreeContextMenuRequested(object sender, FolderContextMenuEventArgs e)
        {
            e.Handled = true;
            ViewItem item = e.Item;
            if (item == null || item.IsInArchive)
            {
                return;   // 書庫内のノードには、出す項目が無い
            }
            FolderNode node = _folderTree.FindNode(item.FullPath) ?? _folderTree.SelectedNode;
            bool real = IsRealPath(item.FullPath);
            FillLocationMenu(_treeMenu, item,
                () => _folderTree.BeginRename(node), real && ItemOperations.CanRename(item),
                () => TreeCreateFolder(item), real && Directory.Exists(item.FullPath));   // 右クリックしたフォルダの中に作る
            _treeMenu.Show(e.ScreenLocation);
        }

        /// <summary>
        /// 場所の項目（フォルダ・書庫）の右クリックメニューを作る。ツリーと親フォルダの一覧（F83）で、同じ項目を同じ並びにする。
        /// 名前の変更とフォルダの作成は、出す側で始め方・作る場所が違うので、動きを渡してもらう。
        /// </summary>
        private void FillLocationMenu(ContextMenuStrip menu, ViewItem item, Action rename, bool canRename, Action createFolder, bool canCreate)
        {
            bool real = IsRealPath(item.FullPath);
            menu.Items.Clear();
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)") { Enabled = real };
            SetupOpenWithMenu(openWith, () => new List<ViewItem> { item });

            AddMenuItem(menu, "開く(&O)", () => GoToLocation(item), true);   // その場所を一覧に開く（F75）
            AddMenuItem(menu, "関連付けで開く(&Q)", async () => await OpenWithAssociationAsync(item), real);   // F75
            AddMenuItem(menu, "エクスプローラで開く(&L)", () => TreeShowInExplorer(item), real);
            menu.Items.Add(openWith);
            AddMenuItem(menu, "名前で検索(&S)", () => CmdSearchTreeItem(item), real && TreeSearchName(item) != null);   // F77
            menu.Items.Add(MakeAddToShelfMenu(real ? new List<string> { item.FullPath } : null));   // F32
            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem(menu, "切り取り(&T)", () => TreeCopy(item, true), real, "Ctrl+X");
            AddMenuItem(menu, "コピー(&C)", () => TreeCopy(item, false), real, "Ctrl+C");
            AddMenuItem(menu, "パスをコピー(&H)", () => CopyPaths(new[] { item.FullPath }), real);   // F73
            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem(menu, "削除(&D)", () => TreeDelete(item), real, DeleteKeyLabel);   // F51
            AddMenuItem(menu, "名前の変更(&M)", rename, canRename, "F2");
            AddMenuItem(menu, "プロパティ(&R)", () => TreeProperties(item), real);
            AddMenuItem(menu, "フォルダの作成(&F)", createFolder, canCreate);
        }

        private static void AddMenuItem(ContextMenuStrip menu, string text, Action action, bool enabled, string shortcut = null)
        {
            var item = new ToolStripMenuItem(text) { Enabled = enabled };
            if (shortcut != null)
            {
                item.ShortcutKeyDisplayString = shortcut;
            }
            item.Click += (s, e) => action();
            menu.Items.Add(item);
        }

        private static bool IsRealPath(string path)
        {
            return !string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path));
        }

        // ---- 操作 ----

        private void TreeShowInExplorer(ViewItem item)
        {
            try
            {
                FileOperations.ShowInExplorer(item.FullPath);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"エクスプローラを開けません: {ex.Message}";
            }
        }

        private void TreeCopy(ViewItem item, bool cut)
        {
            if (item.IsInArchive || !IsRealPath(item.FullPath))
            {
                return;
            }
            try
            {
                FileOperations.SetClipboard(new[] { item.FullPath }, cut);
                _statusLabel.Text = cut ? "切り取りました" : "コピーしました";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"クリップボードを使えません: {ex.Message}";
            }
        }

        private void TreeDelete(ViewItem item)
        {
            if (item.IsInArchive || !IsRealPath(item.FullPath) || !ItemOperations.CanRename(item))   // ドライブの根などは消さない
            {
                return;
            }
            if (MessageBox.Show(this, $"「{item.Name}」をごみ箱へ移しますか。", "削除の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                FileOperations.Delete(new[] { item.FullPath });
                RefreshTreeChildren(item.Parent?.FullPath ?? Path.GetDirectoryName(item.FullPath));   // ツリーから、削除したノードを消す
                _statusLabel.Text = "";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"削除できません: {ex.Message}";
            }
        }

        private void TreeProperties(ViewItem item)
        {
            try
            {
                FileOperations.ShowProperties(item.FullPath);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"プロパティを開けません: {ex.Message}";
            }
        }

        /// <summary>右クリックしたフォルダの中に新しいフォルダを作り、そのノードで名前の編集を始める（B45）。</summary>
        private async void TreeCreateFolder(ViewItem item)
        {
            string path;
            try
            {
                path = FileOperations.CreateFolder(item.FullPath);
                _statusLabel.Text = $"フォルダを作成しました: {Path.GetFileName(path)}";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"フォルダを作成できません: {ex.Message}";
                return;
            }
            await _folderTree.BeginRenameNewChildAsync(item.FullPath, path);   // 親の子を読み直して、作ったノードを足してから
        }

        /// <summary>
        /// 場所の下のフォルダの変化（作成・削除・貼り付け）を、ツリーへ反映する。開いているフォルダは外での変更の見張りでも反映されるが、
        /// 読み込み済みで閉じているフォルダは見張っていないので、ここで読み直す。
        /// </summary>
        private void RefreshTreeChildren(string folderPath)
        {
            if (!string.IsNullOrEmpty(folderPath))
            {
                _folderTree.RefreshPath(folderPath);
            }
        }
    }
}
