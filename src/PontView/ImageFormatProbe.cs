using System;
using System.Collections.Generic;
using System.Text;

namespace PontView
{
    /// <summary>
    /// 画像のバイト列の先頭だけを読んで、形式と細目を返す（処理時間の記録。T7 の D7）。デコードはしない（数マイクロ秒）。
    /// JPEG: ベースライン／プログレッシブ・色の成分・間引き。PNG: ビットの深さ・色の種類・インターレース・アニメ（APNG）。
    /// WebP: 非可逆／可逆／アニメ。読めない・知らない形式は fmt=?。
    /// </summary>
    internal static class ImageFormatProbe
    {
        /// <summary>形式と細目の「名前・値」の並び（PerfProbe.Details に渡す）。</summary>
        public static List<(string Name, object Value)> Describe(byte[] b)
        {
            var d = new List<(string, object)>();
            if (b == null || b.Length < 12)
            {
                d.Add(("fmt", "?"));
                return d;
            }
            try
            {
                if (b[0] == 0xFF && b[1] == 0xD8)
                {
                    Jpeg(b, d);
                }
                else if (b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G')
                {
                    Png(b, d);
                }
                else if (Ascii(b, 0, 4) == "RIFF" && Ascii(b, 8, 4) == "WEBP")
                {
                    WebP(b, d);
                }
                else if (Ascii(b, 0, 4) == "GIF8")
                {
                    d.Add(("fmt", "gif"));
                    d.Add(("w", b[6] | (b[7] << 8)));
                    d.Add(("h", b[8] | (b[9] << 8)));
                }
                else if (b[0] == (byte)'B' && b[1] == (byte)'M')
                {
                    d.Add(("fmt", "bmp"));
                }
                else if ((b[0] == (byte)'I' && b[1] == (byte)'I' && b[2] == 42) || (b[0] == (byte)'M' && b[1] == (byte)'M' && b[3] == 42))
                {
                    d.Add(("fmt", "tiff"));
                }
                else if (Ascii(b, 4, 4) == "ftyp")
                {
                    string brand = Ascii(b, 8, 4).Trim();
                    d.Add(("fmt", brand.StartsWith("avi", StringComparison.Ordinal) ? "avif" : brand.StartsWith("hei", StringComparison.Ordinal) || brand == "mif1" ? "heic" : "isobmff-" + brand));
                }
                else
                {
                    d.Add(("fmt", "?"));
                }
            }
            catch (IndexOutOfRangeException)
            {
                d.Add(("probe", "short"));   // 途中で切れた画像（形式までは分かっている）
            }
            return d;
        }

        /// <summary>JPEG のマーカーをたどり、最初の SOF から細目を読む。</summary>
        private static void Jpeg(byte[] b, List<(string, object)> d)
        {
            d.Add(("fmt", "jpeg"));
            if (!TryReadJpegSof(b, out JpegSof sof))
            {
                return;
            }
            d.Add(("jpeg", sof.Progressive ? "progressive" : sof.Marker == 0xC0 ? "baseline" : $"sof{sof.Marker - 0xC0}"));
            d.Add(("bits", sof.Bits));
            d.Add(("h", sof.Height));
            d.Add(("w", sof.Width));
            d.Add(("comp", sof.Components == 1 ? "gray" : sof.Components == 3 ? "ycc" : sof.Components == 4 ? "cmyk" : sof.Components.ToString()));
            if (sof.Components >= 3)
            {
                int h1 = sof.Sampling >> 4, v1 = sof.Sampling & 0x0F;   // 1 つ目の成分（Y）の間引きの係数
                d.Add(("sub", h1 == 2 && v1 == 2 ? "420" : h1 == 2 && v1 == 1 ? "422" : h1 == 1 && v1 == 1 ? "444" : $"{h1}x{v1}"));
            }
        }

        /// <summary>JPEG の最初の SOF（フレームの見出し）の中身（T28 でデコードの方法を選ぶのにも使う）。</summary>
        internal readonly struct JpegSof
        {
            public JpegSof(byte marker, int bits, int width, int height, int components, int sampling)
            {
                Marker = marker;
                Bits = bits;
                Width = width;
                Height = height;
                Components = components;
                Sampling = sampling;
            }

            public byte Marker { get; }       // 0xC0〜0xCF（SOF0 ベースライン・SOF1 拡張・SOF2 プログレッシブなど）
            public int Bits { get; }          // 1 成分のビット数（ふつう 8）
            public int Width { get; }
            public int Height { get; }
            public int Components { get; }    // 1 グレー・3 YCbCr・4 CMYK
            public int Sampling { get; }      // 1 つ目の成分の間引きの係数（上位 4 ビットが横、下位が縦。成分が 3 未満なら 0）

            /// <summary>プログレッシブ（SOF2・SOF6・SOF10・SOF14）か。</summary>
            public bool Progressive => Marker == 0xC2 || Marker == 0xC6 || Marker == 0xCA || Marker == 0xCE;
        }

        /// <summary>
        /// JPEG のマーカーをたどり、画像の本体（SOS）より前の最初の SOF を読む。無ければ false。
        /// 見出しの途中でバイト列が切れていれば IndexOutOfRangeException（呼ぶ側が受ける）。
        /// </summary>
        internal static bool TryReadJpegSof(byte[] b, out JpegSof sof)
        {
            sof = default;
            int i = 2;
            while (i + 4 <= b.Length)
            {
                if (b[i] != 0xFF)
                {
                    i++;
                    continue;
                }
                byte marker = b[i + 1];
                if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0xFF)
                {
                    i += marker == 0xFF ? 1 : 2;   // 長さの無いマーカー・詰め物
                    continue;
                }
                int length = (b[i + 2] << 8) | b[i + 3];
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    int p = i + 4;
                    int components = b[p + 5];
                    sof = new JpegSof(marker, b[p], (b[p + 3] << 8) | b[p + 4], (b[p + 1] << 8) | b[p + 2], components, components >= 3 ? b[p + 7] : 0);
                    return true;
                }
                if (marker == 0xDA)
                {
                    return false;   // 画像の本体（SOF より前に来ることはない）
                }
                i += 2 + length;
            }
            return false;
        }

