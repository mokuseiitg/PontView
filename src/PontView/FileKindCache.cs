using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PontView
{
    /// <summary>
    /// 拡張子ごとのアイコン（システムのイメージリストの番号）と種類の名前を、シェルに 1 回だけ問い合わせて覚える（F38。一覧の後埋めの前の仮のアイコンにも使う、T13）。
    /// ファイルは開かない（属性だけで問い合わせる）ので、HDD・ネットワークでも待たない。UI スレッドで使う。
    /// </summary>
    public sealed class FileKindCache
    {
        private const uint FileAttributeDirectory = 0x10;
        private const uint FileAttributeNormal = 0x80;
        private const uint ShgfiSysIconIndex = 0x4000;
        private const uint ShgfiTypeName = 0x400;
        private const uint ShgfiSmallIcon = 0x1;
        private const uint ShgfiUseFileAttributes = 0x10;

        private readonly Dictionary<string, (int Icon, string TypeName)> _kinds = new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase);
        private (int Icon, string TypeName)? _folder;

        /// <summary>フォルダか、拡張子（".jpg" の形。無ければ ""）のアイコンと種類の名前。</summary>
        public (int Icon, string TypeName) Get(bool isFolder, string extension)
        {
            if (isFolder)
            {
                _folder ??= Query("folder", FileAttributeDirectory);
                return _folder.Value;
            }
            if (!_kinds.TryGetValue(extension, out var kind))
            {
                kind = Query("file" + extension, FileAttributeNormal);
                _kinds[extension] = kind;
            }
            return kind;
        }

        private static (int, string) Query(string name, uint attributes)
        {
            var info = new SHFILEINFOW();
            uint flags = ShgfiUseFileAttributes | ShgfiSysIconIndex | ShgfiSmallIcon | ShgfiTypeName;
            if (SHGetFileInfoW(name, attributes, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), flags) == IntPtr.Zero)
            {
                return (-1, "");
            }
            return (info.iIcon, info.szTypeName ?? "");
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFOW
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;   // API の構造体の大きさ（パスの長さの制限ではない）
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref SHFILEINFOW info, uint size, uint flags);
    }
}
