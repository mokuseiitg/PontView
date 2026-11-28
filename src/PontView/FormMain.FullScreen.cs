using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 全画面表示（F61 段階 2）。メニュー・ツールバー・アドレスバー・ツリー・一覧・ステータスバー・シークバーを隠し、画像表示部だけを
    /// ウィンドウのある画面いっぱいに出す。マウスを上端に寄せるとイメージバー、下端に寄せるとシークバー（と再生バー）を
    /// 画像の上に浮かせて出し、離れて約 1 秒で消す（画像は動かさない）。入る・戻る: F11・ボタン・メニュー・ダブルクリック、戻る: Esc も。
    /// </summary>
    public partial class FormMain
    {
        private const int EdgeZone = 4;            // 端に寄せたとみなす幅（96 dpi の px）
        private const int HideDelayMs = 1000;      // バーから離れてから消すまで

        private ToolStripMenuItem _fullScreenItem;
        private ToolStripButton _fullScreenButton;   // イメージバーのボタン（D18）。全画面の間は押した状態
        private FullScreenState _fullScreen;       // 全画面の間だけ。入る前の状態
        private Timer _edgeTimer;
        private bool _topShown;
        private bool _bottomShown;
        private long _topLeftAt;                   // マウスがイメージバーから離れた時刻（Stopwatch）。0 は離れていない
        private long _bottomLeftAt;

        /// <summary>全画面に入る前の、ウィンドウとペイン・バーの状態（戻すときに使う）。</summary>
        private sealed class FullScreenState
        {
            public FormBorderStyle Border;
            public FormWindowState WindowState;
            public Rectangle NormalBounds;
            public bool TopPanelVisible, StatusVisible, SeekVisible, LeftCollapsed;
            public int ImageBarIndex, PlaybackBarIndex, SeekBarIndex;
        }

        /// <summary>全画面表示中か。</summary>
        private bool IsFullScreen => _fullScreen != null;

        /// <summary>メニュー「表示」の項目・ダブルクリック・終了時の後片づけをつなぐ。InitZoom・InitPageSeek の後に呼ぶ。</summary>
        private void InitFullScreen()
        {
            _fullScreenItem = new ToolStripMenuItem("全画面表示(&F)") { ShortcutKeys = Keys.F11 };
            _fullScreenItem.Click += (s, e) => ToggleFullScreen();
            _viewMenu.DropDownItems.Insert(_viewMenu.DropDownItems.IndexOf(_actualSizeItem) + 1, _fullScreenItem);
            pictureBox1.ImageDoubleClicked += (s, e) => ToggleFullScreen();
            _edgeTimer = new Timer { Interval = 100 };
            _edgeTimer.Tick += (s, e) => UpdateEdgeBars();
            // 全画面のまま終了したら、戻してからウィンドウの位置を保存する（次の起動は全画面にしない。D15）
            FormClosing += (s, e) =>
            {
                if (!e.Cancel && IsFullScreen)
                {
                    ExitFullScreen();
                }
            };
        }

        /// <summary>イメージバーの「全画面表示」のボタン（BuildImageBar から呼ぶ。D18）。全画面の上端に出したバーからも戻れる。</summary>
        private ToolStripButton NewFullScreenButton()
        {
            _fullScreenButton = ToolGlyphs.Button(ToolGlyphs.FullScreen, "全画面表示 (F11)");
            _fullScreenButton.Click += (s, e) => ToggleFullScreen();
            return _fullScreenButton;
        }

        /// <summary>全画面のときだけ Esc で戻る（どこにフォーカスがあっても。F11 はメニューのショートカット）。処理したら true。</summary>
        private bool HandleFullScreenKey(Keys keyData)
        {
            if (keyData == Keys.Escape && IsFullScreen)
            {
                ExitFullScreen();
                return true;
            }
            return false;
        }

        private void ToggleFullScreen()
        {
            if (IsFullScreen)
            {
                ExitFullScreen();
            }
            else
            {
                EnterFullScreen();
            }
        }

        /// <summary>全画面に入る。今の状態を覚えてから隠し、枠なしでウィンドウのある画面の全体にする（D12・D13）。</summary>
        private void EnterFullScreen()
        {
            Rectangle screen = Screen.FromControl(this).Bounds;
            Control box = splitContainer1.Panel2;
            _fullScreen = new FullScreenState
            {
                Border = FormBorderStyle,
                WindowState = WindowState,
                NormalBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds,
                TopPanelVisible = toolStripContainer1.TopToolStripPanelVisible,
                StatusVisible = statusStrip1.Visible,
                SeekVisible = _pageSeekBar.Visible,
                LeftCollapsed = splitContainer1.Panel1Collapsed,
                ImageBarIndex = box.Controls.GetChildIndex(_imageBar),
                PlaybackBarIndex = box.Controls.GetChildIndex(_playbackBar),
                SeekBarIndex = Controls.GetChildIndex(_pageSeekBar)
            };
            SuspendLayout();
            try
            {
                ApplyMenuBar();   // 全画面の間は隠す（Alt で一時的に出せる。FormMain.MenuBar.cs）
                toolStripContainer1.TopToolStripPanelVisible = false;
                statusStrip1.Visible = false;
                splitContainer1.Panel1Collapsed = true;
                _rightPane.Visible = false;   // 右ペイン（F56 の D14）も隠す
                _rightSplitter.Visible = false;
                HideOverlays();   // 自動的に隠すペインの端のタブも出さない（F57 の D7）
                _leftEdgeTab.Visible = _rightEdgeTab.Visible = false;
                // バーは画像の上に浮かせる（並べ直しの外に出し、出し入れで画像が動かないように）
                _imageBar.Dock = DockStyle.None;
                _imageBar.AutoSize = false;   // 浮かせても幅いっぱいにする
                _playbackBar.Dock = DockStyle.None;
                _pageSeekBar.Dock = DockStyle.None;
                _imageBar.Visible = false;
                _pageSeekBar.Visible = false;
                _playbackBar.Visible = false;
                if (WindowState != FormWindowState.Normal)
                {
                    WindowState = FormWindowState.Normal;
                }
                FormBorderStyle = FormBorderStyle.None;
                Bounds = screen;
            }
            finally
            {
                ResumeLayout(true);
            }
            _topShown = _bottomShown = false;
            _edgeTimer.Start();
            _fullScreenItem.Checked = true;
            _fullScreenButton.Checked = true;
            pictureBox1.Focus();
            Debug.WriteLine($"[F61] 全画面に入る: 画面 {screen}・画像表示部 {pictureBox1.ClientSize.Width}x{pictureBox1.ClientSize.Height}");
        }

        /// <summary>全画面から戻る。覚えた大きさ・位置・最大化と、各ペイン・バーの表示を戻す（D13）。</summary>
        private void ExitFullScreen()
        {
            FullScreenState state = _fullScreen;
            if (state == null)
            {
                return;
            }
            _fullScreen = null;
            _edgeTimer.Stop();
            Control box = splitContainer1.Panel2;
            SuspendLayout();
            try
            {
                FormBorderStyle = state.Border;
                Bounds = state.NormalBounds;
                if (state.WindowState == FormWindowState.Maximized)
                {
                    WindowState = FormWindowState.Maximized;
                }
                splitContainer1.Panel1Collapsed = state.LeftCollapsed;
                ApplyAutoHide();   // 右ペイン（F56）・端のタブ（F57）を設定どおりに戻す
                ApplyMenuBar();
                toolStripContainer1.TopToolStripPanelVisible = state.TopPanelVisible;
                statusStrip1.Visible = state.StatusVisible;
                // 浮かせたバーを元の並べ方（ドッキングと子の順）に戻す
                box.Controls.SetChildIndex(_imageBar, state.ImageBarIndex);
                box.Controls.SetChildIndex(_playbackBar, state.PlaybackBarIndex);
                Controls.SetChildIndex(_pageSeekBar, state.SeekBarIndex);
                _imageBar.AutoSize = true;
                _imageBar.Dock = DockStyle.Top;
                _playbackBar.Dock = DockStyle.Bottom;
                _pageSeekBar.Dock = DockStyle.Bottom;
                _imageBar.Visible = true;
                _pageSeekBar.Visible = state.SeekVisible;
                _playbackBar.Visible = _playbackBar.Playback != null;
            }
            finally
            {
                ResumeLayout(true);
            }
            _fullScreenItem.Checked = false;
            _fullScreenButton.Checked = false;
            Debug.WriteLine($"[F61] 全画面から戻る: ウィンドウ {Bounds}・{WindowState}・画像表示部 {pictureBox1.ClientSize.Width}x{pictureBox1.ClientSize.Height}");
        }

        /// <summary>
        /// マウスの位置を見て、上端・下端のバーを出し入れする（100 ms ごと）。映像の窓の上でも働くよう、イベントではなく位置で見る。
        /// バーの上にいる間・メニューを開いている間・ボタンを押している間は出したままにする。
        /// </summary>
        private void UpdateEdgeBars()
        {
            if (!IsFullScreen || !ContainsFocus && Form.ActiveForm != this)
            {
                return;
            }
            Point mouse = PointToClient(Cursor.Position);
            int edge = EdgeZone * DeviceDpi / 96;
            int width = ClientSize.Width, height = ClientSize.Height;
            bool inside = mouse.X >= 0 && mouse.X < width;
            bool busy = MouseButtons != MouseButtons.None || _imageBar.Items.OfType<ToolStripDropDownItem>().Any(i => i.DropDown.Visible);

            // 上端: イメージバー
            int topHeight = _imageBar.PreferredSize.Height;
            bool overTop = inside && mouse.Y >= 0 && mouse.Y < (_topShown ? topHeight : edge);
            _topShown = UpdateEdge(_topShown, overTop || (_topShown && busy), ref _topLeftAt, show =>
            {
                if (show)
                {
                    _imageBar.Bounds = new Rectangle(0, 0, width, topHeight);
                    _imageBar.BringToFront();
                }
                _imageBar.Visible = show;
            });

            // 下端: シークバー（再生できるものなら、その上に再生バー）
            bool playing = _playbackBar.Playback != null;
            int seekHeight = _pageSeekBar.PreferredSize.Height;
            int playHeight = playing ? _playbackBar.Height : 0;
            int bottomTop = height - seekHeight - playHeight;
            bool overBottom = inside && mouse.Y < height && mouse.Y >= (_bottomShown ? bottomTop : height - edge);
            _bottomShown = UpdateEdge(_bottomShown, overBottom || (_bottomShown && busy), ref _bottomLeftAt, show =>
            {
                if (show)
                {
                    _pageSeekBar.Bounds = new Rectangle(0, height - seekHeight, width, seekHeight);
                    _pageSeekBar.BringToFront();
                }
                _pageSeekBar.Visible = show;
            });

            // 再生バーは、再生できるものに替わると自分で出てくる（PlaybackBar.Playback）ので、毎回シークバーに合わせ直す
            bool showPlay = _bottomShown && playing;
            if (showPlay)
            {
                var bounds = new Rectangle(0, splitContainer1.Panel2.Height - seekHeight - playHeight, width, playHeight);
                if (_playbackBar.Bounds != bounds || !_playbackBar.Visible)
                {
                    _playbackBar.Bounds = bounds;
                    _playbackBar.BringToFront();
                }
            }
            if (_playbackBar.Visible != showPlay)
            {
                _playbackBar.Visible = showPlay;
            }
        }

        /// <summary>1 つの端のバーの出し入れ。乗ったらすぐ出し、離れて HideDelayMs 経ったら消す。新しい「出しているか」を返す。</summary>
        private static bool UpdateEdge(bool shown, bool over, ref long leftAt, Action<bool> apply)
        {
            if (over)
            {
                leftAt = 0;
                if (!shown)
                {
                    apply(true);
                }
                return true;
            }
            if (!shown)
            {
                return false;
            }
            if (leftAt == 0)
            {
                leftAt = Stopwatch.GetTimestamp();
                return true;
            }
            if (Stopwatch.GetElapsedTime(leftAt).TotalMilliseconds < HideDelayMs)
            {
                return true;
            }
            leftAt = 0;
            apply(false);
            return false;
        }
    }
}
