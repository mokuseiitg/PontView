using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 設定画面（F13）。左に分類の一覧、右にその分類の項目を、説明つきで縦に並べる。
    /// 変えたらすぐ反映・すぐ保存し、ボタンは「閉じる」だけ。開いている間は本体を触れない（モーダル。要件 4.1 の A）。
    /// 項目の中身（値の読み書き）は知らず、SettingItem が渡す関数を呼ぶだけ。
    /// </summary>
    public sealed class FormSettings : Form
    {
        private const int Indent = 18;   // 説明・入力欄の字下げ

        private readonly IReadOnlyList<SettingsPage> _pages;
        private readonly ListBox _pageList = new ListBox
        {
            Dock = DockStyle.Left, Width = 150, IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = SystemColors.Control,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 28, AccessibleName = "設定の分類"
        };
        private readonly FlowLayoutPanel _pageHost = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12, 8, 12, 8)
        };
        private readonly Label _message = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        private readonly List<Label> _wrapLabels = new List<Label>();   // 窓の幅に合わせて折り返す説明
        private readonly List<Action> _commits = new List<Action>();    // 入力中の文字・数値を確定する処理（閉じるときにも呼ぶ）
        private readonly List<KeyValuePair<Control, SettingItem>> _enableds = new List<KeyValuePair<Control, SettingItem>>();   // 選べるかが変わる項目（F64）

        public FormSettings(IReadOnlyList<SettingsPage> pages)
        {
            _pages = pages;
            Text = "設定";
            Icon = AppIcon.Shared ?? Icon;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MinimumSize = new Size(640, 420);
            var st = AppSettings.Instance;
            Size = new Size(Math.Max(MinimumSize.Width, st.SettingsWindowWidth), Math.Max(MinimumSize.Height, st.SettingsWindowHeight));

            // 下端: 知らせ（保存の失敗など）と「閉じる」。Esc でも閉じる
            var close = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, Dock = DockStyle.Right, Width = 90 };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 36, Padding = new Padding(8, 6, 8, 6) };
            bottom.Controls.Add(_message);
            bottom.Controls.Add(close);
            CancelButton = close;

            Controls.Add(_pageHost);
            Controls.Add(new Label { Dock = DockStyle.Left, Width = 1, BackColor = SystemColors.ControlDark });   // 分類と項目の境目
            Controls.Add(_pageList);
            Controls.Add(bottom);

            _pageList.Items.AddRange(_pages.Select(p => (object)p.Name).ToArray());
            _pageList.SelectedIndexChanged += (s, e) => ShowPage(_pages[Math.Max(0, _pageList.SelectedIndex)]);
            _pageList.DrawItem += DrawPageName;
            _pageHost.Resize += (s, e) => FitWrapLabels();
            int last = _pages.ToList().FindIndex(p => p.Name == st.SettingsLastPage);
            _pageList.SelectedIndex = Math.Max(0, last);

            FormClosing += (s, e) =>
            {
                CommitAll();
                st.SettingsWindowWidth = Width;
                st.SettingsWindowHeight = Height;
                st.SettingsLastPage = _pages[Math.Max(0, _pageList.SelectedIndex)].Name;
                Save();
            };
        }

        /// <summary>分類の一覧の 1 行を、余白を取って描く（選んでいる行は強調）。</summary>
        private void DrawPageName(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0)
            {
                return;
            }
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(selected ? SystemColors.Highlight : _pageList.BackColor))
            {
                e.Graphics.FillRectangle(back, e.Bounds);
            }
            var text = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, _pages[e.Index].Name, Font, text, selected ? SystemColors.HighlightText : SystemColors.ControlText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            e.DrawFocusRectangle();
        }

        /// <summary>分類の項目を作り直して並べる。</summary>
        private void ShowPage(SettingsPage page)
        {
            CommitAll();
            _pageHost.SuspendLayout();
            foreach (Control old in _pageHost.Controls.Cast<Control>().ToList())
            {
                old.Dispose();
            }
            _pageHost.Controls.Clear();
            _wrapLabels.Clear();
            _commits.Clear();
            _enableds.Clear();
            _message.Text = "";

            _pageHost.Controls.Add(new Label { Text = page.Name, AutoSize = true, Font = new Font(Font.FontFamily, Font.Size * 1.4f), Margin = new Padding(0, 0, 0, 10) });
            foreach (SettingItem item in page.Items)
            {
                _pageHost.Controls.Add(BuildItem(item));
            }
            _pageHost.ResumeLayout();
            FitWrapLabels();
            UpdateEnableds();
        }

        /// <summary>選べるかが変わる項目を、今の値に合わせて灰色にする・戻す（F64）。</summary>
        private void UpdateEnableds()
        {
            foreach (KeyValuePair<Control, SettingItem> pair in _enableds)
            {
                pair.Key.Enabled = pair.Value.Enabled();
            }
        }

        /// <summary>1 項目の部品（入力の部品・説明・赤字の知らせ）を縦に並べたまとまりを作る。</summary>
        private Control BuildItem(SettingItem item)
        {
            var box = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = new Padding(0, 0, 0, 14) };
            var error = new Label { AutoSize = true, ForeColor = Color.Firebrick, Visible = false, Margin = new Padding(Indent, 2, 0, 0) };
            switch (item)
            {
                case CheckSetting check: box.Controls.Add(BuildCheck(check)); break;
                case ChoiceSetting choice: BuildChoice(box, choice); break;
                case NumberSetting number: box.Controls.Add(BuildNumber(number, error)); break;
                case TextSetting text: box.Controls.Add(BuildText(text, error)); break;
                case ActionSetting action: BuildAction(box, action); break;
                case ColorSetting color: box.Controls.Add(BuildColor(color)); break;
            }
            if (item.Enabled != null)
            {
                _enableds.Add(new KeyValuePair<Control, SettingItem>(box, item));
            }
            if (!string.IsNullOrEmpty(item.Description))
            {
                var description = new Label { Text = item.Description, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(Indent, 2, 0, 0) };
                _wrapLabels.Add(description);
                box.Controls.Add(description);
            }
            box.Controls.Add(error);
            _wrapLabels.Add(error);
            return box;
        }

        private Control BuildCheck(CheckSetting item)
        {
            var check = new CheckBox { Text = item.Title, AutoSize = true, Checked = item.Get(), AccessibleDescription = item.Description };
            check.CheckedChanged += (s, e) => Apply(() => item.Set(check.Checked));
            return check;
        }

        private void BuildChoice(FlowLayoutPanel box, ChoiceSetting item)
        {
            box.Controls.Add(new Label { Text = item.Title, AutoSize = true });
            var group = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Margin = new Padding(Indent, 2, 0, 0), AccessibleName = item.Title };
            int current = item.Get();
            for (int i = 0; i < item.Choices.Length; i++)
            {
                int index = i;
                var radio = new RadioButton { Text = item.Choices[i], AutoSize = true, Checked = i == current, AccessibleDescription = item.Description };
                radio.CheckedChanged += (s, e) =>
                {
                    if (radio.Checked)
                    {
                        Apply(() => item.Set(index));
                    }
                };
                group.Controls.Add(radio);
            }
            box.Controls.Add(group);
        }

        private Control BuildNumber(NumberSetting item, Label error)
        {
            var row = Row(item.Title);
            var input = new TextBox { Text = item.Get().ToString(), Width = 80, TextAlign = HorizontalAlignment.Right, AccessibleName = item.Title, AccessibleDescription = item.Description };
            row.Controls.Add(input);
            row.Controls.Add(new Label { Text = $"{item.Unit}（{item.Min}〜{item.Max}）", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
            Action commit = () =>
            {
                if (!int.TryParse(input.Text.Trim(), out int value) || value < item.Min || value > item.Max)
                {
                    ShowError(error, $"{item.Min}〜{item.Max} の整数で入力してください。保存していません。");
                    return;
                }
                ShowError(error, null);
                if (value != item.Get())
                {
                    Apply(() => item.Set(value));
                }
            };
            HookCommit(input, commit);
            return row;
        }

        private Control BuildText(TextSetting item, Label error)
        {
            var row = Row(item.Title);
            var input = new TextBox { Text = item.Get(), Width = 360, AccessibleName = item.Title, AccessibleDescription = item.Description };
            row.Controls.Add(input);
            Action commit = () =>
            {
                if (input.Text == item.Get())
                {
                    ShowError(error, null);
                    return;
                }
                string reason = null;
                Apply(() => reason = item.Set(input.Text));
                ShowError(error, reason == null ? null : reason + "。保存していません。");
                if (reason == null)
                {
                    input.Text = item.Get();   // そろえた形（小文字・重複なし）で出し直す
                }
            };
            HookCommit(input, commit);
            if (item.Default != null)
            {
                var reset = new Button { Text = "既定に戻す", AutoSize = true, AccessibleName = $"{item.Title}を既定に戻す" };
                reset.Click += (s, e) =>
                {
                    if (MessageBox.Show(this, $"{item.Title}を既定（{item.Default}）に戻しますか？", "既定に戻す", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        input.Text = item.Default;
                        commit();
                    }
                };
                row.Controls.Add(reset);
            }
            return row;
        }

        private void BuildAction(FlowLayoutPanel box, ActionSetting item)
        {
            box.Controls.Add(new Label { Text = item.Title, AutoSize = true });
            var status = new Label { Text = item.Status(), AutoSize = true, Margin = new Padding(Indent, 2, 0, 0) };
            _wrapLabels.Add(status);
            box.Controls.Add(status);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(Indent - 3, 2, 0, 0) };
            foreach (KeyValuePair<string, Action> button in item.Buttons)
            {
                var b = new Button { Text = button.Key, AutoSize = true };
                b.Click += (s, e) =>
                {
                    button.Value();
                    status.Text = item.Status();
                };
                row.Controls.Add(b);
            }
            box.Controls.Add(row);
        }

        /// <summary>色の項目（F64）。今の色の見本と「#RRGGBB」、「変更...」で Windows の色の選択のダイアログを出す。</summary>
        private Control BuildColor(ColorSetting item)
        {
            var row = Row(item.Title);
            var swatch = new Panel { Width = 40, Height = 20, BorderStyle = BorderStyle.FixedSingle, BackColor = item.Get(), Margin = new Padding(0, 3, 6, 0) };
            var hex = new Label { Text = CheckerColors.ToHex(item.Get()), AutoSize = true, Margin = new Padding(0, 6, 6, 0) };
            var change = new Button { Text = "変更...", AutoSize = true, AccessibleName = $"{item.Title}を変更", AccessibleDescription = item.Description };
            change.Click += (s, e) =>
            {
                using var dialog = new ColorDialog { Color = item.Get(), FullOpen = true, AnyColor = true };
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                Apply(() => item.Set(dialog.Color));
                swatch.BackColor = item.Get();
                hex.Text = CheckerColors.ToHex(item.Get());
            };
            row.Controls.Add(swatch);
            row.Controls.Add(hex);
            row.Controls.Add(change);
            return row;
        }

        /// <summary>名前のラベルを先頭に置いた横並び（入力欄を続けて足す）。</summary>
        private static FlowLayoutPanel Row(string title)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            return row;
        }

        /// <summary>入力欄から離れたとき・Enter で確定する。</summary>
        private void HookCommit(TextBox input, Action commit)
        {
            input.Leave += (s, e) => commit();
            input.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;   // 警告音を鳴らさない
                    commit();
                }
            };
            _commits.Add(commit);
        }

        private void CommitAll()
        {
            foreach (Action commit in _commits.ToList())
            {
                commit();
            }
        }

        private void ShowError(Label error, string text)
        {
            error.Text = text ?? "";
            error.Visible = text != null;
        }

        /// <summary>設定を変えて（本体への反映は item の Set が行う）、すぐ保存する。</summary>
        private void Apply(Action set)
        {
            set();
            Save();
            UpdateEnableds();   // ほかの項目の選べるかが変わることがある（F64）
        }

        private void Save()
        {
            bool saved = AppSettings.SaveFile();
            _message.ForeColor = saved ? SystemColors.ControlText : Color.Firebrick;
            _message.Text = saved ? "" : $"設定を保存できません（{AppSettings.Instance.SettingFilePath}）。読み取り専用か、ほかのプログラムが使っていないか確かめてください。";
        }

        /// <summary>説明のラベルを、窓の幅で折り返す。</summary>
        private void FitWrapLabels()
        {
            int width = Math.Max(200, _pageHost.ClientSize.Width - _pageHost.Padding.Horizontal - Indent - SystemInformation.VerticalScrollBarWidth);
            foreach (Label label in _wrapLabels)
            {
                label.MaximumSize = new Size(width, 0);
            }
        }
    }
}
