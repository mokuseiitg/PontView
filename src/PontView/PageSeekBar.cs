using System;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ページのシークバー（F53）。今の場所の画像のうち何枚目かを、つまみの位置で示す。クリック・ドラッグでその位置の画像を求め、
    /// ホイールで 1 枚ずつの送りを求める（実際に移るのはつなぎ役。FormMain.PageSeek.cs）。一覧や画像には依存しない。
    /// フォーカスを取らない（今のキー操作を変えない。再生バーと同じ）。マウスが上にある間とドラッグ中は、カーソルに付いて動く
    /// ツールチップに「n / m」を出す。
    /// </summary>
    public sealed class PageSeekBar : Control
    {
        private const int BarHeight = 16;    // バーの高さ（96 dpi）
        private const int TrackHeight = 4;   // 溝の太さ（96 dpi）
        private const int ThumbSize = 10;    // つまみの直径（96 dpi。再生バーより小さくして混同しにくくする）

        private readonly ToolTip _tip = new ToolTip { UseAnimation = false, UseFading = false, ShowAlways = true };   // 窓が前面でなくても出す
        private int _count;
        private int _position = -1;
        private int _span = 1;   // 表示している枚数（タイル表示では並べている枚数。F90）
        private bool _dragging;
        private string _tipText;

        /// <summary>クリック・ドラッグで、その位置の画像（0 から）を求めた。今の位置と同じ番号では知らせない。</summary>
        public event EventHandler<int> PositionRequested;

        /// <summary>ホイールで 1 枚ずつの送りを求めた（+1 は次、-1 は前）。</summary>
        public event EventHandler<int> PageRequested;

        public PageSeekBar()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            AccessibleName = "ページのシークバー";
            AccessibleRole = AccessibleRole.Slider;
            Height = Px(BarHeight);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            Height = Px(BarHeight);   // 表示倍率の違う画面へ移ったとき
        }

        /// <summary>
        /// 画像の数と今の番号（-1 は今の画像が無い）。span は表示している枚数で、2 以上なら範囲のバーで描く（タイル表示。F90）。
        /// 変わったときだけ描き直す。
        /// </summary>
        public void SetPosition(int count, int position, int span = 1)
        {
            if (count == _count && position == _position && span == _span)
            {
                return;
            }
            _count = Math.Max(0, count);
            _position = position >= 0 && position < _count ? position : -1;
            _span = Math.Max(1, span);
            AccessibleDescription = _position >= 0 ? RangeText(_position) : (_count > 0 ? $"- / {_count}" : "画像なし");
            Invalidate();
        }

        protected override Size DefaultSize => new Size(200, BarHeight);

        /// <summary>表示倍率に合わせた大きさ。</summary>
        private int Px(int px) => (int)Math.Round(px * DeviceDpi / 96.0);

        /// <summary>溝の範囲。左右はつまみの半分の余白を取り、縦は真ん中。</summary>
        private Rectangle TrackRect
        {
            get
            {
                int margin = Px(ThumbSize) / 2 + Px(4);
                int h = Px(TrackHeight);
                return new Rectangle(margin, (Height - h) / 2, Math.Max(1, Width - margin * 2), h);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (_position >= 0 && _span > 1 && _count > 1)
            {
                // 範囲のバー: 左端が先頭の画像、右端が並べている最後の画像の位置
                int last = Math.Min(_count - 1, _position + _span - 1);
                SliderPainter.DrawRange(e.Graphics, TrackRect, (double)_position / (_count - 1), (double)last / (_count - 1),
                    Px(ThumbSize), Height / 2);
                return;
            }
            double? ratio = null;
            if (_position >= 0)
            {
                ratio = _count <= 1 ? 0 : (double)_position / (_count - 1);   // 1 枚なら左端
            }
            SliderPainter.Draw(e.Graphics, TrackRect, ratio, Px(ThumbSize), Height / 2);
        }

        /// <summary>x 座標にあたる番号（0 から。四捨五入）。画像が無ければ -1。</summary>
        private int IndexFromX(int x)
        {
            if (_count <= 0)
            {
                return -1;
            }
            return (int)Math.Round(SliderPainter.RatioFromX(TrackRect, x) * (_count - 1));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || _count <= 0)
            {
                return;
            }
            _dragging = true;
            Capture = true;
            RequestAt(e.X);
            ShowTip(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                RequestAt(e.X);
            }
            ShowTip(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_dragging)
            {
                return;
            }
            _dragging = false;
            Capture = false;
            if (!ClientRectangle.Contains(e.Location))
            {
                HideTip();   // バーの外で離した
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            _dragging = _dragging && Capture;   // ほかへ取られたら、ドラッグを終える
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging)
            {
                HideTip();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta != 0 && _count > 0)
            {
                PageRequested?.Invoke(this, e.Delta < 0 ? 1 : -1);   // 画像表示部のホイールと同じ向き（手前で次）
            }
        }

        /// <summary>x の位置の番号を求める。今の番号と同じなら何もしない（数万件でも 1 px ごとに処理が走らない）。</summary>
        private void RequestAt(int x)
        {
            int index = IndexFromX(x);
            if (index >= 0 && index != _position)
            {
                PositionRequested?.Invoke(this, index);
            }
        }

        /// <summary>
        /// カーソルに付いて動くツールチップに「n / m」を出す。番号はカーソルの位置にあたるもの（クリック・ドラッグで移る先）。
        /// バーは窓の下端にあるので、カーソルの右上に出し、画面の右端からはみ出すときは左に出す。
        /// </summary>
        private void ShowTip(Point location)
        {
            int index = IndexFromX(location.X);   // ドラッグ中も、カーソルの位置の番号（移る先）
            if (index < 0)
            {
                HideTip();
                return;
            }
            string text = RangeText(index);
            Size size = TextRenderer.MeasureText(text, SystemFonts.StatusFont) + new Size(Px(10), Px(8));   // 吹き出しの余白の分
            var tip = new Point(location.X + Px(12), -size.Height - Px(4));
            Rectangle area = Screen.FromControl(this).WorkingArea;
            Point screen = PointToScreen(tip);
            if (screen.X + size.Width > area.Right)
            {
                tip.X = location.X - Px(12) - size.Width;   // 右端では左に
            }
            if (screen.Y < area.Top)
            {
                tip.Y = Height + Px(4);   // 上が足りなければ下に
            }
            _tipText = text;
            _tip.Show(text, this, tip);
        }

        /// <summary>index から表示する範囲の文字（タイル表示なら「5～8 / 40」、1 枚なら「5 / 40」）。</summary>
        private string RangeText(int index)
        {
            int last = Math.Min(_count - 1, index + _span - 1);
            return last > index ? $"{index + 1}～{last + 1} / {_count}" : $"{index + 1} / {_count}";
        }

        private void HideTip()
        {
            if (_tipText != null)
            {
                _tip.Hide(this);
                _tipText = null;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
