using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView.FolderView
{
    /// <summary>ListView の名前の編集の枠の文字を差し替える（表示名でなくファイル名を編集させるため）。</summary>
    internal static class LabelEditNative
    {
        private const int LvmGetEditControl = 0x1000 + 24;
        private const int EmSetSel = 0x00B1;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetWindowText(IntPtr hWnd, string text);

        private const int LvmEditLabelW = 0x1000 + 118;

        /// <summary>
        /// index の行の名前の編集を始める。仮想モードの行では ListViewItem.BeginEdit が効かないので、直接知らせる。
        /// ListView の LabelEdit は常に true にしておく（LVS_EDITLABELS が要る。切り替えると窓が作り直されることがある）。
        /// </summary>
        public static void BeginEdit(ListView listView, int index)
        {
            listView.Focus();
            SendMessage(listView.Handle, LvmEditLabelW, (IntPtr)index, IntPtr.Zero);
        }

        /// <summary>編集の枠の文字を text にし、拡張子の前まで（フォルダは全部）を選ぶ（エクスプローラと同じ）。</summary>
        public static void SetEditText(ListView listView, string text, bool selectWithoutExtension)
        {
            IntPtr edit = SendMessage(listView.Handle, LvmGetEditControl, IntPtr.Zero, IntPtr.Zero);
            if (edit == IntPtr.Zero)
            {
                return;
            }
            SetWindowText(edit, text);
            int end = text.Length;
            if (selectWithoutExtension)
            {
                int dot = text.LastIndexOf('.');
                end = dot > 0 ? dot : text.Length;
            }
            SendMessage(edit, EmSetSel, IntPtr.Zero, (IntPtr)end);
        }
    }
}
