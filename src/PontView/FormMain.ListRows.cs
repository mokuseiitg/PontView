using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 一覧の行のモデル（T13）。一覧の中身は、表示順の行（ListRow）の配列を正とし、ListView の項目はそこから作る。
    /// ListView は仮想モードで、見えている行だけを、描くときに行から作る（RetrieveVirtualItem）。
    /// ListView の項目（ListViewItem）を参照で覚えず、行と位置（インデックス）で扱う（仮想モードでは、項目は取り出すたびに別物になるため）。
    /// 行・位置・選択の持ち主は一覧（RowList。部品の土台の上）で、ここはそれへの取り次ぎと、行の見た目（T22）。
    /// </summary>
    public partial class FormMain
    {
        // 本体の一覧（T22。部品の土台の上）。フォルダ・本棚・検索のパネルごとに 1 つずつ
        private RowList _folderList, _shelfList, _searchList;
        private int _rowSeq;

        /// <summary>左ペインに出しているパネルの一覧。</summary>
        private RowList LeftList => _searchView ? _searchList : _shelfView ? _shelfList : _folderList;

        /// <summary>
        /// 一覧の操作（メニュー・キー・列）の相手。ふだんは左ペインの一覧。右ペイン（F56）の一覧を最後に触った
        /// （フォーカスを移した・押した）ときは、その一覧。
        /// </summary>
        private RowList _list => _interactList != null && _interactList != LeftList && IsShownOnRightList(_interactList) ? _interactList : LeftList;

        private RowList _interactList;   // 最後にフォーカスを移した・押した一覧

        /// <summary>list が右ペインに出ているか。</summary>
        private bool IsShownOnRightList(RowList list)
        {
            return _rightPane != null && (list == _shelfList ? IsShownOnRight(_shelfFiler) : list == _searchList && IsShownOnRight(_searchFiler));
        }

        /// <summary>
        /// ページ送りの元の一覧（T22 の K7・D5）。本棚の一覧には画像が無いので、本棚のパネルを出している間はフォルダの一覧で送る。
        /// ステータスバーの情報・破損の枚数・先読みも、この一覧について数える。
        /// </summary>
        private RowList PageList => _searchView ? _searchList : _folderList;

        /// <summary>3 つの一覧（フォルダ・本棚・検索の順）。</summary>
        private IEnumerable<RowList> AllLists => new[] { _folderList, _shelfList, _searchList };

        /// <summary>今までの listView1 にあたる、今の表示の一覧の中の ListView（T22）。</summary>
        private ListView listView1 => _list.View;

        /// <summary>表示順の行（今の表示の一覧のもの）。</summary>
        private IReadOnlyList<ListRow> _rows => _list.Rows;

        /// <summary>検索・本棚の一覧の「場所」の列（今の表示の一覧のもの。フォルダの一覧には無い）。</summary>
        private ColumnHeader _locationColumn => _list.LocationColumn;

        /// <summary>本棚の一覧の「登録日時」の列（今の表示の一覧のもの）。</summary>
        private ColumnHeader _addedColumn => _list.AddedColumn;

        /// <summary>並べ替えの比較（一覧のもの）。</summary>
        private ListRowComparer _rowComparer => _list.Comparer;

        /// <summary>並べ替えの設定の種類（一覧のもの）。</summary>
        private SortContext _sortContext
        {
            get => _list.SortContext;
            set => _list.SortContext = value;
        }

        /// <summary>
        /// 3 つの一覧を作る（T22）。列・今までデザイナで付けていたイベント・タブの順を、ここで付ける。InitFilerPanels から呼ぶ。
        /// フォルダの一覧はデザイナの列を使い、本棚・検索の一覧は同じ並びの列を作って、末尾に「場所」（と「登録日時」）を足す。
        /// </summary>
        private void CreateRowLists()
        {
            _folderList = new RowList("folderList") { Dock = DockStyle.Fill, TabIndex = 3, SortContext = SortContext.Folder };
            _folderList.View.Columns.AddRange(new[] { columnHeaderName, columnHeaderSize, columnHeaderType, columnHeaderUpdateTime, columnHeaderCreationTime });
            _shelfList = new RowList("shelfList") { Dock = DockStyle.Fill, TabIndex = 3, SortContext = SortContext.Shelf };
            _searchList = new RowList("searchList") { Dock = DockStyle.Fill, TabIndex = 3, SortContext = SortContext.Search };
            foreach (RowList list in new[] { _shelfList, _searchList })
            {
                foreach (ColumnHeader column in _folderList.View.Columns)
                {
                    list.View.Columns.Add(new ColumnHeader { Text = column.Text, TextAlign = column.TextAlign, Width = column.Width });
                }
                list.LocationColumn = new ColumnHeader { Text = "場所" };
                list.View.Columns.Add(list.LocationColumn);
                list.LocationColumn.DisplayIndex = 1;   // 名前の右に出す（列の番号は末尾。ほかの列の番号を変えないため。F38）
            }
            _shelfList.View.Name = "shelfListView";   // UI オートメーションで見分ける名前（フォルダの一覧は今までの listView1）
            _searchList.View.Name = "searchListView";
            _shelfList.AddedColumn = new ColumnHeader { Text = "登録日時" };
            _shelfList.View.Columns.Add(_shelfList.AddedColumn);
            foreach (RowList list in AllLists)
            {
                RowList owner = list;
                list.ItemFactory = row =>
                {
                    ListViewItem item = MakeRowItem(owner, row);
                    QueryRowIcon(row);   // 項目ごとのアイコンが要る行は、見えたときに背景で聞く（FormMain.Location.cs）
                    return item;
                };
                ListView view = list.View;
                view.AfterLabelEdit += listView1_AfterLabelEdit;
                view.BeforeLabelEdit += listView1_BeforeLabelEdit;
                view.ColumnClick += listView1_ColumnClick;
                view.ItemSelectionChanged += listView1_ItemSelectionChanged;
                view.DoubleClick += listView1_DoubleClick;
                view.KeyUp += listView1_KeyUp;
                view.MouseDown += listView1_MouseDown;
                view.MouseLeave += listView1_MouseLeave;
                view.MouseUp += listView1_MouseUp;
                view.VirtualItemsSelectionRangeChanged += ListView1_VirtualItemsSelectionRangeChanged;
                view.Enter += (s, e) => _interactList = owner;   // 一覧の操作の相手（F56。右ペインの一覧を触ったら、その一覧）
                view.MouseDown += (s, e) => _interactList = owner;
            }
        }

        /// <summary>3 つの一覧の ListView それぞれに、同じ設定・イベントを付ける（今まで listView1 に付けていたもの）。</summary>
        private void ForEachListView(Action<ListView> action)
        {
            foreach (RowList list in AllLists)
            {
                action(list.View);
            }
        }

        /// <summary>イベントを受けた ListView の一覧。</summary>
        private RowList ListOf(object sender)
        {
            foreach (RowList list in AllLists)
            {
                if (ReferenceEquals(list.View, sender))
                {
                    return list;
                }
            }
            return _list;
        }

        /// <summary>行を作る（作った順の番号を振る）。</summary>
        private ListRow NewRow(object tag)
        {
            return new ListRow(tag, _rowSeq++);
        }

        /// <summary>
        /// 一覧の行を差し替える。ListView にはまだ出さない（続けて ApplySortCore で並べて出す）。
        /// ページ送りの対象も捨てる。omitted は、行にしなかったその場所のファイル（ファイル総数に足す。F66）。
        /// 本棚の一覧・検索の結果・空の一覧では渡さない（0 に戻る）。
        /// </summary>
        private void ReplaceRows(List<ListRow> rows, OmittedFiles omitted = default)
        {
            ReplaceRows(_list, rows, omitted);
        }

        /// <summary>list の行を差し替える（場所の読み込み・外部の変更の反映は、フォルダの一覧を名指しする。T22）。</summary>
        private void ReplaceRows(RowList list, List<ListRow> rows, OmittedFiles omitted = default)
        {
            list.SetRows(rows);
            if (list == PageList)
            {
                _omittedFiles = omitted;   // 一覧に出ないファイルの数は、ページ送りの元の一覧のもの（本棚の一覧では変えない）
                InvalidatePageList();
            }
        }

        /// <summary>一覧を空にして出す（本棚表示・検索表示への切り替えなど）。</summary>
        private void ClearRows()
        {
            ReplaceRows(new List<ListRow>());
            ShowRows(null);
        }

        /// <summary>フォルダの一覧（場所の中身）を空にして出す。場所が無くなったとき（ClearLocation）。</summary>
        private void ClearFolderRows()
        {
            bool suppress = _suppressSelectionShow;
            _suppressSelectionShow = true;
            try
            {
                _folderList.SetRows(new List<ListRow>());
                _folderList.ShowRows(null);
            }
            finally
            {
                _suppressSelectionShow = suppress;
            }
            _omittedFiles = default;
            InvalidatePageList();
        }

        private ListRow RowAt(int index)
        {
            return _list.RowAt(index);
        }

        /// <summary>行の表示の位置。一覧に無ければ -1。</summary>
        private int IndexOfRow(ListRow row)
        {
            return _list.IndexOf(row);
        }

        /// <summary>行の項目（ViewItem・SearchHit・ShelfEntry）そのものから、その行を引く。無ければ null。</summary>
        private ListRow RowOfTag(object tag)
        {
            return _list.RowOfTag(tag);
        }

        /// <summary>選んでいる行（表示順）。</summary>
        private List<ListRow> SelectedRows()
        {
            return _list.SelectedRows();
        }

        private ListRow FocusedRow()
        {
            return _list.FocusedRow;
        }

        private ListRow TopRow()
        {
            return _list.TopRow;
        }

        /// <summary>行を選ぶ。clearOthers なら、ほかの行の選択を外す（その行がすでに選ばれていれば、選び直さない）。</summary>
        private void SelectRow(ListRow row, bool clearOthers, bool focus, bool ensureVisible)
        {
            _list.SelectRow(row, clearOthers, focus, ensureVisible);
        }

        /// <summary>
        /// 行を今の並べ替えの設定で並べ、ListView に出す。行を差し替えていなければ、選択・フォーカス・先頭の行を保つ。
        /// 並びが変わらず、差し替えてもいなければ、何もしない。選択の付け直しは、画像の表示を起こさない。
        /// </summary>
        private void SortRows(RowList list)
        {
            bool suppress = _suppressSelectionShow;
            _suppressSelectionShow = true;
            try
            {
                list.SortRows(list.Comparer);
            }
            finally
            {
                _suppressSelectionShow = suppress;
            }
        }

        /// <summary>
        /// 行を ListView に出す。keep があれば、選択・フォーカス・先頭の行を戻す。無ければ（行の差し替え）、選択を消して先頭から出す。
        /// 選択の付け直しは、画像の表示を起こさない。
        /// </summary>
        private void ShowRows(RowList.Selection keep)
        {
            bool suppress = _suppressSelectionShow;
            _suppressSelectionShow = true;
            try
            {
                _list.ShowRows(keep);
            }
            finally
            {
                _suppressSelectionShow = suppress;
            }
        }

        /// <summary>行の値が変わった（名前の変更・作成日時）。見えている行を描き直す（行の値から作り直される）。</summary>
        private void RefreshRowItems()
        {
            listView1.Invalidate();
        }
        /// <summary>
        /// 行から ListView の項目を作る（RetrieveVirtualItem）。列は、そのときの ListView の列（検索表示の「場所」を含む）に合わせる。
        /// row が null（行を差し替えて、まだ ListView に出す前の描画）なら、空の項目を返す（null を返すと例外になる）。
        /// </summary>
        /// <summary>列の番号が範囲内なら、その列の文字を入れる。</summary>
        private static void SetSubItem(ListViewItem lvi, int index, string text)
        {
            if (index >= 0 && index < lvi.SubItems.Count)
            {
                lvi.SubItems[index].Text = text;
            }
        }

        private ListViewItem MakeRowItem(RowList list, ListRow row)
        {
            row ??= new ListRow(null, -1);
            // 列ごとに描く経路にする。行ごとの経路では、仮想モードの行で、日本語の書体に無い文字（韓国語・絵文字など）の
            // 補い（フォントリンク）が効かず、行全体が別の書体や「□」になる（T13 段階 5 の NG 4。実体の行では起きない）
            var lvi = new ListViewItem(row.Name) { Tag = row, UseItemStyleForSubItems = false };
            for (int i = 1; i < list.View.Columns.Count; i++)
            {
                lvi.SubItems.Add("");
            }
            FillRowItem(list, lvi, row);
            return lvi;
        }

        private void FillRowItem(RowList list, ListViewItem lvi, ListRow row)
        {
            lvi.Text = row.Name;
            lvi.ImageIndex = row.ImageIndex;
            // 列の番号は、3 つの一覧で同じ並び（名前・サイズ・種類・更新日時・作成日時〔・場所・登録日時〕）。
            // 一覧を壊す途中（終了時など）は列が外れて番号が -1 になることがあるので、範囲を確かめてから入れる
            SetSubItem(lvi, columnHeaderType.Index, row.TypeName);
            SetSubItem(lvi, columnHeaderSize.Index, row.Size >= 0 ? ByteData.GetFormatSizeString(row.Size) : "");
            SetSubItem(lvi, columnHeaderUpdateTime.Index, row.Modified?.ToString(DateTimeFormat) ?? "");
            SetSubItem(lvi, columnHeaderCreationTime.Index, row.Created?.ToString(DateTimeFormat) ?? "");
            if (list.LocationColumn != null)
            {
                SetSubItem(lvi, list.LocationColumn.Index, row.Location);
            }
            if (list.AddedColumn != null)
            {
                SetSubItem(lvi, list.AddedColumn.Index, row.Added?.ToString(DateTimeFormat) ?? "");   // 登録日時（F40・F41）
            }
            if (row.Dimmed)
            {
                // 本棚の、無い・確かめられない登録項目（F40）。列ごとに描く経路なので、各列に色を付ける
                foreach (ListViewItem.ListViewSubItem sub in lvi.SubItems)
                {
                    sub.ForeColor = SystemColors.GrayText;
                }
            }
            ApplyDamageColor(lvi, row);   // 破損と分かった画像は薄い赤（B16・F8。FormMain.ImageCheck.cs）
        }

        private bool _listImageListSet;   // 一覧にシステムのイメージリストを付けたか（得られなかったら、場所を開いたときに付け直す）

        /// <summary>
        /// 一覧の小さいアイコンに、システムのイメージリスト（IconCache の番号の元）を付ける。共有のイメージリストなので、
        /// 一覧を閉じても破棄しない（土台の ListView が LVS_SHAREIMAGELISTS で作る）。一覧は詳細表示だけなので、大きいアイコンは付けない。
        /// </summary>
        private void SetListImageList(IntPtr imageList)
        {
            if (imageList == IntPtr.Zero)
            {
                AppLog.Warn("FormMain.ListRows", "一覧のイメージリストを得られない（場所を開いたときに付け直す）");
                return;
            }
            _listImageListSet = true;
            foreach (RowList list in AllLists)
            {
                list.SystemImageList = imageList;   // ハンドルがまだ無い一覧には、ハンドルを作ったときに付く（土台）
            }
            if (_parentList != null)
            {
                _parentList.SystemImageList = imageList;   // 親フォルダの一覧（F83）
            }
        }

        /// <summary>全部の行を 1 回で選ぶ。仮想モードの ListView には、全部を選ぶ API が無いため。</summary>
        private void SelectAllRows()
        {
            _list.SelectAll();
        }

        /// <summary>
        /// 範囲の選択（Shift+クリックなど）の知らせ。仮想モードでは ItemSelectionChanged が来ないので、
        /// 選択が 1 つだけになったときは、1 つ選んだときと同じく画像を表示する。
        /// </summary>
        private void ListView1_VirtualItemsSelectionRangeChanged(object sender, ListViewVirtualItemsSelectionRangeChangedEventArgs e)
        {
            RowList list = ListOf(sender);
            if (_tileMode && list == PageList)
            {
                ScheduleTileSelectionCheck();   // F90
                return;
            }
            if (e.IsSelected && list.View.SelectedIndices.Count == 1)
            {
                OnSingleRowSelected(list, list.View.SelectedIndices[0]);
            }
        }
    }
}
