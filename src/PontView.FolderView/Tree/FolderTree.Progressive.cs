using System;
using System.Collections.Generic;
using System.Threading;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// ネットワーク（「ネットワーク」・サーバー）の子を、届いた順にツリーへ出す（T20）。
    /// 「ネットワーク」の探索は約 30 秒かかるが、コンピュータは数秒で届くので、読み終えるのを待たずに足していく。
    /// </summary>
    public sealed partial class FolderTree
    {
        /// <summary>届いた順に出すノードか（ネットワークのシェルの項目）。読み込み中は、子があっても「（読み込み中…）」を付ける。</summary>
        private static bool IsProgressive(FolderNode node)
        {
            return node.Item is ShellRootItem && node.Item.IsRemote;
        }

        /// <summary>
        /// 途中まで届いた子を合わせ込む。読み込みが取り消された・次の読み込みに替わった・名前の編集中なら何もしない。
        /// 今ある子は消さない（読み直しのとき、まだ届いていない子と、その下の展開・選択を残す。消えた子は読み終えたときに外す）。
        /// 合わせ込んだら true。
        /// </summary>
        private bool MergePartial(FolderNode node, CancellationTokenSource cts, IReadOnlyList<ViewItem> found)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(node.LoadCts, cts) || found.Count == 0 || _renaming != null)
            {
                return false;
            }
            // 届いた子をシェルの順に並べ、まだ届いていない今の子を後ろに残す
            var merged = new List<ViewItem>(found);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ViewItem item in found)
            {
                seen.Add(item.FullPath);
            }
            foreach (FolderNode child in node.Children)
            {
                if (seen.Add(child.Item.FullPath))
                {
                    merged.Add(child.Item);
                }
            }
            if (ReferenceEquals(node, _lastExpanded))
            {
                _toggledNode = node;   // 利用者が開いたフォルダの子を足すときは、そのフォルダを目印にする（LoadAsync と同じ）
            }
            _model.ReplaceChildren(node, merged);
            _toggledNode = null;
            node.Glyph = GlyphState.Has;
            _model.NotifyChanged(node);
            return true;
        }
    }
}
