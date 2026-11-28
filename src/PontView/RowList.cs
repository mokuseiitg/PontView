using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 本体の一覧（T22）。部品の仮想の一覧の土台に、本体の行（<see cref="ListRow"/>）・並べ替えの比較・行の項目からの引き当てを足したもの。
    /// 列・行の見た目・読み込みは FormMain が受け持つ（今までの listView1 の作りのまま）。見た目は今までと同じ（エクスプローラのテーマにしない）。
    /// </summary>
    internal sealed class RowList : VirtualList<ListRow>
    {
        private readonly Dictionary<object, ListRow> _rowOfTag = new Dictionary<object, ListRow>(ReferenceEqualityComparer.Instance);

        public RowList(string name) : base(explorerTheme: false)
        {
            Name = name;
            View.Name = "listView1";   // UI オートメーション・確かめのスクリプトが使う名前（今までと同じ）
            View.UseCompatibleStateImageBehavior = false;
            View.HideSelection = false;
            NameOf = row => row.Name;   // インクリメンタルサーチは、行の名前の頭で探す
        }

        /// <summary>「場所」の列（検索・本棚の一覧だけ。無ければ null）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ColumnHeader LocationColumn { get; set; }

        /// <summary>「登録日時」の列（本棚の一覧だけ。無ければ null）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ColumnHeader AddedColumn { get; set; }

        /// <summary>並べ替えの比較（設定は表示の種類ごとに FormMain が移す）。</summary>
        public ListRowComparer Comparer { get; } = new ListRowComparer();

        /// <summary>並べ替えの設定の種類（フォルダ・書庫の中・検索・本棚の一覧）。</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public SortContext SortContext { get; set; } = SortContext.Folder;

        /// <summary>行を差し替える（まだ出さない）。行の項目からの引き当ても作り直す。</summary>
        public void SetRows(List<ListRow> rows)
        {
            ReplaceRows(rows);
            _rowOfTag.Clear();
            foreach (ListRow row in rows)
            {
                _rowOfTag[row.Tag] = row;
            }
        }

        /// <summary>
        /// 前からある行を含む行の並びに替えて、すぐ出す（届いた順に出す場所。T20）。前からある行の選択・フォーカスは保つ。
        /// 行の項目からの引き当ても作り直す。
        /// </summary>
        public void MergeRows(List<ListRow> rows)
        {
            _rowOfTag.Clear();
            foreach (ListRow row in rows)
            {
                _rowOfTag[row.Tag] = row;
            }
            SetSortedRows(rows);
        }

        /// <summary>行の項目（ViewItem・SearchHit・ShelfEntry）そのものから、その行を引く。無ければ null。</summary>
        public ListRow RowOfTag(object tag)
        {
            return tag != null && _rowOfTag.TryGetValue(tag, out ListRow row) ? row : null;
        }
    }
}
