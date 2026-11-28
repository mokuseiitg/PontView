using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace PontView
{
    /// <summary>
    /// GDI+ が読めない形式（WebP）を、SkiaSharp（Skia、MIT）でデコードして、System.Drawing の Bitmap にする（B10）。
    /// プログレッシブの JPEG の原寸と、WebP のタイルのマスも読む（GDI+・WIC より速いため。T28）。
    /// 描画は CPU（ソフトウェア）のみ。アニメーション（GIF・アニメ WebP）の再生は AnimatedImagePlayback が行う（F18）。
    /// </summary>
    public static class SkiaImageDecoder
    {
        /// <summary>
        /// バイト列が WebP か（先頭が "RIFF"、8 バイト目から "WEBP"）。
        /// </summary>
        public static bool IsWebP(byte[] bytes)
        {
            return bytes != null && bytes.Length >= 12
                && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
                && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P';
        }

        /// <summary>
        /// WebP を最初のフレームだけデコードして、デコード済みの Bitmap（Format32bppPArgb）にする。向き（EXIF 相当）も反映する。
        /// デコードできないときは例外を投げる（呼び出し側が、失敗として表示する）。
        /// </summary>
        public static Bitmap DecodeFirstFrame(byte[] bytes)
        {
            using (var stream = new MemoryStream(bytes, false))
            using (SKCodec codec = SKCodec.Create(stream))
            {
                if (codec == null)
                {
                    throw new InvalidDataException("画像をデコードできません（未対応または壊れた形式）。");
                }
                SKImageInfo info = codec.Info;
                var request = new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (SKBitmap sk = SKBitmap.Decode(codec, request))
                {
                    if (sk == null)
                    {
                        throw new InvalidDataException("画像をデコードできません。");
                    }
                    Bitmap bitmap = CopyToBitmap(sk);
                    bitmap.RotateFlip(PictureLoader.RotationForOrientation((int)codec.EncodedOrigin));
                    return bitmap;
                }
            }
        }

        /// <summary>
        /// JPEG を原寸で読む（1 枚表示のプログレッシブ。T28）。Bitmap（Format32bppPArgb）のメモリへ直接書き、向きを当てる。
        /// Skia が「成功」を返さなければ例外（途中で切れたときの埋め方が GDI+ と違うため。呼ぶ側が GDI+ で読み直す）。
        /// </summary>
        public static Bitmap DecodeJpegFull(byte[] bytes)
        {
            using (SKData data = SKData.CreateCopy(bytes))
            using (SKCodec codec = SKCodec.Create(data))
            {
                if (codec == null)
                {
                    throw new InvalidDataException("画像をデコードできません（未対応または壊れた形式）。");
                }
                SKImageInfo info = codec.Info;
                var request = new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var bitmap = new Bitmap(info.Width, info.Height, PixelFormat.Format32bppPArgb);
                try
                {
                    SKCodecResult result;
                    BitmapData locked = bitmap.LockBits(new Rectangle(0, 0, info.Width, info.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    try
                    {
                        result = codec.GetPixels(request, locked.Scan0, locked.Stride, SKCodecOptions.Default);
                    }
                    finally
                    {
                        bitmap.UnlockBits(locked);
                    }
                    if (result != SKCodecResult.Success)
                    {
                        throw new InvalidDataException($"Skia で読めません（{result}）。");
                    }
                    bitmap.RotateFlip(PictureLoader.RotationForOrientation((int)codec.EncodedOrigin));
                    return bitmap;
                }
                catch
                {
                    bitmap.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        /// 静止の WebP を、box（タイルのマス）に収まる大きさに縮めながら読む（T28）。マスの 2 倍以上で一番小さい大きさで読み、
        /// Mitchell で仕上げる。途中で切れていても読めた分を出す（DecodeFirstFrame と同じ）。original は元の大きさ（向きを当てたあと）。
        /// </summary>
        public static Bitmap DecodeToFit(byte[] bytes, Size box, out Size original)
        {
            using (SKData data = SKData.CreateCopy(bytes))
            using (SKCodec codec = SKCodec.Create(data))
            {
                if (codec == null)
                {
                    throw new InvalidDataException("画像をデコードできません（未対応または壊れた形式）。");
                }
                SKImageInfo info = codec.Info;
                int orientation = (int)codec.EncodedOrigin;
                bool swap = orientation >= 5 && orientation <= 8;
                original = swap ? new Size(info.Height, info.Width) : new Size(info.Width, info.Height);
                Size fit = StillImageDecoder.FitSize(original, box);
                Size target = swap ? new Size(fit.Height, fit.Width) : fit;   // 回す前の向きで縮める

                // マスの 2 倍以上の大きさで読む（足りなければ原寸）
                double want = Math.Min(1.0, Math.Max(2.0 * target.Width / info.Width, 2.0 * target.Height / info.Height));
                SKSizeI read = codec.GetScaledDimensions((float)want);
                if (read.Width < Math.Min(info.Width, target.Width * 2) || read.Height < Math.Min(info.Height, target.Height * 2))
                {
                    read = new SKSizeI(info.Width, info.Height);
                }
                var request = new SKImageInfo(read.Width, read.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var large = new SKBitmap(request))
                using (var small = new SKBitmap(new SKImageInfo(target.Width, target.Height, SKColorType.Bgra8888, SKAlphaType.Premul)))
                {
                    SKCodecResult result = codec.GetPixels(request, large.GetPixels());
                    if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                    {
                        throw new InvalidDataException($"画像をデコードできません（{result}）。");
                    }
                    large.ScalePixels(small, new SKSamplingOptions(SKCubicResampler.Mitchell));
                    Bitmap bitmap = CopyToBitmap(small);
                    bitmap.RotateFlip(PictureLoader.RotationForOrientation(orientation));
                    return bitmap;
                }
            }
        }

        /// <summary>
        /// バイト列が GIF か（先頭が "GIF8"）。
        /// </summary>
        public static bool IsGif(byte[] bytes)
        {
            return bytes != null && bytes.Length >= 6
                && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8';
        }

        /// <summary>SKBitmap（Bgra8888・事前乗算）の画素を、System.Drawing の Bitmap（Format32bppPArgb）へ、行ごとにコピーする。</summary>
        public static Bitmap CopyToBitmap(SKBitmap sk)
        {
            var bitmap = new Bitmap(sk.Width, sk.Height, PixelFormat.Format32bppPArgb);
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, sk.Width, sk.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int rowBytes = sk.Width * 4;
                var row = new byte[rowBytes];
                IntPtr source = sk.GetPixels();
                for (int y = 0; y < sk.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(source, y * sk.RowBytes), row, 0, rowBytes);
                    Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), rowBytes);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            return bitmap;
        }
    }
}
