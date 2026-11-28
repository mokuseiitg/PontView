using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 検索のプリセットの整理の画面（F86 の D5）。名前の変更・削除・上へ・下へと、右クリックの「名前をコピー」。
    /// 写しの上で直し、OK のときだけ呼び出し側が <see cref="Result"/> を使う（キャンセルなら何も変わらない）。
    /// </summary>
    public sealed class FormSearchPresets : Form
    {
        private readonly List<SearchPreset> _presets;
        private readonly ListBox _list = new ListBox { SelectionMode = SelectionMode.MultiExtended, IntegralHeight = false, HorizontalScrollbar = true };
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();

        /// <summary>直したあとの並び（OK のとき）。</summary>
        public IReadOnlyList<SearchPreset> Result => _presets;

        public FormSearchPresets(IEnumerable<SearchPreset> presets)
        {
            _presets = presets.Select(p => p.Clone()).ToList();
            Text = "検索のプリセットの整理";
            Icon = AppIcon.Shared ?? Icon;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(420, 300);
            MinimumSize = new Size(320, 240);

            // 左に一覧、右に縦にボタン（下に OK・キャンセル）
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(4) };
            buttons.Controls.Add(MakeButton("名前の変更(&M)...", RenameSelected));
            buttons.Controls.Add(MakeButton("削除(&D)", DeleteSelected));
            buttons.Controls.Add(MakeButton("上へ(&U)", () => MoveSelected(-1)));
            buttons.Controls.Add(MakeButton("下へ(&W)", () => MoveSelected(+1)));
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 100, Margin = new Padding(3, 24, 3, 3) };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 100 };
            buttons.Controls.Add(ok);
            buttons.Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;

            _list.Dock = DockStyle.Fill;
            _list.AccessibleName = "検索のプリセット";
            _list.KeyDown += OnListKeyDown;
            _list.DoubleClick += (s, e) => RenameSelected();
            _list.MouseDown += OnListMouseDown;
            _list.ContextMenuStrip = _menu;
            _menu.Opening += (s, e) => BuildMenu(e);

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            body.Controls.Add(_list);
            Controls.Add(body);
            Controls.Add(buttons);
            FillList(new[] { 0 });
        }

        private static Button MakeButton(string text, Action action)
        {
            var button = new Button { Text = text, Width = 100 };
            button.Click += (s, e) => action();
            return button;
        }

        /// <summary>一覧を作り直し、selected の位置を選ぶ。</summary>
        private void FillList(IEnumerable<int> selected)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (SearchPreset preset in _presets)
            {
                _list.Items.Add(preset.Name);
            }
            foreach (int index in selected.Where(i => i >= 0 && i < _presets.Count))
            {
                _list.SetSelected(index, true);
            }
            _list.EndUpdate();
        }

        private List<int> SelectedIndices()
        {
            return _list.SelectedIndices.Cast<int>().OrderBy(i => i).ToList();
        }

        // ---- 右クリック・キー ----

        /// <summary>右クリックした行が選ばれていなければ、その行だけを選ぶ（エクスプローラと同じ）。</summary>
        private void OnListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }
            int index = _list.IndexFromPoint(e.Location);
            if (index >= 0 && !_list.GetSelected(index))
            {
                _list.ClearSelected();
                _list.SetSelected(index, true);
            }
        }

        /// <summary>右クリックのメニュー: 名前をコピー・名前の変更・削除（D5b）。</summary>
        private void BuildMenu(System.ComponentModel.CancelEventArgs e)
        {
            _menu.Items.Clear();
            int count = _list.SelectedIndices.Count;
            if (count == 0)
            {
                e.Cancel = true;
                return;
            }
            _menu.Items.Add(new ToolStripMenuItem("名前をコピー(&C)", null, (s, a) => CopyNames()) { ShortcutKeyDisplayString = "Ctrl+C" });
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("名前の変更(&M)...", null, (s, a) => RenameSelected()) { ShortcutKeyDisplayString = "F2", Enabled = count == 1 });
            _menu.Items.Add(new ToolStripMenuItem("削除(&D)", null, (s, a) => DeleteSelected()) { ShortcutKeyDisplayString = "Del" });
        }

        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.C)
            {
                CopyNames();
            }
            else if (e.KeyCode == Keys.F2)
            {
                RenameSelected();
            }
            else if (e.KeyCode == Keys.Delete)
            {
                DeleteSelected();
            }
            else
            {
                return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        // ---- 操作 ----

        /// <summary>選んだプリセットの名前をクリップボードへ写す（いくつかなら 1 行に 1 つ）。</summary>
        private void CopyNames()
        {
            List<int> indices = SelectedIndices();
            if (indices.Count == 0)
            {
                return;
            }
            try
            {
                Clipboard.SetText(string.Join("\r\n", indices.Select(i => _presets[i].Name)));
            }
            catch (ExternalException ex)
            {
                AppLog.Warn("FormSearchPresets", "クリップボードを使えません", ex);
                MessageBox.Show(this, $"クリップボードを使えません: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// 1 つ選んだプリセットの名前を変える。ほかのプリセットと同じ名前になるなら、置き換えてよいか聞き、
        /// はいなら、名前を変えたほうを残して（位置もそのまま）、もう一方を消す。いいえなら変えない（ユーザーの指定）。
        /// </summary>
        private void RenameSelected()
        {
            List<int> indices = SelectedIndices();
            if (indices.Count != 1)
            {
                return;
            }
            SearchPreset preset = _presets[indices[0]];
            string name;
            using (var dialog = new FormShelfName("プリセットの名前の変更", preset.Name, null, "プリセットの名前(&N):"))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                name = dialog.ShelfName;
            }
            SearchPreset other = _presets.Find(p => p != preset && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (other != null)
            {
                if (!FormMain.ConfirmReplacePreset(this, other.Name))
                {
                    return;
                }
                _presets.Remove(other);
            }
            preset.Name = name;
            FillList(new[] { _presets.IndexOf(preset) });
        }

        /// <summary>選んだプリセットを外す（キャンセルで元に戻るので、確認はしない）。</summary>
        private void DeleteSelected()
        {
            List<int> indices = SelectedIndices();
            if (indices.Count == 0)
            {
                return;
            }
            for (int i = indices.Count - 1; i >= 0; i--)
            {
                _presets.RemoveAt(indices[i]);
            }
            FillList(new[] { Math.Min(indices[0], _presets.Count - 1) });
        }

        /// <summary>選んだプリセットを 1 つ上（-1）・下（+1）へ。端に着いたものがあれば動かさない。</summary>
        private void MoveSelected(int direction)
        {
            List<int> indices = SelectedIndices();
            if (indices.Count == 0 || (direction < 0 && indices[0] == 0) || (direction > 0 && indices[indices.Count - 1] == _presets.Count - 1))
            {
                return;
            }
            // 動く向きの先にあるものから順に入れ替える（まとまって動く）
            IEnumerable<int> order = direction < 0 ? indices : Enumerable.Reverse(indices);
            foreach (int index in order)
            {
                (_presets[index], _presets[index + direction]) = (_presets[index + direction], _presets[index]);
            }
            FillList(indices.Select(i => i + direction));
        }
    }
}
