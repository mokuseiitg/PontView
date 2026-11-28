using System;
using System.Threading.Tasks;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 無い場所を飛ばす戻る・進む（F88）と、今の場所が消えたときに 1 つ前の場所へ戻る（F89）。
    /// 履歴そのものと、1 件だけ試す移動（TryGoHistoryAsync）は FormMain.Toolbar.cs。
    /// </summary>
    public partial class FormMain
    {
        private int _historyMoveSerial;   // 履歴の移動を始めるたびに増やす。試している途中で別の移動が始まったら、続きを試さない

        /// <summary>
        /// 戻る（direction=-1）・進む（+1）を 1 つ（ボタン・キー・マウスのボタン）。行き先が無い場所なら、同じ向きに次を試す（F88）。
        /// 全部試して移れなければ、今と同じ「移動できません」。
        /// </summary>
        private async void GoHistoryStep(int direction)
        {
            if (_searchView && direction < 0)
            {
                GoHistory(BackTarget());   // 検索中の戻るは、検索の前の表示へ（B44）
                return;
            }
            int first = _historyIndex + direction;
            if (first < 0 || first >= _history.Count)
            {
                return;
            }
            int serial = ++_historyMoveSerial;
            ViewItem from = _location;   // 移る前の場所（途中で失敗した移動で _location が変わっても、元の場所の行を選ぶ。F85）
            string shown = _history[first];
            int skipped = 0;
            try
            {
                // 同じ向きに 1 件ずつ試す。無い場所は表示を変えずに飛ばし、有りそうでも移れなかった場所（書庫の中の消えたフォルダなど）も飛ばす
                for (int i = first; i >= 0 && i < _history.Count; i += direction)
                {
                    if (await TryGoHistoryAsync(i, from))
                    {
                        if (skipped > 0)
                        {
                            _statusLabel.Text = $"見つからない場所を {skipped} 件飛ばしました";
                        }
                        return;
                    }
                    if (serial != _historyMoveSerial)
                    {
                        return;   // 試している間に、別の移動が始まった
                    }
                    skipped++;
                }
                _statusLabel.Text = $"移動できません: {shown}";
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.HistorySkip", "履歴で移動できない", ex);
                _statusLabel.Text = $"移動できません: {ex.Message}";
            }
        }

        /// <summary>
        /// ツリーで選んでいた場所（removed はそれ自身か、消えた上の階層）が消えたとき、移り先を引き受けるか（F89）。
        /// ディスクから消えていて、履歴の戻る先に消えた場所の外の場所があれば引き受け、UI の次の回にそこへ移る。
        /// 引き受けなければ false（ツリーが親を選ぶ。今までの動き）。隠しの切り替え・本棚から外しただけ（まだ有る）は引き受けない。
        /// </summary>
        private bool TakeOverRemovedLocation(FolderNode removed, FolderNode parent, FolderTree tree)
        {
            string removedPath = removed?.Item?.FullPath;
            if (_searchView || _historyNavigating || string.IsNullOrEmpty(removedPath) || LooksNavigable(removedPath))
            {
                return false;
            }
            if (FindBackCandidate(removedPath, _historyIndex) < 0)
            {
                return false;   // 戻れる場所が無い → 親（D6）
            }
            int serial = ++_historyMoveSerial;
            // ツリーの読み直しの途中なので、移動は次の回に始める（D8）
            BeginInvoke(new Action(() => GoBackOutOfRemoved(removedPath, parent, tree, serial)));
            return true;
        }

        /// <summary>消えた場所の外の、履歴の戻る先へ移る。どこにも移れなければ、今までと同じく親のノードを選ぶ。</summary>
        private async void GoBackOutOfRemoved(string removedPath, FolderNode parent, FolderTree tree, int serial)
        {
            try
            {
                if (await GoBackSkippingAsync(removedPath, serial) || serial != _historyMoveSerial)
                {
                    return;
                }
                tree.Select(parent, raise: true);
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.HistorySkip", "消えた場所から戻れない", ex);
                _statusLabel.Text = $"移動できません: {ex.Message}";
            }
        }

        /// <summary>
        /// 履歴の今の位置から前へ、excludedPath（とその下）でない場所を順に試す（F89・書庫の削除）。移れたら true。
        /// 途中で別の移動が始まったら（serial が変わったら）、続きを試さずに false。
        /// </summary>
        private async Task<bool> GoBackSkippingAsync(string excludedPath, int serial)
        {
            ViewItem from = _location;
            for (int i = FindBackCandidate(excludedPath, _historyIndex); i >= 0; i = FindBackCandidate(excludedPath, i - 1))
            {
                if (await TryGoHistoryAsync(i, from))
                {
                    return true;
                }
                if (serial != _historyMoveSerial)
                {
                    return false;
                }
            }
            return false;
        }

        /// <summary>履歴の start 番目から前へ、excludedPath（とその下）でなく、有りそうな場所の番号。無ければ -1。</summary>
        private int FindBackCandidate(string excludedPath, int start)
        {
            for (int i = Math.Min(start, _history.Count - 1); i >= 0; i--)
            {
                string path = _historyItems[i]?.FullPath ?? _history[i];
                if (!IsSameOrUnder(path, excludedPath) && LooksNavigable(path))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>path が root そのものか、その下（"root\…"。書庫の中も）か。大文字・小文字は区別しない。</summary>
        private static bool IsSameOrUnder(string path, string root)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root))
            {
                return false;
            }
            string trimmed = root.TrimEnd('\\');
            return string.Equals(path.TrimEnd('\\'), trimmed, StringComparison.OrdinalIgnoreCase)
                || (path.Length > trimmed.Length && path.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) && path[trimmed.Length] == '\\');
        }

        /// <summary>フォルダ表示のツリーの口。選んでいた場所が消えたら、履歴の戻る先へ移る（F89）。ほかは既定の動き。</summary>
        private sealed class FolderTreeLocationHooks : FolderTreeHooks
        {
            private readonly FormMain _owner;
            private readonly FolderTree _tree;

            public FolderTreeLocationHooks(FormMain owner, FolderTree tree)
            {
                _owner = owner;
                _tree = tree;
            }

            public override bool SelectionRemoved(FolderNode removed, FolderNode parent)
            {
                return _owner.TakeOverRemovedLocation(removed, parent, _tree);
            }
        }
    }
}
