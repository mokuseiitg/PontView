using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Archive;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// フォルダ・書庫を開いたとき、一覧の並び順で最初の画像を選択して表示する（F16）。
    /// 一覧ができたらすぐ実行する（T24。待ちはしない）。ツリーを矢印キーで続けて動かしたときに毎回読み込まないための抑えは、
    /// ツリーの部品（FolderTree）の「キーで移る間は、止まってから選択を知らせる」に任せる。
    /// 書庫は、最初の画像が重すぎる（大きい・ソリッドで前の分が多い）ときは、自動表示をあきらめる。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>書庫の最初の画像が、これより大きければ自動表示しない（メモリ）。</summary>
        private const long AutoShowMaxImageBytes = 64L * 1024 * 1024;

        /// <summary>ソリッド書庫で、最初の画像までに展開が必要な大きさが、これより大きければ自動表示しない（CPU・時間）。</summary>
        private const long AutoShowMaxSolidBytes = 200L * 1024 * 1024;

        private int _autoShowSeq;   // 自動表示の要求の番号。回している間に新しい要求が来たら、古い方は何もしない
        private ViewItem _autoShowLocation;   // 自動表示を要求した場所
        private bool _autoShowJustOpened;   // 書庫を開いた直後（F21）。画像のある最初のフォルダまで、自動で展開する

        /// <summary>画像のあるフォルダを探すときに調べるフォルダ数の上限（深く大きな書庫で、時間をかけない）。</summary>
        private const int AutoDescendMaxFolders = 300;

        /// <summary>
        /// 場所の移動の直前に設定し、自動表示で一度だけ使う（F12 のドロップ）。
        /// null: 指定なし（設定が ON のときだけ先頭を表示）。空文字: 先頭を表示（設定が OFF でも）。
        /// 画像のパス: その画像を選ぶ。
        /// </summary>
        private string _selectAfterNavigate;

        private void InitAutoShow()
        {
            // 待ちのタイマーは T24 でやめた（呼び出し側を変えないため、入口だけ残す）
        }

        /// <summary>
        /// 場所の選択の最後で呼ぶ。UI スレッドに 1 回だけ回して（一覧を出した直後の描画を先に済ませる）、最初の画像を選ぶ（T24）。
        /// 回している間にまた呼ばれたら、新しい方だけを行う。
        /// </summary>
        /// <param name="justOpenedArchive">書庫を開いた直後か（画像が無ければ、最初の画像のあるフォルダまで展開する）。</param>
        private void RequestAutoShow(bool justOpenedArchive = false)
        {
            _autoShowLocation = _location;
            _autoShowJustOpened = justOpenedArchive;
            int seq = ++_autoShowSeq;
            if (!IsHandleCreated || IsDisposed)
            {
                return;
            }
            BeginInvoke(new Action(() =>
            {
                if (seq == _autoShowSeq)
                {
                    RunAutoShow();
                }
            }));
        }

        /// <summary>
        /// 最初の画像（指定があればその画像）を選んで表示する。書庫を開いた直後で直下に画像が無ければ、画像のある最初のフォルダへ移る（F21）。
        /// 書庫の中を調べる間（目録は覚えてあるので速い）に場所が変わったら、何もしない。
        /// </summary>
        private async void RunAutoShow()
        {
            ViewItem location = _location;
            if (location == null || !ReferenceEquals(location, _autoShowLocation) || IsDisposed)
            {
                return;   // 待つ間に、場所が変わった
            }

            // 指定された画像があれば、それを選ぶ（先頭ではなく）。なければ、設定が ON のときだけ先頭
            string wanted = _selectAfterNavigate;
            _selectAfterNavigate = null;
            if (wanted == null && !AppSettings.Instance.AutoShowFirstImage)
            {
                return;
            }

            List<ListRow> images = GetPageItems();

            // 書庫を開いた直後で、直下に画像が無ければ、画像のある最初のフォルダ（自然順の先頭、ツリーの先頭）まで展開する（F21）
            if (images.Count == 0 && _autoShowJustOpened && location.Kind == ViewItemKind.Archive)
            {
                _autoShowJustOpened = false;
                ViewItem deeper = await FindFirstFolderWithImageAsync(location);
                if (!ReferenceEquals(location, _location) || IsDisposed)
                {
                    return;
                }
                if (deeper != null)
                {
                    _selectAfterNavigate = wanted;   // 展開先でも、ドロップの「先頭を表示」を引き継ぐ
                    if (GoToLocation(deeper))   // 本棚表示なら、本棚ツリーの中で展開する（F32）
                    {
                        return;   // 展開先の場所の選択が、あらためて自動表示を要求する
                    }
                    _selectAfterNavigate = null;
                }
            }

            if (images.Count == 0)
            {
                ClearPicture();   // 画像が無い場所では、前の画像を残さず、表示を消す
                return;
            }

            ListRow target = images[0];
            if (!string.IsNullOrEmpty(wanted))
            {
                ListRow found = images.Find(i => string.Equals((i.Tag as ViewItem)?.FullPath, wanted, StringComparison.OrdinalIgnoreCase));
                if (found != null)
                {
                    target = found;
                }
            }

            // 書庫の中の画像は、重すぎるときはあきらめる（取り出しは途中で止められないので、始める前に判断する）
            if (string.IsNullOrEmpty(wanted) && target.Tag is ArchiveEntryItem entry)
            {
                bool heavy = await IsTooHeavyToAutoShowAsync(entry);
                if (!ReferenceEquals(location, _location) || IsDisposed)
                {
                    return;
                }
                if (heavy)
                {
                    ClearPicture();
                    _statusLabel.Text = "書庫が大きいため、最初の画像は自動表示しませんでした（画像を選ぶと表示します）";
                    return;
                }
            }

            // ほかの項目の選択を外してから選ぶ（同じ場所でファイルをドロップしたとき、表示中の項目の選択が残ると
            // 2 つ選ばれた状態になり、「1 つだけ選んだら表示する」決まりで表示が切り替わらない。実機の確認で発見）
            // 選択すると、B2 のとおり表示される。一覧にフォーカスは移さない（ツリー・アドレスバーの操作を続けられる）
            _folderList.SelectRow(target, true, true, true);
        }

        /// <summary>
        /// 場所 from が、場所 root と同じか、その中（子孫）か。書庫を開いた直後かの判定に使う（直前の場所が、その書庫の中なら、開き直しではない）。
        /// </summary>
        private static bool IsSameOrUnder(ViewItem from, ViewItem root)
        {
            for (ViewItem item = from; item != null; item = item.Parent)
            {
                if (item.Equals(root))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 書庫（または書庫内フォルダ）の中で、画像を直下に持つ最初のフォルダを探す。フォルダは名前の自然順で、深さ優先
        /// （ツリーの先頭から奥へ）。見つからなければ null。調べるフォルダ数に上限がある。目録は覚えてあるので、書庫は読み直さない。
        /// </summary>
        private static async Task<ViewItem> FindFirstFolderWithImageAsync(ViewItem root)
        {
            var budget = new int[] { AutoDescendMaxFolders };
            try
            {
                return await FindFolderWithImageAsync(root, budget);
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.AutoShow", $"画像のあるフォルダを探せません: {root.FullPath}", ex);
                return null;
            }
        }

        private static async Task<ViewItem> FindFolderWithImageAsync(ViewItem parent, int[] budget)
        {
            IReadOnlyList<ViewItem> children = await parent.GetChildrenAsync(ChildFilter.All | ChildFilter.Hidden, System.Threading.CancellationToken.None);
            var folders = children.Where(c => c.Kind == ViewItemKind.ArchiveFolder || c.Kind == ViewItemKind.Folder).ToList();
            folders.Sort((a, b) => NaturalStringComparer.Instance.Compare(a.DisplayName, b.DisplayName));

            foreach (ViewItem folder in folders)
            {
                if (--budget[0] < 0)
                {
                    return null;
                }
                IReadOnlyList<ViewItem> inside = await folder.GetChildrenAsync(ChildFilter.Files | ChildFilter.Hidden, System.Threading.CancellationToken.None);
                if (inside.Any(IsShowableFile))
                {
                    return folder;
                }
                ViewItem deeper = await FindFolderWithImageAsync(folder, budget);
                if (deeper != null)
                {
                    return deeper;
                }
            }
            return null;
        }

        /// <summary>表示対象の画像（動画）のファイルか。</summary>
        private static bool IsShowableFile(ViewItem item)
        {
            return !item.IsContainer && AppSettings.Instance.IsShowable(item.Extension.ToLowerInvariant());
        }

        /// <summary>
        /// 書庫内の画像の取り出しが、重すぎるか。画像が大きい、または、ソリッドで、その画像までに展開する量が多い。
        /// </summary>
        private static async Task<bool> IsTooHeavyToAutoShowAsync(ArchiveEntryItem item)
        {
            try
            {
                if (item.Info.Size > AutoShowMaxImageBytes)
                {
                    return true;
                }
                ArchiveHelper archive = await item.Archive.GetCatalogAsync(System.Threading.CancellationToken.None);
                return archive.IsSolid && archive.EstimateExtractCost(item.EntryIndex) > AutoShowMaxSolidBytes;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.AutoShow", $"書庫の重さを見積もれません: {item.FullPath}", ex);
                return true;   // 見積もれないときは、自動表示しない
            }
        }
    }
}
