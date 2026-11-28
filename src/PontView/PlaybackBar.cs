using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 画像の下の再生バー（F18・F37）。左から、再生／一時停止・ループの制御・自動ループ・音量（音声があるときだけ: ミュートのボタンと音量のつまみ）、
    /// シークバー、速さ（「x1.0」。クリックで一覧から選ぶ）、右端に時刻を描く。シーク・音量は IPlayback へ渡し、
    /// 再生／一時停止・ループ・自動ループ・速さはイベントでつなぎ役へ渡す（状態はつなぎ役が持ち、LoopMode・AutoLoop で表示に渡す）。
    /// どのプレーヤーかは知らない。フォーカスは取らない（キーは画像表示部が受け続ける）。
    /// </summary>
    public sealed class PlaybackBar : Control
    {
        private const int ButtonWidth = 34;
        private const int VolumeWidth = 70;   // 音量のつまみの幅
        private const int TrackHeight = 4;
        private const int ThumbSize = 12;
        private const int Gap = 8;

        private static readonly string[] LoopNames = { "なし", "1 ファイル", "フォルダ全体" };

        private enum DragTarget { None, Seek, Volume }

        private IPlayback _playback;
        private DragTarget _drag;
        private TimeSpan _dragPosition;   // ドラッグ中の位置（ドラッグ中に動かさないプレーヤーのとき、離すまでの表示に使う）
        private Rectangle _hot;           // マウスが上にあるボタン
        private readonly ToolTip _toolTip = new ToolTip();
        private ContextMenuStrip _rateMenu;   // 速さの一覧（初めて開くときに作る）

        /// <summary>再生／一時停止のボタンが押されたとき。</summary>
        public event EventHandler PlayPauseRequested;

        /// <summary>ループの制御のボタンが押されたとき（つなぎ役が次の状態へ進め、LoopMode を設定し直す）。</summary>
        public event EventHandler LoopModeClicked;

        /// <summary>自動ループのボタンが押されたとき。</summary>
        public event EventHandler AutoLoopClicked;

        /// <summary>速さの一覧から選ばれたとき。引数は速さ（1 が等倍）。</summary>
        public event EventHandler<double> RateChosen;

        public PlaybackBar()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Height = 28;
            BackColor = SystemColors.Control;
            AccessibleRole = AccessibleRole.ToolBar;
            AccessibleName = "再生バー";
            Visible = false;
        }

        /// <summary>つなぐプレーヤー。null なら再生バーを隠す（静止画では画像表示領域を減らさない）。</summary>
        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IPlayback Playback
        {
            get => _playback;
            set
            {
                if (_playback != null)
                {
                    _playback.StateChanged -= OnPlaybackChanged;
                    _playback.PositionChanged -= OnPlaybackChanged;
                }
                _playback = value;
                _drag = DragTarget.None;
                if (_playback != null)
                {
                    _playback.StateChanged += OnPlaybackChanged;
                    _playback.PositionChanged += OnPlaybackChanged;
                }
                Visible = _playback != null;
                OnPlaybackChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>表示するループの制御（F37）。変えたら RefreshState を呼ぶ。</summary>
        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public PlaybackLoop LoopMode { get; set; }

        /// <summary>表示する自動ループの ON・OFF（F37）。変えたら RefreshState を呼ぶ。</summary>
        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool AutoLoop { get; set; }

        /// <summary>速さの一覧に出す速さ。</summary>
        [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public double[] RateChoices { get; set; } = { 1.0 };

        /// <summary>速さの表示（「x1.0」「x0.25」など。小数 1 桁以上）。</summary>
        public static string FormatRate(double rate)
        {
            return "x" + rate.ToString("0.0#", CultureInfo.InvariantCulture);
        }

        /// <summary>プレーヤーの状態（ミュートなど）や、ループ・速さを、外から変えたあとに表示へ反映する。</summary>
        public void RefreshState()
        {
            OnPlaybackChanged(this, EventArgs.Empty);
        }

        private void OnPlaybackChanged(object sender, EventArgs e)
        {
            // 読み上げ・UI Automation 向けに、状態と時刻を名前とウィンドウの文字列に入れる
            // （自前で描く部品は UI Automation で名前の無い Pane に見えるため、ウィンドウの文字列にも入れる）
            string name = "再生バー";
            if (_playback != null)
            {
                string audio = _playback.HasAudio ? $" 音量 {(_playback.Muted ? "ミュート" : _playback.Volume.ToString())}" : "";
                name = $"再生バー（{(_playback.IsPlaying ? "再生中" : "一時停止")} {TimeText()} 速さ {FormatRate(_playback.Rate)}"
                    + $" ループ {LoopNames[(int)LoopMode]} 自動ループ {(AutoLoop ? "ON" : "OFF")}{audio}）";
            }
            if (AccessibleName != name)
            {
                AccessibleName = name;
                Text = name;
            }
            Invalidate();
        }

        /// <summary>今の表示の位置（ドラッグ中は、つまみの位置）。</summary>
        private TimeSpan ShownPosition => _drag == DragTarget.Seek ? _dragPosition : _playback.Position;

        /// <summary>「位置 / 長さ」の時刻（mm:ss、1 時間以上は h:mm:ss）。</summary>
        private string TimeText()
        {
            return $"{Format(ShownPosition)} / {Format(_playback.Duration)}";
        }

        private static string Format(TimeSpan time)
        {
            return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");
        }

        // ---- 配置 ----

        private bool ShowVolume => _playback != null && _playback.HasAudio;

        private Rectangle PlayRect => new Rectangle(0, 0, ButtonWidth, Height);

        private Rectangle LoopRect => new Rectangle(ButtonWidth, 0, ButtonWidth, Height);

        private Rectangle AutoLoopRect => new Rectangle(ButtonWidth * 2, 0, ButtonWidth, Height);

        private Rectangle MuteRect => ShowVolume ? new Rectangle(ButtonWidth * 3, 0, ButtonWidth, Height) : Rectangle.Empty;

        /// <summary>音量のつまみの範囲（つまみの中心が動く範囲）。</summary>
        private Rectangle VolumeRect => ShowVolume ? new Rectangle(ButtonWidth * 4 + ThumbSize / 2, (Height - TrackHeight) / 2, VolumeWidth - ThumbSize, TrackHeight) : Rectangle.Empty;

        private Rectangle TimeRect
        {
            get
            {
                int width = TextRenderer.MeasureText("0:00:00 / 0:00:00", Font).Width;
                return new Rectangle(Width - width - Gap, 0, width, Height);
            }
        }

        /// <summary>速さの表示（クリックで一覧を出す）。シークバーと時刻の間。</summary>
        private Rectangle RateRect
        {
            get
            {
                int width = TextRenderer.MeasureText("x0.25", Font).Width + 10;
                return new Rectangle(TimeRect.Left - Gap - width, 3, width, Height - 6);
            }
        }

        /// <summary>シークバーの範囲（つまみの中心が動く範囲）。</summary>
        private Rectangle TrackRect
        {
            get
            {
                int left = (ShowVolume ? ButtonWidth * 4 + VolumeWidth : ButtonWidth * 3) + Gap + ThumbSize / 2;
                int right = RateRect.Left - Gap - ThumbSize / 2;
                return new Rectangle(left, (Height - TrackHeight) / 2, Math.Max(1, right - left), TrackHeight);
            }
        }

        /// <summary>押せる部品（ボタン・速さ）のうち、点の上にあるもの。無ければ空。</summary>
        private Rectangle ClickableAt(Point p)
        {
            foreach (Rectangle rect in new[] { PlayRect, LoopRect, AutoLoopRect, MuteRect, RateRect })
            {
                if (!rect.IsEmpty && rect.Contains(p))
                {
                    return rect;
                }
            }
            return Rectangle.Empty;
        }

        // ---- 描画 ----

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (_playback == null)
            {
                return;
            }

            // 再生／一時停止のボタン（再生中は一時停止の絵）、ループ・自動ループ（ON は背景を強調、OFF は薄い色）、音量のボタン
            DrawButton(g, PlayRect, _playback.IsPlaying ? ToolGlyphs.Pause : ToolGlyphs.Play, false, false);
            DrawButton(g, LoopRect, LoopMode == PlaybackLoop.One ? ToolGlyphs.RepeatOne : ToolGlyphs.RepeatAll,
                LoopMode != PlaybackLoop.None, LoopMode == PlaybackLoop.None);
            DrawButton(g, AutoLoopRect, ToolGlyphs.AutoLoop, AutoLoop, !AutoLoop);
            if (ShowVolume)
            {
                DrawButton(g, MuteRect, _playback.Muted ? ToolGlyphs.Mute : ToolGlyphs.Volume, false, false);
                DrawSlider(g, VolumeRect, _playback.Muted ? 0 : _playback.Volume / 100.0);
            }

            // シークバー
            double ratio = _playback.Duration.Ticks > 0 ? (double)ShownPosition.Ticks / _playback.Duration.Ticks : 0;
            DrawSlider(g, TrackRect, ratio);

            // 速さ（マウスが乗ったら枠を付けて、押せることを示す）と時刻
            Rectangle rate = RateRect;
            if (rate == _hot)
            {
                using (var hot = new SolidBrush(SystemColors.ControlLight))
                using (var border = new Pen(SystemColors.ControlDark))
                {
                    g.FillRectangle(hot, rate);
                    g.DrawRectangle(border, rate.X, rate.Y, rate.Width - 1, rate.Height - 1);
                }
            }
            TextRenderer.DrawText(g, FormatRate(_playback.Rate), Font, rate, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, TimeText(), Font, TimeRect, ForeColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        /// <summary>アイコンのボタンを描く。active なら背景を強調し、dim なら薄い色で描く（OFF の状態）。</summary>
        private void DrawButton(Graphics g, Rectangle rect, string glyph, bool active, bool dim)
        {
            Rectangle inner = Rectangle.Inflate(rect, -2, -2);
            if (active)
            {
                using (var on = new SolidBrush(Color.FromArgb(60, SystemColors.Highlight)))
                {
                    g.FillRectangle(on, inner);
                }
            }
            if (rect == _hot)
            {
                using (var hot = new SolidBrush(Color.FromArgb(active ? 80 : 255, SystemColors.ControlLight)))
                {
                    g.FillRectangle(hot, inner);
                }
            }
            TextRenderer.DrawText(g, glyph, ToolGlyphs.IconFont, rect, dim ? SystemColors.GrayText : ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        /// <summary>つまみつきの横棒（左から割合の分を強調）を描く。描き方はページのシークバーと共通（SliderPainter、F53）。</summary>
        private void DrawSlider(Graphics g, Rectangle track, double ratio)
        {
            SliderPainter.Draw(g, track, ratio, ThumbSize, Height / 2);
        }

        private static double RatioFromX(Rectangle track, int x)
        {
            return SliderPainter.RatioFromX(track, x);
        }

        /// <summary>横棒の範囲（上下は高さいっぱい、左右はつまみの大きさの余白まで）に x が入るか。</summary>
        private static bool OnSlider(Rectangle track, int x)
        {
            return !track.IsEmpty && x >= track.Left - ThumbSize && x <= track.Right + ThumbSize;
        }

        /// <summary>マウスが乗った部品の、今の状態と押すとどうなるかの説明（ツールチップ）。</summary>
        private string TipFor(Rectangle rect)
        {
            if (rect == PlayRect)
            {
                return _playback.IsPlaying ? "一時停止 (Space)" : "再生 (Space)";
            }
            if (rect == LoopRect)
            {
                return $"ループ: {LoopNames[(int)LoopMode]}（クリックで {LoopNames[((int)LoopMode + 1) % 3]}）";
            }
            if (rect == AutoLoopRect)
            {
                return $"自動ループ（アニメ画像）: {(AutoLoop ? "ON" : "OFF")}（クリックで {(AutoLoop ? "OFF" : "ON")}）";
            }
            if (rect == MuteRect)
            {
                return _playback.Muted ? "ミュートを解除" : "ミュート";
            }
            if (rect == RateRect)
            {
                return $"再生の速さ: {FormatRate(_playback.Rate)}（クリックで選ぶ・ホイールで変える）";
            }
            return "";
        }

        // ---- マウス ----

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_playback == null || e.Button != MouseButtons.Left)
            {
                return;
            }
            Rectangle clicked = ClickableAt(e.Location);
            if (clicked == PlayRect)
            {
                PlayPauseRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (clicked == LoopRect)
            {
                LoopModeClicked?.Invoke(this, EventArgs.Empty);
            }
            else if (clicked == AutoLoopRect)
            {
                AutoLoopClicked?.Invoke(this, EventArgs.Empty);
            }
            else if (clicked == RateRect)
            {
                ShowRateMenu();
            }
            else if (!clicked.IsEmpty && clicked == MuteRect)
            {
                _playback.Muted = !_playback.Muted;
                OnPlaybackChanged(this, EventArgs.Empty);
            }
            else if (ShowVolume && OnSlider(VolumeRect, e.X) && e.X < TrackRect.Left - ThumbSize)
            {
                _drag = DragTarget.Volume;
                Capture = true;
                DragTo(e.X);
            }
            else if (OnSlider(TrackRect, e.X))
            {
                _drag = DragTarget.Seek;
                Capture = true;
                DragTo(e.X);
            }
            _toolTip.SetToolTip(this, _hot.IsEmpty ? "" : TipFor(_hot));   // 押したあとの状態の説明にする
        }

        /// <summary>速さの一覧を、速さの表示の上に出す（今の速さにチェック）。</summary>
        private void ShowRateMenu()
        {
            if (_rateMenu == null)
            {
                _rateMenu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
            }
            _rateMenu.Items.Clear();
            foreach (double choice in RateChoices)
            {
                double rate = choice;
                var item = new ToolStripMenuItem(FormatRate(rate)) { Checked = rate == _playback.Rate };
                item.Click += (s, e) => RateChosen?.Invoke(this, rate);
                _rateMenu.Items.Add(item);
            }
            _rateMenu.Show(this, new Point(RateRect.Left, 0), ToolStripDropDownDirection.AboveRight);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Rectangle hot = _playback == null ? Rectangle.Empty : ClickableAt(e.Location);
            if (hot != _hot)
            {
                _hot = hot;
                _toolTip.SetToolTip(this, hot.IsEmpty ? "" : TipFor(hot));
                Invalidate();
            }
            if (_drag != DragTarget.None && _playback != null)
            {
                DragTo(e.X);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_drag == DragTarget.Seek && _playback != null && !_playback.SeekWhileDragging)
            {
                _playback.Seek(_dragPosition);   // 動画は、離したときに移動する（シークが重い形式があるため）
            }
            _drag = DragTarget.None;
            Capture = false;
            OnPlaybackChanged(this, EventArgs.Empty);
        }

        /// <summary>ドラッグ中の位置へ、シーク・音量を合わせる。</summary>
        private void DragTo(int x)
        {
            if (_drag == DragTarget.Volume)
            {
                _playback.Volume = (int)Math.Round(RatioFromX(VolumeRect, x) * 100);
                _playback.Muted = false;
            }
            else
            {
                _dragPosition = TimeSpan.FromTicks((long)(_playback.Duration.Ticks * RatioFromX(TrackRect, x)));
                if (_playback.SeekWhileDragging)
                {
                    _playback.Seek(_dragPosition);   // アニメ画像はドラッグ中もフレームを追う
                }
            }
            OnPlaybackChanged(this, EventArgs.Empty);
        }

        /// <summary>
        /// 速さの表示の上のホイール: 上へ回すと速く、下へ回すと遅く、一覧の隣の速さへ 1 段ずつ変える（端では止まる）。
        /// 細かく回せるホイールは、1 段（120）たまるごとに変える。ほかの場所のホイールは、今までどおり親へ渡す。
        /// </summary>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_playback == null || !RateRect.Contains(e.Location))
            {
                _wheelRest = 0;
                base.OnMouseWheel(e);
                return;
            }
            if (e is HandledMouseEventArgs handled)
            {
                handled.Handled = true;
            }
            _wheelRest += e.Delta;
            int steps = _wheelRest / SystemInformation.MouseWheelScrollDelta;
            if (steps == 0)
            {
                return;
            }
            _wheelRest -= steps * SystemInformation.MouseWheelScrollDelta;
            int current = Array.IndexOf(RateChoices, _playback.Rate);
            int index = Math.Clamp((current < 0 ? Array.IndexOf(RateChoices, 1.0) : current) + steps, 0, RateChoices.Length - 1);
            if (index != current && index >= 0)
            {
                RateChosen?.Invoke(this, RateChoices[index]);
                _toolTip.SetToolTip(this, TipFor(RateRect));
            }
        }
        private int _wheelRest;   // まだ 1 段に満たないホイールの回転

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_hot.IsEmpty)
            {
                _hot = Rectangle.Empty;
                Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
                _rateMenu?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
