using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView.FolderView
{
    /// <summary>
    /// 一覧の列見出しに、並べ替えの印（▲▼）を付ける（ExpTreeLib の ListViewSortGlyph の代わり）。
    /// 見出しのコントロールの書式（HDF_SORTUP・HDF_SORTDOWN）を書き換える。
    /// </summary>
    public static class SortGlyph
    {
        private const int LvmGetHeader = 0x1000 + 31;
        private const int HdmGetItemW = 0x1200 + 11;
        private const int HdmSetItemW = 0x1200 + 12;
        private const int HdiFormat = 0x4;
        private const int HdfSortDown = 0x200;
        private const int HdfSortUp = 0x400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct HDITEMW
        {
            public int mask;
            public int cxy;
            public IntPtr pszText;
            public IntPtr hbm;
            public int cchTextMax;
            public int fmt;
            public IntPtr lParam;
            public int iImage;
            public int iOrder;
            public uint type;
            public IntPtr pvFilter;
            public uint state;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref HDITEMW lParam);

        /// <summary>column の列に印を付け、ほかの列の印を消す。order が None なら全部消す。</summary>
        public static void Set(ListView listView, int column, SortOrder order)
        {
            if (!listView.IsHandleCreated)
            {
                return;
            }
            IntPtr header = SendMessage(listView.Handle, LvmGetHeader, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < listView.Columns.Count; i++)
            {
                var item = new HDITEMW { mask = HdiFormat };
                SendMessage(header, HdmGetItemW, (IntPtr)i, ref item);
                item.fmt &= ~(HdfSortUp | HdfSortDown);
                if (i == column && order != SortOrder.None)
                {
                    item.fmt |= order == SortOrder.Ascending ? HdfSortUp : HdfSortDown;
                }
                SendMessage(header, HdmSetItemW, (IntPtr)i, ref item);
            }
        }
    }
}
