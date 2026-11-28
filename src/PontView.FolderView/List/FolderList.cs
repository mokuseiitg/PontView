using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>項目についての通知。</summary>
    public sealed class ViewItemEventArgs : EventArgs
    {
        public ViewItemEventArgs(ViewItem item)
        {
            Item = item;
        }

        public ViewItem Item { get; }
    }

    /// <summary>
    /// フォルダの一覧（T16。ほかのソフトでも使える汎用の一覧）。仮想モードで、数万件でも並べ替え・スクロールが速い。
    /// 子の読み込みと並べ替えは背景で行う。入れ物（フォルダ・書庫）を先にまとめ、列見出しで並べ替える。
    /// ページ送り・検索・本棚の列は持たない（PontView の本体の一覧は、同じ土台 <see cref="VirtualList{TRow}"/> の上に自前で作る。T22）。
    /// </summary>
    public sealed partial class FolderList : VirtualList<FolderListRow>
    {
        private CancellationTokenSource _cts;
        private FolderListColumn _sortColumn = FolderListColumn.Name;
        private bool _descending;
        private IconCache _icons;
        private bool _visibleWorkQueued;

        public FolderList()
        {
            _list.LabelEdit = true;   // 編集は F2・メニューからだけ始める（ほかは BeforeLabelEdit で取りやめる）
            ItemFactory = MakeRow;
            NameOf = row => row.Item.DisplayName;   // インクリメンタルサーチ（表示名の先頭で探す）
            _list.Columns.Add("名前", 280);
            _list.Columns.Add("サイズ", 90, HorizontalAlignment.Right);
            _list.Columns.Add("種類", 140);
            _list.Columns.Add("更新日時", 130);
            _list.Columns.Add("作成日時", 130);
            _list.ColumnClick += (s, e) => SortBy((FolderListColumn)e.Column);
            _list.CacheVirtualItems += (s, e) => QueueVisibleWork();
            _list.DoubleClick += (s, e) => ActivateFocused();
            _list.KeyDown += OnListKeyDown;
            _list.BeforeLabelEdit += OnBeforeLabelEdit;
            _list.AfterLabelEdit += OnAfterLabelEdit;
            InitShell();
            _list.HandleCreated += (s, e) => SortGlyph.Set(_list, (int)_sortColumn, _descending ? SortOrder.Descending : SortOrder.Ascending);
        }

        /// <summary>項目を開く操作（ダブルクリック・Enter）。</summary>
        public event EventHandler<ViewItemEventArgs> ItemActivated;

        /// <summary>場所の中を読めなかった。</summary>
        public event EventHandler<FolderLoadFailedEventArgs> LoadFailed;

        /// <summary>時間の計測などの記録（確かめ・調査用）。</summary>
        public event Action<string> Diagnostic;

        /// <summary>アイコンの覚え。ツリーと共有するときは設定する（既定は自分で作る）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IconCache Icons
        {
            get => _icons ??= new IconCache();
            set => _icons = value;
        }

        /// <summary>隠し属性の項目も出す（次に読む場所から効く）。</summary>
        [DefaultValue(false)]
        public bool ShowHidden { get; set; }

        /// <summary>出している場所。</summary>
        [Browsable(false)]
        public ViewItem CurrentLocation { get; private set; }

        /// <summary>場所の中を読んでいる最中か。</summary>
        [Browsable(false)]
        public bool IsLoading { get; private set; }

        /// <summary>中の ListView（土台のもの）。</summary>
        private ShellListView _list => ShellView;

        /// <summary>表示順の行（土台のもの）。</summary>
        private IReadOnlyList<FolderListRow> _rows => Rows;

        /// <summary>選んでいる項目（並びの順）。</summary>
        [Browsable(false)]
        public IReadOnlyList<ViewItem> SelectedItems =>
            _list.SelectedIndices.Cast<int>().Where(i => i < _rows.Count).Select(i => _rows[i].Item).ToList();

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _list.SystemImageList = Icons.SmallImageList;
        }

        /// <summary>場所の中を出す。前の読み込みは取り消す。読めなければ空にして LoadFailed を出す。</summary>
        public async Task ShowAsync(ViewItem location)
        {
            _cts?.Cancel();
            var cts = new CancellationTokenSource();
            _cts = cts;
            CurrentLocation = location;
            IsLoading = true;
            var sw = Stopwatch.StartNew();
            try
            {
                ChildFilter filter = ChildFilter.All | (ShowHidden ? ChildFilter.Hidden : 0);
                IReadOnlyList<ViewItem> items = await location.GetChildrenAsync(filter, cts.Token);
                long loaded = sw.ElapsedMilliseconds;
                var comparer = new FolderListComparer(_sortColumn, _descending, Icons.GetTypeName);
                List<FolderListRow> rows = await Task.Run(() =>
                {
                    var list = items.Select(i => new FolderListRow(i)).ToList();
                    list.Sort(comparer);
                    return list;
                }, cts.Token);
                if (cts.IsCancellationRequested)
                {
                    return;
                }
                long sorted = sw.ElapsedMilliseconds;
                SetRows(rows, keepSelection: false);
                Diagnostic?.Invoke($"一覧 {location.DisplayName}: {rows.Count} 件・列挙 {loaded} ms・並べ替え {sorted - loaded} ms・表示 {sw.ElapsedMilliseconds - sorted} ms");
            }
            catch (OperationCanceledException)
            {
                // 次の場所へ移った
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[FolderList] {location.FullPath} を読めない: {ex}");
                SetRows(new List<FolderListRow>(), keepSelection: false);
                LoadFailed?.Invoke(this, new FolderLoadFailedEventArgs(location, ex));
            }
            finally
            {
                if (ReferenceEquals(_cts, cts))
                {
                    IsLoading = false;
                }
            }
        }

        /// <summary>行を差し替えて描き直す。keepSelection なら、選んでいた項目を新しい並びで選び直す。</summary>
        private void SetRows(List<FolderListRow> rows, bool keepSelection)
        {
            if (keepSelection)
            {
                SetSortedRows(rows);   // 選択・フォーカス・先頭の行を、新しい並びで付け直す（土台）
            }
            else
            {
                ReplaceRows(rows);
                ShowRows(null);   // 選択を消して先頭から出す
            }
            QueueVisibleWork();
        }

        /// <summary>列で並べ替える（同じ列なら昇順・降順を切り替える）。背景で並べ、選択は保つ。</summary>
        public async void SortBy(FolderListColumn column)
        {
            _descending = column == _sortColumn && !_descending;
            _sortColumn = column;
            SortGlyph.Set(_list, (int)column, _descending ? SortOrder.Descending : SortOrder.Ascending);
            var rows = new List<FolderListRow>(_rows);
            var comparer = new FolderListComparer(_sortColumn, _descending, Icons.GetTypeName);
            var before = _rows;
            var sw = Stopwatch.StartNew();
            await Task.Run(() => rows.Sort(comparer));
            if (ReferenceEquals(before, _rows))
            {
                SetRows(rows, keepSelection: true);
                Diagnostic?.Invoke($"並べ替え {column}{(_descending ? "（降順）" : "")}: {rows.Count} 件 {sw.ElapsedMilliseconds} ms");
            }
        }

        private void ActivateFocused()
        {
            int index = _list.FocusedItem?.Index ?? -1;
            if (index >= 0 && index < _rows.Count)
            {
                ItemActivated?.Invoke(this, new ViewItemEventArgs(_rows[index].Item));
            }
        }

        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    ActivateFocused();
                    e.Handled = true;
                    break;
                case Keys.A when e.Control:
                    _list.SelectAllRows();
                    e.Handled = true;
                    break;
                case Keys.Apps:
                    RequestContextMenuByKey();
                    e.Handled = true;
                    break;
                case Keys.F10 when e.Shift:
                    RequestContextMenuByKey();
                    e.Handled = true;
                    break;
                case Keys.F2:
                    BeginRename();
                    e.Handled = true;
                    break;
                case Keys.F5:
                    if (CurrentLocation != null)
                    {
                        _ = ShowAsync(CurrentLocation);
                    }
                    e.Handled = true;
                    break;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cts?.Cancel();
                _drop.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
