using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// カメラの RAW を、OS のコーデック（WIC）で読む（F67）。埋め込みのプレビューが十分大きければそれを出し、
    /// 足りなければ現像する（現像は約 1 秒）。背景のスレッドで呼ぶ。バイト列から読むのでファイルを開かない（B15）。
    /// </summary>
    internal static class WicRawDecoder
    {
        /// <summary>現像した画像を縮めて持つときの、長辺の下限（px。D5 の★。ルーペで 2 倍まで見られる大きさ）。</summary>
        public const int MinScaledLongEdge = 2000;

        /// <summary>読んだ結果。Bitmap は向きを当て済み。OriginalSize は元の RAW の大きさ（向きを当てたあと）。</summary>
        public sealed class Result
        {
            public Bitmap Bitmap;
            public Size OriginalSize;
            public bool IsPreview;   // 埋め込みのプレビューを出した
            public bool IsScaled;    // 現像して縮めた
        }

        /// <summary>
        /// RAW を読む。develop が true なら、プレビューを見ずに現像する（「元画像を表示」。D10）。
        /// usePreview・previewMinSize は設定（D2）。コーデックが無いときは CodecMissingException（D8）。
        /// </summary>
        public static Result Decode(byte[] bytes, string ext, bool develop, bool usePreview, int previewMinSize)
        {
            var watch = Stopwatch.StartNew();
            IWICImagingFactory factory = WicNative.Factory;
            GCHandle pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);   // デコードが終わるまで、バイト列を動かさない
            IWICStream stream = null;
            IWICBitmapDecoder decoder = null;
            IWICBitmapFrameDecode frame = null;
            bool named = WicCodecs.RawImageDecoderReads(ext);
            try
            {
                stream = factory.CreateStream();
                stream.InitializeFromMemory(pinned.AddrOfPinnedObject(), (uint)bytes.Length);
                decoder = CreateDecoder(factory, stream, named);
                frame = decoder.GetFrame(0);
                frame.GetSize(out uint width, out uint height);
                int orientation = WicNative.ReadOrientation(frame);
                long opened = watch.ElapsedMilliseconds;

                // プレビューで足りればそれを、足りなければ現像する（D1・D2）
                var result = new Result();
                if (!develop && usePreview)
                {
                    result.Bitmap = TryPreview(factory, decoder, previewMinSize);
                    result.IsPreview = result.Bitmap != null;
                }
                if (result.Bitmap == null)
                {
                    result.Bitmap = Develop(factory, frame, (int)width, (int)height, out result.IsScaled);
                }

                // 向き（D6）。デコーダは向きを当てずに返す（0 段目で確認）
                RotateFlipType rotation = PictureLoader.RotationForOrientation(orientation);
                result.Bitmap.RotateFlip(rotation);
                bool swap = orientation >= 5 && orientation <= 8;
                result.OriginalSize = swap ? new Size((int)height, (int)width) : new Size((int)width, (int)height);
                Debug.WriteLine($"[F67] RAW {ext} {(named ? "Raw Image Decoder（名指し）" : "WIC の自動選択")} {width}x{height} 向き {orientation}"
                    + $" → {(result.IsPreview ? "プレビュー" : result.IsScaled ? "縮めて現像" : "現像")} {result.Bitmap.Width}x{result.Bitmap.Height}"
                    + $"（開く {opened} ms・全体 {watch.ElapsedMilliseconds} ms）");
                return result;
            }
            catch (COMException ex) when (ex.HResult == WicNative.WINCODEC_ERR_COMPONENTNOTFOUND)
            {
                string message = MissingMessage(ext);
                WicImageDecoder.WarnOnce(ext ?? "?", message, ex);
                throw new CodecMissingException(message, ex);
            }
            catch (COMException ex)
            {
                // 壊れた RAW など。呼ぶ側の「画像を読み込めません」に、デコーダの名前を添える
                throw new InvalidOperationException($"WIC（{WicCodecs.DecoderName(ext) ?? "デコーダ不明"}）で RAW を読めません: 0x{ex.HResult:X8}", ex);
            }
            finally
            {
                WicNative.Release(frame);
                WicNative.Release(decoder);
                WicNative.Release(stream);
                pinned.Free();
            }
        }

        /// <summary>
        /// デコーダを作る（D3）。Raw Image Decoder が読む拡張子なら、名指しで作る（WIC の自動選択では、
        /// Pixel の DNG に OS 標準の DNG Decoder が選ばれ、1280 px のプレビューしか出ないため）。それ以外は WIC の自動選択。
        /// </summary>
        private static IWICBitmapDecoder CreateDecoder(IWICImagingFactory factory, IWICStream stream, bool named)
        {
            if (!named)
            {
                return factory.CreateDecoderFromStream(stream, IntPtr.Zero, WicNative.WICDecodeMetadataCacheOnDemand);
            }
            Type type = Type.GetTypeFromCLSID(WicNative.CLSID_RawImageDecoder, true);
            var decoder = (IWICBitmapDecoder)Activator.CreateInstance(type);
            try
            {
                decoder.Initialize(stream, WicNative.WICDecodeMetadataCacheOnDemand);
                return decoder;
            }
            catch
            {
                WicNative.Release(decoder);
                throw;
            }
        }

        /// <summary>埋め込みのプレビューの長辺が minSize 以上なら、それを Bitmap にする。無い・小さいときは null。</summary>
        private static Bitmap TryPreview(IWICImagingFactory factory, IWICBitmapDecoder decoder, int minSize)
        {
            if (decoder.GetPreview(out IWICBitmapSource preview) != 0 || preview == null)
            {
                return null;
            }
            IWICFormatConverter converter = null;
            try
            {
                preview.GetSize(out uint width, out uint height);
                if (Math.Max(width, height) < minSize)
                {
                    return null;
                }
                converter = WicNative.ConvertToPbgra(factory, preview);
                return WicImageDecoder.CopyToBitmap((IWICBitmapSource)converter, (int)width, (int)height, 0, 0);
            }
            finally
            {
                WicNative.Release(converter);
                WicNative.Release(preview);
            }
        }

        /// <summary>
        /// 1 枚目を現像する。長辺が画面より大きければ、画面の長辺（下限 2,000 px）まで縮めて持つ（D5。時間は変わらず、メモリが減る）。
        /// 現像（CopyPixels）は途中で止められない（D9）。
        /// </summary>
        private static Bitmap Develop(IWICImagingFactory factory, IWICBitmapFrameDecode frame, int width, int height, out bool scaled)
        {
            int longEdge = Math.Max(width, height);
            int target = Math.Max(MinScaledLongEdge, ScreenLongEdge());
            scaled = longEdge > target;
            IWICFormatConverter converter = null;
            IWICBitmapScaler scaler = null;
            try
            {
                frame.GetResolution(out double dpiX, out double dpiY);
                converter = WicNative.ConvertToPbgra(factory, frame);
                if (!scaled)
                {
                    return WicImageDecoder.CopyToBitmap((IWICBitmapSource)converter, width, height, dpiX, dpiY);
                }
                int newWidth = (int)Math.Max(1, (long)width * target / longEdge);
                int newHeight = (int)Math.Max(1, (long)height * target / longEdge);
                scaler = factory.CreateBitmapScaler();
                IntPtr source = WicNative.SourcePointer(converter);
                try
                {
                    scaler.Initialize(source, (uint)newWidth, (uint)newHeight, WicNative.WICBitmapInterpolationModeFant);
                }
                finally
                {
                    Marshal.Release(source);
                }
                return WicImageDecoder.CopyToBitmap((IWICBitmapSource)scaler, newWidth, newHeight, dpiX, dpiY);
            }
            finally
            {
                WicNative.Release(scaler);
                WicNative.Release(converter);
            }
        }

        /// <summary>画面（複数あれば最も大きいもの）の長辺（px）。画像表示部はこれより大きくならない。</summary>
        private static int ScreenLongEdge()
        {
            try
            {
                return Screen.AllScreens.Max(s => Math.Max(s.Bounds.Width, s.Bounds.Height));
            }
            catch (Exception ex)
            {
                AppLog.Warn("WicRawDecoder", $"画面の大きさが分からないので、長辺 {MinScaledLongEdge} px で現像する", ex);
                return MinScaledLongEdge;
            }
        }

        /// <summary>RAW を読むデコーダが無いときの知らせ（D8）。</summary>
        private static string MissingMessage(string ext)
        {
            string format = string.IsNullOrEmpty(ext) ? "この RAW" : ext.TrimStart('.').ToUpperInvariant();
            return $"この PC では {format} の画像を表示できません。Microsoft Store の「Raw Image Extension」（無料）を入れると表示できます。";
        }
    }
}
