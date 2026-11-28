using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 親フォルダの一覧（F83）の右クリックメニュー・キー・名前の変更・フォルダの作成（4.9）。
    /// 行のメニューはツリーと同じ項目・並び（FillLocationMenu）。フォルダの作成は、一覧に行が増える所（親の中）に作る。
    /// </summary>
    public partial class FormMain
    {
        private ContextMenuStrip _parentMenu;
        private bool _parentLabelEditing;   // 親の一覧で名前の編集中（見張りの読み直しを編集のあとへ延ばす）
        private bool _parentRightClicked;   // 右ボタンで押した（メニューの相手は、押した所の行）
        private ListRow _parentRightClickedRow;

        /// <summary>名前を変えたのが今の場所（か、それを含む書庫）のとき、新しいパスの同じ所へ移り直すための覚え（D23）。</summary>
        private sealed class RenameRelocation
        {
            public string RenamedPath;   // 名前を変えた項目の新しいパス（ツリーがこの場所を選び直す）
            public string TargetPath;    // 移り直す先（今の場所の新しいパス）
            public string ImagePath;     // 選び直す画像の新しいパス（無ければ null）
        }

        private RenameRelocation _renameRelocation;

        /// <summary>メニュー・キー・名前の編集のイベントを付ける（CreateParentList から呼ぶ）。</summary>
        private void InitParentListMenu()
        {
            _parentMenu = new ContextMenuStrip();
            _parentMenu.Opening += OnParentMenuOpening;
            ListView view = _parentList.View;
            view.ContextMenuStrip = _parentMenu;
            view.KeyDown += OnParentKeyDown;
            view.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    ListViewItem hit = view.HitTest(e.Location).Item;
                    _parentRightClicked = true;
                    _parentRightClickedRow = hit != null ? _parentList.RowAt(hit.Index) : null;
                }
            };
            view.BeforeLabelEdit += OnParentBeforeLabelEdit;
            view.AfterLabelEdit += OnParentAfterLabelEdit;
        }

        /// <summary>
        /// 右クリック・メニューキー。右クリックした行（キーなら選んでいる行）のメニュー、空白ならフォルダの作成・更新のメニュー。
        /// 右クリックで動いた選択は、今の場所の行へ戻す（右クリックでは開かない）。
        /// </summary>
        private void OnParentMenuOpening(object sender, CancelEventArgs e)
        {
            _parentKeyTimer.Stop();   // 右クリックで動いた選択を、キーで選んだものとして開かない
            _parentPendingRow = null;
            ListRow row = _parentRightClicked ? _parentRightClickedRow : SelectedParentRow();
            if (_parentRightClicked)
            {
                _parentRightClicked = false;
                _parentRightClickedRow = null;
                SelectParentAnchor(false);
            }
            bool canCreate = CanCreateFolderInParent();
            if (row?.Tag is ViewItem item)
            {
                bool real = IsRealPath(item.FullPath);
                FillLocationMenu(_parentMenu, item,
                    () => BeginParentRename(row), real && ItemOperations.CanRename(item),
                    () => CreateFolderInParent(), canCreate);
            }
            else
            {
                _parentMenu.Items.Clear();
                AddMenuItem(_parentMenu, "フォルダの作成(&F)", () => CreateFolderInParent(), canCreate);
                AddMenuItem(_parentMenu, "最新の情報に更新(&E)", RefreshParentAndList, true, "F5");
            }
            e.Cancel = false;
        }

        /// <summary>選んでいる行（無ければ null）。</summary>
        private ListRow SelectedParentRow()
        {
            return _parentList.View.SelectedIndices.Count > 0 ? _parentList.RowAt(_parentList.View.SelectedIndices[0]) : null;
        }

        /// <summary>Del・Ctrl+C・Ctrl+X・F2 はツリーと同じ。F5 は親の一覧と下の一覧を読み直す。Enter は何もしない（D16）。</summary>
        private void OnParentKeyDown(object sender, KeyEventArgs e)
        {
            ListRow row = SelectedParentRow();
            ViewItem item = row?.Tag as ViewItem;
            if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                RefreshParentAndList();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;   // 選んだときにもう開いている
            }
            else if (item == null)
            {
                return;
            }
            else if (e.KeyCode == Keys.Delete && DeleteKeyDeletes)   // 設定で切れる（F51）
            {
                e.Handled = true;
                ParentDelete(item);
            }
            else if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.X))
            {
                e.Handled = true;
                TreeCopy(item, e.KeyCode == Keys.X);
            }
            else if (e.KeyCode == Keys.F2)
            {
                e.Handled = true;
                BeginParentRename(row);
            }
        }

        /// <summary>親の一覧と下の一覧を読み直す（F5・メニュー・ツールバーの更新）。</summary>
        private void RefreshParentAndList()
        {
            RefreshList();
            if (ParentListActive && _parentKey != null)
            {
                LoadParentList();
            }
        }

        /// <summary>行の項目を消す（ツリーと同じ確認・ごみ箱）。見張らない場所でも消えた行が残らないよう、あとで読み直す。</summary>
        private void ParentDelete(ViewItem item)
        {
            TreeDelete(item);
            if (ParentListActive && _parentKey != null)
            {
                LoadParentList();
            }
        }

        // ---- 名前の変更（D23） ----

        /// <summary>行の名前の編集を始める（変えられない項目なら鳴らすだけ）。</summary>
        private void BeginParentRename(ListRow row)
        {
            int index = _parentList.IndexOf(row);
            if (index < 0 || !(row.Tag is ViewItem item) || !ItemOperations.CanRename(item))
            {
                System.Media.SystemSounds.Beep.Play();
                return;
            }
            _parentList.View.EnsureVisible(index);
            // 名前の編集を始めると、ListView がその行を選ぶ。選んだら開くので、編集の間は選択で移動しない（終わったら今の場所の行へ戻す）
            _parentSyncing = true;
            try
            {
                _parentList.View.Items[index].BeginEdit();
            }
            finally
            {
                _parentSyncing = false;
            }
        }

        private void OnParentBeforeLabelEdit(object sender, LabelEditEventArgs e)
        {
            if (!(_parentList.RowAt(e.Item)?.Tag is ViewItem item) || item.IsInArchive || !ItemOperations.CanRename(item))
            {
                System.Media.SystemSounds.Beep.Play();
                e.CancelEdit = true;   // 名前を変えられない項目（ドライブ・シェルの項目など）
                return;
            }
            _parentLabelEditing = true;
        }

        /// <summary>名前の編集を確定した。行の文字は行のモデルから描くので、ListView には書かせない。</summary>
        private async void OnParentAfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            e.CancelEdit = true;
            _parentLabelEditing = false;
            ListRow row = _parentList.RowAt(e.Item);
            BeginInvoke(new Action(() => SelectParentAnchor(false)));   // 編集で動いた選択を、今の場所の行へ戻す（編集の枠が閉じてから）
            bool changed = row?.Tag is ViewItem item && !string.IsNullOrEmpty(e.Label) && e.Label != row.Name && e.Label != item.Name;
            if (changed)
            {
                await RenameFromParentListAsync(row, (ViewItem)row.Tag, e.Label);
            }
            ResumeParentRefreshAfterEdit();   // 編集中に来た見張りの読み直し（FormMain.ParentListWatch.cs）
        }

        /// <summary>
        /// ディスク上の名前を変える。変える所の下の見張りを止めてから変え、ツリーのノードも新しい名前にする（B49・F49 と同じ）。
        /// 今の場所（か、それを含む書庫）なら、新しいパスの同じ所へ移り直し、表示中の画像を選び直す（F70 と同じ考え方）。
        /// </summary>
        private async Task RenameFromParentListAsync(ListRow row, ViewItem item, string newName)
        {
            string oldPath = item.FullPath.TrimEnd('\\');
            string location = _folderTree.SelectedItem?.FullPath;
            string target = location != null ? MapRenamedPath(location, oldPath, oldPath) : null;
            bool current = target != null;
            string image = _shownPath;
            bool paused = PauseWatchingUnder(oldPath);
            ViewItem renamed;
            try
            {
                renamed = await Task.Run(() => ItemOperations.Rename(item, newName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                AppLog.Error("FormMain.ParentListMenu", $"親の一覧で名前の変更ができない {oldPath}", ex);
                System.Media.SystemSounds.Beep.Play();
                _statusLabel.Text = $"名前を変えられません: {ex.Message}";   // 行は元の名前のまま
                ResumeWatching(paused);
                return;
            }
            string newPath = renamed.FullPath.TrimEnd('\\');
            Debug.WriteLine($"[F83] 親の一覧で名前の変更 {oldPath} → {newPath}（今の場所: {current}）");
            row.Name = renamed.DisplayName;   // 読み直すまでの行の名前
            _parentList.View.Invalidate();
            if (current)
            {
                _renameRelocation = new RenameRelocation
                {
                    RenamedPath = newPath,
                    TargetPath = MapRenamedPath(location, oldPath, newPath),
                    ImagePath = image != null ? MapRenamedPath(image, oldPath, newPath) : null,
                };
            }
            FolderNode node = _folderTree.FindNode(item.FullPath);
            if (node != null)
            {
                _folderTree.ApplyRename(node, renamed);   // 今の場所なら、ツリーが選択を知らせ、移り直す（TakeRenameRelocation）
            }
            else
            {
                RefreshTreeChildren(Path.GetDirectoryName(oldPath));
            }
            RenameRelocation left = _renameRelocation;
            _renameRelocation = null;
            ResumeWatching(paused && !current);
            if (left != null)
            {
                _selectAfterNavigate = left.ImagePath;   // ツリーのノードが無かった（通知が来なかった）ときは、ここで移る
                NavigateToPath(left.TargetPath);
            }
            _statusLabel.Text = $"名前を変えました: {renamed.Name}";
            if (ParentListActive && _parentKey != null)
            {
                LoadParentList();   // 新しい項目の行にする（見張らない場所でも）
            }
        }

        /// <summary>
        /// ツリーが名前を変えた場所を選び直した（OnTreeLocationSelected の頭で呼ぶ）。親の一覧で名前を変えた今の場所なら、
        /// 選び直す画像を決め、今の場所が書庫の中なら、その中の同じ所へ移る（true を返し、書庫の最上位は出さない）。
        /// </summary>
        private bool TakeRenameRelocation(ViewItem location)
        {
            RenameRelocation r = _renameRelocation;
            if (r == null || !SameItemPath(location.FullPath, r.RenamedPath))
            {
                return false;
            }
            _renameRelocation = null;
            _selectAfterNavigate = r.ImagePath;   // 自動表示（FormMain.AutoShow.cs）がこの画像を選ぶ。無ければ先頭
            if (SameItemPath(r.TargetPath, location.FullPath))
            {
                return false;   // 今の場所そのものの名前を変えた。このまま出す
            }
            NavigateToPath(r.TargetPath);
            return true;
        }

        // ---- フォルダの作成（D23） ----

        /// <summary>親が実在のフォルダか（PC・ネットワーク・ツリーの最上位では作れない）。</summary>
        private bool CanCreateFolderInParent()
        {
            ViewItem parent = _parentOf;
            return parent != null && parent.Kind == ViewItemKind.Folder && !parent.FullPath.StartsWith("::", StringComparison.Ordinal)
                && Directory.Exists(parent.FullPath);
        }

        /// <summary>親の中に新しいフォルダを作り、その行で名前の編集を始める（下の一覧の作成〔B45〕と同じ）。開かない。</summary>
        private async void CreateFolderInParent()
        {
            if (!CanCreateFolderInParent())
            {
                return;
            }
            string parentPath = _parentOf.FullPath;
            string path;
            try
            {
                path = FileOperations.CreateFolder(parentPath);
                RefreshTreeChildren(parentPath);   // 作ったフォルダを、ツリーへ反映
                _statusLabel.Text = $"フォルダを作成しました: {Path.GetFileName(path)}";
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.ParentListMenu", $"親の一覧でフォルダを作成できない {parentPath}", ex);
                _statusLabel.Text = $"フォルダを作成できません: {ex.Message}";
                return;
            }
            // 見張りの読み直し（少しあと）を待たず、すぐ読み直して新しい行を出す
            CancelParentRefresh();
            await LoadParentListAsync();
            ListRow row = SameItemPath(_parentOf?.FullPath, parentPath) ? FindParentRow(path) : null;
            if (row != null)
            {
                BeginParentRename(row);
            }
        }
    }
}
