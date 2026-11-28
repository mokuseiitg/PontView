using System;
using System.Threading;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 続けて送るときの表示（読み込みモード）のメニューと、「表示が済むまで次へ送らない」モード（F14）。
    /// このモードでは、今の画像を差し替えて描き終えるまで（読み込みのループが動いている間）、ページ送りと一覧の上下のキーを捨てる。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>メニューに出すモードと名前（設定画面の 3 択も同じ並び）。</summary>
        private static readonly (PictureLoadMode Mode, string Text)[] LoadModeChoices =
        {
            (PictureLoadMode.CompleteFirst, "読み込めた画像を順に表示する(&C)"),
            (PictureLoadMode.LatestFirst, "最後に送った画像だけを表示する(&L)"),
            (PictureLoadMode.WaitShown, "表示が済むまで次へ送らない(&W)")
        };

        private ToolStripMenuItem _loadModeMenu;   // メニュー「移動」の「続けて送るときの表示」

        /// <summary>
        /// 今のモードが「表示が済むまで次へ送らない」で、送った画像の表示がまだ済んでいないか。
        /// タイル表示では、今のページの画像のマスがまだ出そろっていないか（F91）。
        /// </summary>
        private bool WaitingShown => AppSettings.Instance.PictureLoadMode == PictureLoadMode.WaitShown && (_loadingPicture || _tileLoading);

        private bool _tileLoading;                   // タイルの今のページの画像のマスを作っている間（F91）
        private CancellationToken _tileLoadingPage;  // その持ち主のページ（前のページの終わりで消さないため）
        private int _tileRejected;                   // タイルの今のページの間に捨てた送り（処理時間の記録の rejected。F91 の D6）

        /// <summary>タイルのページを並べ始めた（F91）。そのページの画像のマスが出そろうまで、このモードでは送りを捨てる。</summary>
        private void BeginTileWaiting(CancellationToken page)
        {
            _tileLoading = true;
            _tileLoadingPage = page;
            _tileRejected = 0;
        }

        /// <summary>
        /// タイルのページの画像のマスが出そろった（F91 の D1）。このモードなら同期で描いてから（D3）、次の送りを受け付ける。
        /// 別のページに替わっていたら何もしない（新しいページの分を消さない）。
        /// </summary>
        private void EndTileWaiting(CancellationToken page)
        {
            if (!_tileLoading || _tileLoadingPage != page)
            {
                return;
            }
            PaintShownBeforeNextPage();   // _tileLoading が立っている間に呼ぶ（WaitingShown のときだけ描く）
            _tileLoading = false;
        }

        /// <summary>タイルのページを取りやめた・タイル表示をやめた（F91）。送りを受け付ける。</summary>
        private void CancelTileWaiting()
        {
            _tileLoading = false;
        }

        /// <summary>メニュー「移動」に「続けて送るときの表示」を足し、一覧の上下のキーを受ける。InitSortPaging から呼ぶ（一覧ができたあと）。</summary>
        private void InitWaitPaging(ToolStripMenuItem moveMenu)
        {
            _loadModeMenu = new ToolStripMenuItem("続けて送るときの表示(&S)");
            foreach (var choice in LoadModeChoices)
            {
                var item = new ToolStripMenuItem(choice.Text) { Tag = choice.Mode };
                item.Click += (s, e) => SetPictureLoadMode((PictureLoadMode)((ToolStripItem)s).Tag);
                _loadModeMenu.DropDownItems.Add(item);
            }
            UpdateLoadModeMenu();
            moveMenu.DropDownItems.Add(_loadModeMenu);
            ForEachListView(view => view.KeyDown += OnWaitPagingListKeyDown);   // 一覧は InitFilerPanels で作り済み
        }

        /// <summary>モードを切り替える。メニューを正とし、設定画面もここを通す。</summary>
        private void SetPictureLoadMode(PictureLoadMode mode)
        {
            AppSettings.Instance.PictureLoadMode = mode;
            UpdateLoadModeMenu();
        }

        /// <summary>今のモードの番号（LoadModeChoices の並び。設定画面の 3 択）。</summary>
        private int LoadModeIndex()
        {
            return Math.Max(0, Array.FindIndex(LoadModeChoices, c => c.Mode == AppSettings.Instance.PictureLoadMode));
        }

        private void UpdateLoadModeMenu()
        {
            foreach (ToolStripMenuItem item in _loadModeMenu.DropDownItems)
            {
                item.Checked = (PictureLoadMode)item.Tag == AppSettings.Instance.PictureLoadMode;
            }
        }

        /// <summary>
        /// ページ送りを捨てるか（F14 の D2）。表示が済むまで次へ送らないモードで読み込み中なら、移動先も決めず、選択も動かさない。
        /// </summary>
        private bool RejectPageWhileWaiting()
        {
            if (!WaitingShown)
            {
                return false;
            }
            CountRejected();
            return true;
        }

        /// <summary>捨てた送りを数える（処理時間の記録の rejected。1 枚表示は T31 の D3、タイルは F91 の D6）。</summary>
        private void CountRejected()
        {
            if (_tileLoading)
            {
                _tileRejected++;
            }
            else
            {
                _rejectedWhileLoading++;
            }
        }

        /// <summary>
        /// 差し替えた画像を、次の送りを受け付ける前に描き終える（F14 の D1）。差し替えただけでは、溜まったキー・ホイールの
        /// メッセージが描画より先に処理され、見えないまま次へ進むことがあるため。ほかのモードでは何もしない。
        /// 一覧の選択・イメージバー・シークバー・ステータスバーの描き残しも、その場で描く（B64。押し続けると UI のスレッドが
        /// 空かず、ふつうの描き直しの知らせがキーを離すまで来ないため）。描くのは無効になっている所だけ。
        /// </summary>
        private void PaintShownBeforeNextPage()
        {
            if (WaitingShown)
            {
                pictureBox1.Update();
                RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RdwUpdateNow | RdwAllChildren);
            }
        }

        private const uint RdwAllChildren = 0x0080;   // 子のウィンドウも
        private const uint RdwUpdateNow = 0x0100;     // 無効になっている所を、いま描く（新しく無効にはしない）

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr window, IntPtr updateRect, IntPtr updateRegion, uint flags);

        /// <summary>表示が済むまで次へ送らないモードで読み込み中なら、ページの一覧の上下のキーを捨てる（F14 の D3）。</summary>
        private void OnWaitPagingListKeyDown(object sender, KeyEventArgs e)
        {
            if (!WaitingShown || e.Modifiers != Keys.None || ListOf(sender) != PageList)
            {
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                case Keys.Left:
                case Keys.Right:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Home:
                case Keys.End:
                    e.Handled = true;   // ListView に渡さない（選択を動かさない）
                    e.SuppressKeyPress = true;
                    CountRejected();   // 処理時間の記録の rejected（T31 の D3・F91 の D6）
                    break;
            }
        }
    }
}
