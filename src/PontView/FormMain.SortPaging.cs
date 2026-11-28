using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 一覧の並べ替え（F4）、ページ送り（F5）、一覧と表示画像の連動（B2）の配線。
    /// 計算や読み込みは ListRowComparer・PageNavigator・PictureLoader に任せ、ここは画面との接続だけを書く。
    /// </summary>
    public partial class FormMain
    {
        private readonly PageNavigator _navigator = new PageNavigator();

        /// <summary>ページ送りの対象（一覧の今の並び順の画像の行）。並びや一覧が変わるたびに作り直す。</summary>
        private List<ListRow> _pageItems;
        private readonly Dictionary<ListRow, int> _pageIndex = new Dictionary<ListRow, int>();   // 行 → _pageItems 内の位置
        private ToolStripMenuItem _viewMenu;      // メニュー「表示」（項目を足す側が使う）
        private ListRow _currentRow;           // 表示中の画像の行
        private int _currentIndex = -1;         // _pageItems 内の位置。-2 は未計算、-1 は一覧に無い
        private string _shownPath;              // 表示済みの画像のパス
        private bool _suppressSelectionShow;    // ページ送りで選択を変えたとき、選択変更から再表示しない

        // 並べ替えの設定の種類（_sortContext）は、一覧（RowList）が持つ（T22。FormMain.ListRows.cs）

        private CancellationTokenSource _loadCts;
        private LoadedPicture _loadedPicture;

        private ToolStripStatusLabel _statusLabel;
        private ToolStripMenuItem[] _sortColumnItems;
        private ToolStripMenuItem _sortAscendingItem;
        private ToolStripMenuItem _sortDescendingItem;
        private ToolStripMenuItem _foldersFirstItem;
        private ToolStripMenuItem _archivesWithFoldersItem;
        private ToolStripMenuItem _loopItem;
        private ToolStripMenuItem _autoShowItem;

        private static readonly SortColumn[] SortColumnOrder =
            { SortColumn.Name, SortColumn.Size, SortColumn.Updated, SortColumn.Created, SortColumn.Type };

        #region "   初期化とメニュー"

        /// <summary>
        /// 「表示」「移動」メニューとステータス表示を作り、画像表示部の通知を受ける。
        /// 設定は旧来のメニュー方式（MenuStrip）に置く。
        /// </summary>
        private void InitSortPaging()
        {
            // 知らせは残りの幅いっぱいに置き、収まらない分は切れて見えるようにする（文字に合わせた大きさだと、
            // 幅を超えたとき StatusStrip が項目ごと隠す。B30）。全文はツールチップで読める
            _statusLabel = new ToolStripStatusLabel { Spring = true, TextAlign = System.Drawing.ContentAlignment.MiddleLeft };
            _statusLabel.TextChanged += (s, e) => _statusLabel.ToolTipText = _statusLabel.Text;
            statusStrip1.ShowItemToolTips = true;
            statusStrip1.Items.Add(_statusLabel);

            _navigator.Loop = AppSettings.Instance.PageLoop;
            pictureBox1.PageCommandRequested += (s, command) => Page(command);
            FormClosed += (s, e) =>
            {
                _pendingPicture = null;
                _loadCts?.Cancel();
                _loadedPicture?.Dispose();
            };

            // 「表示」→「並べ替え」
            var sortMenu = new ToolStripMenuItem("並べ替え(&S)");
            string[] columnNames = { "名前(&N)", "サイズ(&Z)", "更新日時(&D)", "作成日時(&C)", "種類(&T)" };
            _sortColumnItems = new ToolStripMenuItem[SortColumnOrder.Length];
            for (int i = 0; i < SortColumnOrder.Length; i++)
            {
                SortColumn column = SortColumnOrder[i];
                _sortColumnItems[i] = new ToolStripMenuItem(columnNames[i]);
                _sortColumnItems[i].Click += (s, e) => SetSortColumn(column);
                sortMenu.DropDownItems.Add(_sortColumnItems[i]);
            }
            sortMenu.DropDownItems.Add(new ToolStripSeparator());
            _sortAscendingItem = new ToolStripMenuItem("昇順(&A)");
            _sortAscendingItem.Click += (s, e) => SetSortDescending(false);
            _sortDescendingItem = new ToolStripMenuItem("降順(&E)");
            _sortDescendingItem.Click += (s, e) => SetSortDescending(true);
            sortMenu.DropDownItems.Add(_sortAscendingItem);
            sortMenu.DropDownItems.Add(_sortDescendingItem);
            sortMenu.DropDownItems.Add(new ToolStripSeparator());
            _foldersFirstItem = new ToolStripMenuItem("フォルダを先頭にまとめる(&F)");
            _foldersFirstItem.Click += (s, e) => SetFoldersFirst(!GetSortSettings().FoldersFirst);
            sortMenu.DropDownItems.Add(_foldersFirstItem);
            _archivesWithFoldersItem = new ToolStripMenuItem("書庫もフォルダと一緒にまとめる(&R)");
            _archivesWithFoldersItem.Click += (s, e) =>
            {
                GetSortSettings().ArchivesWithFolders = !GetSortSettings().ArchivesWithFolders;   // F11
                ApplyUserSort();   // 選んでいる行を見せる（F50、FormMain.SortReveal.cs）
            };
            sortMenu.DropDownItems.Add(_archivesWithFoldersItem);

            var viewMenu = _viewMenu = new ToolStripMenuItem("表示(&V)");
            viewMenu.DropDownItems.Add(sortMenu);
            viewMenu.DropDownItems.Add(new ToolStripSeparator());
            _autoShowItem = new ToolStripMenuItem("開いたとき最初の画像を表示する(&A)")
            {
                CheckOnClick = true,
                Checked = AppSettings.Instance.AutoShowFirstImage
            };
            _autoShowItem.CheckedChanged += (s, e) => AppSettings.Instance.AutoShowFirstImage = _autoShowItem.Checked;
            viewMenu.DropDownItems.Add(_autoShowItem);

            // 「移動」
            var moveMenu = new ToolStripMenuItem("移動(&M)");
            moveMenu.DropDownItems.Add(MakePageItem("次の画像(&N)", PageCommand.Next));
            moveMenu.DropDownItems.Add(MakePageItem("前の画像(&P)", PageCommand.Prev));
            moveMenu.DropDownItems.Add(MakePageItem("先頭の画像(&F)", PageCommand.First));
            moveMenu.DropDownItems.Add(MakePageItem("最後の画像(&L)", PageCommand.Last));
            moveMenu.DropDownItems.Add(new ToolStripSeparator());
            _loopItem = new ToolStripMenuItem("ループ(&R)") { CheckOnClick = true, Checked = _navigator.Loop };
            _loopItem.CheckedChanged += (s, e) =>
            {
                _navigator.Loop = _loopItem.Checked;
                AppSettings.Instance.PageLoop = _loopItem.Checked;
            };
            moveMenu.DropDownItems.Add(_loopItem);
            InitWaitPaging(moveMenu);   // 「続けて送るときの表示」（F14。FormMain.WaitPaging.cs）

            // 「編集」の次に「表示」「移動」を並べる
            int editIndex = menuStrip1.Items.IndexOf(編集EToolStripMenuItem);
            menuStrip1.Items.Insert(editIndex + 1, viewMenu);
            menuStrip1.Items.Insert(editIndex + 2, moveMenu);

            UpdateSortMenu();
        }

        private ToolStripMenuItem MakePageItem(string text, PageCommand command)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (s, e) => Page(command);
            return item;
        }

        #endregion

        #region "   並べ替え（F4）"

        private ListSortSettings GetSortSettings()
        {
            return GetSortSettings(_sortContext);
        }

        private static ListSortSettings GetSortSettings(SortContext context)
        {
            switch (context)
            {
                case SortContext.Archive: return AppSettings.Instance.SortArchive;
                case SortContext.Search: return AppSettings.Instance.SortSearch;   // F38
                case SortContext.Shelf: return AppSettings.Instance.SortShelf;     // 本棚の一覧（F40）
                default: return AppSettings.Instance.SortFolder;
            }
        }

        /// <summary>列の種類から、今の表示の一覧の列番号を返す。</summary>
        private int ColumnIndexOf(SortColumn column)
        {
            return ColumnIndexOf(column, _list);
        }

        /// <summary>列の種類から、list の列番号を返す（場所・登録日時の列は、検索・本棚の一覧だけ）。</summary>
        private int ColumnIndexOf(SortColumn column, RowList list)
        {
            switch (column)
            {
                case SortColumn.Size: return columnHeaderSize.Index;
                case SortColumn.Updated: return columnHeaderUpdateTime.Index;
                case SortColumn.Created: return columnHeaderCreationTime.Index;
                case SortColumn.Type: return columnHeaderType.Index;
                case SortColumn.Location: return list.LocationColumn != null ? list.LocationColumn.Index : columnHeaderName.Index;   // 検索・本棚の一覧だけの列（F38）
                case SortColumn.Order: return -1;   // 登録順は列が無いので、並べ替えの記号を出さない（F40）
                case SortColumn.Added: return list.AddedColumn != null ? list.AddedColumn.Index : -1;
                default: return columnHeaderName.Index;
            }
        }

        /// <summary>
        /// 場所が変わったとき、その種類（フォルダ／書庫内）の並び設定を適用する。
        /// </summary>
        private void ApplySort(ViewItem location)
        {
            _folderList.SortContext = ListSortSettings.GetContext(location);   // 場所はフォルダの一覧だけが出す（T22）
            ApplySortCore(_folderList);
        }

        /// <summary>
        /// 今の種類の並び設定で一覧を並べ直し、メニューと並べ替えの記号を更新する。
        /// </summary>
        private void ApplySortCore()
        {
            ApplySortCore(_list);
        }

        /// <summary>list を、その一覧の種類の並び設定で並べ直す。今の表示の一覧ならメニューも、ページ送りの元なら送りの対象も合わせる。</summary>
        private void ApplySortCore(RowList list)
        {
            ListSortSettings s = GetSortSettings(list.SortContext);
            int column = ColumnIndexOf(s.Column, list);
            list.Comparer.Apply(s);
            SortRows(list);   // 行を並べて一覧に出す。選択は保つ（FormMain.ListRows.cs）
            SortGlyph.Set(list.View, column, s.Descending ? SortOrder.Descending : SortOrder.Ascending);
            if (list == _list)
            {
                UpdateSortMenu();
            }
            if (list == PageList)
            {
                InvalidatePageList();
            }
        }

        private void UpdateSortMenu()
        {
            ListSortSettings s = GetSortSettings();
            for (int i = 0; i < SortColumnOrder.Length; i++)
            {
                _sortColumnItems[i].Checked = SortColumnOrder[i] == s.Column;
            }
            _sortAscendingItem.Checked = !s.Descending;
            _sortDescendingItem.Checked = s.Descending;
            _foldersFirstItem.Checked = s.FoldersFirst;
            _archivesWithFoldersItem.Checked = s.ArchivesWithFolders;
            _archivesWithFoldersItem.Enabled = s.FoldersFirst;   // まとめないときは意味が無い
            if (_sortLocationItem != null)
            {
                _sortLocationItem.Visible = _searchView || ShelfTreeActive;   // 場所の列は検索表示と本棚の一覧だけ（F38・F40）
                _sortLocationItem.Checked = s.Column == SortColumn.Location;
            }
            UpdateShelfSortMenu(s);   // 登録順・登録日時（F40、FormMain.ShelfList.cs）
        }

        private void SetSortColumn(SortColumn column)
        {
            ListSortSettings s = GetSortSettings();
            s.Column = column;
            ApplyUserSort();   // 選んでいる行を見せる（F50）
        }

        private void SetSortDescending(bool descending)
        {
            GetSortSettings().Descending = descending;
            ApplyUserSort();
        }

        private void SetFoldersFirst(bool foldersFirst)
        {
            GetSortSettings().FoldersFirst = foldersFirst;
            ApplyUserSort();
        }

        /// <summary>
        /// 列見出しのクリック。同じ列なら昇順・降順を切り替え、別の列なら昇順で始める。
        /// </summary>
        private void listView1_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            ListSortSettings s = GetSortSettings();
            SortColumn? clicked = null;
            foreach (SortColumn column in SortColumnOrder)
            {
                if (ColumnIndexOf(column) == e.Column)
                {
                    clicked = column;
                    break;
                }
            }
            if (!clicked.HasValue && _locationColumn?.ListView != null && e.Column == _locationColumn.Index)
            {
                clicked = SortColumn.Location;   // 検索表示の場所の列（F38）
            }
            if (!clicked.HasValue && _addedColumn?.ListView != null && e.Column == _addedColumn.Index)
            {
                clicked = SortColumn.Added;   // 本棚の一覧の登録日時の列（F40）
            }
            if (!clicked.HasValue)
            {
                return;
            }
            if (s.Column == clicked.Value)
            {
                s.Descending = !s.Descending;
            }
            else
            {
                s.Column = clicked.Value;
                s.Descending = false;
            }
            ApplyUserSort();   // 選んでいる行を見せる（F50）
        }

        #endregion

        #region "   一覧と表示の連動（B2）・ページ送り（F5）"

        private void InvalidatePageList()
        {
            _pageItems = null;
            _currentIndex = -2;
            UpdateImageBar();   // 位置表示（n / m）
        }

        /// <summary>
        /// ページ送りの対象を返す。一覧の今の並び順のうち、フォルダ・書庫ファイルを除いた画像。
        /// 一覧は表示対象の拡張子だけに絞られているので、フォルダと書庫を除けば画像になる。
        /// </summary>
        private List<ListRow> GetPageItems()
        {
            if (_pageItems == null)
            {
                IReadOnlyList<ListRow> rows = PageList.Rows;   // 本棚のパネルを出している間も、フォルダの一覧で送る（T22 の D5）
                _pageItems = new List<ListRow>(rows.Count);
                _pageIndex.Clear();
                foreach (ListRow row in rows)
                {
                    if (row.IsPage)   // 画像・動画（フォルダ表示は ViewItem、検索表示は SearchHit。F38）
                    {
                        _pageIndex[row] = _pageItems.Count;
                        _pageItems.Add(row);
                    }
                }
            }
            return _pageItems;
        }

        private int GetCurrentIndex()
        {
            if (_currentIndex == -2)
            {
                GetPageItems();
                _currentIndex = _currentRow != null && _pageIndex.TryGetValue(_currentRow, out int index) ? index : -1;
            }
            return _currentIndex;
        }

        /// <summary>
        /// ページ送りを行い、移動先の画像を表示して一覧の選択を追従させる。移動しないときは何もしない。
        /// </summary>
        private void Page(PageCommand command)
        {
            if (_tileMode)
            {
                PageTiles(command);   // n 枚ずつ（F90。FormMain.Tile.cs）
                return;
            }
            if (RejectPageWhileWaiting())
            {
                return;   // 表示が済むまで次へ送らない（F14。FormMain.WaitPaging.cs）
            }
            NotePageDirection(command);   // 先読みの向き（F59。FormMain.Prefetch.cs）
            List<ListRow> items = GetPageItems();
            int current = GetCurrentIndex();
            int target;
            switch (command)
            {
                case PageCommand.Next: target = _navigator.Next(items.Count, current); break;
                case PageCommand.Prev: target = _navigator.Prev(items.Count, current); break;
                case PageCommand.First: target = _navigator.First(items.Count, current); break;
                default: target = _navigator.Last(items.Count, current); break;
            }
            if (target < 0)
            {
                return;
            }
            ShowPageAt(items, target);
        }

        /// <summary>
        /// ページ送りの対象の target 番目を表示し、一覧の選択を追従させる（ページ送りと、フォルダ全体のループ〔F37〕で使う）。
        /// </summary>
        private void ShowPageAt(List<ListRow> items, int target)
        {
            ListRow row = items[target];
            _currentRow = row;
            _currentIndex = target;

            // 一覧の選択を移す。選択変更イベントから再表示しないようにする
            _suppressSelectionShow = true;
            try
            {
                PageList.View.SelectedIndices.Clear();
                PageList.SelectRow(row, false, true, true);
            }
            finally
            {
                _suppressSelectionShow = false;
            }
            ShowPicture(row.Tag);
        }

        /// <summary>
        /// 一覧で画像を1つ選んだら表示する。フォルダ・書庫ファイル・複数選択では表示を変えない。
        /// </summary>
        private void listView1_ItemSelectionChanged(object sender, ListViewItemSelectionChangedEventArgs e)
        {
            RowList list = ListOf(sender);   // 隠れている一覧（本棚のパネルの間のフォルダの一覧）の選択でも、その一覧の行で（T22）
            if (_tileMode && list == PageList)
            {
                ScheduleTileSelectionCheck();   // 選び直しの途中でも来るので、後でまとめて確かめる（F90）
                return;
            }
            if (!e.IsSelected || list.View.SelectedIndices.Count != 1)
            {
                return;
            }
            OnSingleRowSelected(list, e.ItemIndex);
        }

        /// <summary>
        /// 一覧で 1 つだけ選んだ行が画像なら表示する（ItemSelectionChanged と、範囲の選択の知らせから）。
        /// </summary>
        private void OnSingleRowSelected(RowList list, int index)
        {
            if (_suppressSelectionShow || list != PageList)
            {
                return;   // 本棚の一覧には画像が無い
            }
            ListRow row = list.RowAt(index);
            if (row == null || !row.IsPage)
            {
                return;   // フォルダ・書庫ファイル
            }
            _currentRow = row;
            _currentIndex = -2;
            ShowPicture(row.Tag);
        }

        #endregion

        #region "   画像の表示（B14・B15）"

        /// <summary>画像の読み込みの要求（表示する項目）。</summary>
        private sealed class PictureRequest
        {
            public string Path;
            public object Item;   // 一覧の行の Tag（ViewItem か、検索の結果の SearchHit。F38）
        }

        private PictureRequest _pendingPicture;   // 次に読み込む要求（最新優先モード）。新しい要求で上書きする
        private object _desiredItem;              // 今の選択画像（完了優先モード。ViewItem か SearchHit）。表示が追いつく先
        private bool _loadingPicture;             // 読み込みのループが動いているか

        /// <summary>
        /// 画像を表示する。読み込みは背景で、同時に1枚だけ行い、待っている要求は最新の1つだけにする。
        /// 高速なページ送り（ホイールなど）で要求が溜まっても、デコードが並列に走ってメモリが膨らまないようにする
        /// （巨大な画像は1枚で 1GB 近く使うため）。
        /// </summary>
        /// <param name="item">一覧の行の Tag。フォルダ表示は ViewItem、検索表示（F38）は SearchHit。</param>
        private void ShowPicture(object item)
        {
            if (_tileMode)
            {
                ShowTilesFor(item);   // その画像から n 枚を並べる（F90。FormMain.Tile.cs）
                return;
            }
            // 表示する画像の、一覧での位置を合わせて、イメージバーの位置表示（n / m）を更新する
            if (_currentRow == null || !ReferenceEquals(_currentRow.Tag, item))
            {
                _currentRow = PageList.RowOfTag(item);
                _currentIndex = -2;
            }
            UpdateImageBar();
            UpdatePrefetch();   // 先読みの範囲を決め直す（F59。FormMain.Prefetch.cs）
            NoteShowRequest(item);   // 処理時間の記録の、要求の時刻（T7。FormMain.Perf.cs）

            string path = PathOfTag(item);
            NoteRequestWhileLoading(path);   // 読み込み中に送られた回数（T29 の D4。FormMain.DecodeAhead.cs）
            _desiredItem = item;
            if (path == _shownPath)
            {
                ApplyPlannedPrefetch(item);   // 表示中の画像を選び直した。読み込みが無いので、先読みの範囲をすぐ渡す（T24）
            }
            if (AppSettings.Instance.PictureLoadMode != PictureLoadMode.LatestFirst)
            {
                // 完了優先: 読み込み中の要求は取り消さない。完了して表示したあと、今の選択画像が別なら続けて読み込む
                // （表示が済むまで次へ送らないモードも同じ道。読み込み中の送りは Page で捨てる。F14）
                if (!_loadingPicture && path != _shownPath)
                {
                    _ = LoadDesiredPicturesAsync();
                }
                return;
            }

            // 最新優先
            if (path == _shownPath)
            {
                // すでに表示している画像へ戻った。待っている要求と、読み込み中の要求は不要
                _pendingPicture = null;
                _loadCts?.Cancel();
                return;
            }
            _pendingPicture = new PictureRequest { Path = path, Item = item };
            _loadCts?.Cancel();   // 読み込み中の古い要求は、取り消す（途中なら、結果を捨てる）
            if (!_loadingPicture)
            {
                _ = LoadPicturesAsync();
            }
        }

        /// <summary>
        /// 表示している画像を消す（画像が無くなった・無い場所へ移った）。読み込み中の要求も取りやめる。
        /// </summary>
        private void ClearPicture()
        {
            _pendingPicture = null;
            _desiredItem = null;
            _loadCts?.Cancel();
            ClearPrefetch();   // 先読みをやめ、デコード済みの持ち物を捨てる（F59）
            ClearTiles();      // 並べている分も（F90）
            ShowLoadedPicture(null);
            _shownPath = null;
            _currentRow = null;
            _currentIndex = -2;
            UpdateStatusInfo();   // F47
        }

        /// <summary>
        /// 完了優先モード: 今の選択画像を読み込んで必ず表示し、表示したとき選択が別の画像なら、続けてそれを読み込む。
        /// 連続スクロール中も、読み込めた画像が順に表示される。読み込みは同時に1枚だけ。
        /// </summary>
        private async Task LoadDesiredPicturesAsync()
        {
            _loadingPicture = true;
            try
            {
                while (!IsDisposed)
                {
                    object target = _desiredItem;
                    string targetPath = PathOfTag(target);
                    if (targetPath == null || targetPath == _shownPath)
                    {
                        break;   // 表示が追いついた
                    }
                    var cts = new CancellationTokenSource();
                    _loadCts = cts;
                    try
                    {
                        await LoadAndShowAsync(new PictureRequest { Path = targetPath, Item = target }, cts.Token, true);
                    }
                    finally
                    {
                        _loadCts = null;
                        cts.Dispose();
                    }
                    if (ReferenceEquals(_desiredItem, target) && _shownPath != targetPath)
                    {
                        break;   // 読み込めなかった（失敗・取り消し）。同じ画像を繰り返し読まない
                    }
                }
            }
            finally
            {
                _loadingPicture = false;
            }
        }

        /// <summary>
        /// 最新優先モード: 待っている要求を、最新の1つずつ読み込んで表示する。読み込み中に新しい要求が来たら、その結果は表示せず捨てる。
        /// </summary>
        private async Task LoadPicturesAsync()
        {
            _loadingPicture = true;
            try
            {
                while (_pendingPicture != null && !IsDisposed)
                {
                    PictureRequest request = _pendingPicture;
                    _pendingPicture = null;
                    var cts = new CancellationTokenSource();
                    _loadCts = cts;
                    try
                    {
                        await LoadAndShowAsync(request, cts.Token);
                    }
                    finally
                    {
                        _loadCts = null;
                        cts.Dispose();
                    }
                }
            }
            finally
            {
                _loadingPicture = false;
            }
        }

        /// <param name="alwaysShow">true なら、新しい要求があっても、読み込めた画像を表示する（完了優先）。</param>
        private async Task LoadAndShowAsync(PictureRequest request, CancellationToken token, bool alwaysShow = false)
        {
            using IDisposable busy = _busy.Begin("画像 " + System.IO.Path.GetFileName(request.Path));   // デコード・取り出しの間は待ちカーソル（F54）
            using CancellationTokenRegistration endOnCancel = token.Register(busy.Dispose);   // 書庫からの取り出しは途中で止まらないことがあるので、取り消したらすぐ終える
            using IDisposable developing = BeginRawDevelop(request.Path, out bool developRaw);   // 「元画像を表示」なら RAW を現像する（F67。FormMain.Raw.cs）
            LoadedPicture picture = null;
            ImageBytes shownBytes = null;   // 画像のバイト列（T21。動画は null）
            long started = Stopwatch.GetTimestamp();   // 表示までの時間の計測（F59）
            bool fromDecoded = false;
            bool isVideo = AppSettings.Instance.IsVideo(request.Path);
            ShowTiming timing = BeginShowTiming(request.Path, request.Item);   // 処理時間の記録（T7。OFF なら null）
            string outcome = "cancel";
            _requestsWhileLoading = 0;   // この読み込みの間に送られた回数を数え直す（T29 の D4）
            try
            {
                if (isVideo)
                {
                    // 動画（FormMain.Playback.cs）。書庫の中の動画は目録の番号で取り出す。検索の結果（SearchHit）は書庫の外のファイル（F38）
                    picture = await LoadVideoAsync(request.Path, request.Item as ArchiveEntryItem, token);
                    timing?.Video(picture);
                }
                else if (await ClaimDecodedAsync(request.Path, request.Item, developRaw, token) is DecodedPicture ready)
                {
                    // 先読みでデコードまで済んでいる・デコード中のものを待った・直前の画像（F59・T29。FormMain.DecodeAhead.cs）
                    shownBytes = ready.Bytes;
                    picture = ready.Picture;
                    fromDecoded = true;
                    timing?.FromDecoded(ready.DecodeMs, ready.Picture.Decoder, ready.Bytes.Data, ready.Waited ? ready.WaitMs : 0, ready.Behind);
                }
                else
                {
                    // 画像: バイト列はキャッシュか、ファイル・書庫から（T21。FormMain.ImageCache.cs）。デコードは背景で
                    shownBytes = await LoadImageBytesAsync(request.Path, request.Item, token, timing?.Bytes);
                    if (shownBytes == null)
                    {
                        return;   // 取り消された
                    }
                    byte[] data = shownBytes.Data;
                    string name = request.Item is ArchiveEntryItem entry ? entry.Name : request.Path;   // 拡張子で読み方を決める（B25）
                    timing?.BeginDecode(data, IsDecodingAhead(request.Path));
                    picture = await DecodeTimedAsync(timing, data, token, name, developRaw);   // 記録が ON なら背景での始めと終わりも残す（T31。FormMain.Perf.cs）
                    timing?.EndDecode(picture);
                }
                if (picture == null)
                {
                    return;   // 取り消された
                }
                if (token.IsCancellationRequested || (!alwaysShow && _pendingPicture != null) || IsDisposed)
                {
                    picture.Dispose();   // 新しい要求があるので、表示せずに破棄する
                    return;
                }
                timing?.BeginUi();
                ShowLoadedPicture(picture, true);   // 差し替えてから前の画像を破棄する（直前の静止画は 1 枚持つ。T29 の D9。FormMain.Playback.cs）
                EndUiTiming(timing, picture);   // 最初の描画を待つ記録にする（T31。FormMain.Perf.cs）
                outcome = "shown";
                _shownPath = request.Path;
                _shownBytes = shownBytes;   // 次の差し替えで直前の画像として持つため（T29 の D9）
                ProtectShownBytes(shownBytes);   // 表示中の画像は、キャッシュから捨てない（T21 の D5）
                ApplyPlannedPrefetch(request.Item);   // 表示が済んだので、先読みの範囲を渡す（T24 の案 2）
                StartDecodeAhead();   // 先の画像のデコードを、同期の描画の前に始めて描画と重ねる（T29 の D5。FormMain.DecodeAhead.cs）
                PaintShownBeforeNextPage();   // 描き終えてから次の送りを受け付ける（F14。FormMain.WaitPaging.cs）
                Debug.WriteLine($"[F59] 表示: {System.IO.Path.GetFileName(request.Path)} {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms（{(fromDecoded ? "デコード済み" : "デコードした")}）");
                UpdateStatusInfo();   // 画素の大きさ・fps（F47）
                if (_statusLabel.Text.StartsWith("画像を読み込めません"))
                {
                    _statusLabel.Text = "";   // 読み込みの失敗の表示だけを消す（ほかの通知は残す）
                }
                ClearDamageStatus();
                _ = ReportImageIntegrityAsync(picture, request.Path, request.Item);   // 表示のあと、背景の途切れの判定を待つ（B16）
            }
            catch (Exception ex)
            {
                outcome = "failed";
                AppLog.Error("FormMain.SortPaging", $"画像を読み込めません: {request.Path}", ex);
                ApplyPlannedPrefetch(request.Item);   // 読めなくても、先へ送るときのために先読みの範囲は渡す（T24 の D4）
                bool undecodable = RecordUndecodable(request.Path, request.Item, ex);   // 一覧の行を薄い赤に（B16）
                if (!token.IsCancellationRequested && (alwaysShow || _pendingPicture == null) && !IsDisposed)
                {
                    // 前の画像を残さず、失敗を画面に出す
                    ShowLoadedPicture(null);
                    _shownPath = null;
                    StartDecodeAhead();   // 失敗しても、先へ送るときのために先の画像のデコードを始める（T29 の D5）
                    PaintShownBeforeNextPage();   // 失敗も「済んだ」とする（F14 の D6）
                    UpdateStatusInfo();
                    _statusLabel.Text = $"画像を読み込めません: {System.IO.Path.GetFileName(request.Path)}（{ex.Message}）";
                    if (undecodable)
                    {
                        ShowUndecodableNotice(request.Path);   // 途切れの画像と同じく帯でも知らせる（B16）
                    }
                }
            }
            finally
            {
                FinishShowTiming(timing, outcome, isVideo);   // 送りの回数を足して 1 行にする（T7・T31。FormMain.Perf.cs）
            }
        }

        #endregion
    }
}
