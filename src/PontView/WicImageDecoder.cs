using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace PontView
{
    /// <summary>
    /// OS のコーデック（WIC）で、画像の 1 枚目（1 フレーム目）を読む（B25）。バイト列から読むのでファイルを開かない（B15）。
    /// 背景のスレッドで呼ぶ。COM のオブジェクトは使い終わったらすぐ解放する。
    /// </summary>
    internal static class WicImageDecoder
    {
        private static readonly HashSet<string> s_warnedFormats = new HashSet<string>(StringComparer.Ordinal);   // 「コーデックが無い」をログに残した形式

        /// <summary>中身が AVIF か（ISO BMFF の ftyp の銘柄に avif・avis がある）。</summary>
        public static bool IsAvif(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 16 || Encoding.ASCII.GetString(bytes, 4, 4) != "ftyp")
            {
                return false;
            }
            int boxSize = (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
            int end = Math.Min(Math.Max(boxSize, 16), Math.Min(bytes.Length, 256));
            // 主の銘柄（8〜11）と、互換の銘柄（16〜）を見る（12〜15 は版）
            for (int i = 8; i + 4 <= end; i += 4)
            {
                if (i == 12)
                {
                    continue;
                }
                string brand = Encoding.ASCII.GetString(bytes, i, 4);
                if (brand == "avif" || brand == "avis")
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 1 枚目を 32 ビット（乗算済みアルファ）の Bitmap にする。10 ビット・HDR も 8 ビットへ（トーンマップはしない）。
        /// この PC にコーデックが無いときは CodecMissingException、ほかの失敗は COMException など。
        /// </summary>
        /// <param name="ext">拡張子（小文字の ".avif" の形。知らせとログに使う。分からなければ null）</param>
        public static Bitmap DecodeFirstFrame(byte[] bytes, string ext, bool avif)
        {
            IWICImagingFactory factory = WicNative.Factory;
            GCHandle pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);   // デコードが終わるまで、バイト列を動かさない
            IWICStream stream = null;
            IWICBitmapDecoder decoder = null;
            IWICBitmapFrameDecode frame = null;
            IWICFormatConverter converter = null;
            try
            {
                stream = factory.CreateStream();
                stream.InitializeFromMemory(pinned.AddrOfPinnedObject(), (uint)bytes.Length);
                decoder = factory.CreateDecoderFromStream(stream, IntPtr.Zero, WicNative.WICDecodeMetadataCacheOnDemand);
                frame = decoder.GetFrame(0);
                frame.GetSize(out uint width, out uint height);
                frame.GetResolution(out double dpiX, out double dpiY);
                converter = WicNative.ConvertToPbgra(factory, frame);
                return CopyToBitmap((IWICBitmapSource)converter, (int)width, (int)height, dpiX, dpiY);
            }
            catch (COMException ex) when (ex.HResult == WicNative.WINCODEC_ERR_COMPONENTNOTFOUND || ex.HResult == WicNative.MF_E_TOPO_CODEC_NOT_FOUND)
            {
                string message = MissingMessage(ext, avif);
                WarnOnce(avif ? ".avif" : ext ?? "?", message, ex);
                throw new CodecMissingException(message, ex);
            }
            catch (COMException ex)
            {
                // 壊れた画像など。呼ぶ側の「画像を読み込めません」に、デコーダの名前を添える
                string name = avif ? WicCodecs.DecoderName(".avif") : WicCodecs.DecoderName(ext);
                throw new InvalidOperationException($"WIC（{name ?? "デコーダ不明"}）で読めません: 0x{ex.HResult:X8}", ex);
            }
            finally
            {
                WicNative.Release(converter);
                WicNative.Release(frame);
                WicNative.Release(decoder);
                WicNative.Release(stream);
                pinned.Free();
            }
        }

        /// <summary>32bppPBGRA のピクセル（変換・縮小の出力）を、Bitmap のメモリへ直接写す（間に別のバッファを作らない）。</summary>
        internal static Bitmap CopyToBitmap(IWICBitmapSource converter, int width, int height, double dpiX, double dpiY)
        {
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            try
            {
                if (dpiX > 0 && dpiY > 0)
                {
                    bitmap.SetResolution((float)dpiX, (float)dpiY);
                }
                BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    converter.CopyPixels(IntPtr.Zero, (uint)data.Stride, (uint)((long)data.Stride * height), data.Scan0);
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        /// <summary>コーデックが無いときの知らせ（D7・D8）。</summary>
        internal static string MissingMessage(string ext, bool avif)
        {
            if (avif)
            {
                return "この PC では AVIF を表示できません。Microsoft Store の「AV1 Video Extension」（無料）を入れると表示できます。";
            }
            string name = WicCodecs.DecoderName(ext);
            string format = string.IsNullOrEmpty(ext) ? "この形式" : ext.TrimStart('.').ToUpperInvariant();
            return $"この PC では {format} の画像を表示できません（デコーダ: {name ?? "不明"}）。OS の拡張機能（Microsoft Store の画像・動画の拡張機能）が足りない可能性があります。";
        }

        /// <summary>コーデックが無いことを、形式ごとに 1 度だけ警告でログに残す（D8）。</summary>
        internal static void WarnOnce(string format, string message, Exception ex)
        {
            lock (s_warnedFormats)
            {
                if (!s_warnedFormats.Add(format))
                {
                    return;
                }
            }
            AppLog.Warn("WicImageDecoder", $"{format}: {message}", ex);
        }
    }

    /// <summary>この PC に、その形式を読むコーデックが無い（OS の拡張機能が足りない）。Message は利用者向けの文。</summary>
    internal sealed class CodecMissingException : Exception
    {
        public CodecMissingException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }
}
