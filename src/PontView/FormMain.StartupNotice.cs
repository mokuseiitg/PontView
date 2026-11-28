using System.Collections.Generic;

namespace PontView
{
    /// <summary>
    /// 起動の途中の知らせ（壊れた設定ファイルなど。B60）。起動の復元（本棚表示・前回の場所）がステータスバーを
    /// 上書きするので、溜めておき、復元が終わってから出す。
    /// </summary>
    public partial class FormMain
    {
        private readonly List<string> _startupNotices = new List<string>();
        private bool _startupNoticesShown;   // 起動の復元が終わり、溜めた知らせを出した

        /// <summary>起動の途中の知らせを溜める。起動の復元が終わったあとなら、すぐステータスバーに出す。</summary>
        private void AddStartupNotice(string text)
        {
            if (_startupNoticesShown)
            {
                _statusLabel.Text = text;
                return;
            }
            _startupNotices.Add(text);
        }

        /// <summary>
        /// 溜めた知らせをステータスバーに出す（複数なら「／」でつなぐ。全文はツールチップ）。起動の復元の後に呼ぶ。
        /// 復元で選んだ本棚などの知らせが後から届くこともあるので、いま待っている処理の後に出す。
        /// </summary>
        private void ShowStartupNotices()
        {
            _startupNoticesShown = true;
            if (_startupNotices.Count == 0 || IsDisposed)
            {
                return;
            }
            string text = string.Join("／", _startupNotices);
            _startupNotices.Clear();
            BeginInvoke(new System.Action(() => _statusLabel.Text = text));
        }
    }
}
