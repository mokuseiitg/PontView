using System;
using System.Runtime.InteropServices;

namespace PontView.Items
{
    /// <summary>
    /// アイコンの問い合わせに使うシェルの宣言（SHGetFileInfo と解析名からの PIDL）。
    /// 構造体の文字列の長さは API の構造体の大きさで、パスの長さの制限ではない（パスは呼ぶ側の文字列のまま渡す）。
    /// </summary>
    internal static class ShellNative
    {
        public const uint FileAttributeDirectory = 0x10;
        public const uint FileAttributeNormal = 0x80;

        public const uint ShgfiIcon = 0x100;
        public const uint ShgfiDisplayName = 0x200;
        public const uint ShgfiTypeName = 0x400;
        public const uint ShgfiSysIconIndex = 0x4000;
        public const uint ShgfiLinkOverlay = 0x8000;
        public const uint ShgfiSmallIcon = 0x1;
        public const uint ShgfiOpenIcon = 0x2;
        public const uint ShgfiPidl = 0x8;
        public const uint ShgfiUseFileAttributes = 0x10;
        public const uint ShgfiOverlayIndex = 0x40;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFOW
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        public static readonly uint SizeOfInfo = (uint)Marshal.SizeOf<SHFILEINFOW>();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        public static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFOW info, uint size, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
        public static extern IntPtr SHGetFileInfo(IntPtr pidl, uint attributes, ref SHFILEINFOW info, uint size, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

        [DllImport("ole32.dll")]
        public static extern void CoTaskMemFree(IntPtr p);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }
}
