using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PontView
{
    /// <summary>
    /// ルーペ（F62）の窓の位置・元の画像から切り出す四角を求め、描く。計算は画面に依存しない静的なメソッドにしてある。
    /// 窓の中身は、画面に縮小して描いた絵ではなく、元の大きさの画像から切り出して拡大する（細部が見えるように）。
    /// </summary>
    internal static class LoupeRenderer
    {
        /// <summary>拡大率の選択肢（今の表示の何倍か）。設定には番号で持つ。</summary>
        public static readonly float[] Scales = { 1.5f, 2f, 3f, 4f, 6f, 8f };
        public const int DefaultScaleIndex = 1;   // 2 倍

        /// <summary>これ以上の倍率（元の 1 画素が窓の中で何画素になるか）では、画素の四角がそのまま見えるよう最近傍で描く。</summary>
        private const float NearestFrom = 3f;

        /// <summary>窓の四角（マウスの位置を中心にする。画像表示部からはみ出た分は、描くときに切れる）。</summary>
        public static Rectangle WindowRect(Point center, Size window)
        {
            return new Rectangle(center.X - window.Width / 2, center.Y - window.Height / 2, window.Width, window.Height);
        }

        /// <summary>
        /// 元の画像から切り出す四角（画像の画素の座標。画像の外にかかってもよい）。
        /// 表示の倍率 s = 描いている四角（倍率・スクロールの計算。F61）の幅 ÷ 画像の幅、ルーペの倍率 = s × scale。
        /// </summary>
        public static RectangleF SourceRect(Rectangle imageRect, Size image, Point center, Size window, float scale)
        {
            float shown = (float)imageRect.Width / image.Width;
            float zoom = shown * scale;
            float cx = (center.X - imageRect.X) / shown;
            float cy = (center.Y - imageRect.Y) / shown;
            float width = window.Width / zoom;
            float height = window.Height / zoom;
            return new RectangleF(cx - width / 2, cy - height / 2, width, height);
        }

        /// <summary>
        /// 窓を描く。画像の外にかかる分は背景（単色・市松模様。F64）で塗り、画像にかかる分だけを切り出して描く。最後に 1 px の枠。
        /// </summary>
        public static void Draw(Graphics g, Image image, Rectangle imageRect, Point center, Size window, float scale, Brush background, Color border)
        {
            Rectangle dest = WindowRect(center, window);
            Size size = image.Size;
            RectangleF source = SourceRect(imageRect, size, center, window, scale);
            float zoom = dest.Width / source.Width;   // 元の 1 画素が窓の中で何画素になるか

            GraphicsState state = g.Save();
            try
            {
                g.SetClip(dest, CombineMode.Intersect);
                g.FillRectangle(background, dest);

                // 切り出しのうち、画像の中の分と、それを描く窓の中の四角
                RectangleF inside = RectangleF.Intersect(source, new RectangleF(0, 0, size.Width, size.Height));
                if (inside.Width > 0 && inside.Height > 0)
                {
                    var target = Rectangle.Round(new RectangleF(
                        dest.X + (inside.X - source.X) * zoom, dest.Y + (inside.Y - source.Y) * zoom,
                        inside.Width * zoom, inside.Height * zoom));
                    g.InterpolationMode = zoom >= NearestFrom ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    using var attributes = new ImageAttributes();
                    attributes.SetWrapMode(WrapMode.TileFlipXY);   // 画像の端の補間で、外の黒が混ざらないように
                    g.DrawImage(image, target, inside.X, inside.Y, inside.Width, inside.Height, GraphicsUnit.Pixel, attributes);
                }
            }
            finally
            {
                g.Restore(state);
            }
            using var pen = new Pen(border);
            g.DrawRectangle(pen, dest.X, dest.Y, dest.Width - 1, dest.Height - 1);
        }
    }
}
