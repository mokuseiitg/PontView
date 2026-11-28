using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PontView
{
    /// <summary>
    /// Windows の画像コーデック（WIC）の COM の口のうち、使うメソッドだけを宣言したもの（B25）。
    /// 使わないメソッドも vtable の並びを保つために、名前だけの空の宣言（_ で始まる）を置く。並びを変えてはいけない。
    /// 依存を増やさないよう、WPF・Vanara の定義は使わない。COM の登録も要らない（OS の部品）。
    /// </summary>
    internal static class WicNative
    {
        public static readonly Guid CLSID_WICImagingFactory2 = new Guid("317d06e8-5f24-433d-bdf7-79ce68d8abc2");
        public static readonly Guid GUID_WICPixelFormat32bppPBGRA = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc910");

        /// <summary>Microsoft Raw Image Decoder（Store の「Raw Image Extension」。F67 の 0 段目で確認）。</summary>
        public static readonly Guid CLSID_RawImageDecoder = new Guid("41945702-8302-44a6-9445-ac98e8afa086");

        public const uint WICDecoder = 0x1;                         // WICComponentType
        public const uint WICComponentEnumerateDefault = 0;         // WICComponentEnumerateOptions
        public const uint WICDecodeMetadataCacheOnDemand = 0;       // WICDecodeOptions
        public const uint WICBitmapDitherTypeNone = 0;
        public const uint WICBitmapPaletteTypeCustom = 0;
        public const uint WICBitmapInterpolationModeFant = 3;      // 縮小の質がよい補間（F67）
        public const uint WICBitmapInterpolationModeHighQualityCubic = 4;   // 高品質キュービック（Windows 10 から。T28 の仕上げの縮小）
        private const ushort VT_UI2 = 18;                           // PROPVARIANT の型

        /// <summary>この形式を読むデコーダが無い（OS の拡張機能が入っていないなど）。</summary>
        public const int WINCODEC_ERR_COMPONENTNOTFOUND = unchecked((int)0x88982F50);

        /// <summary>この形式を読むコーデックが無い（AVIF で AV1 の拡張が無いときに、HEIF のデコーダが返す。0 段目で確認）。</summary>
        public const int MF_E_TOPO_CODEC_NOT_FOUND = unchecked((int)0xC00D5212);

        private static readonly Lazy<IWICImagingFactory> s_factory = new Lazy<IWICImagingFactory>(CreateFactory, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>共有の工場。最初に使う背景のスレッド（MTA）で作り、使い回す。UI のスレッドでは使わない。</summary>
        public static IWICImagingFactory Factory => s_factory.Value;

        /// <summary>WIC の工場を作る。どのスレッドから使ってもよい（WIC の工場はフリースレッド）。</summary>
        public static IWICImagingFactory CreateFactory()
        {
            Type type = Type.GetTypeFromCLSID(CLSID_WICImagingFactory2, true);
            return (IWICImagingFactory)Activator.CreateInstance(type);
        }

        /// <summary>COM のオブジェクトをすぐ解放する（大きな画像のネイティブのメモリを残さない）。null は何もしない。</summary>
        public static void Release(object comObject)
        {
            if (comObject != null && Marshal.IsComObject(comObject))
            {
                Marshal.ReleaseComObject(comObject);
            }
        }

        /// <summary>WIC の「長さを問い合わせてから読む」形の文字列を読む。</summary>
        public delegate void StringGetter(uint cch, StringBuilder buffer, out uint actual);

        public static string ReadString(StringGetter getter)
        {
            getter(0, null, out uint length);
            if (length == 0)
            {
                return "";
            }
            var buffer = new StringBuilder((int)length);
            getter(length, buffer, out _);
            return buffer.ToString();
        }

        /// <summary>
        /// WIC の画像（フレーム・プレビュー・変換・縮小のどれでも）の、IWICBitmapSource の生のポインタ。
        /// 変換や縮小の入力に渡す（型の違う口をまとめて受けるため）。使い終わったら Marshal.Release する。
        /// </summary>
        public static IntPtr SourcePointer(object source)
        {
            return Marshal.GetComInterfaceForObject(source, typeof(IWICBitmapSource));
        }

        /// <summary>source を 32bppPBGRA へ変換する変換器を作る。</summary>
        public static IWICFormatConverter ConvertToPbgra(IWICImagingFactory factory, object source)
        {
            IWICFormatConverter converter = factory.CreateFormatConverter();
            IntPtr pointer = SourcePointer(source);
            try
            {
                Guid format = GUID_WICPixelFormat32bppPBGRA;
                converter.Initialize(pointer, ref format, WICBitmapDitherTypeNone, IntPtr.Zero, 0, WICBitmapPaletteTypeCustom);
                return converter;
            }
            catch
            {
                Release(converter);
                throw;
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }

        /// <summary>source を width×height へ縮める縮小器を作る（mode は補間の方法。T28）。</summary>
        public static IWICBitmapScaler CreateScaler(IWICImagingFactory factory, object source, int width, int height, uint mode)
        {
            IWICBitmapScaler scaler = factory.CreateBitmapScaler();
            IntPtr pointer = SourcePointer(source);
            try
            {
                scaler.Initialize(pointer, (uint)width, (uint)height, mode);
                return scaler;
            }
            catch
            {
                Release(scaler);
                throw;
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }

        /// <summary>
        /// フレームのメタデータから、写真の向き（System.Photo.Orientation、1〜8）を読む。無い・読めないときは 1（F67 の D6）。
        /// </summary>
        public static int ReadOrientation(IWICBitmapFrameDecode frame)
        {
            if (frame.GetMetadataQueryReader(out IWICMetadataQueryReader reader) != 0 || reader == null)
            {
                return 1;
            }
            IntPtr value = Marshal.AllocHGlobal(24);   // PROPVARIANT（x64 で 24 バイト）
            try
            {
                for (int i = 0; i < 24; i++)
                {
                    Marshal.WriteByte(value, i, 0);
                }
                if (reader.GetMetadataByName("System.Photo.Orientation", value) != 0)
                {
                    return 1;
                }
                ushort type = (ushort)Marshal.ReadInt16(value);
                int orientation = type == VT_UI2 ? (ushort)Marshal.ReadInt16(value, 8) : 1;
                PropVariantClear(value);
                return orientation;
            }
            finally
            {
                Marshal.FreeHGlobal(value);
                Release(reader);
            }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(IntPtr value);
    }

    [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICImagingFactory
    {
        void _CreateDecoderFromFilename();
        IWICBitmapDecoder CreateDecoderFromStream([MarshalAs(UnmanagedType.Interface)] IWICStream stream, IntPtr vendor, uint options);
        void _CreateDecoderFromFileHandle();
        void _CreateComponentInfo();
        void _CreateDecoder();
        void _CreateEncoder();
        void _CreatePalette();
        IWICFormatConverter CreateFormatConverter();
        IWICBitmapScaler CreateBitmapScaler();
        void _CreateBitmapClipper();
        void _CreateBitmapFlipRotator();
        IWICStream CreateStream();
        void _CreateColorContext();
        void _CreateColorTransformer();
        void _CreateBitmap();
        void _CreateBitmapFromSource();
        void _CreateBitmapFromSourceRect();
        void _CreateBitmapFromMemory();
        void _CreateBitmapFromHBITMAP();
        void _CreateBitmapFromHICON();
        IEnumUnknown CreateComponentEnumerator(uint componentTypes, uint options);
    }

    [ComImport, Guid("00000100-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumUnknown
    {
        [PreserveSig]
        int Next(uint count, [MarshalAs(UnmanagedType.IUnknown)] out object element, out uint fetched);
        void _Skip();
        void _Reset();
        void _Clone();
    }

    /// <summary>IWICComponentInfo → IWICBitmapCodecInfo の並び（デコーダの名前と拡張子を読む）。</summary>
    [ComImport, Guid("E87A44C4-B76E-4c47-8B09-298EB12A2714"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapCodecInfo
    {
        // IWICComponentInfo
        void _GetComponentType();
        Guid GetCLSID();
        void _GetSigningStatus();
        void GetAuthor(uint cch, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder author, out uint actual);
        void _GetVendorGUID();
        void _GetVersion();
        void _GetSpecVersion();
        void GetFriendlyName(uint cch, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, out uint actual);
        // IWICBitmapCodecInfo
        void _GetContainerFormat();
        void _GetPixelFormats();
        void _GetColorManagementVersion();
        void _GetDeviceManufacturer();
        void _GetDeviceModels();
        void _GetMimeTypes();
        void GetFileExtensions(uint cch, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder extensions, out uint actual);
    }

    /// <summary>IStream の並び（11 個）のあとに IWICStream のメソッド。使うのは InitializeFromMemory だけ。</summary>
    [ComImport, Guid("135FF860-22B7-4DDF-B0F6-218F4F299A43"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICStream
    {
        void _Read();
        void _Write();
        void _Seek();
        void _SetSize();
        void _CopyTo();
        void _Commit();
        void _Revert();
        void _LockRegion();
        void _UnlockRegion();
        void _Stat();
        void _Clone();
        void _InitializeFromIStream();
        void _InitializeFromFilename();
        void InitializeFromMemory(IntPtr buffer, uint size);
    }

    [ComImport, Guid("9EDDE9E7-8DEE-47ea-99DF-E6FAF2ED44BF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapDecoder
    {
        void _QueryCapability();
        void Initialize([MarshalAs(UnmanagedType.Interface)] IWICStream stream, uint options);
        Guid GetContainerFormat();
        void _GetDecoderInfo();
        void _CopyPalette();
        void _GetMetadataQueryReader();
        [PreserveSig]
        int GetPreview([MarshalAs(UnmanagedType.Interface)] out IWICBitmapSource preview);   // 無ければ 0 以外（F67）
        void _GetColorContexts();
        void _GetThumbnail();
        uint GetFrameCount();
        IWICBitmapFrameDecode GetFrame(uint index);
    }

    /// <summary>IWICBitmapSource の並び（フレーム・変換の共通）。</summary>
    [ComImport, Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapSource
    {
        void GetSize(out uint width, out uint height);
        Guid GetPixelFormat();
        void GetResolution(out double dpiX, out double dpiY);
        void _CopyPalette();
        void CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
    }

    [ComImport, Guid("3B16811B-6A43-4ec9-A813-3D930C13B940"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapFrameDecode
    {
        // IWICBitmapSource
        void GetSize(out uint width, out uint height);
        Guid GetPixelFormat();
        void GetResolution(out double dpiX, out double dpiY);
        void _CopyPalette();
        void CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
        // IWICBitmapFrameDecode
        [PreserveSig]
        int GetMetadataQueryReader([MarshalAs(UnmanagedType.Interface)] out IWICMetadataQueryReader reader);   // 無ければ 0 以外（F67）
    }

    /// <summary>メタデータの読み取り（F67。向きを読む）。</summary>
    [ComImport, Guid("30989668-E1C9-4597-B395-458EEDB808DF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICMetadataQueryReader
    {
        void _GetContainerFormat();
        void _GetLocation();
        [PreserveSig]
        int GetMetadataByName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr value);
    }

    /// <summary>縮小（F67。RAW を現像するときに、持つ画像を小さくする）。</summary>
    [ComImport, Guid("00000302-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICBitmapScaler
    {
        // IWICBitmapSource
        void GetSize(out uint width, out uint height);
        Guid GetPixelFormat();
        void GetResolution(out double dpiX, out double dpiY);
        void _CopyPalette();
        void CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
        // IWICBitmapScaler
        void Initialize(IntPtr source, uint width, uint height, uint mode);
    }

    [ComImport, Guid("00000301-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWICFormatConverter
    {
        // IWICBitmapSource
        void GetSize(out uint width, out uint height);
        Guid GetPixelFormat();
        void GetResolution(out double dpiX, out double dpiY);
        void _CopyPalette();
        void CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
        // IWICFormatConverter
        void Initialize(IntPtr source, ref Guid destinationFormat,
            uint dither, IntPtr palette, double alphaThreshold, uint paletteTranslate);   // source は SourcePointer で渡す（F67）
    }
}
