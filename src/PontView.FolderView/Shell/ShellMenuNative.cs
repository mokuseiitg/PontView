using System;
using System.Runtime.InteropServices;

namespace PontView.FolderView
{
    /// <summary>
    /// シェルの右クリックメニュー（IContextMenu）の宣言（T16）。Vanara の ShellContextMenu は、作って捨てるのを繰り返すと落ちたので
    /// （2026-10-31、0xC0000005・0xC0000374）、今の本体（ExpTreeLib の WindowsContextMenu）と同じく、インターフェースを直接呼ぶ。
    /// </summary>
    internal static class ShellMenuNative
    {
        public const uint CmfNormal = 0x0;
        public const uint CmfExplore = 0x4;
        public const uint CmfCanRename = 0x10;
        public const uint CmfExtendedVerbs = 0x100;
        public const uint GcsVerbW = 0x4;
        public const uint CmicMaskUnicode = 0x4000;
        public const uint CmicMaskShiftDown = 0x10000000;
        public const uint CmicMaskControlDown = 0x40000000;
        public const uint CmicMaskPtInvoke = 0x20000000;
        public const uint TpmReturnCmd = 0x100;
        public const uint TpmRightButton = 0x2;
        public const int SwShowNormal = 1;
        public const uint FirstCommand = 1;
        public const uint LastCommand = 0x7FFF;

        public static readonly Guid IidContextMenu = new Guid("000214e4-0000-0000-c000-000000000046");

        [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IContextMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
        }

        [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IContextMenu2
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
            [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        }

        [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IContextMenu3
        {
            [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
            [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
            [PreserveSig] int GetCommandString(UIntPtr idCmd, uint type, IntPtr reserved, IntPtr name, uint cchMax);
            [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
            [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
        }

        /// <summary>コマンドの実行の情報（文字列は使わないので IntPtr のまま）。</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct CMINVOKECOMMANDINFOEX
        {
            public int cbSize;
            public uint fMask;
            public IntPtr hwnd;
            public IntPtr lpVerb;
            public IntPtr lpParameters;
            public IntPtr lpDirectory;
            public int nShow;
            public uint dwHotKey;
            public IntPtr hIcon;
            public IntPtr lpTitle;
            public IntPtr lpVerbW;
            public IntPtr lpParametersW;
            public IntPtr lpDirectoryW;
            public IntPtr lpTitleW;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll")]
        public static extern bool DestroyMenu(IntPtr hmenu);

        [DllImport("user32.dll")]
        public static extern int TrackPopupMenuEx(IntPtr hmenu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    }
}
