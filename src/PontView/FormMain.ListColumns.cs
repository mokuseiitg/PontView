using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 一覧の列幅（F26）と列の並び（F87）。既定の幅は、日時などの最長の例をフォントで測って決める。
    /// フォルダ・本棚・検索の 3 つの一覧（T22）は、幅と並びをそれぞれ別に覚えて復元する（F87。右ペインに置いても同じ一覧）。
    /// 親フォルダの一覧（F83）の幅と並びは FormMain.ParentListOrder.cs。
    /// </summary>
    public partial class FormMain
    {
        private const int ColumnPadding = 24;       // 文字の左右の余白（アイコン・区切りの分、96dpi 基準）
        private const int NameColumnMin = 160;      // 名前の列の既定の幅（96dpi 基準）
        private const int ColumnWidthMax = ListColumnMemory.WidthMax;   // 記憶した幅の上限（これを超える値は壊れた設定とみなす）

        private bool _restoringColumns;   // 列幅・並びの設定中（変更イベントを記憶として扱わない）
        private readonly Dictionary<RowList, List<int>> _defaultColumnOrders = new Dictionary<RowList, List<int>>();   // 作ったときの並び（既定）

        /// <summary>
        /// 3 つの一覧の幅と並びを復元（無ければ既定）し、変更を一覧ごとに記憶する。列見出しのドラッグで並びを変えられるようにする。
        /// メニュー「表示」に「列幅を既定に戻す」を足す。InitLayout の後（メニュー「表示」の作成後）に呼ぶ。
        /// </summary>
        private void InitListColumns()
        {
            foreach (RowList list in AllLists)
            {
                RowList owner = list;
                _defaultColumnOrders[owner] = ListColumnMemory.Order(owner.View);   // 場所の列は名前の右（CreateRowLists）
                owner.View.AllowColumnReorder = true;
                ApplyListColumns(owner, false);
                owner.View.ColumnWidthChanged += (s, e) => RememberListColumns(owner);
                // 並びの変更の通知は、並びが変わる前に来る。変わったあとで覚える
                owner.View.ColumnReordered += (s, e) => BeginInvoke(new Action(() => RememberListColumns(owner)));
            }

            var resetItem = new ToolStripMenuItem("列幅を既定に戻す(&W)");
            resetItem.Click += (s, e) => ResetAllListColumns();
            _viewMenu.DropDownItems.Add(resetItem);
        }

        /// <summary>4 つの一覧（親の一覧も）の幅と並びを既定に戻し、それを覚える（F87 の D4）。</summary>
        private void ResetAllListColumns()
        {
            foreach (RowList list in AllLists)
            {
                ApplyListColumns(list, true);
                RememberListColumns(list);
            }
            ResetParentColumns();   // FormMain.ParentListOrder.cs
        }

        /// <summary>
        /// 一覧に、覚えた幅と並びを当てる。useDefault か、覚えたものが無い・壊れているときは既定にする。
        /// 本棚・検索の幅が無いときは、F86 までの共有の幅から始める（F87 の D5）。
        /// </summary>
        private void ApplyListColumns(RowList list, bool useDefault)
        {
            ListView view = list.View;
            int count = view.Columns.Count;
            List<int> widths = useDefault ? null : SavedColumnWidths(list);
            if (!ListColumnMemory.IsValidWidths(widths, count))
            {
                widths = DefaultListColumnWidths(list, !useDefault);
            }
            List<int> order = useDefault ? null : SavedColumnOrder(list);
            if (!ListColumnMemory.IsValidOrder(order, count))
            {
                order = _defaultColumnOrders[list];
            }
            _restoringColumns = true;
            try
            {
                ListColumnMemory.ApplyWidths(view, widths);
                ListColumnMemory.ApplyOrder(view, order);
            }
            finally
            {
                _restoringColumns = false;
            }
        }

        /// <summary>一覧の今の幅と並びを、その一覧の設定へ覚える（保存は終了時。ほかの一覧には写さない。F87）。</summary>
        private void RememberListColumns(RowList list)
        {
            if (_restoringColumns || IsDisposed)
            {
                return;
            }
            List<int> widths = ListColumnMemory.Widths(list.View);
            List<int> order = ListColumnMemory.Order(list.View);
            AppSettings st = AppSettings.Instance;
            if (list == _shelfList)
            {
                st.ShelfListColumnWidths = widths;
                st.ShelfListColumnOrder = order;
            }
            else if (list == _searchList)
            {
                st.SearchListColumnWidths = widths;
                st.SearchListColumnOrder = order;
            }
            else
            {
                st.ColumnWidths = widths;
                st.FolderListColumnOrder = order;
            }
        }

        private List<int> SavedColumnWidths(RowList list)
        {
            AppSettings st = AppSettings.Instance;
            return list == _shelfList ? st.ShelfListColumnWidths : list == _searchList ? st.SearchListColumnWidths : st.ColumnWidths;
        }

        private List<int> SavedColumnOrder(RowList list)
        {
            AppSettings st = AppSettings.Instance;
            return list == _shelfList ? st.ShelfListColumnOrder : list == _searchList ? st.SearchListColumnOrder : st.FolderListColumnOrder;
        }

        /// <summary>
        /// 一覧の既定の幅（列の番号の順）。fromShared なら、F86 までの共有の幅（妥当なものだけ）を使う（F87 の D5）。
        /// 場所の列（本棚・検索）・登録日時の列（本棚）は末尾の番号。
        /// </summary>
        private List<int> DefaultListColumnWidths(RowList list, bool fromShared)
        {
            AppSettings st = AppSettings.Instance;
            int count = FolderColumnCount();
            var widths = new List<int>(fromShared && ListColumnMemory.IsValidWidths(st.ColumnWidths, count) ? st.ColumnWidths : DefaultColumnWidths());
            if (list.LocationColumn != null)
            {
                int location = st.SearchLocationColumnWidth;
                widths.Add(fromShared && InWidthRange(location) ? location : DefaultLocationColumnWidth());
            }
            if (list.AddedColumn != null)
            {
                int added = st.ShelfAddedColumnWidth;
                widths.Add(fromShared && InWidthRange(added) ? added : widths[columnHeaderUpdateTime.Index]);
            }
            return widths;
        }

        private static bool InWidthRange(int width)
        {
            return width >= ListColumnMemory.WidthMin && width <= ListColumnMemory.WidthMax;
        }

        /// <summary>
        /// 既定の列幅。名前以外は、その列の最長の例の文字幅に余白を足す。名前は、固定の幅（日時などを切らないことを優先）。
        /// </summary>
        private int[] DefaultColumnWidths()
        {
            var widths = new int[FolderColumnCount()];
            widths[columnHeaderName.Index] = Dpi(NameColumnMin) + Dpi(80);
            widths[columnHeaderSize.Index] = MeasureColumn("1,023.99MB", columnHeaderSize);
            widths[columnHeaderType.Index] = MeasureColumn("ファイル フォルダー", columnHeaderType);
            widths[columnHeaderUpdateTime.Index] = MeasureColumn(new DateTime(2026, 12, 31, 23, 59, 59).ToString(DateTimeFormat), columnHeaderUpdateTime);
            widths[columnHeaderCreationTime.Index] = MeasureColumn(new DateTime(2026, 12, 31, 23, 59, 59).ToString(DateTimeFormat), columnHeaderCreationTime);
            return widths;
        }

        /// <summary>
        /// 例の文字列の幅と、列見出しの文字の幅の大きいほうに、余白を足した幅を返す。
        /// </summary>
        private int MeasureColumn(string sample, ColumnHeader header)
        {
            int sampleWidth = TextRenderer.MeasureText(sample, listView1.Font).Width;
            int headerWidth = TextRenderer.MeasureText(header.Text, listView1.Font).Width;
            return Math.Max(sampleWidth, headerWidth) + Dpi(ColumnPadding);
        }

        /// <summary>フォルダ表示の列の数（検索表示・本棚の一覧だけの場所・登録日時の列〔末尾〕を除く。F38・F40）。</summary>
        private int FolderColumnCount()
        {
            return _folderList.View.Columns.Count;
        }
    }
}
