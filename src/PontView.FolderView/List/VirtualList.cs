using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;

namespace PontView.FolderView
{
    /// <summary>
    /// 仮想モードの一覧の土台（T22）。行の型（TRow）は使う側が決め、表示順の行の配列を正として、
    /// ListView の項目は見えている行だけ、描くときに <see cref="ItemFactory"/> で作る。
    /// 行と位置の対応・並べ替えたあとの選択とスクロールの保ち方・全部の選択・インクリメンタルサーチを受け持つ。
    /// 列・行の見た目・読み込み・並べ替えの規則は持たない（<see cref="FolderList"/> と PontView の本体の一覧が、この上に作る）。
    /// </summary>
    public class VirtualList<TRow> : UserControl where TRow : class
    {
        private readonly ShellListView _view;
        private List<TRow> _rows = new List<TRow>();
        private readonly Dictionary<TRow, int> _index = new Dictionary<TRow, int>(ReferenceEqualityComparer.Instance);
        private bool _rowsReplaced;   // 行を差し替えて、まだ ListView に出していない

        /// <param name="explorerTheme">エクスプローラのテーマで描くか（PontView の本体の一覧は、今までの見た目のため false）。</param>
        public VirtualList(bool explorerTheme = true)
        {
            _view = new ShellListView(explorerTheme) { Dock = DockStyle.Fill, MultiSelect = true };
            Controls.Add(_view);
            _view.RetrieveVirtualItem += (s, e) => e.Item = MakeItem(e.ItemIndex);
            _view.SearchForVirtualItem += OnSearchForVirtualItem;
        }

        /// <summary>中の ListView。列・イベント・表示の設定は、使う側がこれに直接行う。</summary>
        [Browsable(false)]
        public ListView View => _view;

        /// <summary>部品の中から使う、元の型の ListView。</summary>
        internal ShellListView ShellView => _view;

        /// <summary>行から ListView の項目を作る。行が無い（差し替えて、まだ出す前の描画）ときは null を渡す。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<TRow, ListViewItem> ItemFactory { get; set; }

        /// <summary>インクリメンタルサーチで比べる、行の名前。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Func<TRow, string> NameOf { get; set; }

        /// <summary>システムの小さいアイコンのイメージリスト（共有。破棄しない）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IntPtr SystemImageList
        {
            get => _view.SystemImageList;
            set => _view.SystemImageList = value;
        }

        /// <summary>行を出し直して、選択を付け直している最中か（この間の選択の変化は、利用者の操作ではない）。</summary>
        [Browsable(false)]
        public bool RestoringSelection { get; private set; }

        /// <summary>表示順の行。</summary>
        [Browsable(false)]
        public IReadOnlyList<TRow> Rows => _rows;

        /// <summary>行の数。</summary>
        [Browsable(false)]
        public int Count => _rows.Count;

        public TRow RowAt(int index)
        {
            return index >= 0 && index < _rows.Count ? _rows[index] : null;
        }

        /// <summary>行の表示の位置。一覧に無ければ -1。</summary>
        public int IndexOf(TRow row)
        {
            return row != null && _index.TryGetValue(row, out int index) ? index : -1;
        }

        /// <summary>選んでいる行（表示順）。</summary>
        public List<TRow> SelectedRows()
        {
            var rows = new List<TRow>(_view.SelectedIndices.Count);
            foreach (int index in _view.SelectedIndices)
            {
                TRow row = RowAt(index);
                if (row != null)
                {
                    rows.Add(row);
                }
            }
            return rows;
        }

        [Browsable(false)]
        public TRow FocusedRow => RowAt(_view.FocusedItem?.Index ?? -1);

        [Browsable(false)]
        public TRow TopRow => RowAt(_view.TopItem?.Index ?? -1);

        /// <summary>行を選ぶ。clearOthers なら、ほかの行の選択を外す（その行がすでに選ばれていれば、選び直さない）。</summary>
        public void SelectRow(TRow row, bool clearOthers, bool focus, bool ensureVisible)
        {
            int index = IndexOf(row);
            if (index < 0)
            {
                return;
            }
            if (clearOthers)
            {
                foreach (int other in _view.SelectedIndices.Cast<int>().ToList())
                {
                    if (other != index)
                    {
                        _view.Items[other].Selected = false;
                    }
                }
            }
            _view.SelectedIndices.Add(index);   // 仮想モードでは、項目を作らずに選ぶ
            if (focus)
            {
                _view.Items[index].Focused = true;
            }
            if (ensureVisible)
            {
                _view.EnsureVisible(index);
            }
        }

        /// <summary>全部の行を 1 回で選ぶ（仮想モードで 1 行ずつ選ぶと、件数に比例して遅い）。</summary>
        public void SelectAll()
        {
            _view.SelectAllRows();
        }

        /// <summary>
        /// 行を差し替える。ListView にはまだ出さない（続けて <see cref="SortRows"/> か <see cref="ShowRows"/> で出す）。
        /// </summary>
        public void ReplaceRows(List<TRow> rows)
        {
            _rows = rows;
            _rowsReplaced = true;
            RebuildIndex();
        }

