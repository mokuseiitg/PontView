using System;
using System.Runtime.InteropServices;

namespace PontView.FolderView
{
    /// <summary>ListView にシステムのイメージリストを付けるための宣言と、テーマの設定。</summary>
    internal static class ListViewNative
    {
        public const int LvsShareImageLists = 0x40;   // 部品を破棄してもイメージリストを破棄しない（システムのイメージリストを共有するため）
        private const int LvmFirst = 0x1000;
        private const int LvmSetImageList = LvmFirst + 3;
        private const int LvsilSmall = 1;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string subAppName, string subIdList);

        /// <summary>小さいアイコンのイメージリストに、システムのイメージリストを付ける。</summary>
        public static void SetSmallImageList(IntPtr listView, IntPtr imageList)
        {
            SendMessage(listView, LvmSetImageList, (IntPtr)LvsilSmall, imageList);
        }

        /// <summary>エクスプローラと同じ見た目（選択・ホバーの色、展開の印）にする。</summary>
        public static void UseExplorerTheme(IntPtr hWnd)
        {
            SetWindowTheme(hWnd, "Explorer", null);
        }
    }
}
