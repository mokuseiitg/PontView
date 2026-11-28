using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PontView.Items;
using static PontView.FolderView.ShellMenuNative;

namespace PontView.FolderView
{
    /// <summary>右クリックメニューに足す、アプリ固有の項目。</summary>
    public sealed class ShellMenuExtraItem
    {
        public ShellMenuExtraItem(string text, Action click, bool atTop = true)
        {
            Text = text;
            Click = click;
            AtTop = atTop;
        }

        /// <summary>項目の文字（&amp; でアクセスキー）。"-" は区切り線。</summary>
        public string Text { get; }

        /// <summary>選ばれたときの処理。</summary>
        public Action Click { get; }

        /// <summary>シェルの項目より上（既定）か、下か。</summary>
        public bool AtTop { get; }

        public bool Enabled { get; set; } = true;
    }

    /// <summary>
    /// エクスプローラと同じ右クリックメニュー（シェルの IContextMenu）を出す（ExpTreeLib の WindowsContextMenu の代わり）。
    /// メニューの描画・入れ子（送る など）のメッセージは、出している間だけ持ち主の窓を見張って IContextMenu2/3 へ渡す。
    /// 「名前の変更」は、シェルに任せず呼んだ側（ツリー・一覧の F2 と同じ編集）で行う。
    /// </summary>
    public static class ShellMenuHost
    {
        /// <summary>
        /// items（同じフォルダの中の項目）のシェルのメニューを screen の位置に出し、選ばれたコマンドを実行する。
        /// 「名前の変更」が選ばれたら renameRequested を呼ぶ。メニューを出せなければ、理由を書いた InvalidOperationException。
        /// </summary>
        public static void Show(Control owner, IReadOnlyList<ViewItem> items, Point screen, Action renameRequested,
            IReadOnlyList<ShellMenuExtraItem> extras = null)
        {
            if (items == null || items.Count == 0)
            {
                return;
            }
            using (ShellUiObject ui = ShellUiObject.Create(items, IidContextMenu, owner.Handle))
            {
                var menu = (IContextMenu)ui.Object;
                IntPtr hmenu = CreatePopupMenu();
                var forwarder = new MenuMessageForwarder(ui.Object as IContextMenu2, ui.Object as IContextMenu3);
                try
                {
                    uint flags = CmfNormal | CmfExplore | CmfCanRename | (Control.ModifierKeys.HasFlag(Keys.Shift) ? CmfExtendedVerbs : 0);
                    int hr = menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, flags);
                    if (hr < 0)
                    {
                        throw new InvalidOperationException($"メニューを作れません（0x{hr:X8}）。");
                    }
                    InsertExtras(hmenu, extras);
                    forwarder.AssignHandle(owner.Handle);
                    int command = TrackPopupMenuEx(hmenu, TpmReturnCmd | TpmRightButton, screen.X, screen.Y, owner.Handle, IntPtr.Zero);
                    forwarder.ReleaseHandle();
                    if (command <= 0)
                    {
                        return;   // 取りやめ
                    }
                    if (command >= ExtraFirstCommand)
                    {
                        extras[command - ExtraFirstCommand].Click?.Invoke();   // アプリ固有の項目
                        return;
                    }
                    uint offset = (uint)command - FirstCommand;
                    if (string.Equals(GetVerb(menu, offset), "rename", StringComparison.OrdinalIgnoreCase))
                    {
                        renameRequested?.Invoke();
                        return;
                    }
                    Invoke(menu, offset, owner.Handle, screen);
                }
                finally
                {
                    if (forwarder.Handle != IntPtr.Zero)
                    {
                        forwarder.ReleaseHandle();
                    }
                    DestroyMenu(hmenu);
                }
            }
        }

