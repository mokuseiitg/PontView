using System;
using System.ComponentModel;
using System.Windows.Forms;

namespace PontView.FolderView
{
    /// <summary>
    /// システムのイメージリスト（共有）を付けた、仮想モードの ListView の土台（ツリーと一覧で共通）。
    /// エクスプローラのテーマで描き、二重バッファでちらつきを抑える。部品を破棄しても、システムのイメージリストは破棄しない。
    /// </summary>
    internal class ShellListView : ListView
    {
        private IntPtr _systemImageList;
        private readonly bool _explorerTheme;

        /// <param name="explorerTheme">エクスプローラのテーマで描くか（PontView の本体の一覧は、今までの見た目のため false。T22）。</param>
        public ShellListView(bool explorerTheme = true)
        {
            _explorerTheme = explorerTheme;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            VirtualMode = true;
            DoubleBuffered = true;
        }

        /// <summary>システムの小さいアイコンのイメージリスト（共有。破棄しない）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IntPtr SystemImageList
        {
            get => _systemImageList;
            set
            {
                _systemImageList = value;
                if (IsHandleCreated && value != IntPtr.Zero)
                {
                    ListViewNative.SetSmallImageList(Handle, value);
                }
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= ListViewNative.LvsShareImageLists;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_explorerTheme)
            {
                ListViewNative.UseExplorerTheme(Handle);
            }
            if (_systemImageList != IntPtr.Zero)
            {
                ListViewNative.SetSmallImageList(Handle, _systemImageList);
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct LVITEMSTATE
        {
            public int mask;
            public int iItem;
            public int iSubItem;
            public int state;
            public int stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref LVITEMSTATE lParam);

        /// <summary>全部の行を選ぶ。仮想モードで 1 行ずつ選ぶと件数に比例して遅いので、1 回の知らせで選ぶ（T13 と同じ）。</summary>
        public void SelectAllRows()
        {
            const int LvmSetItemState = 0x1000 + 43;
            const int LvisSelected = 0x2;
            var item = new LVITEMSTATE { state = LvisSelected, stateMask = LvisSelected };
            SendMessage(Handle, LvmSetItemState, (IntPtr)(-1), ref item);
        }

        /// <summary>いちばん上に見えている行の位置と、見えている行の数（目安）。</summary>
        public (int Top, int Count) VisibleRange()
        {
            if (VirtualListSize == 0)
            {
                return (0, 0);
            }
            int top = TopItem?.Index ?? 0;
            int rowHeight = Math.Max(1, GetItemRect(top).Height);
            return (top, Math.Min(VirtualListSize - top, ClientSize.Height / rowHeight + 2));
        }
    }
}
