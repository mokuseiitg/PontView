using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 一覧の右クリックメニューと、切り取り・コピー・貼り付け・削除・名前の変更・プロパティなどの操作（F27）。
    /// Leeyes と同じ自前のメニュー。実フォルダの項目・書庫内の項目・空白部で、出す項目を変える。
    /// 書庫内の項目には、編集系（切り取り・貼り付け・削除・名前の変更・プロパティ）を出さない。
    /// </summary>
    public partial class FormMain
    {
        private ContextMenuStrip _listMenu;
        private bool _rightClickedBlank;   // 空白部を右クリックした（メニューを開くまでの印）

        /// <summary>メニュー・キー操作・名前の変更を登録する。</summary>
        private void InitListMenu()
        {
            _listMenu = new ContextMenuStrip();
            _listMenu.Opening += OnListMenuOpening;
            ForEachListView(view =>
            {
                view.LabelEdit = true;   // 名前の変更（メニュー・F2）
                view.FullRowSelect = true;   // 選択は行全体（F68。エクスプローラの詳細表示と同じ。破損の薄い赤の行でも選んだ行が分かる）
                view.ContextMenuStrip = _listMenu;
                view.MouseDown += OnListMouseDownForMenu;
                view.KeyDown += OnListKeyDown;
            });
        }

        /// <summary>右クリックした項目が未選択なら、その項目だけを選ぶ。空白部なら、空白部のメニューにする。</summary>
        private void OnListMouseDownForMenu(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }
            ListViewItem hit = listView1.GetItemAt(e.X, e.Y);
            _rightClickedBlank = hit == null;
            if (hit == null)
            {
                listView1.SelectedIndices.Clear();
            }
            else if (!hit.Selected)
            {
                listView1.SelectedIndices.Clear();
                hit.Selected = true;
            }
        }

        /// <summary>Ctrl+X・C・V（切り取り・コピー・貼り付け）、Ctrl+A（全選択。F71）と F2（名前の変更）。</summary>
        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            if (ListOf(sender) == _searchList && HandleSearchListKey(e))
            {
                return;   // 検索の結果の Del・F2・Ctrl+C・Ctrl+X（F81、FormMain.SearchMenu.cs）
            }
            if (e.Control && e.KeyCode == Keys.A)
            {
                // キーはフォーカスのある一覧にだけ来るので、その一覧を全選択する（ListView は Ctrl+A を自分では扱わない）
                e.Handled = true;
                e.SuppressKeyPress = true;   // 選択のあとの文字の入力（インクリメンタルサーチ）にしない
                ListOf(sender)?.SelectAll();
            }
            else if (e.Control && e.KeyCode == Keys.C)
            {
                e.Handled = true;
                CmdCopy(false);
            }
            else if (e.Control && e.KeyCode == Keys.X)
            {
                e.Handled = true;
                CmdCopy(true);
            }
            else if (e.Control && e.KeyCode == Keys.V)
            {
                e.Handled = true;
                CmdPaste();
            }
            else if (e.KeyCode == Keys.F2)
            {
                e.Handled = true;
                CmdRename();
            }
            else if (e.KeyCode == Keys.F5 && !e.Control && !e.Alt)
            {
                RefreshListByKey(ListOf(sender), e);   // 最新の情報に更新（B53）
            }
        }

        /// <summary>
        /// 一覧の F5（B53）。フォルダの一覧はツールバーのボタンと同じ（親の一覧も読み直す。F83）、検索の結果は検索し直す。
        /// 本棚の一覧は自分のキーの処理（OnShelfListKeyDown）が扱うので、ここでは受けない（二重に動かさない）。
        /// </summary>
        private void RefreshListByKey(RowList list, KeyEventArgs e)
        {
            if (list == _folderList)
            {
                e.Handled = true;
                RefreshParentAndList();   // FormMain.ParentListMenu.cs
            }
            else if (list == _searchList)
            {
                e.Handled = true;
                _ = RunSearchAsync();   // 右ペインに置いた検索でも、その一覧で押せば検索し直す
            }
        }

        // ---- メニューの組み立て ----

        private void OnListMenuOpening(object sender, CancelEventArgs e)
        {
            _listMenu.Items.Clear();
            bool blank = _rightClickedBlank || listView1.SelectedIndices.Count == 0;
            _rightClickedBlank = false;
            // どのメニューにするかは、右クリックした一覧で決める（右ペインの本棚・検索の一覧も。B55）
            if (_list == _searchList)
            {
                BuildSearchMenu();   // 検索の結果のメニュー（F38・F81、FormMain.SearchMenu.cs）
                e.Cancel = _listMenu.Items.Count == 0;
                return;
            }
            if (_list == _shelfList)
            {
                BuildShelfListMenu(blank);   // 本棚の一覧のメニュー（F40、FormMain.ShelfList.cs）
                e.Cancel = _listMenu.Items.Count == 0;
                return;
            }
            ViewItem location = _location;
            if (location == null)
            {
                e.Cancel = true;
                return;
            }

            if (blank)
            {
                BuildBlankMenu(location);
            }
            else if (SelectedListItems().Any(i => i.IsInArchive))
            {
                BuildArchiveItemMenu();
            }
            else
            {
                BuildFileItemMenu();
            }
            e.Cancel = _listMenu.Items.Count == 0;
        }

        private ToolStripMenuItem AddItem(string text, EventHandler click, bool enabled = true, string shortcut = null)
        {
            var item = new ToolStripMenuItem(text) { Enabled = enabled };
            if (shortcut != null)
            {
                item.ShortcutKeyDisplayString = shortcut;
            }
            item.Click += click;
            _listMenu.Items.Add(item);
            return item;
        }

        private void AddOpenWithItem()
        {
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)");
            SetupOpenWithMenu(openWith, SelectedListItems);
            _listMenu.Items.Add(openWith);
        }

        /// <summary>実フォルダの項目（ファイル・フォルダ・書庫ファイル）のメニュー。</summary>
        private void BuildFileItemMenu()
        {
            bool single = listView1.SelectedIndices.Count == 1;
            bool real = RealSelectedPaths() != null;
            AddItem("開く(&O)", (s, e) => CmdOpen());
            AddItem("関連付けで開く(&Q)", (s, e) => CmdOpenWithAssociation(), real);
            AddItem("エクスプローラで開く(&L)", (s, e) => CmdShowInExplorer(), real);   // ファイルは選んだ状態、フォルダはその中（F74）
            AddOpenWithItem();
            AddItem("名前で検索(&S)", (s, e) => CmdSearchListItem(), single && SearchableListItem() != null);   // F72 の追記
            _listMenu.Items.Add(MakeAddToShelfMenu(ShelfCandidates(SelectedListItems())));   // すべてがフォルダ・書庫のときだけ（F32）
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("切り取り(&T)", (s, e) => CmdCopy(true), real, "Ctrl+X");
            AddItem("コピー(&C)", (s, e) => CmdCopy(false), real, "Ctrl+C");
            AddItem("パスをコピー(&H)", (s, e) => CopyPaths(CopyablePaths(SelectedListItems())), CopyablePaths(SelectedListItems()).Count > 0);   // F73
            AddItem("貼り付け(&P)", (s, e) => CmdPaste(), FileOperations.CanPaste() && PasteTargetFolder() != null, "Ctrl+V");
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("削除(&D)", (s, e) => CmdDelete(), real && !_tileMode, DeleteKeyLabel);   // タイル表示の間は灰色（F90）   // Delete キーを切っていれば Del を出さない（F51）
            AddItem("名前の変更(&M)", (s, e) => CmdRename(), real && single, "F2");
            AddItem("プロパティ(&R)", (s, e) => CmdProperties(), real && single);
        }

        /// <summary>書庫内の項目のメニュー。編集系は出さない。</summary>
        private void BuildArchiveItemMenu()
        {
            bool files = SelectedListItems().All(i => !i.IsContainer || i.Kind == ViewItemKind.Archive);
            AddItem("開く(&O)", (s, e) => CmdOpen());
            AddItem("関連付けで開く(&Q)", (s, e) => CmdOpenWithAssociation());   // 一時フォルダへ取り出してから開く（F76）
            ViewItem archive = FindParentArchiveFile();
            AddItem("エクスプローラで開く(&L)", (s, e) => ShelfShowInExplorer(archive.FullPath), archive != null);   // 書庫のファイルを選んだ状態（F74）
            AddOpenWithItem();
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("コピー(&C)", async (s, e) => await CopyArchiveItemsAsync(), files, "Ctrl+C");
            AddItem("パスをコピー(&H)", (s, e) => CopyPaths(CopyablePaths(SelectedListItems())));   // 「書庫のパス\中のパス」（F73）
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("親フォルダ／書庫の削除(&B)", (s, e) => CmdDeleteParentArchive(), FindParentArchiveFile() != null);
        }

        /// <summary>空白部のメニュー。</summary>
        private void BuildBlankMenu(ViewItem location)
        {
            bool realLocation = location.Kind == ViewItemKind.Folder;
            if (realLocation)
            {
                AddItem("貼り付け(&P)", (s, e) => CmdPaste(), FileOperations.CanPaste(), "Ctrl+V");
                AddItem("エクスプローラで開く(&L)", (s, e) => CmdShowInExplorer());   // 今のフォルダ（F74）
                _listMenu.Items.Add(new ToolStripSeparator());
            }
            _listMenu.Items.Add(BuildSortSubMenu());
            if (realLocation)
            {
                AddItem("最新の情報に更新(&E)", (s, e) => RefreshParentAndList(), true, "F5");   // F5・ツールバーと同じ（B53）
            }
        }

        /// <summary>「並べ替え」のサブメニュー（メニュー「表示」の並べ替えと同じ内容）。</summary>
        private ToolStripMenuItem BuildSortSubMenu()
        {
            var menu = new ToolStripMenuItem("並べ替え(&S)");
            ListSortSettings sort = GetSortSettings();
            string[] names = { "名前(&N)", "サイズ(&Z)", "更新日時(&D)", "作成日時(&C)", "種類(&T)" };
            for (int i = 0; i < SortColumnOrder.Length; i++)
            {
                SortColumn column = SortColumnOrder[i];
                var item = new ToolStripMenuItem(names[i]) { Checked = column == sort.Column };
                item.Click += (s, e) => SetSortColumn(column);
                menu.DropDownItems.Add(item);
            }
            menu.DropDownItems.Add(new ToolStripSeparator());
            var asc = new ToolStripMenuItem("昇順(&A)") { Checked = !sort.Descending };
            asc.Click += (s, e) => SetSortDescending(false);
            var desc = new ToolStripMenuItem("降順(&E)") { Checked = sort.Descending };
            desc.Click += (s, e) => SetSortDescending(true);
            menu.DropDownItems.Add(asc);
            menu.DropDownItems.Add(desc);
            menu.DropDownItems.Add(new ToolStripSeparator());
            var first = new ToolStripMenuItem("フォルダを先頭にまとめる(&F)") { Checked = sort.FoldersFirst };
            first.Click += (s, e) => SetFoldersFirst(!GetSortSettings().FoldersFirst);
            menu.DropDownItems.Add(first);
            var archives = new ToolStripMenuItem("書庫もフォルダと一緒にまとめる(&R)") { Checked = sort.ArchivesWithFolders, Enabled = sort.FoldersFirst };
            archives.Click += (s, e) => _archivesWithFoldersItem.PerformClick();   // メニュー「表示 → 並べ替え」と同じ処理（F11）
            menu.DropDownItems.Add(archives);
            return menu;
        }

        // ---- 操作 ----

        /// <summary>選択中の項目が、すべて実在のファイル・フォルダなら、そのパス。そうでなければ null。</summary>
        private List<string> RealSelectedPaths()
        {
            var paths = new List<string>();
            foreach (ViewItem item in SelectedListItems())
            {
                if (item.IsInArchive || !(File.Exists(item.FullPath) || Directory.Exists(item.FullPath)))
                {
                    return null;
                }
                paths.Add(item.FullPath);
            }
            return paths.Count > 0 ? paths : null;
        }

        /// <summary>貼り付け先。フォルダを 1 つだけ選んでいればそのフォルダ、そうでなければ今開いているフォルダ。実フォルダでなければ null。</summary>
        private string PasteTargetFolder()
        {
            List<ViewItem> selected = SelectedListItems();
            if (selected.Count == 1 && selected[0].Kind == ViewItemKind.Folder && Directory.Exists(selected[0].FullPath))
            {
                return selected[0].FullPath;
            }
            ViewItem location = _location;
            if (location != null && location.Kind == ViewItemKind.Folder && Directory.Exists(location.FullPath))
            {
                return location.FullPath;
            }
            return null;
        }

        /// <summary>開く: フォルダ・書庫はその中へ、画像は表示、そのほかのファイルは関連付けのアプリで開く。</summary>
        private async void CmdOpen()
        {
            bool navigated = false;
            foreach (ViewItem item in SelectedListItems())
            {
                bool image = !item.IsContainer && AppSettings.Instance.IsShowable(item.Extension.ToLowerInvariant());
                if (item.IsContainer || image)
                {
                    if (!navigated)
                    {
                        navigated = true;
                        if (item.IsContainer)
                        {
                            GoToLocation(item);   // 本棚表示なら、本棚ツリーの中で（F32）
                        }
                        else
                        {
                            ShowPicture(item);
                        }
                    }
                    continue;
                }
                await OpenWithAssociationAsync(item);
            }
        }

        private async void CmdOpenWithAssociation()
        {
            foreach (ViewItem item in SelectedListItems())
            {
                await OpenWithAssociationAsync(item);
            }
        }

        /// <summary>関連付けのアプリで開く。書庫内のファイルは、一時フォルダへ取り出してから開く。</summary>
        private async System.Threading.Tasks.Task OpenWithAssociationAsync(ViewItem item)
        {
            try
            {
                string path = await ResolveLaunchPathAsync(item);
                if (path != null)
                {
                    FileOperations.OpenWithAssociation(path);
                    _statusLabel.Text = "";
                }
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"開けません: {ex.Message}";
            }
        }

        /// <summary>切り取り・コピー。選択中の実ファイルをクリップボードへ。</summary>
        private void CmdCopy(bool cut)
        {
            List<string> paths = RealSelectedPaths();
            if (paths == null)
            {
                if (!cut && SelectedListItems().Any(i => i.IsInArchive))
                {
                    _ = CopyArchiveItemsAsync();   // 書庫内のコピー（取り出して、クリップボードへ）
                }
                return;
            }
            try
            {
                FileOperations.SetClipboard(paths, cut);
                _statusLabel.Text = cut ? $"{paths.Count} 件を切り取りました" : $"{paths.Count} 件をコピーしました";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"クリップボードを使えません: {ex.Message}";
            }
        }

        /// <summary>貼り付け。</summary>
        private void CmdPaste()
        {
            string target = PasteTargetFolder();
            if (target == null || !FileOperations.CanPaste())
            {
                return;
            }
            try
            {
                int count = FileOperations.Paste(target);
                RefreshTreeChildren(_location?.FullPath);   // 貼り付けたフォルダを、ツリーへ反映
                _statusLabel.Text = count > 0 ? $"{count} 件を貼り付けました" : "";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"貼り付けできません: {ex.Message}";
            }
        }

        /// <summary>削除（ごみ箱へ）。確認してから行う。</summary>
        private void CmdDelete()
        {
            if (RefuseListDeleteInTile())   // F90
            {
                return;
            }
            List<string> paths = RealSelectedPaths();
            if (paths == null)
            {
                return;
            }
            string message = paths.Count == 1
                ? $"「{Path.GetFileName(paths[0])}」をごみ箱へ移しますか。"
                : $"選択した {paths.Count} 件をごみ箱へ移しますか。";
            if (MessageBox.Show(this, message, "削除の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                FileOperations.Delete(paths);
                RefreshTreeChildren(_location?.FullPath);   // 削除したフォルダ・書庫を、ツリーから消す
                _statusLabel.Text = "";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"削除できません: {ex.Message}";
            }
        }

        /// <summary>名前の変更（一覧の項目名を編集状態にする）。</summary>
        private void CmdRename()
        {
            if (listView1.SelectedIndices.Count == 1 && RealSelectedPaths() != null)
            {
                listView1.Items[listView1.SelectedIndices[0]].BeginEdit();
            }
        }

        /// <summary>プロパティ（シェルのプロパティの画面）。</summary>
        private void CmdProperties()
        {
            List<string> paths = RealSelectedPaths();
            if (paths == null || paths.Count != 1)
            {
                return;
            }
            try
            {
                FileOperations.ShowProperties(paths[0]);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"プロパティを開けません: {ex.Message}";
            }
        }

        /// <summary>エクスプローラで開く。選択中の実ファイルは選択した状態で、なければ今のフォルダを開く。</summary>
        private void CmdShowInExplorer()
        {
            List<string> paths = RealSelectedPaths();
            string target = paths != null ? paths[0] : (_location != null && Directory.Exists(_location.FullPath) ? _location.FullPath : null);
            if (target == null)
            {
                return;
            }
            try
            {
                FileOperations.ShowInExplorer(target);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"エクスプローラを開けません: {ex.Message}";
            }
        }

        /// <summary>書庫内の選択項目を、一時フォルダへ取り出して、クリップボードへコピーする（貼り付けで、取り出し先へコピーされる）。</summary>
        private async System.Threading.Tasks.Task CopyArchiveItemsAsync()
        {
            var paths = new List<string>();
            try
            {
                foreach (ViewItem item in SelectedListItems())
                {
                    string path = await ResolveLaunchPathAsync(item);
                    if (path == null)
                    {
                        return;
                    }
                    paths.Add(path);
                }
                if (paths.Count > 0)
                {
                    FileOperations.SetClipboard(paths, false);
                    _statusLabel.Text = $"{paths.Count} 件を書庫から取り出して、コピーしました";
                }
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"コピーできません: {ex.Message}";
            }
        }

        /// <summary>今開いている書庫（書庫内書庫なら、いちばん外側の書庫ファイル）の、実ファイル。書庫の外なら null。</summary>
        private ViewItem FindParentArchiveFile()
        {
            for (ViewItem item = _location; item != null; item = item.Parent)
            {
                if (item.Kind == ViewItemKind.Archive && File.Exists(item.FullPath))
                {
                    return item;
                }
            }
            return null;
        }

        /// <summary>
        /// 今開いている書庫のファイルを、確認してからごみ箱へ移す。先に、書庫に入る前の場所（履歴の戻る先）へ移る（F89）。
        /// 戻れる場所が無ければ、書庫のあるフォルダへ。
        /// </summary>
        private async void CmdDeleteParentArchive()
        {
            ViewItem archive = FindParentArchiveFile();
            if (archive == null)
            {
                return;
            }
            string path = archive.FullPath;
            string folder = Path.GetDirectoryName(path);
            if (MessageBox.Show(this, $"書庫「{Path.GetFileName(path)}」をごみ箱へ移しますか。", "書庫の削除の確認",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                // 書庫から出てから、削除する（移動の終わりを待つ。T16）。その書庫と書庫の中の場所は、戻る先にしない
                if (!await GoBackSkippingAsync(path, ++_historyMoveSerial))
                {
                    await NavigateToPathAsync(folder);
                }
                FileOperations.Delete(new[] { path });
                _folderTree.RefreshPath(folder);   // 削除した書庫を、ツリーから消す（外での変更の見張りでも消える）
                _statusLabel.Text = "";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"書庫を削除できません: {ex.Message}";
            }
        }
    }
}
