using System;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 本棚の名前を入れるダイアログ（F32）。空の名前と、validate が理由を返した名前（同じ名前の本棚がある、など）は受け付けない。
    /// </summary>
    public sealed class FormShelfName : Form
    {
        private readonly TextBox _nameBox;
        private readonly Label _errorLabel;
        private readonly Func<string, string> _validate;

        /// <summary>入力された名前（前後の空白を除いたもの）。</summary>
        public string ShelfName
        {
            get { return _nameBox.Text.Trim(); }
        }

        /// <param name="validate">名前を確かめ、受け付けないときは理由を、よければ null を返す。</param>
        /// <param name="prompt">入力欄の見出し（既定は本棚の名前。フォルダ・書庫の名前の変更でも使う。F49）。</param>
        /// <param name="selectWithoutExtension">初めに拡張子の前までを選ぶか（書庫の名前）。</param>
        public FormShelfName(string title, string initialName, Func<string, string> validate,
            string prompt = "本棚の名前(&N):", bool selectWithoutExtension = false)
        {
            _validate = validate;
            Text = title;
            Icon = AppIcon.Shared ?? Icon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(360, 120);

            var label = new Label { Text = prompt, AutoSize = true, Location = new Point(12, 14) };
            _nameBox = new TextBox { Text = initialName, Location = new Point(12, 34), Width = 336 };
            _errorLabel = new Label { AutoSize = true, Location = new Point(12, 60), ForeColor = Color.Firebrick };
            var ok = new Button { Text = "OK", Location = new Point(192, 84), Width = 75 };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Location = new Point(273, 84), Width = 75 };
            ok.Click += (s, e) => TryAccept();
            Controls.AddRange(new Control[] { label, _nameBox, _errorLabel, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += (s, e) =>
            {
                int dot = _nameBox.Text.LastIndexOf('.');
                _nameBox.Select(0, selectWithoutExtension && dot > 0 ? dot : _nameBox.Text.Length);
            };
        }

        private void TryAccept()
        {
            string name = ShelfName;
            string error = name.Length == 0 ? "名前を入れてください" : _validate?.Invoke(name);
            if (error != null)
            {
                _errorLabel.Text = error;
                _nameBox.Focus();
                _nameBox.SelectAll();
                return;
            }
            DialogResult = DialogResult.OK;
        }
    }
}