        /// <summary>
        /// 行を comparer で並べて出す。行を差し替えていなければ、選択・フォーカス・先頭の行を保つ。
        /// 並びが変わらず、差し替えてもいなければ、何もせずに false を返す。
        /// </summary>
        public bool SortRows(IComparer<TRow> comparer)
        {
            var sorted = new List<TRow>(_rows);
            sorted.Sort(comparer);
            return SetSortedRows(sorted);
        }

        /// <summary>
        /// 並べ終わった行（今の行の並べ替え）を出す。背景で並べたときに使う。行を差し替えていなければ、選択などを保つ。
        /// 並びが変わらず、差し替えてもいなければ、何もせずに false を返す。
        /// </summary>
        public bool SetSortedRows(List<TRow> sorted)
        {
            if (!_rowsReplaced && sorted.SequenceEqual(_rows))
            {
                return false;
            }
            Selection keep = _rowsReplaced ? null : Selection.Capture(this);   // 並べ替える前の位置で、選択を行として覚える
            _rows = sorted;
            RebuildIndex();
            ShowRows(keep);
            return true;
        }

        /// <summary>
        /// 行を ListView に出す。keep があれば、選択・フォーカス・先頭の行を戻す。無ければ、選択を消して先頭から出す。
        /// 仮想モードの ListView は選択を位置で覚えているので、どちらでも選択を消してから付け直す。
        /// </summary>
        public void ShowRows(Selection keep)
        {
            _rowsReplaced = false;
            bool restoring = RestoringSelection;
            RestoringSelection = true;
            _view.BeginUpdate();
            try
            {
                _view.SelectedIndices.Clear();
                if (keep == null)
                {
                    ListViewItem focused = _view.FocusedItem;
                    if (focused != null)
                    {
                        focused.Focused = false;   // 行の数を変えても、フォーカスの位置は残るため
                    }
                }
                _view.VirtualListSize = _rows.Count;   // 先頭の行の位置は保たれる
                if (keep == null && _rows.Count > 0)
                {
                    _view.EnsureVisible(0);
                }
                keep?.Restore(this);
                _view.Invalidate();   // 行の数が同じでも、中身は変わっている
            }
            finally
            {
                _view.EndUpdate();
                RestoringSelection = restoring;
            }
            keep?.RestoreTop(this);   // 描き直しのあとでないと、先頭の行の指定が効かない
        }

        /// <summary>今の選択・フォーカス・先頭の行を覚える（行の並びを変えたあと、<see cref="ShowRows"/> に渡して戻す）。</summary>
        public Selection CaptureSelection()
        {
            return Selection.Capture(this);
        }

        private void RebuildIndex()
        {
            _index.Clear();
            for (int i = 0; i < _rows.Count; i++)
            {
                _index[_rows[i]] = i;
            }
        }

        private ListViewItem MakeItem(int index)
        {
            ListViewItem item = ItemFactory?.Invoke(RowAt(index));
            return item ?? new ListViewItem("");   // null を返すと例外になる
        }

        /// <summary>
        /// キー入力で名前の頭へ移る（インクリメンタルサーチ）。仮想モードでは ListView が探せないので、行の名前から探す。
        /// 開始の位置から末尾へ、無ければ先頭へ回って、名前が打った文字で始まる行（大文字小文字を区別しない）を返す。
        /// </summary>
        private void OnSearchForVirtualItem(object sender, SearchForVirtualItemEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Text) || _rows.Count == 0 || NameOf == null)
            {
                return;
            }
            int start = Math.Clamp(e.StartIndex, 0, _rows.Count - 1);
            for (int n = 0; n < _rows.Count; n++)
            {
                int i = (start + n) % _rows.Count;
                if ((NameOf(_rows[i]) ?? "").StartsWith(e.Text, StringComparison.CurrentCultureIgnoreCase))
                {
                    e.Index = i;
                    return;
                }
            }
        }

        /// <summary>
        /// 並べ替えの前の選択・フォーカス（行で覚え、並べ替えたあと位置で付け直す）と、スクロールの位置（先頭の行の位置）。
        /// スクロールの位置は、行ではなく位置で保つ（以前の ListView.Sort と同じ）。
        /// </summary>
        public sealed class Selection
        {
            private List<TRow> _selected;
            private TRow _focused;
            private int _topIndex;

            internal static Selection Capture(VirtualList<TRow> list)
            {
                return new Selection
                {
                    _selected = list.SelectedRows(),
                    _focused = list.FocusedRow,
                    _topIndex = list._view.TopItem?.Index ?? -1,
                };
            }

            internal void Restore(VirtualList<TRow> list)
            {
                // 全部の行を選んでいたら、まとめて選ぶ（1 行ずつだと、50,000 行で約 1.3 秒かかる）
                if (_selected.Count > 0 && _selected.Count == list._rows.Count)
                {
                    list.SelectAll();
                }
                else
                {
                    foreach (TRow row in _selected)
                    {
                        list.SelectRow(row, false, false, false);
                    }
                }
                int focused = list.IndexOf(_focused);
                if (focused >= 0)
                {
                    list._view.Items[focused].Focused = true;
                }
            }

            internal void RestoreTop(VirtualList<TRow> list)
            {
                int count = list._view.Items.Count;
                if (_topIndex > 0 && count > 0)
                {
                    list._view.TopItem = list._view.Items[Math.Min(_topIndex, count - 1)];
                }
            }
        }
    }
}
