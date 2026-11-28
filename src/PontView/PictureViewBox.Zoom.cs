using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 画像表示部の表示モード・拡大縮小・スクロール（F61 段階 1）。計算は ViewTransform、ここは描画と操作
    /// （+・-・0・Ctrl+ホイール・左ドラッグ・Ctrl+矢印）。ホイールは今のままページ送り（D4）。
    /// </summary>
    public partial class PictureViewBox
    {
        private const float NearestFromScale = 2f;   // 利用者が拡大したとき、これ以上は最近傍で描く（D10）
        private const int DragThreshold = 4;          // クリックとドラッグを分ける動き（96 dpi の px。D7）

        private readonly ViewTransform _view = new ViewTransform();
        private Point? _pressPoint;   // 左ボタンを押した位置（ページ送りのボタンの外で押したとき）
        private Point _dragLast;      // ドラッグ中の、前の位置
        private bool _dragging;

        /// <summary>倍率・表示モードが変わったとき（ステータスバーの倍率・メニューのチェックの更新に使う）。</summary>
        public event EventHandler ViewChanged;

        /// <summary>表示モード（D1）。変えると一時的な倍率を捨てて、最初の位置から見せ直す。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public ViewFitMode FitMode => _view.Mode;

        /// <summary>倍率を指定のモードの倍率（%）。</summary>
        [Browsable(false)]
        public float FixedPercent => _view.Percent;

        /// <summary>合わせるモードで、小さい画像は拡大しない（D1）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool NoEnlarge
        {
            get => _view.NoEnlarge;
            set
            {
                _view.NoEnlarge = value;
                _view.Reset();
                OnViewChanged();
            }
        }

        /// <summary>拡大縮小した倍率を、次の画像でも保つ（D2）。true なら拡大縮小で「倍率を指定」のモードになる。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool KeepZoom { get; set; }

        /// <summary>実サイズ（D5）にしているか（メニューのチェック）。</summary>
        [Browsable(false)]
        public bool IsActualSize => _view.IsActualSize;

        /// <summary>今の倍率（%）。画像が無ければ 0。</summary>
        [Browsable(false)]
        public float CurrentPercent => Image == null ? 0 : _view.Scale(ClientSize, Image.Size) * 100;

        /// <summary>表示モードを変える（メニュー・ツールバー）。</summary>
        public void SetFitMode(ViewFitMode mode, float percent)
        {
            _view.SetMode(mode, percent);
            OnViewChanged();
            TraceView($"表示モード {mode}");
        }

        /// <summary>次の画像を出す前に呼ぶ。一時的な倍率と位置を捨てる（D2・D8）。アニメのコマの差し替えでは呼ばない。</summary>
        public void ResetView()
        {
            _view.Reset();
            OnViewChanged();
        }

        /// <summary>開いたときの表示から変えたか（D19 のボタンを押せるか）。画像が無ければ false。</summary>
        [Browsable(false)]
        public bool IsViewChanged => Image != null && _view.IsChanged;

        /// <summary>「表示を戻す」（D19）: 拡大縮小・実サイズ・スクロールをやめ、今の表示モードで開いたときの表示に戻す。</summary>
        public void RestoreView()
        {
            _view.Reset();
            OnViewChanged();
            TraceView("表示を戻す");
        }

        /// <summary>拡大（in が true）・縮小する。anchor が null なら表示部の中央を中心にする（D3）。</summary>
        public void ZoomStep(bool zoomIn, Point? anchor = null)
        {
            Image image = Image;
            if (image == null)
            {
                return;
            }
            float scale = _view.Scale(ClientSize, image.Size);
            float next = Math.Clamp(zoomIn ? scale * ViewTransform.Step : scale / ViewTransform.Step, ViewTransform.MinScale, ViewTransform.MaxScale);
            if (zoomIn ? next <= scale : next >= scale)
            {
                return;   // 範囲の端（全体に合わせた 1×1 の画像は 800% を超えているので、拡大で縮まないように）
            }
            _view.ZoomTo(next, anchor ?? new Point(ClientSize.Width / 2, ClientSize.Height / 2), ClientSize, image.Size, KeepZoom);
            OnViewChanged();
            TraceView(zoomIn ? "拡大" : "縮小");
        }

        /// <summary>実サイズ（100%）と元の表示を切り替える（D5）。</summary>
        public void ToggleActualSize()
        {
            if (Image != null)
            {
                _view.ToggleActualSize(ClientSize, Image.Size);
                OnViewChanged();
                TraceView(_view.IsActualSize ? "実サイズ" : "実サイズから戻す");
            }
        }

        /// <summary>画像を描いている四角（倍率とスクロールの計算。画像が無ければ空）。ルーペの倍率の元（F62・D11）。</summary>
        [Browsable(false)]
        public Rectangle ImageBounds => Image == null ? Rectangle.Empty : _view.Bounds(ClientSize, Image.Size);

        /// <summary>確かめ用の記録（ログには入れない）。操作のあとの倍率・モード・描く四角。</summary>
        private void TraceView(string operation)
        {
            Debug.WriteLine($"[F61] {operation} → {CurrentPercent:0.##}%（モード {_view.Mode}・指定 {_view.Percent:0.##}%・描く四角 {ImageBounds}・表示部 {ClientSize.Width}x{ClientSize.Height}）");
        }

        /// <summary>表示が変わった: 描き直し、ルーペの覚えた絵を捨て、知らせる。</summary>
        private void OnViewChanged()
        {
            ForgetLoupeBackground();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            OnViewChanged();   // 合わせるモードは倍率が変わる。SizeMode.Normal は大きさが変わっても描き直さないため
        }

        /// <summary>
        /// 画像を描く。全体が見えるときは今までと同じ描き方（PictureBox の Zoom と同じ）。はみ出すときは、見えている部分の
        /// 画素だけを切り出して描く（大きく拡大しても重くならない。D10）。利用者が拡大した 200% 以上は最近傍。
        /// </summary>
        private void DrawPicture(Graphics g, Image image, Rectangle dest)
        {
            Rectangle visible = Rectangle.Intersect(dest, ClientRectangle);
            if (visible.IsEmpty)
            {
                return;
            }
            float sx = (float)dest.Width / image.Width;
            float sy = (float)dest.Height / image.Height;
            InterpolationMode oldMode = g.InterpolationMode;
            PixelOffsetMode oldOffset = g.PixelOffsetMode;
            if (sx >= NearestFromScale && !_view.IsFitting)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;   // 画素の四角を描く四角の格子にそろえる
            }
            try
            {
                if (visible == dest)
                {
                    g.DrawImage(image, dest);
                    return;
                }
                // 見えている部分の元の画素（整数に広げる）と、それを描く四角
                int left = Math.Max(0, (int)Math.Floor((visible.Left - dest.X) / sx));
                int top = Math.Max(0, (int)Math.Floor((visible.Top - dest.Y) / sy));
                int right = Math.Min(image.Width, (int)Math.Ceiling((visible.Right - dest.X) / sx));
                int bottom = Math.Min(image.Height, (int)Math.Ceiling((visible.Bottom - dest.Y) / sy));
                var target = Rectangle.Round(new RectangleF(dest.X + left * sx, dest.Y + top * sy, (right - left) * sx, (bottom - top) * sy));
                long start = Stopwatch.GetTimestamp();
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);   // 切り出しの端の補間で、外の黒が混ざらないように
                g.DrawImage(image, target, left, top, right - left, bottom - top, GraphicsUnit.Pixel, attributes);
                Debug.WriteLine($"[F61] 一部を描く {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms（元 {right - left}x{bottom - top}・{sx * 100:0.#}%）");   // 重さの計測（#10）
            }
            finally
            {
                g.InterpolationMode = oldMode;
                g.PixelOffsetMode = oldOffset;
            }
        }

        // ---- 操作 ----

        /// <summary>左ボタンを押した（ページ送りのボタンの外）。動かずに離せばクリック、動けばドラッグ（D7）。</summary>
        private void BeginPress(Point location)
        {
            _pressPoint = location;
            _dragLast = location;
            _dragging = false;
        }

        /// <summary>押したまま動いた。しきい値を超えたらドラッグにして、画像を動かす（D6）。ドラッグ中なら true。</summary>
        private bool ContinuePress(MouseEventArgs e)
        {
            if (!_pressPoint.HasValue || (e.Button & MouseButtons.Left) == 0)
            {
                return false;
            }
            if (!_dragging)
            {
                int threshold = DragThreshold * DeviceDpi / 96;
                Point start = _pressPoint.Value;
                if (Math.Abs(e.X - start.X) < threshold && Math.Abs(e.Y - start.Y) < threshold)
                {
                    return false;
                }
                _dragging = true;
                Cursor = Cursors.Hand;
            }
            if (Image != null && _view.ScrollBy(e.X - _dragLast.X, e.Y - _dragLast.Y, ClientSize, Image.Size))
            {
                OnViewChanged();
            }
            _dragLast = e.Location;
            return true;
        }

        /// <summary>左ボタンを離した。動かずに離したならクリック（アニメ画像の再生／一時停止。F36）。</summary>
        private void EndPress()
        {
            bool click = _pressPoint.HasValue && !_dragging;
            bool dragged = _dragging;
            _pressPoint = null;
            _dragging = false;
            if (dragged)
            {
                if (_loupeEnabled)
                {
                    Cursor = Cursors.Cross;
                }
                else
                {
                    ResetCursor();
                }
            }
            if (click)
            {
                ImageClicked?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                EndPress();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            // ほかの窓に捕まえられた（ドラッグの途中で Alt+Tab など）ときは、クリックにしない
            if (!Capture && _pressPoint.HasValue)
            {
                _dragging = true;
                EndPress();
            }
            base.OnMouseCaptureChanged(e);
        }

        /// <summary>拡大縮小・実サイズ・スクロールのキー（D3・D5・D6）。処理したら true。</summary>
        private bool HandleZoomKey(KeyEventArgs e)
        {
            if (e.Alt)
            {
                return false;
            }
            switch (e.KeyCode)
            {
                case Keys.Oemplus:   // 「+」（日本語の配列では「;」のキー。Shift の有無は問わない）
                case Keys.Add:
                    ZoomStep(true);
                    return true;
                case Keys.OemMinus:
                case Keys.Subtract:
                    ZoomStep(false);
                    return true;
                case Keys.D0:
                case Keys.NumPad0:
                    ToggleActualSize();
                    return true;
            }
            if (!e.Control)
            {
                return false;
            }
            // Ctrl+矢印: 表示部の 1/4 ずつ（画像を逆へ動かす）
            int dx = 0, dy = 0;
            switch (e.KeyCode)
            {
                case Keys.Left: dx = ClientSize.Width / 4; break;
                case Keys.Right: dx = -ClientSize.Width / 4; break;
                case Keys.Up: dy = ClientSize.Height / 4; break;
                case Keys.Down: dy = -ClientSize.Height / 4; break;
                default: return false;
            }
            if (Image != null && _view.ScrollBy(dx, dy, ClientSize, Image.Size))
            {
                OnViewChanged();
                TraceView("スクロール");
            }
            return true;
        }
    }
}
