using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚（F32）の画面の操作。本棚バー・本棚ツリーの右クリックメニュー・キー・その場での名前の変更と、shelf.json への保存。
    /// 操作そのものは FormMain.ShelfEdit.cs（本棚・登録項目の操作、整理）と FormMain.ShelfAdd.cs（登録・ドラッグ＆ドロップ）。
    /// </summary>
    public partial class FormMain
    {
        private ContextMenuStrip _shelfMenu;
        private ToolStripItem _shelfAddButton, _shelfCleanButton;
        private bool _cleaning;               // 整理の最中（重ねない）

        /// <summary>右クリック・キー・名前の変更・ドラッグ＆ドロップ・F5 を登録する（開閉・F2 は部品が行う）。</summary>
        private void InitShelfMenu()
        {
            _shelfMenu = new ContextMenuStrip();
            _shelfTree.MenuRequested += ShowShelfMenu;
            _shelfTree.Tree.KeyDown += OnShelfKeyDown;
            _shelfTree.RenameRequested += OnShelfRenameRequested;
            _shelfTree.RefreshRequested += CmdRefreshShelfNode;
            _shelfTree.NodeDragOver += OnShelfDragOver;   // FormMain.ShelfAdd.cs
            _shelfTree.NodeDragDrop += OnShelfDragDrop;
        }

        // ---- 本棚バー ----

        /// <summary>本棚表示のときだけ、ツリーの上端に出すバー（新しい本棚・追加 ▾・整理・更新）。</summary>
        private ToolStrip BuildShelfBar()
        {
            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, RenderMode = ToolStripRenderMode.System };
            var create = ToolGlyphs.Button(ToolGlyphs.NewShelf, "新しい本棚");
            create.Click += (s, e) => CmdNewShelf(null);
            var add = new ToolStripDropDownButton(ToolGlyphs.Add) { Font = ToolGlyphs.IconFont, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "選んでいる本棚に追加", AccessibleName = "選んでいる本棚に追加", AutoToolTip = false };
            var addFolder = new ToolStripMenuItem("フォルダを選んで追加(&F)...") { Font = SystemFonts.MenuFont };
            addFolder.Click += (s, e) => CmdAddFolderByDialog();
            var addArchive = new ToolStripMenuItem("書庫を選んで追加(&A)...") { Font = SystemFonts.MenuFont };
            addArchive.Click += (s, e) => CmdAddArchiveByDialog();
            add.DropDownItems.Add(addFolder);
            add.DropDownItems.Add(addArchive);
            var clean = ToolGlyphs.Button(ToolGlyphs.Clean, "整理（選んでいる本棚の、存在しない項目を外す）");
            clean.Click += async (s, e) => await CmdCleanShelfAsync(_shelfTree.SelectedShelf);
            var refresh = ToolGlyphs.Button(ToolGlyphs.Refresh, "最新の情報に更新 (F5)");
            refresh.Click += (s, e) => CmdRefreshShelfNode(_shelfTree.SelectedNode);
            // テキストの書き出し・取り込み（F39）
            var text = new ToolStripDropDownButton(ToolGlyphs.ImportExport) { Font = ToolGlyphs.IconFont, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "本棚の書き出し・取り込み", AccessibleName = "本棚の書き出し・取り込み", AutoToolTip = false };
            var export = new ToolStripMenuItem("本棚を書き出す(&X)...") { Font = SystemFonts.MenuFont };
            export.Click += (s, e) => CmdExportShelf(_shelfTree.SelectedShelf);
            var import = new ToolStripMenuItem("本棚に取り込む(&I)...") { Font = SystemFonts.MenuFont };
            import.Click += (s, e) => CmdImportShelf(_shelfTree.SelectedShelf);
            text.DropDownItems.Add(export);
            text.DropDownItems.Add(import);
            var fromText = new ToolStripMenuItem("テキストから新しい本棚を作る(&T)...") { Font = SystemFonts.MenuFont };
            fromText.Click += (s, e) => CmdNewShelfFromText();
            text.DropDownItems.Add(fromText);
            text.DropDownOpening += (s, e) => export.Enabled = _shelfTree.SelectedShelf != null;
            bar.Items.AddRange(new ToolStripItem[] { create, add, clean, refresh, text });
            _shelfAddButton = add;
            _shelfCleanButton = clean;
            UpdateShelfBar();
            return bar;
        }

        /// <summary>本棚を選んでいないときは、追加・整理を使えなくする。</summary>
        private void UpdateShelfBar()
        {
            if (_shelfAddButton == null || _shelfTree == null)
            {
                return;
            }
            bool shelf = _shelfTree.SelectedShelf != null;
            _shelfAddButton.Enabled = shelf;
            _shelfCleanButton.Enabled = shelf && !_cleaning;
        }

        // ---- 右クリックメニュー ----

        /// <summary>右クリックのメニューを出す。node は右クリックしたノード（選ばれている）、null なら空白部。</summary>
        private void ShowShelfMenu(FolderNode node, Point screen)
        {
            _shelfMenu.Items.Clear();
            switch (node?.Item)
            {
                case ShelfItem shelf:
                    BuildShelfNodeMenu(node, shelf.Shelf);
                    break;
                case ShelfEntryItem entry:
                    BuildEntryNodeMenu(node, entry.Entry);
                    break;
                case ViewItem item:
                    BuildItemNodeMenu(node, item);
                    break;
                default:
                    AddShelfMenuItem("新しい本棚(&N)...", () => CmdNewShelf(null));
                    AddShelfMenuItem("テキストから新しい本棚を作る(&T)...", CmdNewShelfFromText);   // F39
                    break;
            }
            if (ShelfTree.ShelfOf(node) is Shelf owner)
            {
                // 本棚・登録項目・下の階層のどれでも、属する本棚の書き出し・取り込み（F39）
                if (_shelfMenu.Items.Count > 0)
                {
                    _shelfMenu.Items.Add(new ToolStripSeparator());
                }
                AddShelfMenuItem("本棚を書き出す(&X)...", () => CmdExportShelf(owner));
                AddShelfMenuItem("本棚に取り込む(&I)...", () => CmdImportShelf(owner));
                AddShelfMenuItem("テキストから新しい本棚を作る(&T)...", CmdNewShelfFromText);
            }
            if (_shelfMenu.Items.Count > 0)
            {
                _shelfMenu.Show(screen);
            }
        }

        private ToolStripMenuItem AddShelfMenuItem(string text, Action action, bool enabled = true, string shortcut = null)
        {
            var item = new ToolStripMenuItem(text) { Enabled = enabled, ShortcutKeyDisplayString = shortcut };
            item.Click += (s, e) => action();
            _shelfMenu.Items.Add(item);
            return item;
        }

        private void BuildShelfNodeMenu(FolderNode node, Shelf shelf)
        {
            int index = _shelfDoc.Shelves.IndexOf(shelf);
            AddShelfMenuItem("新しい本棚(&N)...", () => CmdNewShelf(null));
            AddShelfMenuItem("フォルダを選んで追加(&F)...", () => CmdAddFolderByDialog(shelf));
            AddShelfMenuItem("書庫を選んで追加(&A)...", () => CmdAddArchiveByDialog(shelf));
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("存在しない項目の削除(&E)", async () => await CmdCleanShelfAsync(shelf), !_cleaning);
            AddShelfMenuItem("最新の情報に更新(&G)", () => CmdRefreshShelfNode(node), true, "F5");
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("上へ移動(&U)", () => CmdMoveShelfNode(node, -1), index > 0);
            AddShelfMenuItem("下へ移動(&W)", () => CmdMoveShelfNode(node, +1), index < _shelfDoc.Shelves.Count - 1);
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("削除(&D)", () => CmdDeleteShelf(node, shelf), true, "Del");
            AddShelfMenuItem("名前の変更(&M)", () => BeginShelfRename(node), true, "F2");
        }

        private void BuildEntryNodeMenu(FolderNode node, ShelfEntry entry)
        {
            ShelfEntryState state = _shelfTree.GetState(entry);
            Shelf owner = ShelfTree.ShelfOf(node);
            int index = owner.Entries.IndexOf(entry);
            bool usable = state != ShelfEntryState.Missing && state != ShelfEntryState.Unavailable;
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)") { Enabled = usable };
            SetupOpenWithMenu(openWith, () => PathItems(entry.Path));
            AddShelfMenuItem("開く(&O)", () => OnShelfNodeActivated(node));   // Enter・ダブルクリックと同じ（F75）
            AddShelfMenuItem("関連付けで開く(&Q)", () => ShelfOpenWithAssociation(entry.Path), usable);   // F75
            AddShelfMenuItem("エクスプローラで開く(&L)", () => ShelfShowInExplorer(entry.Path), usable);
            AddShelfMenuItem("名前で検索(&S)", () => CmdSearchShelfEntry(entry));   // 見つからない項目でも使える（F72）
            _shelfMenu.Items.Add(openWith);
            _shelfMenu.Items.Add(MakeMoveToShelfMenu(owner, new List<ShelfEntry> { entry }));   // 見つからない項目も移せる（F82）
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("切り取り(&T)", () => ShelfCopy(entry.Path, true), usable, "Ctrl+X");
            AddShelfMenuItem("コピー(&C)", () => ShelfCopy(entry.Path, false), usable, "Ctrl+C");
            AddShelfMenuItem("パスをコピー(&H)", () => CopyPaths(new[] { entry.Path }));   // 見つからない項目でも、登録したパスを写す（F73）
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("上へ移動(&U)", () => CmdMoveShelfNode(node, -1), index > 0);
            AddShelfMenuItem("下へ移動(&W)", () => CmdMoveShelfNode(node, +1), index < owner.Entries.Count - 1);
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("本棚から外す(&D)", () => CmdRemoveEntry(node, entry), true, "Del");
            AddShelfMenuItem("フォルダ・書庫の名前の変更(&N)...", () => CmdRenameShelfEntryOnDisk(entry), usable);   // F49
            AddShelfMenuItem("プロパティ(&R)", () => TreePropertiesOf(entry.Path), usable);
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("最新の情報に更新(&G)", () => CmdRefreshShelfNode(node), true, "F5");
            AddShelfMenuItem("存在しない項目の削除(&E)", async () => await CmdCleanShelfAsync(owner), !_cleaning);
        }

        /// <summary>パス（登録項目・検索の結果）を関連付けのアプリで開く（F75・F76）。項目を作れなければ、PathItems が警告を残す。</summary>
        private async void ShelfOpenWithAssociation(string path)
        {
            foreach (ViewItem item in PathItems(path))
            {
                await OpenWithAssociationAsync(item);
            }
        }

        /// <summary>実在のパスの閲覧項目（外部アプリへ渡す対象）。無ければ空。</summary>
        private List<ViewItem> PathItems(string path)
        {
            try
            {
                ViewItem item = FileSystemItem.FromPath(_items, null, path);
                return item != null ? new List<ViewItem> { item } : new List<ViewItem>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                AppLog.Warn("FormMain.ShelfMenu", $"項目を作れません: {path}", ex);
                return new List<ViewItem>();
            }
        }

        /// <summary>下の階層（フォルダ表示と同じ動作）。書庫内のノードには、フォルダ表示と同じくメニューを出さない。</summary>
        private void BuildItemNodeMenu(FolderNode node, ViewItem item)
        {
            if (item.IsInArchive)
            {
                return;
            }
            bool real = IsRealPath(item.FullPath);
            bool canChange = real && ItemOperations.CanRename(item);   // ドライブ・共有の根は、消さない・名前を変えない
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)") { Enabled = real };
            SetupOpenWithMenu(openWith, () => new List<ViewItem> { item });
            AddShelfMenuItem("開く(&O)", () => OnShelfNodeActivated(node));   // Enter・ダブルクリックと同じ（F75）
            AddShelfMenuItem("関連付けで開く(&Q)", async () => await OpenWithAssociationAsync(item), real);   // F75
            AddShelfMenuItem("エクスプローラで開く(&L)", () => ShelfShowInExplorer(item.FullPath), real);
            _shelfMenu.Items.Add(openWith);
            AddShelfMenuItem("名前で検索(&S)", () => CmdSearchTreeItem(item), real && TreeSearchName(item) != null);   // F77
            _shelfMenu.Items.Add(MakeAddToShelfMenu(IsShelfCandidate(item) ? new List<string> { item.FullPath } : null));
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("切り取り(&T)", () => ShelfCopy(item.FullPath, true), real, "Ctrl+X");
            AddShelfMenuItem("コピー(&C)", () => ShelfCopy(item.FullPath, false), real, "Ctrl+C");
            AddShelfMenuItem("パスをコピー(&H)", () => CopyPaths(new[] { item.FullPath }), real);   // F73
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("削除(&D)", () => CmdDeleteItemNode(node, item), canChange, DeleteKeyLabel);   // F51
            AddShelfMenuItem("名前の変更(&M)", () => BeginShelfRename(node), canChange, "F2");   // F49
            AddShelfMenuItem("プロパティ(&R)", () => TreePropertiesOf(item.FullPath), real);
            _shelfMenu.Items.Add(new ToolStripSeparator());
            AddShelfMenuItem("最新の情報に更新(&G)", () => CmdRefreshShelfNode(node), true, "F5");
        }

        // ---- キー・名前の変更 ----

        /// <summary>Delete・Ctrl+C・Ctrl+X（部品が使わないキー。開閉・F2・F5 は部品と口で扱う）。</summary>
        private void OnShelfKeyDown(object sender, KeyEventArgs e)
        {
            FolderNode node = _shelfTree.SelectedNode;
            if (node == null)
            {
                return;
            }
            if (e.KeyCode == Keys.Delete)
            {
                ShelfDelete(node);
                e.Handled = true;
            }
            else if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.X))
            {
                string path = ShelfTree.PathOf(node);
                if (path != null && !node.Item.IsInArchive)
                {
                    ShelfCopy(path, e.KeyCode == Keys.X);
                }
                e.Handled = true;
            }
        }

        /// <summary>Delete: 本棚は削除、登録項目は本棚から外す、下の階層はごみ箱へ。</summary>
        private void ShelfDelete(FolderNode node)
        {
            switch (node.Item)
            {
                case ShelfItem shelf:
                    CmdDeleteShelf(node, shelf.Shelf);
                    break;
                case ShelfEntryItem entry:
                    CmdRemoveEntry(node, entry.Entry);
                    break;
                case ViewItem item when DeleteKeyDeletes && !item.IsInArchive && ItemOperations.CanRename(item) && IsRealPath(item.FullPath):
                    CmdDeleteItemNode(node, item);   // ファイルを消すので、Delete キーの設定に従う（F51）
                    break;
            }
        }

        /// <summary>その場での名前の変更を始める（本棚の名前・下の階層のディスク上の名前。F49。登録項目は変えない。B56）。</summary>
        private void BeginShelfRename(FolderNode node)
        {
            _shelfTree.BeginRename(node);   // 始めてよいか・初めの文字は、本棚のツリーの口が決める
        }

        /// <summary>その場の編集を確定した（取りやめ・変えていないときは来ない）。</summary>
        private void OnShelfRenameRequested(FolderNode node, string newName)
        {
            switch (node.Item)
            {
                case ShelfItem shelfItem:
                    Shelf shelf = shelfItem.Shelf;
                    string label = newName.Trim();
                    string error = ValidateShelfName(label, shelf);
                    if (error != null)
                    {
                        _statusLabel.Text = error;
                        return;
                    }
                    shelf.Name = label;   // 前後の空白を除いた名前
                    _shelfTree.NameChanged(node);
                    if (ReferenceEquals(_shelfTree.SelectedNode, node))
                    {
                        SetTitle($"本棚: {shelf.Name}");
                    }
                    break;
                default:
                    RenameShelfItemNode(node, node.Item, newName);   // 下の階層はディスク上の名前（FormMain.ShelfRename.cs）
                    return;
            }
            SaveShelf();
        }

        /// <summary>本棚の名前を確かめる。受け付けないときは理由を返す。except は、名前を変えようとしている本棚自身。</summary>
        private string ValidateShelfName(string name, Shelf except)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "本棚の名前を入れてください";
            }
            Shelf same = _shelfDoc.FindShelf(name.Trim());
            return same != null && !ReferenceEquals(same, except) ? $"同じ名前の本棚があります: {name.Trim()}" : null;
        }

        // ---- 保存 ----

        /// <summary>shelf.json へ保存する。失敗したら知らせる（変更はメモリ上に残り、次の変更のときに保存し直す）。</summary>
        private void SaveShelf()
        {
            ScheduleShelfListRefresh();   // 本棚を変えたら、本棚の一覧も合わせる（F40。保存に失敗しても、メモリ上の変更は出す）
            try
            {
                ShelfStore.Save(_shelfDoc);
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.ShelfMenu", "shelf.json を保存できません", ex);
                _statusLabel.Text = $"本棚を保存できません: {ex.Message}";
                MessageBox.Show(this, $"本棚を保存できません。\n{ex.Message}", "本棚", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