        /// <summary>PNG の IHDR と、acTL（アニメ）のチャンクの有無を読む（先頭の 64 KB まで）。</summary>
        private static void Png(byte[] b, List<(string, object)> d)
        {
            d.Add(("fmt", "png"));
            d.Add(("w", BigEndian(b, 16)));
            d.Add(("h", BigEndian(b, 20)));
            d.Add(("bits", b[24]));
            byte color = b[25];
            d.Add(("color", color switch { 0 => "gray", 2 => "rgb", 3 => "palette", 4 => "graya", 6 => "rgba", _ => color.ToString() }));
            d.Add(("interlace", b[28] == 1));
            bool animated = false;
            int i = 8;
            int limit = Math.Min(b.Length, 65536);
            while (i + 8 <= limit)
            {
                int length = BigEndian(b, i);
                string type = Ascii(b, i + 4, 4);
                if (type == "acTL")
                {
                    animated = true;
                    break;
                }
                if (type == "IDAT" || length < 0)
                {
                    break;
                }
                i += 12 + length;
            }
            d.Add(("anim", animated));
        }

        /// <summary>WebP の種類（VP8＝非可逆・VP8L＝可逆・VP8X の拡張。アニメの印）と、幅・高さ。</summary>
        private static void WebP(byte[] b, List<(string, object)> d)
        {
            d.Add(("fmt", "webp"));
            string chunk = Ascii(b, 12, 4);
            switch (chunk)
            {
                case "VP8 ":
                    d.Add(("webp", "lossy"));
                    d.Add(("w", (b[26] | (b[27] << 8)) & 0x3FFF));
                    d.Add(("h", (b[28] | (b[29] << 8)) & 0x3FFF));
                    break;
                case "VP8L":
                    d.Add(("webp", "lossless"));
                    int bits = b[21] | (b[22] << 8) | (b[23] << 16) | (b[24] << 24);
                    d.Add(("w", (bits & 0x3FFF) + 1));
                    d.Add(("h", ((bits >> 14) & 0x3FFF) + 1));
                    break;
                case "VP8X":
                    d.Add(("webp", (b[20] & 0x02) != 0 ? "anim" : "extended"));
                    d.Add(("w", (b[24] | (b[25] << 8) | (b[26] << 16)) + 1));
                    d.Add(("h", (b[27] | (b[28] << 8) | (b[29] << 16)) + 1));
                    break;
                default:
                    d.Add(("webp", "?"));
                    break;
            }
        }

        private static int BigEndian(byte[] b, int i)
        {
            return (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
        }

        private static string Ascii(byte[] b, int start, int count)
        {
            return start + count <= b.Length ? Encoding.ASCII.GetString(b, start, count) : "";
        }
    }
}
