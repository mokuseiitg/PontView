using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 履歴の戻る・進むのキーとマウス（F48）。Backspace（設定で ON/OFF）、ブラウザ用のキー、マウスの戻る・進むボタン。
    /// 移動の処理は、無い場所を飛ばす GoHistoryStep（F88、FormMain.HistorySkip.cs）を使う。
    /// </summary>
    public partial class FormMain
    {
        private const string BackToolTip = "戻る (Alt+←)";
        private const string BackToolTipWithBackspace = "戻る (Alt+← / Backspace)";

        private XButtonFilter _xButtonFilter;

        /// <summary>キーとマウスのフィルタを付ける。InitToolbars（戻るボタンを作った後）から呼ぶ。</summary>
        private void InitHistoryInput()
        {
            KeyDown += OnHistoryKeyDown;

            // マウスのボタンは、メイン画面のどの部品の上でも効かせるため、アプリのメッセージのフィルタで受ける
            _xButtonFilter = new XButtonFilter(this);
            Application.AddMessageFilter(_xButtonFilter);
            FormClosed += (s, e) => Application.RemoveMessageFilter(_xButtonFilter);

            UpdateBackToolTip();
        }

        /// <summary>「戻る」のツールチップを、Backspace の設定に合わせる。読み上げ名（B33）は変えない。</summary>
        private void UpdateBackToolTip()
        {
            _backButton.ToolTipText = AppSettings.Instance.BackspaceGoesBack ? BackToolTipWithBackspace : BackToolTip;
        }

        private void OnHistoryKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyData)   // 修飾キー付きは一致しない（Ctrl+Backspace などは何もしない）
            {
                case Keys.Back:
                    // 文字の入力中（アドレスバー・名前の変更など）は、文字の削除のまま
                    if (!AppSettings.Instance.BackspaceGoesBack || IsTextInputFocused())
                    {
                        return;
                    }
                    e.Handled = true;
                    e.SuppressKeyPress = true;   // WM_CHAR を出さない（一覧のインクリメンタルサーチに渡さない）
                    GoHistoryStep(-1);
                    break;
                case Keys.BrowserBack:
                    e.Handled = true;
                    GoHistoryStep(-1);
                    break;
                case Keys.BrowserForward:
                    e.Handled = true;
                    GoHistoryStep(+1);
                    break;
            }
        }

        /// <summary>
        /// キーボードのフォーカスが文字の入力欄にあるか。名前の変更の欄は ListView の中の窓（WinForms の部品ではない）なので、
        /// 型ではなく窓のクラス名で見る（Edit・WindowsForms10.EDIT…・RICHEDIT…）。
        /// </summary>
        private static bool IsTextInputFocused()
        {
            IntPtr focus = GetFocus();
            if (focus == IntPtr.Zero)
            {
                return false;
            }
            var name = new StringBuilder(256);
            return GetClassNameW(focus, name, name.Capacity) > 0
                && name.ToString().IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// マウスの戻る（XButton1）・進む（XButton2）ボタン。離したときに動く（エクスプローラ・ブラウザと同じ）。
        /// メイン画面の窓へのものだけを扱い、押したときの分も部品へは渡さない（二重に動かないように）。
        /// </summary>
        private sealed class XButtonFilter : IMessageFilter
        {
            private const int WM_XBUTTONDOWN = 0x020B;
            private const int WM_XBUTTONUP = 0x020C;
            private const int WM_XBUTTONDBLCLK = 0x020D;
            private const int XBUTTON1 = 1;
            private const int XBUTTON2 = 2;

            private readonly FormMain _owner;

            public XButtonFilter(FormMain owner)
            {
                _owner = owner;
            }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_XBUTTONDOWN && m.Msg != WM_XBUTTONUP && m.Msg != WM_XBUTTONDBLCLK)
                {
                    return false;
                }
                // 設定画面・メニュー（別の窓）の上は扱わない。FromChildHandle は親をたどるので、動画の窓の上も本体の部品になる
                if (Control.FromChildHandle(m.HWnd)?.FindForm() != _owner)
                {
                    return false;
                }
                if (m.Msg == WM_XBUTTONUP)
                {
                    int button = (int)(((long)m.WParam >> 16) & 0xFFFF);   // HIWORD(wParam)
                    if (button == XBUTTON1)
                    {
                        _owner.GoHistoryStep(-1);
                    }
                    else if (button == XBUTTON2)
                    {
                        _owner.GoHistoryStep(+1);
                    }
                }
                return true;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetFocus();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hWnd, StringBuilder className, int maxCount);
    }
}
