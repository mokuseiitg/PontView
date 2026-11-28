using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ページのシークバー（F53）のつなぎ役。ウィンドウの下部（ステータスバーのすぐ上）に幅いっぱいで置き、
    /// ページ送りの対象（GetPageItems）の今の位置を渡す。バーで求められた位置へは、ページ送りと同じ ShowPageAt で移る。
    /// </summary>
    public partial class FormMain
    {
        private PageSeekBar _pageSeekBar;
        private ToolStripMenuItem _pageSeekItem;   // メニュー「表示」の「シークバー」

        /// <summary>シークバーを作ってステータスバーの上に置き、メニュー「表示」の項目をつなぐ。InitToolbars の後に呼ぶ。</summary>
        private void InitPageSeek()
        {
            _pageSeekBar = new PageSeekBar { Dock = DockStyle.Bottom, Visible = AppSettings.Instance.ShowPageSeekBar };
            _pageSeekBar.PositionRequested += (s, index) =>
            {
                List<ListRow> items = GetPageItems();
                if (index >= 0 && index < items.Count && _tileMode)
                {
                    ShowTilesAt(items, index);   // その位置から n 枚（F90）
                }
                else if (index >= 0 && index < items.Count)
                {
                    ShowPageAt(items, index);
                }
            };
            _pageSeekBar.PageRequested += (s, direction) => Page(direction > 0 ? PageCommand.Next : PageCommand.Prev);

            // 下端に置く部品は、後ろ（子の順の大きい方）ほど外側になる。ステータスバーより内側に置き、そのすぐ上にする
            Controls.Add(_pageSeekBar);
            Controls.SetChildIndex(_pageSeekBar, Controls.GetChildIndex(statusStrip1));

            _pageSeekItem = new ToolStripMenuItem("シークバー(&K)") { CheckOnClick = true, Checked = AppSettings.Instance.ShowPageSeekBar };
            _pageSeekItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.ShowPageSeekBar = _pageSeekItem.Checked;
                _pageSeekBar.Visible = _pageSeekItem.Checked;
            };
            _viewMenu.DropDownItems.Insert(_viewMenu.DropDownItems.IndexOf(_listPaneItem) + 1, _pageSeekItem);   // ツリー・一覧の表示の並び
            UpdatePageSeek();
        }

        /// <summary>シークバーに、画像の数と今の番号を渡す。イメージバーと同じ時に呼ぶ（UpdateImageBar）。</summary>
        private void UpdatePageSeek()
        {
            if (_pageSeekBar == null)
            {
                return;
            }
            List<ListRow> items = GetPageItems();
            int index = _currentRow != null ? GetCurrentIndex() : -1;
            _pageSeekBar.SetPosition(items.Count, index, _tileMode && _tileTop >= 0 ? TileCount : 1);   // タイル表示は範囲のバー（F90）
        }
    }
}
