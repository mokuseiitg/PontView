using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// アドレスバーへのパス入力（F10）。Enter または「移動」ボタンで、入力したフォルダへ移動する。
    /// 失敗したときは、ステータスバーに理由を表示する。
    /// </summary>
    public partial class FormMain
    {
        private bool _addressJustFocused;   // フォーカスを受けた直後（クリックでキャレットが置かれる前）

        /// <summary>
        /// アドレスバーの Enter キーとフォーカス時の全選択を登録する。InitSortPaging の後（ステータス表示の作成後）に呼ぶ。
        /// </summary>
        private void InitAddressBar()
        {
            toolStripTextBoxPath.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;   // 警告音を出さない
                    NavigateToAddress();
                }
            };

            // コピーしたファイル・フォルダ（エクスプローラの Ctrl+C）を、Ctrl+V・Shift+Insert でパスとして貼り付ける（F22）
            toolStripTextBoxPath.KeyDown += (s, e) =>
            {
                bool paste = (e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert);
                if (paste && TryPasteFilePath())
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            // フォーカスを受けたら全文を選択する（貼り付け・上書きしやすくする）。
            // Tab などのキー操作では、イベント処理の後に選択する。クリックでは、マウスのボタンを離したときに
            // キャレットが置かれて選択が解除されるので、その直後にもう一度選択する
            toolStripTextBoxPath.Enter += (s, e) =>
            {
                _addressJustFocused = true;
                BeginInvoke(new Action(() => toolStripTextBoxPath.SelectAll()));
            };
            toolStripTextBoxPath.TextBox.MouseUp += (s, e) =>
            {
                if (_addressJustFocused && toolStripTextBoxPath.SelectionLength == 0)
                {
                    toolStripTextBoxPath.SelectAll();
                }
                _addressJustFocused = false;
            };
            toolStripTextBoxPath.Leave += (s, e) => _addressJustFocused = false;
        }

        /// <summary>
        /// アドレスバーのパスへ移動する。移動できなかったときは、ステータスバーに理由を出す。
        /// </summary>
        private void NavigateToAddress()
        {
            string path = NormalizeAddress(toolStripTextBoxPath.Text);
            if (path.Length == 0)
            {
                return;
            }

            // 移動の前に前のメッセージを消す（移動先で書庫を開けなかったときの表示は、移動の中で出る）
            _statusLabel.Text = "";
            SwitchToFolderViewForOpen();   // 本棚表示なら、フォルダ表示へ切り替える（Leeyes と同じ。F32）
            if (File.Exists(path))
            {
                OpenDroppedPath(path);   // ファイル（書庫・画像）は、ドロップと同じ処理で開く（F22）
                return;
            }
            if (!NavigateToPath(path))
            {
                _statusLabel.Text = $"移動できません: {path}（存在しないか、フォルダではありません）";
                AppLog.Warn("FormMain.AddressBar", $"移動できない（存在しないか、フォルダではない）: {path}");
            }
        }

        /// <summary>
        /// クリップボードにファイル・フォルダのコピーがあれば、その最初のパスをアドレスバーへ入れる（F22）。入れたときは true。
        /// 文字列のとき（false）は、テキストボックスの標準の貼り付けにする。
        /// </summary>
        private bool TryPasteFilePath()
        {
            try
            {
                if (!Clipboard.ContainsFileDropList())
                {
                    return false;
                }
                string first = Clipboard.GetFileDropList().Cast<string>().FirstOrDefault();
                if (string.IsNullOrEmpty(first))
                {
                    return false;
                }
                toolStripTextBoxPath.Text = first;
                toolStripTextBoxPath.SelectAll();
                _statusLabel.Text = "貼り付けたパスで、Enter を押すと移動します";
                return true;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return false;   // 他のアプリがクリップボードを使用中
            }
        }

        /// <summary>
        /// アドレスバーにフォーカスを移し、全文を選択する（起動時に復元しなかったとき、F24）。
        /// アドレスバーを隠しているときは移さない（今のフォーカスのまま。F58）。
        /// </summary>
        private void FocusAddressBar()
        {
            if (!AppSettings.Instance.ShowAddressBar)
            {
                return;
            }
            toolStripTextBoxPath.Focus();
            toolStripTextBoxPath.SelectAll();
        }

        /// <summary>
        /// 入力されたパスの前後の空白と引用符を取り除く。エクスプローラの「パスのコピー」は引用符付きで貼り付けられる。
        /// </summary>
        private static string NormalizeAddress(string text)
        {
            return (text ?? "").Trim().Trim('"').Trim();
        }
    }
}
