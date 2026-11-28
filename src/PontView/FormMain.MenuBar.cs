using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// メニューバーの自動非表示（F29）。「メニューバーを表示」が OFF のとき、メニューバーを隠し、Alt キーで一時的に出す
    /// （昔のエクスプローラと同じ）。タイトルバーの右クリック（システムメニュー）からも、表示・非表示を切り替えられる。
    /// 隠していても、メニュー項目のショートカットキー（Ctrl+O など）は効く。
    /// </summary>
    public partial class FormMain
    {
        private const int WM_SYSCOMMAND = 0x0112;
        private const int WM_INITMENUPOPUP = 0x0117;
        private const int SysCommandMenuBar = 0x1000;   // システムメニューへ足す項目の番号（0xF000 未満、下位 4 ビットは 0）
        private const uint MF_STRING = 0x0000, MF_SEPARATOR = 0x0800, MF_BYCOMMAND = 0x0000, MF_CHECKED = 0x0008, MF_UNCHECKED = 0x0000;

        [DllImport("user32.dll")] private static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")] private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);
        [DllImport("user32.dll")] private static extern uint CheckMenuItem(IntPtr hMenu, uint uIDCheckItem, uint uCheck);

        private ToolStripMenuItem _menuBarItem;
        private bool _menuTemporarilyShown;   // Alt で一時的に出している
        private bool _altPressedAlone;        // Alt を押してから、ほかのキーを押していない

        /// <summary>
        /// 設定の反映、メニュー「表示」の項目、Alt での一時表示の登録。メニュー「表示」の作成（InitSortPaging）の後に呼ぶ。
        /// </summary>
        private void InitMenuBar()
        {
            _menuBarItem = new ToolStripMenuItem("メニューバーを表示(&M)") { CheckOnClick = true, Checked = AppSettings.Instance.ShowMenuBar };
            _menuBarItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.ShowMenuBar = _menuBarItem.Checked;
                _menuTemporarilyShown = false;
                ApplyMenuBar();
            };
            _viewMenu.DropDownItems.Add(new ToolStripSeparator());
            _viewMenu.DropDownItems.Add(_menuBarItem);

            // Alt を単独で押して離したとき（ほかのキーを押さずに）、一時的に出す。
            // 離した処理の途中でメニューバーが見える状態になっていれば、WinForms 標準のメニュー操作（先頭の項目を選択、矢印・Esc）が始まる
            KeyDown += (s, e) =>
            {
                // メニューバーが出ている間（一時表示）の Alt は、隠すための操作。出し直さない
                bool shownTemporarily = menuStrip1.Visible && (!AppSettings.Instance.ShowMenuBar || IsFullScreen);
                _altPressedAlone = e.KeyCode == Keys.Menu && !e.Control && !e.Shift && !shownTemporarily;
            };
            KeyUp += (s, e) =>
            {
                if (e.KeyCode == Keys.Menu && _altPressedAlone && (!AppSettings.Instance.ShowMenuBar || IsFullScreen) && !_menuTemporarilyShown)
                {
                    ShowTemporaryMenuBar();
                }
                _altPressedAlone = false;
            };

            // 一時表示を終える条件: メニューを終えた（項目の実行・Esc・外のクリック）、メニューバーが操作から外れた、ウィンドウが非アクティブになった
            menuStrip1.MenuDeactivate += (s, e) => EndTemporaryMenuBar();
            menuStrip1.Leave += (s, e) => EndTemporaryMenuBar();
            Deactivate += (s, e) => EndTemporaryMenuBar();

            ApplyMenuBar();
        }

        /// <summary>設定どおりに、メニューバーを出す・隠す。一時表示のあいだは出す。</summary>
        private void ApplyMenuBar()
        {
            menuStrip1.Visible = (AppSettings.Instance.ShowMenuBar && !IsFullScreen) || _menuTemporarilyShown;   // 全画面の間は隠す（F61）
        }

        private void ShowTemporaryMenuBar()
        {
            _menuTemporarilyShown = true;
            ApplyMenuBar();
        }

        /// <summary>一時表示を終えて、また隠す。</summary>
        private void EndTemporaryMenuBar()
        {
            if (!_menuTemporarilyShown)
            {
                return;
            }
            _menuTemporarilyShown = false;
            // メニューの項目を実行している最中に隠さないよう、処理が終わってから隠す
            BeginInvoke(new Action(ApplyMenuBar));
        }

        /// <summary>
        /// 隠しているときの、Alt+文字（メニューのアクセスキー）と、メニュー項目のショートカットキーの処理。
        /// </summary>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (HandleFullScreenKey(keyData))   // 全画面の Esc（FormMain.FullScreen.cs。F61）
            {
                return true;
            }
            if (menuStrip1 != null && !menuStrip1.Visible)
            {
                // Alt+文字: その項目を出して開く
                Keys key = keyData & Keys.KeyCode;
                if ((keyData & Keys.Alt) == Keys.Alt && (keyData & (Keys.Control | Keys.Shift)) == 0 && key >= Keys.A && key <= Keys.Z)
                {
                    ToolStripMenuItem top = menuStrip1.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => HasAccessKey(i.Text, (char)key));
                    if (top != null && top.Enabled)
                    {
                        ShowTemporaryMenuBar();
                        menuStrip1.Focus();
                        top.ShowDropDown();
                        return true;
                    }
                }

                // ショートカットキー: 隠していても、メニュー項目の ShortcutKeys を実行する
                if (keyData != Keys.None)
                {
                    ToolStripMenuItem item = FindShortcutItem(menuStrip1.Items, keyData);
                    if (item != null)
                    {
                        item.PerformClick();
                        return true;
                    }
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private static bool HasAccessKey(string text, char letter)
        {
            int index = text.IndexOf('&');
            return index >= 0 && index + 1 < text.Length && char.ToUpperInvariant(text[index + 1]) == char.ToUpperInvariant(letter);
        }

        private static ToolStripMenuItem FindShortcutItem(ToolStripItemCollection items, Keys keyData)
        {
            foreach (ToolStripItem item in items)
            {
                var menuItem = item as ToolStripMenuItem;
                if (menuItem == null)
                {
                    continue;
                }
                if (menuItem.ShortcutKeys == keyData && menuItem.Enabled && menuItem.DropDownItems.Count == 0)
                {
                    return menuItem;
                }
                ToolStripMenuItem found = FindShortcutItem(menuItem.DropDownItems, keyData);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        // ---- タイトルバーの右クリック（システムメニュー）----

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // システムメニューへ「メニューバーを表示」を足す（ウィンドウのハンドルを作り直したときも足し直す）
            IntPtr menu = GetSystemMenu(Handle, false);
            if (menu != IntPtr.Zero)
            {
                AppendMenu(menu, MF_SEPARATOR, UIntPtr.Zero, null);
                AppendMenu(menu, MF_STRING, (UIntPtr)SysCommandMenuBar, "メニューバーを表示(&B)");   // システムメニューの「移動(&M)」と衝突しない文字
            }
        }

        /// <summary>システムメニューの項目の実行と、チェックの更新。処理したときは true。</summary>
        private bool HandleMenuBarMessage(ref Message m)
        {
            if (m.Msg == WM_SYSCOMMAND && ((int)m.WParam & 0xFFF0) == SysCommandMenuBar)
            {
                if (_menuBarItem != null)
                {
                    _menuBarItem.Checked = !_menuBarItem.Checked;
                }
                return true;
            }
            if (m.Msg == WM_INITMENUPOPUP && _menuBarItem != null)
            {
                bool isSystemMenu = ((int)m.LParam >> 16) != 0;
                if (isSystemMenu)
                {
                    CheckMenuItem(m.WParam, SysCommandMenuBar, MF_BYCOMMAND | (_menuBarItem.Checked ? MF_CHECKED : MF_UNCHECKED));
                }
            }
            return false;
        }
    }
}
