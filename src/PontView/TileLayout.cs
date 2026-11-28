using System;
using System.Drawing;

namespace PontView
{
    /// <summary>
    /// タイル表示（F90）のマスの割り付け。枚数と画像表示部の大きさから縦横の数を決め、各マスの四角と、
    /// マスの中に画像を収める四角を返す。描画やデータには依存しない。
    /// </summary>
    internal static class TileLayout
    {
        /// <summary>選べる枚数（2 は左右の 2 枚）。</summary>
        public static readonly int[] Counts = { 2, 4, 6, 9, 12 };

        /// <summary>選べない値なら既定の 4 枚にする（設定ファイルを手で書き換えたときなど）。</summary>
        public static int Normalize(int count)
        {
            return Array.IndexOf(Counts, count) >= 0 ? count : 4;
        }

        /// <summary>メニューに出す名前（横長のときの縦横）。</summary>
        public static string Label(int count)
        {
            switch (count)
            {
                case 2: return "2 枚（左右）";
                case 6: return "3×2（6 枚）";
                case 9: return "3×3（9 枚）";
                case 12: return "4×3（12 枚）";
                default: return "2×2（4 枚）";
            }
        }

        /// <summary>
        /// 横・縦のマスの数。2 枚はいつも左右（見開き）。6・12 枚は、縦長の表示部なら縦と横を入れ替える。
        /// </summary>
        public static Size Grid(int count, Size client)
        {
            bool tall = client.Height > client.Width;
            switch (count)
            {
                case 2: return new Size(2, 1);
                case 6: return tall ? new Size(2, 3) : new Size(3, 2);
                case 9: return new Size(3, 3);
                case 12: return tall ? new Size(3, 4) : new Size(4, 3);
                default: return new Size(2, 2);
            }
        }

        /// <summary>
        /// slot 番目（0 が先頭の画像）のマスの四角。段は上から下、段の中は向きに従って左から右か右から左へ並べる。
        /// 2 枚（見開き）はマスの間をあけない。
        /// </summary>
        public static Rectangle CellRect(int slot, int count, bool rightToLeft, Rectangle area, int gap)
        {
            Size grid = Grid(count, area.Size);
            if (count == 2)
            {
                gap = 0;
            }
            int row = slot / grid.Width;
            int col = slot % grid.Width;
            if (rightToLeft)
            {
                col = grid.Width - 1 - col;
            }
            // 余りの px は左・上のマスから 1 px ずつ配る（マスの端がそろうように、境目を割合で決める）
            int Edge(int total, int n, int i) => total * i / n;
            int innerW = area.Width - gap * (grid.Width - 1);
            int innerH = area.Height - gap * (grid.Height - 1);
            int x0 = area.Left + Edge(innerW, grid.Width, col) + gap * col;
            int x1 = area.Left + Edge(innerW, grid.Width, col + 1) + gap * col;
            int y0 = area.Top + Edge(innerH, grid.Height, row) + gap * row;
            int y1 = area.Top + Edge(innerH, grid.Height, row + 1) + gap * row;
            return new Rectangle(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }

        /// <summary>
        /// 大きさ image の画像を、縦横比を保ってマスに収める四角（拡大もする）。2 枚（見開き）では、左右の画像を
        /// 真ん中の継ぎ目に寄せる（左のマスは右寄せ、右のマスは左寄せ）。ほかはマスの真ん中に置く。
        /// </summary>
        /// <param name="limit">これより大きく描かない大きさ（元の画像の大きさ）。Size.Empty なら制限しない。</param>
        public static Rectangle FitInCell(Size image, Rectangle cell, int count, bool leftCell, Size limit)
        {
            if (image.Width <= 0 || image.Height <= 0 || cell.Width <= 0 || cell.Height <= 0)
            {
                return Rectangle.Empty;
            }
            double scale = Math.Min((double)cell.Width / image.Width, (double)cell.Height / image.Height);
            if (limit.Width > 0 && limit.Height > 0)
            {
                scale = Math.Min(scale, Math.Min((double)limit.Width / image.Width, (double)limit.Height / image.Height));
            }
            int w = Math.Max(1, (int)Math.Round(image.Width * scale));
            int h = Math.Max(1, (int)Math.Round(image.Height * scale));
            int x = cell.Left + (cell.Width - w) / 2;
            if (count == 2)
            {
                x = leftCell ? cell.Right - w : cell.Left;
            }
            return new Rectangle(x, cell.Top + (cell.Height - h) / 2, w, h);
        }

        /// <summary>slot 番目のマスが左の列か（見開きの寄せの向きに使う）。</summary>
        public static bool IsLeftColumn(int slot, int count, bool rightToLeft)
        {
            int col = slot % Grid(count, new Size(1, 0)).Width;   // 2 枚は縦長でも左右なので、大きさは関係ない
            return rightToLeft ? col == 1 : col == 0;
        }
    }
}
