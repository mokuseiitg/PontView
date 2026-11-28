using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PontView
{
    /// <summary>
    /// つまみつきの横棒（灰色の溝・左から割合の分を強調色・丸いつまみ）の描き方と、x 座標と割合の変換。
    /// 再生バー（PlaybackBar、F18）とページのシークバー（PageSeekBar、F53）で同じ見た目にするため、共通にした。
    /// </summary>
    public static class SliderPainter
    {
        /// <summary>
        /// 溝 track に、割合 ratio（0〜1）の分の強調と、直径 thumbSize のつまみを描く。つまみの縦の中心は centerY。
        /// ratio が null なら、溝だけを描く（つまみも強調も無し）。
        /// </summary>
        public static void Draw(Graphics g, Rectangle track, double? ratio, int thumbSize, int centerY)
        {
            using var rest = new SolidBrush(SystemColors.ControlDark);
            using var done = new SolidBrush(SystemColors.Highlight);
            g.FillRectangle(rest, track);
            if (ratio == null)
            {
                return;
            }
            int thumbX = track.Left + (int)Math.Round(track.Width * Math.Clamp(ratio.Value, 0, 1));
            g.FillRectangle(done, track.Left, track.Top, thumbX - track.Left, track.Height);
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(done, thumbX - thumbSize / 2, centerY - thumbSize / 2, thumbSize, thumbSize);
            g.SmoothingMode = old;
        }

        /// <summary>
        /// 溝 track に、割合 from〜to（0〜1）の範囲を、高さ bandHeight の角の丸い帯で描く（タイル表示の範囲のバー。F90）。
        /// 帯の両端は、つまみと同じく溝の端の位置から bandHeight の半分だけはみ出す（1 枚でも丸く見える）。
        /// </summary>
        public static void DrawRange(Graphics g, Rectangle track, double from, double to, int bandHeight, int centerY)
        {
            using var rest = new SolidBrush(SystemColors.ControlDark);
            using var done = new SolidBrush(SystemColors.Highlight);
            g.FillRectangle(rest, track);
            int x0 = track.Left + (int)Math.Round(track.Width * Math.Clamp(from, 0, 1));
            int x1 = track.Left + (int)Math.Round(track.Width * Math.Clamp(to, 0, 1));
            var band = new Rectangle(x0 - bandHeight / 2, centerY - bandHeight / 2, x1 - x0 + bandHeight, bandHeight);
            using var path = new GraphicsPath();
            int r = bandHeight;   // 角の丸みの直径（両端を半円に）
            path.AddArc(band.Left, band.Top, r, r, 90, 180);
            path.AddArc(band.Right - r, band.Top, r, r, 270, 180);
            path.CloseFigure();
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(done, path);
            g.SmoothingMode = old;
        }

        /// <summary>x 座標を、溝の上の割合（0〜1）にする。溝の外は端に寄せる。</summary>
        public static double RatioFromX(Rectangle track, int x)
        {
            return track.Width <= 0 ? 0 : Math.Clamp((double)(x - track.Left) / track.Width, 0, 1);
        }
    }
}