        /// <summary>
        /// items（同じフォルダの中の項目）のシェルのコマンドを、メニューを出さずに動詞（"delete" など）で実行する。
        /// 確認の画面・ごみ箱へ移すかは、シェル（エクスプローラ）の設定どおり。実行できなければ、理由を書いた InvalidOperationException。
        /// </summary>
        public static void InvokeVerb(Control owner, IReadOnlyList<ViewItem> items, string verb)
        {
            if (items == null || items.Count == 0)
            {
                return;
            }
            using (ShellUiObject ui = ShellUiObject.Create(items, IidContextMenu, owner.Handle))
            {
                var menu = (IContextMenu)ui.Object;
                IntPtr hmenu = CreatePopupMenu();
                IntPtr ansi = Marshal.StringToHGlobalAnsi(verb);
                IntPtr unicode = Marshal.StringToHGlobalUni(verb);
                try
                {
                    menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, CmfNormal);   // 動詞で呼ぶ前にメニューを作らせないと、動かないハンドラーがある
                    var info = new CMINVOKECOMMANDINFOEX
                    {
                        cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                        fMask = CmicMaskUnicode,
                        hwnd = owner.Handle,
                        lpVerb = ansi,
                        lpVerbW = unicode,
                        nShow = SwShowNormal,
                    };
                    int hr = menu.InvokeCommand(ref info);
                    if (hr < 0 && hr != unchecked((int)0x800704C7))   // 利用者の取りやめ（ERROR_CANCELLED）は失敗にしない
                    {
                        throw new InvalidOperationException($"コマンド（{verb}）を実行できません（0x{hr:X8}）。");
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ansi);
                    Marshal.FreeHGlobal(unicode);
                    DestroyMenu(hmenu);
                }
            }
        }

        private const int ExtraFirstCommand = 0x8000;   // アプリ固有の項目の番号（シェルの範囲 1〜0x7FFF の外）

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool InsertMenu(IntPtr hmenu, uint position, uint flags, UIntPtr id, string text);

        [DllImport("user32.dll")]
        private static extern int GetMenuItemCount(IntPtr hmenu);

        /// <summary>アプリ固有の項目を、シェルの項目の上（区切り線で分ける）か下（区切り線のあと）に差し込む。</summary>
        private static void InsertExtras(IntPtr hmenu, IReadOnlyList<ShellMenuExtraItem> extras)
        {
            const uint MfByPosition = 0x400;
            const uint MfString = 0x0;
            const uint MfSeparator = 0x800;
            const uint MfGrayed = 0x1;
            if (extras == null || extras.Count == 0)
            {
                return;
            }
            uint top = 0;
            bool anyBottom = false;
            for (int i = 0; i < extras.Count; i++)
            {
                ShellMenuExtraItem x = extras[i];
                bool separator = x.Text == "-";
                uint flags = MfByPosition | (separator ? MfSeparator : MfString) | (x.Enabled ? 0 : MfGrayed);
                var id = (UIntPtr)(uint)(ExtraFirstCommand + i);
                if (x.AtTop)
                {
                    InsertMenu(hmenu, top++, flags, id, separator ? null : x.Text);
                    continue;
                }
                if (!anyBottom)
                {
                    InsertMenu(hmenu, (uint)GetMenuItemCount(hmenu), MfByPosition | MfSeparator, UIntPtr.Zero, null);
                    anyBottom = true;
                }
                InsertMenu(hmenu, (uint)GetMenuItemCount(hmenu), flags, id, separator ? null : x.Text);
            }
            if (top > 0)
            {
                InsertMenu(hmenu, top, MfByPosition | MfSeparator, UIntPtr.Zero, null);
            }
        }

        /// <summary>選ばれたコマンドの動詞（"rename" など）。動詞を持たないコマンドは null。選ばれた 1 つだけに聞く。</summary>
        private static string GetVerb(IContextMenu menu, uint offset)
        {
            const int Max = 256;
            IntPtr buffer = Marshal.AllocCoTaskMem(Max * 2);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                return menu.GetCommandString((UIntPtr)offset, GcsVerbW, IntPtr.Zero, buffer, Max) == 0 ? Marshal.PtrToStringUni(buffer) : null;
            }
            finally
            {
                Marshal.FreeCoTaskMem(buffer);
            }
        }

        private static void Invoke(IContextMenu menu, uint offset, IntPtr hwnd, Point screen)
        {
            uint mask = CmicMaskUnicode | CmicMaskPtInvoke
                | (Control.ModifierKeys.HasFlag(Keys.Shift) ? CmicMaskShiftDown : 0)
                | (Control.ModifierKeys.HasFlag(Keys.Control) ? CmicMaskControlDown : 0);
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = mask,
                hwnd = hwnd,
                lpVerb = (IntPtr)offset,    // 動詞の代わりに、メニューの中の番号（MAKEINTRESOURCE）
                lpVerbW = (IntPtr)offset,
                nShow = SwShowNormal,
                ptX = screen.X,
                ptY = screen.Y,
            };
            int hr = menu.InvokeCommand(ref info);
            if (hr < 0 && hr != unchecked((int)0x800704C7))   // 利用者の取りやめ（ERROR_CANCELLED）は失敗にしない
            {
                throw new InvalidOperationException($"メニューのコマンドを実行できません（0x{hr:X8}）。");
            }
        }

        /// <summary>メニューを出している間、持ち主の窓のメニューのメッセージを IContextMenu2/3 へ渡す（送る・新規作成などの入れ子・オーナー描画）。</summary>
        private sealed class MenuMessageForwarder : NativeWindow
        {
            private const int WmInitMenuPopup = 0x0117;
            private const int WmDrawItem = 0x002B;
            private const int WmMeasureItem = 0x002C;
            private const int WmMenuChar = 0x0120;

            private readonly IContextMenu2 _menu2;
            private readonly IContextMenu3 _menu3;

            public MenuMessageForwarder(IContextMenu2 menu2, IContextMenu3 menu3)
            {
                _menu2 = menu2;
                _menu3 = menu3;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmInitMenuPopup || m.Msg == WmDrawItem || m.Msg == WmMeasureItem || m.Msg == WmMenuChar)
                {
                    if (_menu3 != null && _menu3.HandleMenuMsg2((uint)m.Msg, m.WParam, m.LParam, out IntPtr result) == 0)
                    {
                        m.Result = result;
                        return;
                    }
                    if (_menu2 != null && m.Msg != WmMenuChar && _menu2.HandleMenuMsg((uint)m.Msg, m.WParam, m.LParam) == 0)
                    {
                        m.Result = m.Msg == WmInitMenuPopup ? IntPtr.Zero : (IntPtr)1;
                        return;
                    }
                }
                base.WndProc(ref m);
            }
        }
    }
}
