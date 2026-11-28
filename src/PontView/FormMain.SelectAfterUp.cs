using System;
using System.Windows.Forms;
using PontView.Items;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 「上へ」で親へ移ったとき、一覧で元の場所（フォルダ・書庫）の行を選ぶ（F43。エクスプローラと同じ）。
    /// 移る前の場所を覚えておき、親の一覧を作ったあとに選ぶ。選んだら、その移動では最初の画像の自動表示（F16）をしない。
    /// 履歴の移動（戻る・進む）でも、さっきまでの場所が行き先の中にあれば、同じに選ぶ（F85）。
    /// </summary>
    public partial class FormMain
    {
        private string _upFromPath;         // 「上へ」で移る前の場所のパス。1 回使ったら捨てる
        private string _upFromParentPath;   // その親のパス。着いた場所がこれと違えば（移動が目的に着かなかった）使わない

        /// <summary>「上へ」で移る前に、今の場所を覚える。</summary>
        private void RememberUpFrom(ViewItem from)
        {
            _upFromPath = from?.FullPath;
            _upFromParentPath = from?.Parent?.FullPath;
        }

        /// <summary>
        /// 履歴の移動（戻る・進む）の前に、今の場所が行き先（targetPath）の中にあれば、その経路の直下の項目を覚える（F85）。
        /// 例: 今が D:\a\b\c.zip、行き先が D:\a なら D:\a\b。中に無ければ何も覚えない（今までどおり自動表示）。
        /// </summary>
        private void RememberHistoryFrom(ViewItem from, string targetPath)
        {
            ForgetUpFrom();
            if (string.IsNullOrEmpty(targetPath))
            {
                return;
            }
            // 親をたどり、親が行き先と同じになる項目を探す（深さの分だけ。1 回の移動に 1 度）
            for (ViewItem item = from; item?.Parent != null; item = item.Parent)
            {
                if (string.Equals(item.Parent.FullPath, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    _upFromPath = item.FullPath;
                    _upFromParentPath = targetPath;
                    return;
                }
            }
        }

        /// <summary>覚えた場所を捨てる（移動しなかった・移動の処理が済んだ）。</summary>
        private void ForgetUpFrom()
        {
            _upFromPath = null;
            _upFromParentPath = null;
        }

        /// <summary>
        /// ShowLocation で一覧を作ったあとに呼ぶ。「上へ」で親（location）へ着いたなら、元の場所の行を選んで見える位置へスクロールする。
        /// 選んだら true（呼び出し側は自動表示をしない）。行が無い（消えた・隠しの設定で出ない）ときは何も選ばず false。
        /// </summary>
        private bool SelectUpFromRow(ViewItem location)
        {
            string from = _upFromPath;
            string parent = _upFromParentPath;
            ForgetUpFrom();
            if (from == null || !string.Equals(location.FullPath, parent, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            // 移動 1 回につき 1 度だけの探索なので、行の数だけ調べる
            foreach (ListRow row in _folderList.Rows)
            {
                if (row.Tag is ViewItem item && string.Equals(item.FullPath, from, StringComparison.OrdinalIgnoreCase))
                {
                    _folderList.SelectRow(row, true, true, true);   // 選ぶだけで開かない。一覧にフォーカスは移さない
                    return true;
                }
            }
            return false;
        }

    }
}
