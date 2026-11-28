using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 利用者が並べ替えたあと、選んでいる行が見える位置までスクロールする（F50）。
    /// フォルダを開いたとき・見張りの読み直しなど、利用者の並べ替えでないときは呼ばない（スクロールの位置を保つ）。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>今の一覧を、利用者の操作（列見出し・メニュー・ツールバー）で並べ直し、選んでいる行を見せる。</summary>
        private void ApplyUserSort()
        {
            ApplySortCore();
            RevealSelectedRow(_list);
        }

        /// <summary>
        /// 選んでいる行が見えるようにスクロールする。フォーカスのある行が選ばれていればその行、なければ選ばれている最初の行。
        /// 選択が無ければ何もしない。
        /// </summary>
        private static void RevealSelectedRow(RowList list)
        {
            ListView view = list.View;
            if (view.SelectedIndices.Count == 0)
            {
                return;
            }
            int index = view.FocusedItem?.Index ?? -1;
            if (index < 0 || !view.SelectedIndices.Contains(index))
            {
                index = view.SelectedIndices[0];
            }
            view.EnsureVisible(index);
        }
    }
}
