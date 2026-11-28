using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace PontView
{
    /// <summary>
    /// OS の標準の動画のプレーヤーの、映像の大きさとフレームレート（F47）。
    /// 大きさは GetNativeVideoSize（止めたまま開いて映像を描く前は 0 なので、そのときはストリームの属性 MF_MT_FRAME_SIZE）、
    /// フレームレートはストリームの属性（MF_MT_FRAME_RATE）から読む。
    /// </summary>
    public sealed partial class OsVideoPlayback
    {
        private const ushort VT_UI8 = 21;
        private const int ReadInfoMaxTries = 50;   // 200 ms ごとに 10 秒まで試す（映像を出せない動画で、試し続けない）

        private static Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");

        private int _infoTries;

        public Size VideoSize { get; private set; } = Size.Empty;
        public double? FrameRate { get; private set; }
        public event EventHandler InfoChanged;

        /// <summary>大きさが分かるまで、問い合わせのたびに呼ぶ。分かったら、フレームレートも読んで知らせる。</summary>
        private void ReadVideoInfo()
        {
            if (_player == null || !VideoSize.IsEmpty || _infoTries >= ReadInfoMaxTries)
            {
                return;
            }
            _infoTries++;
            if (_player.GetNativeVideoSize(out Size video, out Size _) < 0 || video.Width <= 0 || video.Height <= 0)
            {
                // 止めたまま開くと映像を描かないので 0 のまま（検証 NG 2）。ストリームの属性から読む
                ulong? frameSize = ReadStreamPair(ref MF_MT_FRAME_SIZE);
                if (!frameSize.HasValue)
                {
                    return;   // まだ開いている途中
                }
                video = new Size((int)(frameSize.Value >> 32), (int)(frameSize.Value & 0xFFFFFFFF));
            }
            VideoSize = video;
            ulong? rate = ReadStreamPair(ref MF_MT_FRAME_RATE);
            FrameRate = rate.HasValue ? (double)(uint)(rate.Value >> 32) / (uint)(rate.Value & 0xFFFFFFFF) : (double?)null;
            InfoChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// ストリームを順に見て、最初に見つかった 2 つ組の属性（上位 32 ビットと下位 32 ビットが、どちらも 0 でない UINT64）を返す。
        /// 映像の属性は音声のストリームには無いので、映像のストリームの値になる。無ければ null。
        /// </summary>
        private ulong? ReadStreamPair(ref Guid attribute)
        {
            // メディアの項目は ReleaseComObject で解放しない。同じ COM の実体には同じ RCW が使われ、
            // プレーヤー（_player）の RCW まで切り離されて、以後の呼び出しが例外になる（検証 NG 3）。参照はガベージコレクションに任せる
            if (_player.GetMediaItem(out IMFPMediaItem item) < 0 || item == null)
            {
                return null;
            }
            if (item.GetNumberOfStreams(out int count) < 0)
            {
                return null;
            }
            for (int i = 0; i < count; i++)
            {
                if (item.GetStreamAttribute(i, ref attribute, out PROPVARIANT value) < 0 || value.vt != VT_UI8)
                {
                    continue;
                }
                ulong pair = (ulong)value.value;   // フレームレートは分子と分母、大きさは幅と高さ
                if ((pair >> 32) > 0 && (pair & 0xFFFFFFFF) > 0)
                {
                    return pair;
                }
            }
            return null;
        }

        /// <summary>IMFPMediaItem。メソッドの並びは mfplay.h のとおり（使うのは GetNumberOfStreams・GetStreamAttribute だけ）。</summary>
        [ComImport, Guid("90EB3E6B-ECBF-45cc-B1DA-C6FE3EA70D57"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFPMediaItem
        {
            [PreserveSig] int GetMediaPlayer(out IntPtr player);
            [PreserveSig] int GetURL(out IntPtr url);
            [PreserveSig] int GetObject(out IntPtr obj);
            [PreserveSig] int GetUserData(out IntPtr userData);
            [PreserveSig] int SetUserData(IntPtr userData);
            [PreserveSig] int GetStartStopPosition(IntPtr startType, IntPtr startValue, IntPtr stopType, IntPtr stopValue);
            [PreserveSig] int SetStartStopPosition(IntPtr startType, IntPtr startValue, IntPtr stopType, IntPtr stopValue);
            [PreserveSig] int HasVideo(out int hasVideo, out int selected);
            [PreserveSig] int HasAudio(out int hasAudio, out int selected);
            [PreserveSig] int IsProtected(out int isProtected);
            [PreserveSig] int GetDuration(ref Guid positionType, out PROPVARIANT value);
            [PreserveSig] int GetNumberOfStreams(out int count);
            [PreserveSig] int GetStreamSelection(int index, out int enabled);
            [PreserveSig] int SetStreamSelection(int index, int enabled);
            [PreserveSig] int GetStreamAttribute(int index, ref Guid attribute, out PROPVARIANT value);
        }
    }
}
