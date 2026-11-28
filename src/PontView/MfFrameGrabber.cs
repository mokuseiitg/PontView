using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace PontView
{
    /// <summary>
    /// Windows の標準（Media Foundation の Source Reader）で、動画の最初のフレームを 1 コマ取り出す（F90 の D6。VLC が無いとき）。
    /// 1 枚表示で VLC が無いときに使う MFPlay と同じ Media Foundation なので、読める形式も同じ。窓は作らず、
    /// 1 コマ読んだらすぐ閉じる。背景のスレッドから 1 本ずつ呼ぶ。
    /// </summary>
    internal static class MfFrameGrabber
    {
        private const uint FirstVideoStream = 0xFFFFFFFC;   // MF_SOURCE_READER_FIRST_VIDEO_STREAM
        private const uint AllStreams = 0xFFFFFFFE;         // MF_SOURCE_READER_ALL_STREAMS
        private const uint EndOfStream = 0x2;               // MF_SOURCE_READERF_ENDOFSTREAM
        private const int MaxReads = 60;                    // 最初のフレームが来るまでに読む回数の上限

        private static readonly Guid EnableVideoProcessing = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
        private static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid SubType = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid DefaultStride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid VideoMajor = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid Rgb32 = new Guid("00000016-0000-0010-8000-00AA00389B71");

        private static readonly object StartupLock = new object();
        private static bool _started;

        /// <summary>path の動画の最初のフレーム（元の大きさ）。読めなければ例外。取り消されたら OperationCanceledException。</summary>
        public static Bitmap Grab(string path, CancellationToken token)
        {
            EnsureStartup();
            Check(MFCreateAttributes(out IMFAttributes attributes, 1));
            IMFSourceReader reader = null;
            IMFMediaType request = null;
            IMFMediaType current = null;
            try
            {
                Check(attributes.SetUINT32(EnableVideoProcessing, 1));   // YUV などを RGB32 に変えてもらう
                Check(MFCreateSourceReaderFromURL(path, attributes, out reader));
                Check(reader.SetStreamSelection(AllStreams, false));     // 音などは読まない
                Check(reader.SetStreamSelection(FirstVideoStream, true));
                Check(MFCreateMediaType(out request));
                Check(request.SetGUID(MajorType, VideoMajor));
                Check(request.SetGUID(SubType, Rgb32));
                Check(reader.SetCurrentMediaType(FirstVideoStream, IntPtr.Zero, request));
                Check(reader.GetCurrentMediaType(FirstVideoStream, out current));
                Check(current.GetUINT64(FrameSize, out ulong size));
                int width = (int)(size >> 32);
                int height = (int)(size & 0xFFFFFFFF);
                int stride = current.GetUINT32(DefaultStride, out uint rawStride) >= 0 ? unchecked((int)rawStride) : width * 4;
                return ReadFirstFrame(reader, width, height, stride, token);
            }
            finally
            {
                Release(current);
                Release(request);
                Release(reader);
                Release(attributes);
            }
        }

        /// <summary>最初の映像のサンプルが来るまで読み、絵にする。</summary>
        private static Bitmap ReadFirstFrame(IMFSourceReader reader, int width, int height, int stride, CancellationToken token)
        {
            for (int i = 0; i < MaxReads; i++)
            {
                token.ThrowIfCancellationRequested();
                Check(reader.ReadSample(FirstVideoStream, 0, out _, out uint flags, out _, out IMFSample sample));
                if (sample == null)
                {
                    if ((flags & EndOfStream) != 0)
                    {
                        break;
                    }
                    continue;   // 区切りの知らせなど。次を読む
                }
                try
                {
                    return CopyToBitmap(sample, width, height, stride);
                }
                finally
                {
                    Release(sample);
                }
            }
            throw new InvalidOperationException("動画のフレームを読めませんでした");
        }

        /// <summary>サンプルの中身（RGB32）を写した絵にする。行の向きが下から上（stride が負）なら上下を入れ替える。</summary>
        private static Bitmap CopyToBitmap(IMFSample sample, int width, int height, int stride)
        {
            Check(sample.ConvertToContiguousBuffer(out IMFMediaBuffer buffer));
            try
            {
                Check(buffer.Lock(out IntPtr data, out _, out int length));
                try
                {
                    int pitch = Math.Abs(stride);
                    if ((long)pitch * height > length)
                    {
                        throw new InvalidOperationException("動画のフレームの大きさが合いません");
                    }
                    using var view = new Bitmap(width, height, pitch, PixelFormat.Format32bppRgb, data);
                    var frame = new Bitmap(view);   // 入れ物から切り離した写し
                    if (stride < 0)
                    {
                        frame.RotateFlip(RotateFlipType.RotateNoneFlipY);
                    }
                    return frame;
                }
                finally
                {
                    buffer.Unlock();
                }
            }
            finally
            {
                Release(buffer);
            }
        }

        private static void EnsureStartup()
        {
            lock (StartupLock)
            {
                if (!_started)
                {
                    Check(MFStartup(0x00020070, 1));   // MF_VERSION・MFSTARTUP_NOSOCKET。アプリの終わりまで止めない
                    _started = true;
                }
            }
        }

        private static void Check(int hr)
        {
            if (hr < 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }
        }

        private static void Release(object com)
        {
            if (com != null)
            {
                Marshal.ReleaseComObject(com);
            }
        }

        // ---- Media Foundation の相互運用（mfapi.h・mfidl.h・mfreadwrite.h・mfobjects.h） ----

        [DllImport("mfplat.dll")]
        private static extern int MFStartup(int version, int flags);

        [DllImport("mfplat.dll")]
        private static extern int MFCreateAttributes(out IMFAttributes attributes, uint initialSize);

        [DllImport("mfplat.dll")]
        private static extern int MFCreateMediaType(out IMFMediaType type);

        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes attributes, out IMFSourceReader reader);

        /// <summary>IMFAttributes。並びは mfobjects.h のとおり（使わないものは並びを保つための空の宣言）。</summary>
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFAttributes
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
            [PreserveSig] int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
            void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
            void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
            void SetUINT64(); void SetDouble();
            [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
            void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        }

        /// <summary>IMFMediaType（IMFAttributes を受け継ぐ。COM の相互運用では、受け継いだ分も並べて書く）。</summary>
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
            [PreserveSig] int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
            void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
            void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
            void SetUINT64(); void SetDouble();
            [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
            void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        }

        /// <summary>IMFSourceReader。</summary>
        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            void GetStreamSelection();
            [PreserveSig] int SetStreamSelection(uint streamIndex, [MarshalAs(UnmanagedType.Bool)] bool selected);
            void GetNativeMediaType();
            [PreserveSig] int GetCurrentMediaType(uint streamIndex, out IMFMediaType type);
            [PreserveSig] int SetCurrentMediaType(uint streamIndex, IntPtr reserved, IMFMediaType type);
            void SetCurrentPosition();
            [PreserveSig] int ReadSample(uint streamIndex, uint controlFlags, out uint actualStreamIndex, out uint streamFlags, out long timestamp, out IMFSample sample);
            void Flush(); void GetServiceForStream(); void GetPresentationAttribute();
        }

        /// <summary>IMFSample（IMFAttributes を受け継ぐ）。</summary>
        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64();
            void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
            void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID();
            void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration();
            void GetBufferCount(); void GetBufferByIndex();
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
        }

        /// <summary>IMFMediaBuffer。</summary>
        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
            [PreserveSig] int Unlock();
        }
    }
}
