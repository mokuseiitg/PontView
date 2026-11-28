using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>タイルの右下に重ねる印（F90）。</summary>
    public enum TileMark
    {
        None,
        Video,
        Animation
    }

    /// <summary>
    /// タイル表示の 1 マスの中身（F90）。縮めた絵（Thumb）の持ち主はこのマス（差し替えるときに捨てる）。
    /// </summary>
    public sealed class TileCell
    {
        public string Name;          // ツールチップと、読めないときに出す名前
        public Image Thumb;          // 縮めた絵。null なら読み込み中か、仮の絵
        public TileMark Mark;
        public Size Original;        // 元の画像の大きさ（「小さい画像は拡大しない」で、これより大きく描かない）
        public bool Loading = true;  // 読み込み中（枠だけを描く）
        public bool Failed;          // 読めなかった（「×」と名前を描く）
    }

    /// <summary>
    /// 画像表示部のタイル表示（F90）。今の場所の画像を数枚ずつマスに並べて描く。1 枚表示の拡大縮小・ルーペ・
    /// ページ送りのボタン・ドラッグは使わない。キーとホイールは 1 枚表示と同じくページ送りの要求として知らせる。
    /// </summary>
    public partial class PictureViewBox
    {
        private const int TileGap = 4;   // マスの間（96 dpi）

        private TileCell[] _tiles;       // null なら 1 枚表示
        private int _tileCount = 4;      // 並べる枚数（マスの数）
        private bool _tileRightToLeft;
        private ToolTip _tileTip;
        private int _tipSlot = -1;

        /// <summary>タイル表示の間か。</summary>
        public bool TileMode => _tiles != null;

        /// <summary>マスを左ダブルクリックした（引数は先頭からの番号）。</summary>
        public event EventHandler<int> TileDoubleClicked;

        /// <summary>
        /// タイル表示にして、マスの中身を差し替える。cells の数がマスより少なければ、残りのマスは空白にする。
        /// 前の中身の絵は、呼び出し側が捨てる（キャッシュと分けて持つため）。
        /// </summary>
        public void ShowTiles(TileCell[] cells, int count, bool rightToLeft)
        {
            _tiles = cells ?? Array.Empty<TileCell>();
            _tileCount = count;
            _tileRightToLeft = rightToLeft;
            _tipSlot = -1;
            _tileTip?.Hide(this);
            Invalidate();
        }

        /// <summary>1 枚表示に戻す。</summary>
        public void HideTiles()
        {
            if (_tiles == null)
            {
                return;
            }
            _tiles = null;
            _tipSlot = -1;
            _tileTip?.Hide(this);
            Invalidate();
        }

        /// <summary>1 マスだけ描き直す（読み込めたとき）。</summary>
        public void InvalidateTile(int slot)
        {
            if (_tiles != null)
            {
                Invalidate(TileCellRect(slot));
            }
        }

        /// <summary>マスの大きさ（縮めるときの目安）。表示部が小さいときも 1 px 以上。</summary>
        public Size TileCellSize
        {
            get
            {
                Rectangle cell = TileCellRect(0);
                return new Size(Math.Max(1, cell.Width), Math.Max(1, cell.Height));
            }
        }

        private int TilePx(int px) => (int)Math.Round(px * DeviceDpi / 96.0);

        private Rectangle TileArea => Rectangle.Inflate(ClientRectangle, -TilePx(TileGap), -TilePx(TileGap));

        private Rectangle TileCellRect(int slot)
        {
            return TileLayout.CellRect(slot, _tileCount, _tileRightToLeft, TileArea, TilePx(TileGap));
        }

        /// <summary>位置にあるマスの番号。中身の無いマス・マスの外は -1。</summary>
        private int TileSlotAt(Point location)
        {
            for (int slot = 0; _tiles != null && slot < _tiles.Length && slot < _tileCount; slot++)
            {
                if (TileCellRect(slot).Contains(location))
                {
                    return slot;
                }
            }
            return -1;
        }

        /// <summary>全部のマスを描く。印と読み込み中の枠を描かなければ、コピー用の絵になる。</summary>
        private void DrawTiles(Graphics g, bool decorations)
        {
            for (int slot = 0; slot < _tiles.Length && slot < _tileCount; slot++)
            {
                TileCell cell = _tiles[slot];
                Rectangle rect = TileCellRect(slot);
                if (cell == null || !g.IsVisible(rect))
                {
                    continue;
                }
                bool left = TileLayout.IsLeftColumn(slot, _tileCount, _tileRightToLeft);
                if (cell.Thumb != null)
                {
                    Size limit = NoEnlarge ? cell.Original : Size.Empty;   // 1 枚表示と同じく、小さい画像は拡大しない（設定）
                    Rectangle fit = TileLayout.FitInCell(cell.Thumb.Size, rect, _tileCount, left, limit);
                    InterpolationMode old = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(cell.Thumb, fit);
                    g.InterpolationMode = old;
                }
                if (!decorations)
                {
                    continue;
                }
                if (cell.Failed)
                {
                    TextRenderer.DrawText(g, "×\n" + cell.Name, Font, rect, Color.FromArgb(240, 149, 149),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                }
                else if (cell.Thumb == null)
                {
                    DrawTilePlaceholder(g, rect, cell);
                }
                if (cell.Mark != TileMark.None)
                {
                    DrawTileMark(g, rect, cell.Mark);
                }
            }
        }

        /// <summary>読み込み中は細い破線の枠、動画の仮の絵は暗い四角を、マスの真ん中に描く。</summary>
        private void DrawTilePlaceholder(Graphics g, Rectangle rect, TileCell cell)
        {
            Rectangle inner = Rectangle.Inflate(rect, -rect.Width / 8, -rect.Height / 8);
            if (cell.Loading)
            {
                using var pen = new Pen(Color.FromArgb(120, _messageColor)) { DashStyle = DashStyle.Dash };
                g.DrawRectangle(pen, inner);
                return;
            }
            using var back = new SolidBrush(Color.FromArgb(68, 68, 65));
            g.FillRectangle(back, inner);
            TextRenderer.DrawText(g, cell.Name, Font, inner, Color.FromArgb(211, 209, 199),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        }

        /// <summary>マスの右下に、半透明の黒の角丸に白の文字で「▶ 動画」「アニメ」を重ねる。</summary>
        private void DrawTileMark(Graphics g, Rectangle rect, TileMark mark)
        {
            string text = mark == TileMark.Video ? "▶ 動画" : "アニメ";
            Size size = TextRenderer.MeasureText(g, text, Font);
            int pad = TilePx(4);
            var box = new Rectangle(rect.Right - size.Width - pad * 3, rect.Bottom - size.Height - pad * 2, size.Width + pad * 2, size.Height);
            using (var path = new GraphicsPath())
            using (var back = new SolidBrush(Color.FromArgb(170, Color.Black)))
            {
                int r = TilePx(8);
                path.AddArc(box.Left, box.Top, r, r, 180, 90);
                path.AddArc(box.Right - r, box.Top, r, r, 270, 90);
                path.AddArc(box.Right - r, box.Bottom - r, r, r, 0, 90);
                path.AddArc(box.Left, box.Bottom - r, r, r, 90, 90);
                path.CloseFigure();
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(back, path);
                g.SmoothingMode = old;
            }
            TextRenderer.DrawText(g, text, Font, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        /// <summary>
        /// 並べたタイルを、画面に描いている大きさのまま 1 枚の絵にする（コピー用）。背景の色・市松模様とマスの間を含め、
        /// 印・読み込み中の枠は入れない。タイル表示でなければ null。
        /// </summary>
        public Bitmap RenderTiles()
        {
            if (_tiles == null || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            {
                return null;
            }
            var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                if (_checkerBrush != null)
                {
                    g.FillRectangle(_checkerBrush, ClientRectangle);
                }
                else
                {
                    g.Clear(BackColor);
                }
                DrawTiles(g, false);
            }
            return bitmap;
        }

        /// <summary>タイル表示の間のマウスの押し下げ。ダブルクリックだけを知らせ、1 回のクリックでは何もしない。</summary>
        private void OnTileMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Clicks >= 2)
            {
                int slot = TileSlotAt(e.Location);
                if (slot >= 0)
                {
                    TileDoubleClicked?.Invoke(this, slot);
                }
            }
        }

        /// <summary>マスの上ではツールチップでファイル名を出す（マスが変わったときだけ出し直す）。</summary>
        private void OnTileMouseMove(Point location)
        {
            int slot = TileSlotAt(location);
            if (slot == _tipSlot)
            {
                return;
            }
            _tipSlot = slot;
            _tileTip ??= new ToolTip { UseAnimation = false, UseFading = false };
            if (slot < 0 || string.IsNullOrEmpty(_tiles[slot]?.Name))
            {
                _tileTip.Hide(this);
                return;
            }
            _tileTip.Show(_tiles[slot].Name, this, location.X + TilePx(12), location.Y + TilePx(16));
        }

        private void OnTileMouseLeave()
        {
            _tipSlot = -1;
            _tileTip?.Hide(this);
        }
    }
}
