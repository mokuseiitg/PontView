using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 本棚を選んだときの一覧（F40）。本棚の登録項目を一覧の行（Tag は ShelfEntry）にし、一覧から開く・外す・表示名を変えるなどを行う。
    /// 名前・種類・場所・登録日時はディスクを読まずにすぐ出し、サイズ・日時・有る/無いは背景で調べてから入れる。
    /// 並びは、フォルダ用・書庫内用とは別の「本棚の一覧用」（既定は登録順）として覚える。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>背景で調べた登録項目の値（サイズ・日時）。一度調べたものは覚え、F5 で調べ直す。</summary>
        private readonly record struct ShelfEntryInfo(long Size, DateTime? Modified, DateTime? Created);

        private Shelf _shelfListShelf;   // 一覧に登録項目を並べている本棚（並べていなければ null）
        private readonly HashSet<ShelfEntry> _shelfFilling = new HashSet<ShelfEntry>();   // 背景で調べている最中の登録項目
        private bool _shelfListRefreshPending;

        private ToolStripMenuItem _sortOrderItem, _sortAddedItem;
        private readonly Dictionary<ShelfEntry, ShelfEntryInfo> _shelfInfos = new Dictionary<ShelfEntry, ShelfEntryInfo>();

        /// <summary>登録日時の列・並べ替えのメニュー・一覧のキーとドロップを用意する。InitShelfMenu の後に呼ぶ。</summary>
        private void InitShelfList()
        {

            // メニュー「表示 → 並べ替え」の「種類」の次に「登録順」「登録日時」（本棚の一覧のときだけ見せる）
            ToolStripMenuItem typeItem = _sortColumnItems[_sortColumnItems.Length - 1];
            ToolStrip sortMenu = typeItem.Owner;
            _sortOrderItem = new ToolStripMenuItem("登録順(&O)") { Visible = false };
            _sortOrderItem.Click += (s, e) => SetSortColumn(SortColumn.Order);
            _sortAddedItem = new ToolStripMenuItem("登録日時(&G)") { Visible = false };
            _sortAddedItem.Click += (s, e) => SetSortColumn(SortColumn.Added);
            int at = sortMenu.Items.IndexOf(typeItem) + 1;
            sortMenu.Items.Insert(at, _sortAddedItem);
            sortMenu.Items.Insert(at, _sortOrderItem);

            // Enter で開く。Enter はダイアログ用のキーとして先に処理されるので、入力のキーとして受ける（検索表示と同じ）
            _shelfList.View.PreviewKeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.IsInputKey = true;
                }
            };
            _shelfList.View.KeyDown += OnShelfListKeyDown;

            // 外からのドロップで登録する
            _shelfList.View.AllowDrop = true;
            _shelfList.View.DragEnter += OnShelfListDragOver;
            _shelfList.View.DragOver += OnShelfListDragOver;
            _shelfList.View.DragDrop += OnShelfListDragDrop;
        }

        // ---- 一覧に出す・やめる ----

        /// <summary>
        /// 本棚の登録項目を、本棚の一覧に並べる（本棚のパネルを出しているときに呼ぶ）。
        /// 本棚の一覧は登録項目だけで、フォルダ・書庫の中は出さない（T22 の K9）。場所の列・登録日時の列は一覧が持つ。
        /// </summary>
        private void ShowShelfList(Shelf shelf)
        {
            _shelfListShelf = shelf;
            ReplaceRows(_shelfList, shelf.Entries.Select((entry, i) => MakeShelfRow(NewRow(entry), entry, i)).ToList());
            ApplySortCore(_shelfList);   // 本棚の一覧用の並びで出す（並べ替えの記号・メニューも合わせる）
            if (ShelfTreeActive)
            {
                SetTitle($"本棚: {shelf.Name}");   // 右ペインの本棚（F56）は、左のタイトルに触らない
            }
            _ = FillShelfRowsAsync(shelf);
        }

        /// <summary>本棚の一覧を空にする（本棚のツリーで何も選んでいないとき）。</summary>
        private void ClearShelfList()
        {
            _shelfListShelf = null;
            _shelfList.SetRows(new List<ListRow>());
            _shelfList.ShowRows(null);
            if (ShelfTreeActive)
            {
                SetTitle("");   // 場所が無いので、タイトルは「PontView 0.1.0」だけ（F55）
            }
        }

        /// <summary>並べ替えのメニューの「登録順」「登録日時」を、本棚の一覧のときだけ見せる（UpdateSortMenu から呼ぶ）。</summary>
        private void UpdateShelfSortMenu(ListSortSettings s)
        {
            if (_sortOrderItem == null)
            {
                return;
            }
            bool shelfList = ShelfTreeActive;   // 本棚のパネルを出しているときだけ（T22）
            _sortOrderItem.Visible = _sortAddedItem.Visible = shelfList;
            _sortOrderItem.Checked = s.Column == SortColumn.Order;
            _sortAddedItem.Checked = s.Column == SortColumn.Added;
        }

        // ---- 行 ----

        /// <summary>登録項目の値を行に写す（ディスクは読まない。サイズ・日時は、背景で調べた分があれば入れる）。</summary>
        private ListRow MakeShelfRow(ListRow row, ShelfEntry entry, int order)
        {
            string ext = Path.GetExtension(entry.Path);
            bool archive = ext.Length > 0 && AppSettings.Instance.ArchveExtentions.Contains(ext.ToLowerInvariant());
            row.Name = entry.DisplayName;
            row.IsArchive = archive;
            row.IsFolder = !archive;
            row.Order = order;
            row.Location = Path.GetDirectoryName(entry.Path) ?? "";
            row.Added = entry.Added?.LocalDateTime;
            row.ImageIndex = _shelfTree.EntryIcon(entry);
            ApplyShelfState(row, entry, archive ? $"書庫（{ext.TrimStart('.').ToLowerInvariant()}）" : "フォルダ");
            return row;
        }

        /// <summary>有る/無い（本棚ツリーの状態）と、調べたサイズ・日時を行に写す。</summary>
        private void ApplyShelfState(ListRow row, ShelfEntry entry, string kind)
        {
            ShelfEntryState state = _shelfTree.GetState(entry);
            row.Dimmed = state == ShelfEntryState.Missing || state == ShelfEntryState.Unavailable;
            row.TypeName = state == ShelfEntryState.Missing ? "見つかりません"
                : state == ShelfEntryState.Unavailable ? "確かめられません"
                : kind;
            if (!row.Dimmed && _shelfInfos.TryGetValue(entry, out ShelfEntryInfo info))
            {
                row.Size = info.Size;
                row.Modified = info.Modified;
                row.Created = info.Created;
            }
            else
            {
                row.Size = -1;   // 空欄（まだ調べていない・無い）
                row.Modified = row.Created = null;
            }
        }

        /// <summary>
        /// 本棚の変更（登録・外す・表示名・並べ替え・本棚の名前）を一覧へ反映する。変更が続いても 1 回にまとめる（SaveShelf から呼ぶ）。
        /// </summary>
        private void ScheduleShelfListRefresh()
        {
            if (_shelfListShelf == null || _shelfListRefreshPending || !IsHandleCreated)
            {
                return;
            }
            _shelfListRefreshPending = true;
            BeginInvoke(new Action(() =>
            {
                _shelfListRefreshPending = false;
                RefreshShelfList(false);
            }));
        }

        /// <summary>
        /// 本棚の一覧を、今の登録項目で作り直す。選択・フォーカス・先頭の行は保つ（同じ登録項目の行を使い回す）。
        /// recheck なら、サイズ・日時と有る/無いを調べ直す（F5）。
        /// </summary>
        private void RefreshShelfList(bool recheck)
        {
            Shelf shelf = _shelfListShelf;
            if (shelf == null || IsDisposed)
            {
                return;
            }
            if (!_shelfDoc.Shelves.Contains(shelf))
            {
                return;   // 本棚が削除された（ツリーがほかのノードを選び、一覧もそこへ移る）
            }
            if (recheck)
            {
                foreach (ShelfEntry entry in shelf.Entries)
                {
                    _shelfInfos.Remove(entry);
                }
            }
            // 本棚の一覧を名指しで作り直す（フォルダ表示の間に本棚を変えても、ほかの一覧に触らない。T22）
            RowList.Selection keep = _shelfList.CaptureSelection();
            var rows = new List<ListRow>(shelf.Entries.Count);
            for (int i = 0; i < shelf.Entries.Count; i++)
            {
                ShelfEntry entry = shelf.Entries[i];
                rows.Add(MakeShelfRow(_shelfList.RowOfTag(entry) ?? NewRow(entry), entry, i));
            }
            rows.Sort(_shelfList.Comparer);
            _shelfList.SetRows(rows);
            bool suppress = _suppressSelectionShow;
            _suppressSelectionShow = true;
            try
            {
                _shelfList.ShowRows(keep);
            }
            finally
            {
                _suppressSelectionShow = suppress;
            }
            if (ShelfTreeActive)
            {
                SetTitle($"本棚: {shelf.Name}");
            }
            _ = FillShelfRowsAsync(shelf);
        }

        /// <summary>本棚ツリーの存在の確認の結果（灰色）を、一覧にも反映する。</summary>
        private void UpdateShelfListStates()
        {
            if (_shelfListShelf == null)
            {
                return;
            }
            RefreshShelfList(false);
        }

        /// <summary>
        /// まだ調べていない登録項目のサイズ・日時と有る/無いを、背景で調べて一覧に入れる（ネットワークは制限時間つき。UI を止めない）。
        /// ローカルの項目を先に調べて出し、ネットワークの項目はそのあと（届かない共有を待つ間も、ローカルの値を出す）。
        /// 調べた項目は、無い項目も含めて覚え、次からは調べない（F5 で調べ直す）。調べている最中の項目は重ねて調べない。
        /// </summary>
        private async Task FillShelfRowsAsync(Shelf shelf)
        {
            List<ShelfEntry> pending = shelf.Entries.Where(e => !_shelfInfos.ContainsKey(e) && !_shelfFilling.Contains(e)).ToList();
            var groups = new[]
            {
                pending.Where(e => !ShelfEntryChecker.IsNetwork(e.Path)).ToList(),
                pending.Where(e => ShelfEntryChecker.IsNetwork(e.Path)).ToList()
            };
            foreach (List<ShelfEntry> entries in groups.Where(g => g.Count > 0))
            {
                List<string> paths = entries.Select(e => e.Path).ToList();
                (ShelfEntryState[] states, ShelfEntryInfo[] infos) result;
                _shelfFilling.UnionWith(entries);
                try
                {
                    result = await Task.Run(() => ReadShelfInfos(paths));
                }
                catch (Exception ex)
                {
                    AppLog.Warn("FormMain.ShelfList", "本棚の一覧の項目を調べられません", ex);
                    _statusLabel.Text = $"本棚の項目を確かめられません: {ex.Message}";
                    return;
                }
                finally
                {
                    _shelfFilling.ExceptWith(entries);
                }
                if (IsDisposed)
                {
                    return;
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    _shelfInfos[entries[i]] = result.infos[i];
                    if (result.states[i] != ShelfEntryState.Unknown && shelf.Entries.Contains(entries[i]))
                    {
                        _shelfTree.SetState(entries[i], result.states[i]);   // ツリーの灰色も合わせる
                    }
                }
                if (ReferenceEquals(shelf, _shelfListShelf))
                {
                    RefreshShelfList(false);   // 調べた値で並べ直す（サイズ・日時で並べているとき）。もう調べた項目は調べない
                }
            }
        }

        /// <summary>背景で、有る/無いを確かめ（F32 の確認と同じ）、有る項目のサイズ・日時を読む。無い・読めない項目は空欄の値。</summary>
        private static (ShelfEntryState[] states, ShelfEntryInfo[] infos) ReadShelfInfos(List<string> paths)
        {
            ShelfEntryState[] states = ShelfEntryChecker.CheckAll(paths, CancellationToken.None);
            var infos = new ShelfEntryInfo[paths.Count];
            for (int i = 0; i < paths.Count; i++)
            {
                infos[i] = new ShelfEntryInfo(-1, null, null);
                if (states[i] != ShelfEntryState.Exists)
                {
                    continue;
                }
                try
                {
                    var file = new FileInfo(paths[i]);
                    if (file.Exists)
                    {
                        infos[i] = new ShelfEntryInfo(file.Length, file.LastWriteTime, file.CreationTime);
                    }
                    else
                    {
                        var folder = new DirectoryInfo(paths[i]);
                        infos[i] = new ShelfEntryInfo(-1, folder.LastWriteTime, folder.CreationTime);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
                {
                    AppLog.Warn("FormMain.ShelfList", $"本棚の項目の情報を読めません: {paths[i]}", ex);
                }
            }
            return (states, infos);
        }

        // ---- 一覧での操作 ----

        /// <summary>選んでいる行の登録項目（表示順）。</summary>
        private List<ShelfEntry> SelectedShelfEntries()
        {
            return SelectedRows().Select(r => r.Tag).OfType<ShelfEntry>().ToList();
        }

        /// <summary>登録項目を開く（フォルダのパネルに切り替えて、その場所を開く。T22 の D2）。</summary>
        private void OpenShelfListEntry(ShelfEntry entry)
        {
            OpenShelfEntry(_shelfTree.FindEntryNode(entry), entry, null);
        }

        private void OnShelfListKeyDown(object sender, KeyEventArgs e)
        {
            if (_shelfListShelf == null)
            {
                return;
            }
            List<ShelfEntry> selected = SelectedShelfEntries();
            if (e.KeyCode == Keys.Enter && selected.Count > 0)
            {
                e.Handled = e.SuppressKeyPress = true;
                OpenShelfListEntry(selected[0]);
            }
            else if (e.KeyCode == Keys.Delete && selected.Count > 0)
            {
                e.Handled = true;
                RemoveShelfListEntries(selected);
            }
            else if (e.KeyCode == Keys.F2)
            {
                e.Handled = true;   // 登録項目の名前は変えない（B56）
            }
            else if (e.Control && e.KeyCode == Keys.C && selected.Count > 0)
            {
                e.Handled = true;
                CopyShelfListEntries(selected);
            }
            else if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                RefreshShelfList(true);   // 有る/無いとサイズ・日時を調べ直す
            }
        }

        /// <summary>選んだ登録項目を本棚から外す（確認を出す。フォルダ・書庫そのものは消えない）。</summary>
        private void RemoveShelfListEntries(List<ShelfEntry> entries)
        {
            Shelf shelf = _shelfListShelf;
            string what = entries.Count == 1 ? $"「{entries[0].DisplayName}」" : $"選んだ {entries.Count} 件";
            string message = $"{what}を本棚「{shelf.Name}」から外しますか。\nフォルダ・書庫そのものは消えません。";
            if (MessageBox.Show(this, message, "本棚から外す", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            RemoveEntries(shelf, entries);
            SaveShelf();   // 一覧も作り直す（ScheduleShelfListRefresh）
            _statusLabel.Text = entries.Count == 1
                ? $"本棚「{shelf.Name}」から外しました: {entries[0].DisplayName}"
                : $"本棚「{shelf.Name}」から {entries.Count} 件を外しました";
        }

        private void CopyShelfListEntries(List<ShelfEntry> entries)
        {
            try
            {
                FileOperations.SetClipboard(entries.Select(x => x.Path), false);
                _statusLabel.Text = $"{entries.Count} 件をコピーしました";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"クリップボードを使えません: {ex.Message}";
            }
        }

        // ---- 右クリックメニュー ----

        /// <summary>本棚の一覧の右クリックメニュー（OnListMenuOpening から呼ぶ）。blank は空白部の右クリック。</summary>
        private void BuildShelfListMenu(bool blank)
        {
            Shelf shelf = _shelfListShelf;
            List<ShelfEntry> selected = blank ? new List<ShelfEntry>() : SelectedShelfEntries();
            if (selected.Count == 0)
            {
                AddItem("新しい本棚(&N)...", (s, e) => CmdNewShelf(null));
                AddItem("本棚に取り込む(&I)...", (s, e) => CmdImportShelf(shelf));
                AddItem("テキストから新しい本棚を作る(&T)...", (s, e) => CmdNewShelfFromText());
                AddItem("本棚を書き出す(&X)...", (s, e) => CmdExportShelf(shelf));
                _listMenu.Items.Add(new ToolStripSeparator());
                AddItem("存在しない項目の削除(&E)", async (s, e) => await CmdCleanShelfAsync(shelf), !_cleaning);
                AddItem("最新の情報に更新(&G)", (s, e) => RefreshShelfList(true), true, "F5");
                return;
            }
            ShelfEntry first = selected[0];
            bool single = selected.Count == 1;
            List<ShelfEntry> usable = selected.Where(IsUsableEntry).ToList();
            bool firstUsable = IsUsableEntry(first);

            AddItem("開く(&O)", (s, e) => OpenShelfListEntry(first), single, "Enter");
            AddItem("関連付けで開く(&Q)", (s, e) => ShelfOpenWithAssociation(first.Path), single && firstUsable);   // F76
            AddItem("エクスプローラで開く(&L)", (s, e) => ShelfShowInExplorer(first.Path), single && firstUsable);
            AddItem("名前で検索(&S)", (s, e) => CmdSearchShelfEntry(first), single);   // 見つからない項目でも使える（F72）
            var openWith = new ToolStripMenuItem("アプリケーションから開く(&A)") { Enabled = single && firstUsable };
            SetupOpenWithMenu(openWith, () => PathItems(first.Path));   // FormMain.ShelfMenu.cs
            _listMenu.Items.Add(openWith);
            _listMenu.Items.Add(MakeMoveToShelfMenu(shelf, selected));   // 選んだものをまとめて移す（F82）
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("コピー(&C)", (s, e) => CopyShelfListEntries(usable), usable.Count > 0, "Ctrl+C");
            AddItem("パスをコピー(&H)", (s, e) => CopyPaths(selected.Select(x => x.Path)));   // 見つからない項目も含めて写す（F73）
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("本棚から外す(&D)", (s, e) => RemoveShelfListEntries(selected), true, "Del");
            AddItem("プロパティ(&R)", (s, e) => TreePropertiesOf(first.Path), single && firstUsable);
            _listMenu.Items.Add(new ToolStripSeparator());
            AddItem("存在しない項目の削除(&E)", async (s, e) => await CmdCleanShelfAsync(shelf), !_cleaning);
            AddItem("最新の情報に更新(&G)", (s, e) => RefreshShelfList(true), true, "F5");
        }

        /// <summary>開ける（無い・確かめられないではない）登録項目か。</summary>
        private bool IsUsableEntry(ShelfEntry entry)
        {
            ShelfEntryState state = _shelfTree.GetState(entry);
            return state != ShelfEntryState.Missing && state != ShelfEntryState.Unavailable;
        }

        // ---- ドロップで登録 ----

        private void OnShelfListDragOver(object sender, DragEventArgs e)
        {
            e.Effect = _shelfListShelf != null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnShelfListDragDrop(object sender, DragEventArgs e)
        {
            Shelf shelf = _shelfListShelf;
            if (shelf != null && e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
            {
                // ドラッグ元（エクスプローラ）を待たせないよう、登録はドロップの処理が戻ってから行う（本棚ツリーと同じ）
                BeginInvoke(new Action(() => AddEligible(shelf, paths)));
            }
        }
    }
}
