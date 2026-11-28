using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 親フォルダの一覧（F83）の前後のフォルダのボタン（D8）と、並べ替え・列幅（4.4）・列の並び（F87）。
    /// 並びは下の一覧と同じ比較で、親の一覧用の設定を 1 つだけ持つ（列見出しだけで変える）。
    /// </summary>
    public partial class FormMain
    {
        // ---- 前後のフォルダのボタン（D8） ----

        /// <summary>親の一覧の今の並びで、前（-1）・次（+1）の行へ移れるか。読み込み中・端では移れない。</summary>
        private bool CanMoveParent(int direction)
        {
            int index = CurrentParentIndex();
            return !_parentLoading && index >= 0 && index + direction >= 0 && index + direction < _parentList.Count;
        }

        /// <summary>親の一覧の前（-1）・次（+1）の行を選んで開く。</summary>
        private void MoveParentSelection(int direction)
        {
            if (!CanMoveParent(direction))
            {
                return;
            }
            ListRow row = _parentList.RowAt(CurrentParentIndex() + direction);
            _parentSyncing = true;
            try
            {
                _parentList.SelectRow(row, true, true, true);
            }
            finally
            {
                _parentSyncing = false;
            }
            _parentKeyTimer.Stop();
            OpenParentRow(row);
        }

        /// <summary>前後の基準の行の位置（選んでいる行。無ければ今の場所の行）。</summary>
        private int CurrentParentIndex()
        {
            if (_parentList.View.SelectedIndices.Count > 0)
            {
                return _parentList.View.SelectedIndices[0];
            }
            return _parentList.IndexOf(FindParentRow(_parentAnchor?.FullPath));
        }

        // ---- 並べ替えと列幅（4.4） ----

        /// <summary>列見出しのクリック。同じ列なら昇順・降順を切り替え、別の列なら昇順で始める（下の一覧と同じ）。</summary>
        private void OnParentColumnClick(object sender, ColumnClickEventArgs e)
        {
            SortColumn? clicked = null;
            foreach (SortColumn column in SortColumnOrder)
            {
                if (ColumnIndexOf(column, _parentList) == e.Column)
                {
                    clicked = column;
                }
            }
            if (!clicked.HasValue)
            {
                return;
            }
            ListSortSettings s = AppSettings.Instance.ParentListSort;
            if (s.Column == clicked.Value)
            {
                s.Descending = !s.Descending;
            }
            else
            {
                s.Column = clicked.Value;
                s.Descending = false;
            }
            _parentList.Comparer.Apply(s);
            _parentSyncing = true;
            try
            {
                _parentList.SortRows(_parentList.Comparer);   // 選択は保つ
            }
            finally
            {
                _parentSyncing = false;
            }
            SortGlyph.Set(_parentList.View, e.Column, s.Descending ? SortOrder.Descending : SortOrder.Ascending);
            RevealSelectedRow(_parentList);   // 選んでいる行を見せる（F50、FormMain.SortReveal.cs）
            UpdateNavButtons();
        }

        private List<int> _defaultParentOrder;   // 作ったときの列の並び（既定。F87）

        /// <summary>
        /// 覚えた列幅と列の並び（F87）を当てる。無い・壊れていれば既定（名前と更新日時が左ペインに収まる幅。並びは名前の右に更新日時）。
        /// 列見出しのドラッグで並びを変えられるようにする。
        /// </summary>
        private void ApplyParentColumnWidths(bool useDefault = false)
        {
            ListView view = _parentList.View;
            if (_defaultParentOrder == null)
            {
                _defaultParentOrder = ListColumnMemory.Order(view);   // 作ったときの並び（CreateParentList）
                view.AllowColumnReorder = true;
                // 並びの変更の通知は、並びが変わる前に来る。変わったあとで覚える
                view.ColumnReordered += (s, e) => BeginInvoke(new System.Action(RememberParentColumnWidths));
            }
            int count = view.Columns.Count;
            List<int> saved = useDefault ? null : AppSettings.Instance.ParentListColumnWidths;
            List<int> widths;
            if (ListColumnMemory.IsValidWidths(saved, count))
            {
                widths = saved;
            }
            else
            {
                widths = DefaultColumnWidths().ToList();
                widths[columnHeaderName.Index] = Dpi(NameColumnMin);
            }
            List<int> order = useDefault ? null : AppSettings.Instance.ParentListColumnOrder;
            if (!ListColumnMemory.IsValidOrder(order, count))
            {
                order = _defaultParentOrder;
            }
            _restoringParentColumns = true;
            try
            {
                ListColumnMemory.ApplyWidths(view, widths);
                ListColumnMemory.ApplyOrder(view, order);
            }
            finally
            {
                _restoringParentColumns = false;
            }
        }

        /// <summary>幅と並びを既定に戻して覚える（メニュー「列幅を既定に戻す」。F87 の D4）。</summary>
        private void ResetParentColumns()
        {
            ApplyParentColumnWidths(true);
            RememberParentColumnWidths();
        }

        /// <summary>列幅と列の並びを設定へ覚える（保存は終了時。パスは入れない）。</summary>
        private void RememberParentColumnWidths()
        {
            if (_restoringParentColumns || IsDisposed)
            {
                return;
            }
            AppSettings.Instance.ParentListColumnWidths = ListColumnMemory.Widths(_parentList.View);
            AppSettings.Instance.ParentListColumnOrder = ListColumnMemory.Order(_parentList.View);
        }
    }
}
