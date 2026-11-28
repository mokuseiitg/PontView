using System.Collections.Generic;
using System.Threading;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// ネットワーク（「ネットワーク」・サーバー）の子を、届いた順に一覧へ出す（T20）。
    /// 「ネットワーク」の探索は約 30 秒かかるが、コンピュータは数秒で届くので、読み終えるのを待たずに足していく。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>届いた順に一覧へ出す場所か（ネットワークのシェルの項目）。</summary>
        private static bool IsProgressiveLocation(ViewItem location)
        {
            return location is ShellRootItem && location.IsRemote;
        }

        /// <summary>
        /// 途中まで届いた子を一覧に出す。読み込みが取り消された・次の場所に替わったなら何もしない。出したら true。
        /// 件数は少ない（コンピュータ・共有）ので、行は UI スレッドで作る。
        /// </summary>
        private bool ShowPartialRows(ViewItem location, CancellationTokenSource cts, IReadOnlyList<ViewItem> found)
        {
            if (cts.IsCancellationRequested || !ReferenceEquals(_listCts, cts) || !ReferenceEquals(_location, location) || found.Count == 0)
            {
                return false;
            }
            int firstSeq = _rowSeq;
            _rowSeq += found.Count;
            (List<ListRow> rows, _, _) = MakeRows(found, firstSeq, _folderTree.Icons, _folderTree.ShowHiddenFolders);
            MergeFolderRows(location, rows);
            return true;
        }

        /// <summary>
        /// フォルダの一覧を candidates の行にする。同じ項目の行が前からあれば、その行を使い続け、選択・フォーカスを保つ。
        /// そのあと、場所の種類の並び設定で並べる。
        /// </summary>
        private void MergeFolderRows(ViewItem location, List<ListRow> candidates)
        {
            var rows = new List<ListRow>(candidates.Count);
            foreach (ListRow candidate in candidates)
            {
                rows.Add(_folderList.RowOfTag(candidate.Tag) ?? candidate);   // 途中経過と結果の項目は、同じもの（同じ参照）が届く
            }
            bool suppress = _suppressSelectionShow;
            _suppressSelectionShow = true;   // 選択の付け直しで、画像の表示を起こさない
            try
            {
                _folderList.MergeRows(rows);
            }
            finally
            {
                _suppressSelectionShow = suppress;
            }
            if (_folderList == PageList)
            {
                InvalidatePageList();
            }
            ApplySort(location);
        }
    }
}
