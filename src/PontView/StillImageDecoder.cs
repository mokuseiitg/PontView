using System;
using System.Drawing;

namespace PontView
{
    /// <summary>
    /// JPEG・PNG・WebP の静止画を、速い方法（WIC・Skia）で読む入口（T28）。形式は拡張子でなく、バイト列の先頭で決める。
    /// 対象外の形式は null を返し、呼ぶ側が今の方法（GDI+ など）で読む。読めないときは例外（呼ぶ側が今の方法で読み直す）。
    /// 状態を持たないので、どのスレッドから同時に呼んでもよい（背景のスレッドで呼ぶ）。
    /// </summary>
    internal static class StillImageDecoder
    {
        private enum Kind
        {
            Other,
            Jpeg,
            Png,
            WebP,
        }

        /// <summary>先頭から分かる形式と細目。</summary>
        private readonly struct Format
        {
            public Format(Kind kind, bool progressive = false, bool cmyk = false, bool animated = false)
            {
                Kind = kind;
                Progressive = progressive;
                Cmyk = cmyk;
                Animated = animated;
            }

            public Kind Kind { get; }
            public bool Progressive { get; }   // プログレッシブの JPEG
            public bool Cmyk { get; }          // 4 成分（CMYK）の JPEG
            public bool Animated { get; }      // アニメの WebP
        }

        /// <summary>
        /// 1 枚表示の原寸（D1）。JPEG・PNG は WIC、プログレッシブの JPEG は Skia。CMYK の JPEG は対象外（WIC は GDI+ より
        /// 2.8 倍遅く、Skia は色が違うため。今の GDI+ で読む）。対象外は null（decoder も null）。decoder には方法の名前（wic・skia。処理時間の記録）。
        /// </summary>
        public static Bitmap DecodeFull(byte[] bytes, out string decoder)
        {
            Format format = Probe(bytes);
            decoder = null;
            if (format.Kind == Kind.Jpeg && format.Cmyk)
            {
                return null;
            }
            if (format.Kind == Kind.Jpeg && format.Progressive)
            {
                decoder = "skia";
                return SkiaImageDecoder.DecodeJpegFull(bytes);
            }
            if (format.Kind == Kind.Jpeg || format.Kind == Kind.Png)
            {
                decoder = "wic";
                return WicStillDecoder.DecodeFull(bytes);
            }
            return null;
        }

        /// <summary>
        /// タイルのマス（D2）。box に収まる大きさに縮めながら読む。JPEG（CMYK を除く）・PNG は WIC、静止の WebP は Skia。
        /// 対象外は null（CMYK の JPEG・アニメの WebP・ほかの形式）。original は元の大きさ（向きを当てたあと）。
        /// </summary>
        public static Bitmap DecodeToFit(byte[] bytes, Size box, out Size original, out string decoder)
        {
            Format format = Probe(bytes);
            original = Size.Empty;
            decoder = null;
            switch (format.Kind)
            {
                case Kind.Jpeg when !format.Cmyk:   // CMYK は WIC の高品質の縮小が遅いので、今の方法
                    decoder = "wic-scale";
                    return WicStillDecoder.DecodeToFit(bytes, box, !format.Progressive, out original);
                case Kind.Png:
                    decoder = "wic-scale";
                    return WicStillDecoder.DecodeToFit(bytes, box, false, out original);
                case Kind.WebP when !format.Animated:   // アニメは今の方法（アニメの印を付けるため）
                    decoder = "skia-scale";
                    return SkiaImageDecoder.DecodeToFit(bytes, box, out original);
                default:
                    return null;
            }
        }

        /// <summary>縦横比を保って box に収まる大きさ（元より大きくはしない。1 px 以上）。タイルのマスの大きさの決まり（F90）。</summary>
        public static Size FitSize(Size image, Size box)
        {
            double scale = Math.Min(1.0, Math.Min((double)box.Width / image.Width, (double)box.Height / image.Height));
            int width = Math.Max(1, (int)Math.Round(image.Width * scale));
            int height = Math.Max(1, (int)Math.Round(image.Height * scale));
            return new Size(width, height);
        }

        /// <summary>バイト列の先頭だけを読んで、形式を決める（5.1）。JPEG は SOF0・SOF1・SOF2 の 8 ビットだけを対象にする。</summary>
        private static Format Probe(byte[] b)
        {
            if (b == null || b.Length < 16)
            {
                return new Format(Kind.Other);
            }
            if (b[0] == 0xFF && b[1] == 0xD8)
            {
                return ProbeJpeg(b);
            }
            if (b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G')
            {
                return new Format(Kind.Png);
            }
            if (SkiaImageDecoder.IsWebP(b))
            {
                // VP8X（拡張）の印にアニメ（0x02）があればアニメ
                bool extended = b.Length >= 21 && b[12] == (byte)'V' && b[13] == (byte)'P' && b[14] == (byte)'8' && b[15] == (byte)'X';
                return new Format(Kind.WebP, animated: extended && (b[20] & 0x02) != 0);
            }
            return new Format(Kind.Other);
        }

        /// <summary>JPEG の SOF を読む。ロスレス・算術符号・12 ビットなどは対象外（今の方法で読む）。</summary>
        private static Format ProbeJpeg(byte[] b)
        {
            try
            {
                if (!ImageFormatProbe.TryReadJpegSof(b, out ImageFormatProbe.JpegSof sof) || sof.Bits != 8)
                {
                    return new Format(Kind.Other);
                }
                bool progressive = sof.Marker == 0xC2;
                if (sof.Marker != 0xC0 && sof.Marker != 0xC1 && !progressive)
                {
                    return new Format(Kind.Other);
                }
                return new Format(Kind.Jpeg, progressive, sof.Components == 4);
            }
            catch (IndexOutOfRangeException)
            {
                return new Format(Kind.Other);   // 見出しの途中で切れている（今の方法で読み、失敗を出す）
            }
        }
    }
}
