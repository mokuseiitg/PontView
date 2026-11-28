using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using LibVLCSharp.Shared;

namespace PontView
{
    /// <summary>
    /// VLC で動画の最初のフレームを 1 コマ取り出す（F90 の D6。タイル表示の動画で、OS のサムネイルが得られないとき）。
    /// 1 枚表示で動画を止めたまま開いたときと同じ最初のフレーム。窓は作らず、縮めた大きさの絵をメモリへ描かせ、
    /// 1 コマ受け取ったらすぐ閉じる（再生はしない。開いたままにしてメモリを使わない）。背景のスレッドから 1 本ずつ呼ぶ。
    /// </summary>
    internal sealed class VlcFrameGrabber
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);   // 1 本あたりの打ち切り

        private readonly Size _max;
        private readonly ManualResetEventSlim _done = new ManualResetEventSlim(false);
        private readonly object _lock = new object();
        private IntPtr _buffer;
        private int _width, _height;
        private Bitmap _frame;

        // VLC から呼ばれる口。取り出しが終わるまで捨てられないよう、フィールドに持つ
        private readonly MediaPlayer.LibVLCVideoFormatCb _formatCb;
        private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanupCb;
        private readonly MediaPlayer.LibVLCVideoLockCb _lockCb;
        private readonly MediaPlayer.LibVLCVideoUnlockCb _unlockCb;
        private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCb;

        private VlcFrameGrabber(Size max)
        {
            _max = max;
            _formatCb = OnFormat;
            _cleanupCb = OnCleanup;
            _lockCb = OnLock;
            _unlockCb = (opaque, picture, planes) => { };
            _displayCb = OnDisplay;
        }

        /// <summary>
        /// 動画の最初のフレームを、max に収まる大きさで返す。動画は path（書庫の外のファイル）か stream（書庫から取り出したもの）の
        /// どちらか。取り出せない（壊れている・時間切れ）ときは例外、取り消されたら OperationCanceledException。
        /// </summary>
        public static Bitmap Grab(string vlcDirectory, string path, Stream stream, Size max, CancellationToken token)
        {
            LibVLC libVlc = VlcPlayback.SharedLibVlc(vlcDirectory);
            var grabber = new VlcFrameGrabber(max);
            using var input = stream != null ? new StreamMediaInput(stream) : null;
            using var media = input != null ? new Media(libVlc, input) : new Media(libVlc, path, FromType.FromPath);
            media.AddOption(":no-audio");   // 音は要らない（出さない）
            media.AddOption(":no-spu");     // 字幕を重ねない
            using var player = new MediaPlayer(libVlc);
            player.SetVideoFormatCallbacks(grabber._formatCb, grabber._cleanupCb);
            player.SetVideoCallbacks(grabber._lockCb, grabber._unlockCb, grabber._displayCb);
            player.EncounteredError += (s, e) => grabber._done.Set();
            player.EndReached += (s, e) => grabber._done.Set();   // 映像の無いファイル
            try
            {
                player.Play(media);
                int signaled = WaitHandle.WaitAny(new[] { grabber._done.WaitHandle, token.WaitHandle }, Timeout);
                token.ThrowIfCancellationRequested();
                lock (grabber._lock)
                {
                    if (grabber._frame != null)
                    {
                        Bitmap frame = grabber._frame;
                        grabber._frame = null;
                        return frame;
                    }
                }
                throw new InvalidOperationException(signaled == WaitHandle.WaitTimeout ? "VLC が時間内にフレームを出さなかった" : "VLC がフレームを出さずに終わった");
            }
            finally
            {
                player.Stop();   // ここで描き先の後片づけ（OnCleanup）も呼ばれる
                lock (grabber._lock)
                {
                    grabber._frame?.Dispose();
                    grabber._frame = null;
                }
                GC.KeepAlive(grabber);
            }
        }

        /// <summary>映像の大きさが決まった: max に収まる大きさ（拡大はしない）の RV32 で描かせ、その分の入れ物を用意する。</summary>
        private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
        {
            double scale = Math.Min(1.0, Math.Min((double)_max.Width / Math.Max(1u, width), (double)_max.Height / Math.Max(1u, height)));
            _width = Math.Max(2, (int)Math.Round(width * scale));
            _height = Math.Max(2, (int)Math.Round(height * scale));
            Marshal.Copy(new[] { (byte)'R', (byte)'V', (byte)'3', (byte)'2' }, 0, chroma, 4);   // 32 ビットの BGRX
            width = (uint)_width;
            height = (uint)_height;
            pitches = (uint)(_width * 4);
            lines = (uint)_height;
            _buffer = Marshal.AllocHGlobal(_width * 4 * _height);
            return 1;   // 入れ物は 1 つ
        }

        private void OnCleanup(ref IntPtr opaque)
        {
            if (_buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
            }
        }

        private IntPtr OnLock(IntPtr opaque, IntPtr planes)
        {
            Marshal.WriteIntPtr(planes, _buffer);
            return IntPtr.Zero;
        }

        /// <summary>フレームが描けた: 最初の 1 コマだけを写して、終わりを知らせる。</summary>
        private void OnDisplay(IntPtr opaque, IntPtr picture)
        {
            lock (_lock)
            {
                if (_frame != null || _done.IsSet || _buffer == IntPtr.Zero)
                {
                    return;
                }
                using (var view = new Bitmap(_width, _height, _width * 4, PixelFormat.Format32bppRgb, _buffer))
                {
                    _frame = new Bitmap(view);   // 入れ物から切り離した写し
                }
            }
            _done.Set();
        }
    }
}
