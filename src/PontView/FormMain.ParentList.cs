using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// ツリーの代わりに出す、親フォルダの一覧（F83）。今の場所の親（書庫の中なら、いちばん外の書庫の親フォルダ）の
    /// フォルダ・書庫を並べ、選んだら下の一覧に開く。場所の移動はいつもツリーを通す（隠れたツリーが選び、ShowLocation が動く）。
    /// 一覧は置き場所に依存させない（ポイントで出すペインへ移すときは、置き場所を付け替えるだけ）。
    /// 右クリック・キー・名前の変更は FormMain.ParentListMenu.cs、見張りは FormMain.ParentListWatch.cs。
    /// </summary>
    public partial class FormMain
    {
        private const int ParentKeySelectDelayMs = 200;   // キーで移る間は、止まってから開く（ツリーと同じ）
        private const string ParentRootsKey = "<roots>";  // 親が無い（ツリーの最上位を並べる）ときの親の印

        private RowList _parentList;
        private ViewItem _parentOf;          // 親の一覧が出す親（null はツリーの最上位）
        private ViewItem _parentAnchor;      // 今の場所の、親の一覧での項目（選んでおく行）
        private string _parentKey;           // 出したい親の印（パス。最上位は ParentRootsKey）
        private string _parentRowsKey;       // 今出している行の親の印（無ければ null）
        private bool _parentLoaded;          // 出している行が、今の親の新しい中身か（false なら、出すときに読み直す）
        private bool _parentLoading;         // 読み込み中（前後のボタンを押せなくする）
        private CancellationTokenSource _parentCts;
        private bool _parentSyncing;         // 行をプログラムで選んでいる間（選択の通知で移動しない）
        private bool _restoringParentColumns;
        private ListRow _parentPendingRow;   // キーで選んだ行（止まってから開く）
        private System.Windows.Forms.Timer _parentKeyTimer;

        /// <summary>親の一覧を出す設定か（ツリーの場所が出ているときだけ）。前後のボタンの相手を決める。</summary>
        private bool ParentListShown => AppSettings.Instance.ShowParentList && AppSettings.Instance.ShowTreePane;

        /// <summary>親の一覧が働くときか（フォルダ表示で、出す設定）。働かない間は読まず、見張らない。</summary>
        private bool ParentListActive => ParentListShown && !_shelfView && !_searchView;

        /// <summary>親の一覧を作り、フォルダのパネルの上（ツリーと同じ所）に置く。InitFilerPanels から、一覧を作ったあとに呼ぶ。</summary>
        private void CreateParentList()
        {
            _parentList = new RowList("parentList") { Dock = DockStyle.Fill, Visible = false };
            ListView view = _parentList.View;
            view.Name = "parentListView";   // UI オートメーションで見分ける名前
            view.MultiSelect = false;
            view.LabelEdit = true;          // 名前の変更（F2・メニュー・選んでいる行のもう一度のクリック。D23）
            foreach (ColumnHeader column in _folderList.View.Columns)
            {
                view.Columns.Add(new ColumnHeader { Text = column.Text, TextAlign = column.TextAlign, Width = column.Width });
            }
            view.Columns[columnHeaderUpdateTime.Index].DisplayIndex = 1;   // 名前の右に更新日時（狭い幅で名前と更新日時が見える。D5）
            _parentList.ItemFactory = row =>
            {
                ListViewItem item = MakeRowItem(_parentList, row);
                QueryRowIcon(row, _parentList);   // 項目ごとのアイコンが要る行（PC の下のドライブなど）
                return item;
            };
            _parentList.Comparer.Apply(AppSettings.Instance.ParentListSort);
            view.ItemSelectionChanged += OnParentSelectionChanged;
            view.ColumnClick += OnParentColumnClick;
            view.ColumnWidthChanged += (s, e) => RememberParentColumnWidths();
            _parentKeyTimer = new System.Windows.Forms.Timer { Interval = ParentKeySelectDelayMs };
            _parentKeyTimer.Tick += (s, e) =>
            {
                _parentKeyTimer.Stop();
                ListRow row = _parentPendingRow;
                _parentPendingRow = null;
                if (row != null && _parentList.IndexOf(row) >= 0)
                {
                    OpenParentRow(row);
                }
            };
            InitParentListMenu();    // 右クリック・キー・名前の変更（FormMain.ParentListMenu.cs）
            InitParentListWatch();   // 見張り（FormMain.ParentListWatch.cs）
            _folderFiler.TopHost.Controls.Add(_parentList);
        }

        /// <summary>
        /// 親の一覧が働くか（切り替え・フォルダ表示との行き来）が変わったかもしれないときに呼ぶ。働かなくなったら読み込み・見張りをやめ、
        /// 次に出したときに読み直す（D21・4.10）。働くようになったら、ツリーの今の場所で合わせる。
        /// </summary>
        private void UpdateParentListActive()
        {
            if (_parentList == null)
            {
                return;
            }
            UpdateParentListButtonsVisible();   // FormMain.ParentListToggle.cs
            if (!ParentListActive)
            {
                CancelParentLoad();
                StopParentWatch();
                _parentLoaded = false;
                return;
            }
            SyncParentList(_folderTree.SelectedItem);
            UpdateNavButtons();
        }

        /// <summary>
        /// 場所が替わった（ShowLocation・切り替え）。親が同じなら今の場所の行を選び直すだけ、替わったら背景で読み直す（D11）。
        /// 本棚・検索の表示の場所（フォルダのツリーの場所でない）では何もしない。
        /// </summary>
        private void SyncParentList(ViewItem location)
        {
            if (_parentList == null || location == null || _shelfView || _searchView)
            {
                return;
            }
            (ViewItem parent, ViewItem anchor) = ParentOf(location);
            string key = parent?.FullPath ?? ParentRootsKey;
            if (!string.Equals(key, _parentKey, StringComparison.OrdinalIgnoreCase))
            {
                CancelParentLoad();
                StopParentWatch();
                _parentLoaded = false;
            }
            _parentOf = parent;
            _parentAnchor = anchor;
            _parentKey = key;
            if (!ParentListActive)
            {
                return;
            }
            if (_parentLoaded)
            {
                SelectParentAnchor(true);
            }
            else if (!_parentLoading)
            {
                LoadParentList();   // 同じ親を読み込み中なら、読み終えたときに今の場所の行を選ぶ
            }
        }

        /// <summary>
        /// 親と、今の場所の行の項目を決める（D2・D9・D12）。書庫の中なら、いちばん外の書庫が行で、その親フォルダが親。
        /// 「書庫の中も開く」（D26）が ON なら書庫の中でもそのまま、今の場所が行で、その親（書庫の中のこともある）が親。
        /// ツリーの最上位なら親は null（最上位を並べる）。
        /// </summary>
        private (ViewItem Parent, ViewItem Anchor) ParentOf(ViewItem location)
        {
            ViewItem anchor = location;
            bool climb = !AppSettings.Instance.ParentListIntoArchives;
            for (ViewItem x = location; climb && x != null; x = x.Parent)
            {
                if (x.Kind == ViewItemKind.Archive && !x.IsInArchive)
                {
                    anchor = x;   // 上へたどって最後に見つかる、ディスク上の書庫ファイル
                }
            }
            if (anchor.Parent != null)
            {
                return (anchor.Parent, anchor);
            }
            if (_folderTree.RootNodes.Any(n => SameItemPath(n.Item.FullPath, anchor.FullPath)))
            {
                return (null, anchor);
            }
            // ツリーを通らずに作った項目（親の無い共有など）は、パスの 1 つ上を親にする
            string dir = anchor.FullPath.StartsWith("::", StringComparison.Ordinal) ? null : Path.GetDirectoryName(anchor.FullPath.TrimEnd('\\'));
            ViewItem parent = string.IsNullOrEmpty(dir) ? null : FileSystemItem.FromPath(_items, null, dir);
            return (parent, anchor);
        }

        /// <summary>今の親の中身を背景で読み、行を出す（終わりを待たない呼び出し元のため）。</summary>
        private void LoadParentList()
        {
            _ = LoadParentListAsync();
        }

        /// <summary>今の親の中身を背景で読み、行を出す。同じ親の行を出しているなら、選択・スクロール・並びを保つ（見張り・F5）。</summary>
        private async Task LoadParentListAsync()
        {
            ViewItem parent = _parentOf;
            ViewItem anchor = _parentAnchor;
            string key = _parentKey;
            if (key == null)
            {
                return;
            }
            bool keepView = string.Equals(key, _parentRowsKey, StringComparison.OrdinalIgnoreCase);
            if (!keepView)
            {
                ShowParentRows(new List<ListRow>(), null);   // 前の親の行と取り違えないよう、すぐ空にする
            }
            // 空の一覧を読む間は、一覧の上を待ち状態にする（F54）
            using IDisposable busy = keepView ? null : _busy.Begin("親の一覧 " + (parent?.DisplayName ?? "最上位"), _parentList.View);
            CancelParentLoad();
            var cts = new CancellationTokenSource();
            _parentCts = cts;
            _parentLoading = true;
            UpdateNavButtons();
            try
            {
                var watch = Stopwatch.StartNew();
                IReadOnlyList<ViewItem> children = await ReadParentChildrenAsync(parent, anchor, cts.Token);
                long enumMs = watch.ElapsedMilliseconds;
                bool showHidden = _folderTree.ShowHiddenFolders;   // 隠しフォルダはツリーと同じ設定（D17）
                IconCache icons = _folderTree.Icons;
                int firstSeq = _rowSeq;
                _rowSeq += children.Count;
                // 並べ替えも背景で行う（3,000 行で UI が約 80 ms 止まった。F83 の検証 10）
                var comparer = new ListRowComparer();
                comparer.Apply(AppSettings.Instance.ParentListSort);
                List<ListRow> rows = await Task.Run(() =>
                {
                    List<ListRow> made = MakeParentRows(children, firstSeq, icons, showHidden);
                    made.Sort(comparer);
                    return made;
                }, cts.Token);
                if (cts.IsCancellationRequested || IsDisposed)
                {
                    return;
                }
                Debug.WriteLine($"[F83] 親の一覧: {rows.Count} 件・列挙 {enumMs} ms・行の作成 {watch.ElapsedMilliseconds - enumMs} ms（{key}）");
                ShowParentRows(rows, key, comparer);
                _parentLoaded = true;
                StartParentWatch(parent);   // 見張りは読み終えてから（FormMain.ParentListWatch.cs）
            }
            catch (Exception ex) when (!cts.IsCancellationRequested)
            {
                AppLog.Error("FormMain.ParentList", $"親フォルダを読めません: {key}", ex);
                _statusLabel.Text = $"親フォルダを読めません: {parent?.DisplayName}（{ex.Message}）";
                ShowParentRows(new List<ListRow>(), key);
                _parentLoaded = true;
            }
            catch (Exception) when (cts.IsCancellationRequested)
            {
                // 別の親へ移った・親の一覧をやめた
            }
            finally
            {
                if (ReferenceEquals(_parentCts, cts))
                {
                    _parentCts = null;
                    _parentLoading = false;
                    UpdateNavButtons();
                }
            }
        }

        /// <summary>読み込み中の親の中身の読み込みをやめる。</summary>
        private void CancelParentLoad()
        {
            _parentCts?.Cancel();
            _parentCts = null;
            _parentLoading = false;
        }

        /// <summary>親の子（入れ物）を読む。親が無ければツリーの最上位（D12）、サーバーの親（ネットワーク）は列挙しない（D13）。</summary>
        private async Task<IReadOnlyList<ViewItem>> ReadParentChildrenAsync(ViewItem parent, ViewItem anchor, CancellationToken token)
        {
            if (parent == null)
            {
                await _treeRootsTask;
                return _folderTree.RootNodes.Select(n => n.Item).ToList();
            }
            if (IsServerPath(anchor?.FullPath))
            {
                return new List<ViewItem> { anchor };   // 「ネットワーク」の探索は遅い（T20）。今の場所の 1 行だけ
            }
            return await parent.GetChildrenAsync(ChildFilter.Containers | ChildFilter.Hidden, token);
        }

        /// <summary>サーバー（\\server。共有の名前が無い）のパスか。</summary>
        private static bool IsServerPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return false;
            }
            return path.TrimEnd('\\').IndexOf('\\', 2) < 0;
        }

        /// <summary>子から親の一覧の行を作る（背景のスレッドで）。入れ物だけ（D3）。隠しはツリーと同じ設定に従う（D17）。</summary>
        private static List<ListRow> MakeParentRows(IReadOnlyList<ViewItem> children, int firstSeq, IconCache icons, bool showHidden)
        {
            var rows = new List<ListRow>(children.Count);
            foreach (ViewItem child in children)
            {
                if (!child.IsContainer || (!showHidden && (child.Info.Attributes & FileAttributes.Hidden) != 0))
                {
                    continue;
                }
                rows.Add(MakeRow(child, firstSeq + rows.Count, icons));   // 下の一覧と同じ行（FormMain.Location.cs）
            }
            return rows;
        }

        /// <summary>
        /// 行を出す。key が今出している親と同じなら（読み直し）、中身が同じときは何もせず、違えば選択・スクロールを保って差し替える。
        /// 違う親なら先頭から出す。どちらも、今の場所の行を選ぶ。
        /// </summary>
        private void ShowParentRows(List<ListRow> rows, string key, ListRowComparer sortedBy = null)
        {
            bool keepView = key != null && string.Equals(key, _parentRowsKey, StringComparison.OrdinalIgnoreCase);
            if (keepView && SameParentRows(_parentList.Rows, rows))
            {
                SelectParentAnchor(false);
                return;   // 画像のファイルの変化など、行に出ないものの通知
            }
            string topPath = (_parentList.TopRow?.Tag as ViewItem)?.FullPath;
            _parentRowsKey = key;
            _parentSyncing = true;
            try
            {
                _parentList.SetRows(rows);
                if (sortedBy != null && SameOrder(sortedBy, _parentList.Comparer))
                {
                    _parentList.ShowRows(null);   // 背景で並べ終えている
                }
                else
                {
                    _parentList.SortRows(_parentList.Comparer);   // 読む間に並びを替えた・並べていない
                }
                ListSortSettings s = AppSettings.Instance.ParentListSort;
                SortGlyph.Set(_parentList.View, ColumnIndexOf(s.Column, _parentList), s.Descending ? SortOrder.Descending : SortOrder.Ascending);
            }
            finally
            {
                _parentSyncing = false;
            }
            SelectParentAnchor(!keepView);
            if (keepView && topPath != null)
            {
                int top = _parentList.IndexOf(FindParentRow(topPath));
                if (top >= 0)
                {
                    _parentList.View.TopItem = _parentList.View.Items[top];   // スクロールの位置を保つ（4.10）
                }
            }
            UpdateNavButtons();
        }

        /// <summary>2 つの比較が同じ並びにするか。</summary>
        private static bool SameOrder(ListRowComparer a, ListRowComparer b)
        {
            return a.Column == b.Column && a.Descending == b.Descending && a.FoldersFirst == b.FoldersFirst && a.ArchivesWithFolders == b.ArchivesWithFolders;
        }

        /// <summary>読み直した行が、今の行と同じ（同じパスの項目が同じ名前・日時・サイズ）か。</summary>
        private static bool SameParentRows(IReadOnlyList<ListRow> current, List<ListRow> rows)
        {
            if (current.Count != rows.Count)
            {
                return false;
            }
            var old = new Dictionary<string, ListRow>(StringComparer.OrdinalIgnoreCase);
            foreach (ListRow row in current)
            {
                old[((ViewItem)row.Tag).FullPath] = row;
            }
            foreach (ListRow row in rows)
            {
                if (!old.TryGetValue(((ViewItem)row.Tag).FullPath, out ListRow o) || o.Name != row.Name
                    || o.Modified != row.Modified || o.Size != row.Size)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>今の場所の行を選ぶ（開かない）。行が無ければ（隠し・消えた）選択を外す（D10）。</summary>
        private void SelectParentAnchor(bool ensureVisible)
        {
            ListRow row = FindParentRow(_parentAnchor?.FullPath);
            _parentSyncing = true;
            try
            {
                if (row == null)
                {
                    _parentList.View.SelectedIndices.Clear();
                }
                else
                {
                    _parentList.SelectRow(row, true, true, ensureVisible);
                }
            }
            finally
            {
                _parentSyncing = false;
            }
            UpdateNavButtons();
        }

        /// <summary>パスの行（場所が替わったときに 1 回だけ探す）。無ければ null。</summary>
        private ListRow FindParentRow(string path)
        {
            if (path == null)
            {
                return null;
            }
            foreach (ListRow row in _parentList.Rows)
            {
                if (SameItemPath(((ViewItem)row.Tag).FullPath, path))
                {
                    return row;
                }
            }
            return null;
        }

        private static bool SameItemPath(string a, string b)
        {
            return a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 行が選ばれた。クリックならすぐ、キーなら止まってから開く（D7。ツリーと同じ）。
        /// 右クリックで選ばれたときは開かない（メニューを出すときに今の場所の行へ戻す）。
        /// </summary>
        private void OnParentSelectionChanged(object sender, ListViewItemSelectionChangedEventArgs e)
        {
            if (!e.IsSelected || _parentSyncing || _parentList.RestoringSelection || _parentLabelEditing)
            {
                return;
            }
            ListRow row = _parentList.RowAt(e.ItemIndex);
            if (row == null || (Control.MouseButtons & MouseButtons.Right) != 0)
            {
                return;
            }
            _parentKeyTimer.Stop();
            if ((Control.MouseButtons & MouseButtons.Left) != 0)
            {
                _parentPendingRow = null;
                OpenParentRow(row);
                return;
            }
            _parentPendingRow = row;
            _parentKeyTimer.Start();
        }

        /// <summary>行の場所を開く（隠れたツリーで移動し、下の一覧が替わる）。今の場所の行なら何もしない（D16）。</summary>
        private void OpenParentRow(ListRow row)
        {
            if (!(row.Tag is ViewItem item) || IsDisposed || SameItemPath(item.FullPath, _parentAnchor?.FullPath))
            {
                return;
            }
            Debug.WriteLine($"[F83] 親の一覧で開く: {item.FullPath}");
            if (!NavigateToPath(item.FullPath))
            {
                _statusLabel.Text = $"移動できません: {item.DisplayName}";
            }
        }
    }
}
