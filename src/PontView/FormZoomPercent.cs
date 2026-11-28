using System;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 「倍率を指定」の入力（F61 の D1）。1〜800% の整数を受け付ける小さなダイアログ。
    /// </summary>
    internal sealed class FormZoomPercent : Form
    {
        private readonly NumericUpDown _number;

        /// <summary>入力した倍率（%）。</summary>
        public int Percent => (int)_number.Value;

        public FormZoomPercent(int current)
        {
            Text = "倍率を指定";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            // 「倍率: [   ] %」と、OK・キャンセル
            _number = new NumericUpDown { Minimum = 1, Maximum = 800, Value = Math.Clamp(current, 1, 800), Width = 80, TextAlign = HorizontalAlignment.Right };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true };
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Top };
            row.Controls.Add(new Label { Text = "倍率（1〜800）:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 4, 0) });
            row.Controls.Add(_number);
            row.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Top, Margin = new Padding(0, 12, 0, 0) };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
            table.Controls.Add(row);
            table.Controls.Add(buttons);
            Controls.Add(table);
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += (s, e) => { _number.Select(); _number.Select(0, _number.Text.Length); };
        }
    }
}
