using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 右ペイン（F56）の一覧・本棚のツリーで選んだとき、左のフォルダのパネルをその場所へ移す（K2・D4〜D6）。
    /// 選択が落ち着いてから（今の一覧で選んだ画像を出すときと同じ待ち）動かす。右の選択とフォーカスはそのまま残す。
    /// ページ送りは、いつも左の一覧で送る（K7）。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>右の選択が落ち着くまでの待ち（D4。右の一覧は矢印キーの移動を部品が抑えないので、ここで待つ）。</summary>
        private const int RightSelectDelayMs = 300;

        private Timer _rightSelectTimer;
        private object _rightPending;   // 待っている間に選ばれたもの（右の一覧の ListRow か、本棚のツリーの FolderNode）

        /// <summary>右の一覧の選択の知らせを受ける。InitRightPane の後に呼ぶ。</summary>
        private void InitRightSelect()
        {
            _rightSelectTimer = new Timer { Interval = RightSelectDelayMs };
            _rightSelectTimer.Tick += (s, e) =>
            {
                _rightSelectTimer.Stop();
                object pending = _rightPending;
                _rightPending = null;
                OpenFromRight(pending);
            };
            foreach (RowList list in new[] { _shelfList, _searchList })
            {
                RowList owner = list;
                list.View.ItemSelectionChanged += (s, e) => OnRightListSelected(owner);
                list.View.VirtualItemsSelectionRangeChanged += (s, e) => OnRightListSelected(owner);
            }
        }

        /// <summary>右の一覧で選んだ。1 つだけ選んでいたら、落ち着いてから左を動かす（D4）。</summary>
        private void OnRightListSelected(RowList list)
        {
            FilerPanel panel = list == _shelfList ? _shelfFiler : _searchFiler;
            if (_suppressSelectionShow || list.RestoringSelection || !IsShownOnRight(panel) || list.View.SelectedIndices.Count != 1)
            {
                return;
            }
            QueueRightOpen(list.RowAt(list.View.SelectedIndices[0]));
        }

        /// <summary>右で選んだものを、落ち着いてから左で開くよう予約する（続けて選ぶと、最後の 1 つだけ開く）。</summary>
        private void QueueRightOpen(object pending)
        {
            if (pending == null)
            {
                return;
            }
            _rightPending = pending;
            _rightSelectTimer.Stop();
            _rightSelectTimer.Start();
        }

        /// <summary>右で開く操作（ダブルクリック・Enter）。待たずにすぐ左を動かす（D6）。</summary>
        private void OpenFromRightNow(object item)
        {
            _rightSelectTimer.Stop();
            _rightPending = null;
            OpenFromRight(item);
        }

        /// <summary>
        /// 右で選んだものを、左のフォルダのパネルで開く。検索の結果の画像はそのフォルダを開いてその画像を選び（F70 と同じ）、
        /// フォルダ・書庫と本棚の登録項目はそこを開いて最初の画像を出す（F16）。左が本棚・検索のパネルなら、フォルダのパネルにする。
        /// </summary>
        private void OpenFromRight(object item)
        {
            if (item != null)
            {
                _statusLabel.Text = "";   // 前の知らせ（見つかりません など）を残さない
            }
            switch (item)
            {
                case ListRow { Tag: SearchHit hit }:
                    SwitchLeftToFolder();
                    if (hit.IsPicture)
                    {
                        OpenLocation(hit.Directory, hit.FullPath);   // FormMain.Drop.cs。移動しないときも、その画像を選ぶ
                    }
                    else
                    {
                        OpenLocation(hit.FullPath, "");
                    }
                    break;
                case ListRow { Tag: ShelfEntry entry }:
                    SwitchLeftToFolder();
                    OpenShelfEntry(_shelfTree.FindEntryNode(entry), entry, null);   // FormMain.ShelfOpen.cs
                    break;
                case FolderNode node when ShelfTree.EntryOf(node) is ShelfEntry entry:
                    SwitchLeftToFolder();
                    OpenShelfEntry(node, entry, (node.Item as ViewItem)?.FullPath);
                    break;
            }
        }

        /// <summary>左ペインが本棚・検索のパネルなら、フォルダのパネルにする（右から開く前）。</summary>
        private void SwitchLeftToFolder()
        {
            if (_shelfView || _searchView)
            {
                SetShelfView(false);
            }
        }
    }
}
