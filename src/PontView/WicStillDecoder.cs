using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace PontView
{
    /// <summary>
    /// OS のコーデック（WIC）で、JPEG・PNG の 1 枚目を原寸で、またはマスの大きさに縮めながら読む（T28）。
    /// 向き（EXIF）を当てた Format32bppPArgb の Bitmap を返す。結果は GDI+ と同じ（色のプロファイルは当てない）。
    /// 背景のスレッドで呼ぶ。どのスレッドから同時に呼んでもよい。読めなければ例外（COMException など）。
    /// </summary>
    internal static class WicStillDecoder
    {
        /// <summary>原寸で読む（1 枚表示）。32 ビット乗算済みに変えながら、Bitmap のメモリへ直接書く。</summary>
        public static Bitmap DecodeFull(byte[] bytes)
        {
            using (var chain = new Chain(bytes))
            {
                chain.Frame.GetSize(out uint width, out uint height);
                chain.Frame.GetResolution(out double dpiX, out double dpiY);
                int orientation = WicNative.ReadOrientation(chain.Frame);
                chain.Convert();
                Bitmap bitmap = WicImageDecoder.CopyToBitmap(chain.Source, (int)width, (int)height, dpiX, dpiY);
                bitmap.RotateFlip(PictureLoader.RotationForOrientation(orientation));
                return bitmap;
            }
        }

        /// <summary>
        /// box（タイルのマス）に収まる大きさに縮めながら読む（D3 の 2 段）。原寸の絵は作らない。
        /// scaleFirst なら縮めてから 32 ビットに変える（ベースラインの JPEG。DCT の段階で縮めて読む）。
        /// そうでなければ変えてから縮める（PNG・プログレッシブ。透過の縁が正しく混ざる）。original は元の大きさ（向きを当てたあと）。
        /// </summary>
        public static Bitmap DecodeToFit(byte[] bytes, Size box, bool scaleFirst, out Size original)
        {
            using (var chain = new Chain(bytes))
            {
                chain.Frame.GetSize(out uint width, out uint height);
                int orientation = WicNative.ReadOrientation(chain.Frame);
                bool swap = orientation >= 5 && orientation <= 8;   // 90 度・270 度回す向きは、縦と横が入れ替わる
                original = swap ? new Size((int)height, (int)width) : new Size((int)width, (int)height);
                Size fit = StillImageDecoder.FitSize(original, box);
                Size target = swap ? new Size(fit.Height, fit.Width) : fit;   // 回す前の向きで縮める

                // 縮小と、32 ビット乗算済みへの変換をつなぐ（読むのは最後の CopyPixels のとき）
                if (!scaleFirst)
                {
                    chain.Convert();
                }
                ScaleTwoStep(chain, (int)width, (int)height, target);
                if (scaleFirst)
                {
                    chain.Convert();
                }
                Bitmap bitmap = WicImageDecoder.CopyToBitmap(chain.Source, target.Width, target.Height, 0, 0);
                bitmap.RotateFlip(PictureLoader.RotationForOrientation(orientation));
                return bitmap;
            }
        }

        /// <summary>
        /// 2 倍より大きく縮めるときは Fant で 2 倍の大きさまで縮めてから高品質キュービックで仕上げ、2 倍以下なら高品質キュービックだけ（D3）。
        /// Fant だけより遅いが、細い線・文字が今の GDI+ の高品質バイキュービックに近い。
        /// </summary>
        private static void ScaleTwoStep(Chain chain, int width, int height, Size target)
        {
            if (width > target.Width * 2 || height > target.Height * 2)
            {
                chain.Scale(Math.Min(width, target.Width * 2), Math.Min(height, target.Height * 2), WicNative.WICBitmapInterpolationModeFant);
                chain.Scale(target.Width, target.Height, WicNative.WICBitmapInterpolationModeHighQualityCubic);
            }
            else if (width != target.Width || height != target.Height)
            {
                chain.Scale(target.Width, target.Height, WicNative.WICBitmapInterpolationModeHighQualityCubic);
            }
        }

        /// <summary>
        /// デコーダから縮小・変換までのつながり。作った COM のオブジェクトを覚え、まとめて逆順に解放する。
        /// バイト列は、解放するまで動かないように固定する。
        /// </summary>
        private sealed class Chain : IDisposable
        {
            private readonly List<object> _objects = new List<object>();   // 作った順
            private GCHandle _pinned;
            private object _last;   // つながりの末尾（縮小・変換の入力にする）

            public Chain(byte[] bytes)
            {
                _pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    IWICImagingFactory factory = WicNative.Factory;
                    IWICStream stream = Add(factory.CreateStream());
                    stream.InitializeFromMemory(_pinned.AddrOfPinnedObject(), (uint)bytes.Length);
                    IWICBitmapDecoder decoder = Add(factory.CreateDecoderFromStream(stream, IntPtr.Zero, WicNative.WICDecodeMetadataCacheOnDemand));
                    Frame = Add(decoder.GetFrame(0));
                    _last = Frame;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            /// <summary>1 枚目のフレーム。</summary>
            public IWICBitmapFrameDecode Frame { get; }

            /// <summary>つながりの末尾を、画素を写せる形で返す。</summary>
            public IWICBitmapSource Source => (IWICBitmapSource)_last;

            /// <summary>末尾を 32 ビット乗算済み（PBGRA）に変える。</summary>
            public void Convert()
            {
                _last = Add(WicNative.ConvertToPbgra(WicNative.Factory, _last));
            }

            /// <summary>末尾を width×height に縮める。</summary>
            public void Scale(int width, int height, uint mode)
            {
                _last = Add(WicNative.CreateScaler(WicNative.Factory, _last, width, height, mode));
            }

            private T Add<T>(T comObject)
            {
                _objects.Add(comObject);
                return comObject;
            }

            public void Dispose()
            {
                for (int i = _objects.Count - 1; i >= 0; i--)
                {
                    WicNative.Release(_objects[i]);
                }
                _objects.Clear();
                if (_pinned.IsAllocated)
                {
                    _pinned.Free();
                }
            }
        }
    }
}
