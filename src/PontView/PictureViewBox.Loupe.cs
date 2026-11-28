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
    /// 画像表示部のルーペ（F62）。中ボタンで ON/OFF の要求を出し（決めるのはつなぎ役）、ON の間はマウスの位置を中心に、
    /// 元の画像から切り出して拡大した窓を重ねる。計算と描画は LoupeRenderer。
    /// </summary>
    public partial class PictureViewBox
    {
        private bool _loupeEnabled;
        private float _loupeScale = LoupeRenderer.Scales[LoupeRenderer.DefaultScaleIndex];
        private Size _loupeSize = new Size(320, 240);
        private Point? _loupeCenter;   // 窓の中心（マウスの位置）。マウスが画像表示部の上にないときは null

        /// <summary>中ボタンが押されたとき（ルーペの ON/OFF の要求）。ON にしてよいかは、つなぎ役が決める。</summary>
        public event EventHandler LoupeToggleRequested;

        /// <summary>ルーペを出すか。ON の間はカーソルを十字にし、端のページ送りのボタンは出さない。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool LoupeEnabled
        {
            get => _loupeEnabled;
            set
            {
                if (_loupeEnabled == value)
                {
                    return;
                }
                Rectangle old = LoupeBounds;
                _loupeEnabled = value;
                ForgetLoupeBackground();
                SetHover(Edge.None, false);
                Point mouse = PointToClient(MousePosition);
                _loupeCenter = value && ClientRectangle.Contains(mouse) ? mouse : null;
                if (value)
                {
                    Cursor = Cursors.Cross;   // どこが中心か分かるように
                }
                else
                {
                    ResetCursor();
                }
                Invalidate(old);
                Invalidate(LoupeBounds);
                Debug.WriteLine($"[F62] ルーペ {(value ? "ON" : "OFF")}");
            }
        }

        /// <summary>ルーペの拡大率（今の表示の何倍か）と窓の大きさ（px）を替える。ON ならすぐ描き直す。</summary>
        public void SetLoupe(float scale, Size size)
        {
            Rectangle old = LoupeBounds;
            _loupeScale = scale;
            _loupeSize = size;
            Invalidate(old);
            Invalidate(LoupeBounds);
        }

        /// <summary>窓と枠が占める四角（描き直しの範囲）。出していなければ空。</summary>
        private Rectangle LoupeBounds
        {
            get { return _loupeEnabled && _loupeCenter.HasValue ? Rectangle.Inflate(LoupeRenderer.WindowRect(_loupeCenter.Value, _loupeSize), 1, 1) : Rectangle.Empty; }
        }

        /// <summary>窓の中心を動かす（null は隠す）。前の窓と新しい窓の四角だけを描き直す。</summary>
        private void MoveLoupe(Point? center)
        {
            if (!_loupeEnabled || center == _loupeCenter)
            {
                return;
            }
            Invalidate(LoupeBounds);
            _loupeCenter = center;
            Invalidate(LoupeBounds);
        }

        private Bitmap _loupeBackground;       // ルーペの間だけ覚える、背景と画像を描いた絵（画像表示部の大きさ）
        private Image _loupeBackgroundImage;   // 覚えたときの画像（アニメ画像のフレーム・ページ送りで替わったら作り直す）

        /// <summary>
        /// ルーペの間は、背景と画像を 1 度だけ描いて覚えた絵から、描き直す範囲を写す（巨大な画像で、窓を動かすたびに
        /// 縮小し直すと 1 回 70 ms 以上かかったため。#7 の計測）。使えないとき（ルーペが OFF・画像が無い）は false。
        /// </summary>
        private bool PaintFromLoupeBackground(Graphics g, Rectangle clip)
        {
            Image image = Image;
            if (!_loupeEnabled || image == null || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            {
                return false;
            }
            if (_loupeBackground == null || _loupeBackground.Size != ClientSize || !ReferenceEquals(_loupeBackgroundImage, image))
            {
                // 覚えた絵が無い・古いので、表示と同じ四角（倍率・スクロール。F61）に描き直して覚える
                ForgetLoupeBackground();
                var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(bitmap))
                {
                    if (_checkerBrush != null)
                    {
                        bg.FillRectangle(_checkerBrush, ClientRectangle);
                    }
                    else
                    {
                        bg.Clear(BackColor);
                    }
                    DrawPicture(bg, image, ImageBounds);
                }
                _loupeBackground = bitmap;
                _loupeBackgroundImage = image;
            }
            CompositingMode old = g.CompositingMode;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(_loupeBackground, clip, clip, GraphicsUnit.Pixel);
            g.CompositingMode = old;
            return true;
        }

        /// <summary>覚えた絵を捨てる（ルーペの ON/OFF・背景の変更・破棄のとき）。</summary>
        private void ForgetLoupeBackground()
        {
            _loupeBackground?.Dispose();
            _loupeBackground = null;
            _loupeBackgroundImage = null;
        }

        private void DrawLoupe(Graphics g)
        {
            Image image = Image;
            if (!_loupeEnabled || !_loupeCenter.HasValue || image == null)
            {
                return;
            }
            Color border = CheckerColors.IsLight(BackColor) ? Color.FromArgb(64, 64, 64) : Color.FromArgb(192, 192, 192);
            if (_checkerBrush != null)
            {
                LoupeRenderer.Draw(g, image, ImageBounds, _loupeCenter.Value, _loupeSize, _loupeScale, _checkerBrush, border);
                return;
            }
            using var background = new SolidBrush(BackColor);
            LoupeRenderer.Draw(g, image, ImageBounds, _loupeCenter.Value, _loupeSize, _loupeScale, background, border);
        }
    }
}
