using System;
using System.Drawing;
using System.Globalization;

namespace PontView
{
    /// <summary>
    /// 画像表示部の背景の色（F64）の計算。市松模様の 2 色は、指定の色を HSL にして明るさだけを ± 差 動かして作る。
    /// 画面に依存しない（確かめやすくするため）。明るさ・差は 0〜1 ではなく % で受け取る。
    /// </summary>
    public static class CheckerColors
    {
        /// <summary>既定の背景の色（黒。今までと同じ）。</summary>
        public static readonly Color DefaultColor = Color.Black;

        /// <summary>
        /// 市松模様の 2 色（暗い方・明るい方）。片側に動かせない（黒・白に近い）ときは、2 色の差（2 × 差）を保ったまま
        /// 動かせる側へずらす（黒で差 6% なら 0% と 12%）。差は 1〜30% に収める。
        /// </summary>
        public static (Color Dark, Color Light) Make(Color baseColor, int contrastPercent)
        {
            ToHsl(baseColor, out double h, out double s, out double l);
            double d = Math.Clamp(contrastPercent, 1, 30) / 100.0;
            double low = l - d;
            double high = l + d;
            if (low < 0)
            {
                high -= low;   // 足りない分を明るい側へ
                low = 0;
            }
            else if (high > 1)
            {
                low -= high - 1;   // 足りない分を暗い側へ
                high = 1;
            }
            return (FromHsl(h, s, low), FromHsl(h, s, high));
        }

        /// <summary>明るい色か（HSL の明るさが 50% 以上）。知らせの文字を黒にするかを決める。</summary>
        public static bool IsLight(Color color)
        {
            ToHsl(color, out _, out _, out double l);
            return l >= 0.5;
        }

        /// <summary>「#RRGGBB」の形にする（設定ファイルに保存する形）。</summary>
        public static string ToHex(Color color)
        {
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        /// <summary>「#RRGGBB」を読む。読めなければ false（呼び出し側は既定の色にする）。</summary>
        public static bool TryParseHex(string text, out Color color)
        {
            color = DefaultColor;
            string t = (text ?? "").Trim();
            if (t.Length != 7 || t[0] != '#'
                || !int.TryParse(t.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
            {
                return false;
            }
            color = Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            return true;
        }

        /// <summary>RGB → HSL（色相 0〜1・彩度 0〜1・明るさ 0〜1）。</summary>
        private static void ToHsl(Color c, out double h, out double s, out double l)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) / 2;
            if (max == min)
            {
                h = 0;   // 無彩色
                s = 0;
                return;
            }
            double delta = max - min;
            s = l > 0.5 ? delta / (2 - max - min) : delta / (max + min);
            if (max == r)
            {
                h = (g - b) / delta + (g < b ? 6 : 0);
            }
            else if (max == g)
            {
                h = (b - r) / delta + 2;
            }
            else
            {
                h = (r - g) / delta + 4;
            }
            h /= 6;
        }

        /// <summary>HSL → RGB。</summary>
        private static Color FromHsl(double h, double s, double l)
        {
            if (s == 0)
            {
                int gray = ToByte(l);
                return Color.FromArgb(gray, gray, gray);
            }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            return Color.FromArgb(ToByte(HueToRgb(p, q, h + 1.0 / 3)), ToByte(HueToRgb(p, q, h)), ToByte(HueToRgb(p, q, h - 1.0 / 3)));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            t = t < 0 ? t + 1 : (t > 1 ? t - 1 : t);   // 0〜1 に回す
            if (t < 1.0 / 6)
            {
                return p + (q - p) * 6 * t;
            }
            if (t < 1.0 / 2)
            {
                return q;
            }
            if (t < 2.0 / 3)
            {
                return p + (q - p) * (2.0 / 3 - t) * 6;
            }
            return p;
        }

        private static int ToByte(double v)
        {
            return (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
        }
    }
}
