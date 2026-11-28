using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 外部アプリの登録画面（F31）。一覧（10 件まで）と編集欄、プレースホルダの凡例（ダブルクリックでパラメータへ挿入）、
    /// 引数の分かれ方のプレビューを持つ。OK で、編集した一覧を <see cref="Apps"/> に確定する。
    /// </summary>
    public class FormExternalApps : Form
    {
        private readonly List<ExternalApp> _apps;
        private readonly string _samplePath;
        private bool _loading;   // 編集欄への読み込み中（変更イベントで、登録内容を書き換えない）

        private ListBox _list;
        private TextBox _name, _exe, _args, _work;
        private ComboBox _multi;
        private CheckBox _autoAppend;
        private ListView _legend;
        private ListBox _preview;
        private Label _message;
        private Button _add, _remove, _up, _down;

        /// <summary>確定した登録内容（OK で閉じたとき）。</summary>
        public List<ExternalApp> Apps
        {
            get { return _apps; }
        }

        /// <param name="apps">今の登録内容（コピーを編集する）</param>
        /// <param name="samplePath">凡例の例とプレビューに使うパス。無ければ例のパスを使う</param>
        public FormExternalApps(List<ExternalApp> apps, string samplePath)
        {
            _apps = new List<ExternalApp>();
            foreach (ExternalApp a in apps)
            {
                _apps.Add(a.Clone());
            }
            _samplePath = string.IsNullOrEmpty(samplePath) ? @"C:\Photos\旅行 2026\IMG 0001.JPG" : samplePath;

            BuildLayout();
            RefreshList(_apps.Count > 0 ? 0 : -1);
        }

        private void BuildLayout()
        {
            Text = "アプリケーションの登録";
            Icon = AppIcon.Shared ?? Icon;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(820, 668);

            _list = new ListBox { Location = new Point(12, 12), Size = new Size(210, 200) };
            _list.SelectedIndexChanged += (s, e) => LoadSelected();
            _add = MakeButton("追加(&N)", 12, 218, 50, (s, e) => AddApp());
            _remove = MakeButton("削除(&D)", 66, 218, 50, (s, e) => RemoveApp());
            _up = MakeButton("↑", 120, 218, 46, (s, e) => MoveApp(-1));
            _down = MakeButton("↓", 170, 218, 46, (s, e) => MoveApp(1));

            int x = 240, w = 568;
            AddLabel("名前(&M):", x, 14);
            _name = new TextBox { Location = new Point(x + 90, 10), Size = new Size(w - 90, 23) };
            AddLabel("実行ファイル(&E):", x, 46);
            _exe = new TextBox { Location = new Point(x + 90, 42), Size = new Size(w - 90 - 70, 23) };
            var browseExe = MakeButton("参照...", x + w - 64, 41, 64, (s, e) => BrowseExe());
            AddLabel("パラメータ(&P):", x, 78);
            _args = new TextBox { Location = new Point(x + 90, 74), Size = new Size(w - 90, 23) };
            AddLabel("作業フォルダ(&W):", x, 110);
            _work = new TextBox { Location = new Point(x + 90, 106), Size = new Size(w - 90 - 70, 23) };
            var browseWork = MakeButton("参照...", x + w - 64, 105, 64, (s, e) => BrowseWork());
            var workHint = new Label
            {
                Text = "空のときは、渡すファイルの親フォルダ",
                Location = new Point(x + 90, 132),
                AutoSize = true,
                ForeColor = SystemColors.GrayText
            };
            AddLabel("複数選択(&S):", x, 160);
            _multi = new ComboBox
            {
                Location = new Point(x + 90, 156),
                Size = new Size(260, 23),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _multi.Items.Add("1 件ずつ起動する（6 件以上は確認）");
            _multi.Items.Add("まとめて 1 回で起動する");
            _autoAppend = new CheckBox
            {
                Text = "パラメータにプレースホルダが無いとき、末尾に {path} を足す(&A)",
                Location = new Point(x + 90, 186),
                AutoSize = true
            };

            foreach (Control c in new Control[] { _list, _name, _exe, _args, _work, _multi, _autoAppend, workHint })
            {
                Controls.Add(c);
            }
            _name.TextChanged += (s, e) => OnFieldChanged();
            _exe.TextChanged += (s, e) => OnFieldChanged();
            _args.TextChanged += (s, e) => OnFieldChanged();
            _work.TextChanged += (s, e) => OnFieldChanged();
            _multi.SelectedIndexChanged += (s, e) => OnFieldChanged();
            _autoAppend.CheckedChanged += (s, e) => OnFieldChanged();

            // 凡例: ダブルクリックでパラメータの欄へ挿入する
            var legendLabel = new Label
            {
                Text = "パラメータに使える記号（凡例）。ダブルクリックで、パラメータの欄へ挿入します（{{ と }} は、波かっこそのもの）",
                Location = new Point(12, 252),
                AutoSize = true
            };
            _legend = new ListView
            {
                Location = new Point(12, 272),
                Size = new Size(796, 190),
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false
            };
            _legend.Columns.Add("記号", 90);
            _legend.Columns.Add("意味", 300);
            _legend.Columns.Add("例（サンプルのファイル）", 400);
            foreach (PlaceholderInfo p in ExternalAppLauncher.Placeholders)
            {
                string example = ExternalAppLauncher.BuildArguments("{" + p.Name + "}", false, new[] { _samplePath })[0];
                var item = new ListViewItem("{" + p.Name + "}") { Tag = p.Name };
                item.SubItems.Add(p.Meaning);
                item.SubItems.Add(example);
                _legend.Items.Add(item);
            }
            _legend.DoubleClick += (s, e) => InsertPlaceholder();

            var previewLabel = new Label
            {
                Text = "プレビュー（サンプルのファイルを渡したとき。「」の中が 1 つの引数）",
                Location = new Point(12, 472),
                AutoSize = true
            };
            _preview = new ListBox { Location = new Point(12, 492), Size = new Size(796, 120), HorizontalScrollbar = true };
            _message = new Label { Location = new Point(12, 622), Size = new Size(620, 36), ForeColor = Color.Firebrick };

            var ok = new Button { Text = "OK", Location = new Point(652, 630), Size = new Size(75, 26) };
            var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Location = new Point(733, 630), Size = new Size(75, 26) };
            ok.Click += (s, e) => OnOk();
            AcceptButton = ok;
            CancelButton = cancel;

            foreach (Control c in new Control[] { _add, _remove, _up, _down, browseExe, browseWork, legendLabel, _legend, previewLabel, _preview, _message, ok, cancel })
            {
                Controls.Add(c);
            }
        }

        private Button MakeButton(string text, int x, int y, int width, EventHandler click)
        {
            var b = new Button { Text = text, Location = new Point(x, y), Size = new Size(width, 24) };
            b.Click += click;
            return b;
        }

        private void AddLabel(string text, int x, int y)
        {
            Controls.Add(new Label { Text = text, Location = new Point(x, y), AutoSize = true });
        }

        private ExternalApp Selected
        {
            get { return _list.SelectedIndex >= 0 ? _apps[_list.SelectedIndex] : null; }
        }

        /// <summary>一覧を作り直し、index 番目を選ぶ。</summary>
        private void RefreshList(int index)
        {
            _loading = true;
            _list.Items.Clear();
            for (int i = 0; i < _apps.Count; i++)
            {
                _list.Items.Add($"{i + 1}  {_apps[i].Name}");
            }
            _loading = false;
            if (index >= 0 && index < _list.Items.Count)
            {
                _list.SelectedIndex = index;
            }
            else
            {
                LoadSelected();
            }
        }

        /// <summary>選んだ登録を、編集欄へ読み込む。</summary>
        private void LoadSelected()
        {
            ExternalApp app = Selected;
            _loading = true;
            bool has = app != null;
            foreach (Control c in new Control[] { _name, _exe, _args, _work, _multi, _autoAppend })
            {
                c.Enabled = has;
            }
            _name.Text = has ? app.Name : "";
            _exe.Text = has ? app.Executable : "";
            _args.Text = has ? app.Arguments : "";
            _work.Text = has ? app.WorkingDirectory : "";
            _multi.SelectedIndex = has ? (int)app.MultiMode : -1;
            _autoAppend.Checked = has && app.AutoAppendPath;
            _loading = false;
            _add.Enabled = _apps.Count < ExternalAppStore.MaxApps;
            _remove.Enabled = has;
            _up.Enabled = has && _list.SelectedIndex > 0;
            _down.Enabled = has && _list.SelectedIndex < _apps.Count - 1;
            UpdatePreview();
        }

        /// <summary>編集欄の変更を、選んでいる登録へ書き戻す。</summary>
        private void OnFieldChanged()
        {
            ExternalApp app = Selected;
            if (_loading || app == null)
            {
                return;
            }
            app.Name = _name.Text;
            app.Executable = _exe.Text;
            app.Arguments = _args.Text;
            app.WorkingDirectory = _work.Text;
            app.MultiMode = _multi.SelectedIndex == 1 ? MultiSelectMode.Batch : MultiSelectMode.OneByOne;
            app.AutoAppendPath = _autoAppend.Checked;
            int index = _list.SelectedIndex;
            _loading = true;
            _list.Items[index] = $"{index + 1}  {app.Name}";
            _loading = false;
            UpdatePreview();
        }

        /// <summary>引数の分かれ方を、1 引数ずつ見せる。誤りがあれば、メッセージに出す。</summary>
        private void UpdatePreview()
        {
            _preview.Items.Clear();
            _message.Text = "";
            ExternalApp app = Selected;
            if (app == null)
            {
                return;
            }
            string error = ExternalAppLauncher.Validate(app);
            _message.Text = error ?? "";
            if (ExternalAppLauncher.FindUnknownPlaceholder(app.Arguments) != null)
            {
                return;   // 不明なプレースホルダがあるときは、引数を作れない
            }
            _preview.Items.Add("実行ファイル: " + Environment.ExpandEnvironmentVariables(app.Executable));
            List<string> args = ExternalAppLauncher.BuildArguments(app.Arguments, app.AutoAppendPath, new[] { _samplePath });
            for (int i = 0; i < args.Count; i++)
            {
                _preview.Items.Add($"引数 {i + 1}: 「{args[i]}」");
            }
            if (args.Count == 0)
            {
                _preview.Items.Add("（引数なし）");
            }
        }

        /// <summary>凡例で選んだ記号を、パラメータの欄のキャレット位置へ挿入する。</summary>
        private void InsertPlaceholder()
        {
            if (_legend.SelectedItems.Count == 0 || !_args.Enabled)
            {
                return;
            }
            string text = (string)_legend.SelectedItems[0].Text;
            int pos = _args.SelectionStart;
            _args.Text = _args.Text.Remove(pos, _args.SelectionLength).Insert(pos, text);
            _args.SelectionStart = pos + text.Length;
            _args.Focus();
        }

        private void AddApp()
        {
            if (_apps.Count >= ExternalAppStore.MaxApps)
            {
                return;
            }
            _apps.Add(new ExternalApp { Name = "新しいアプリケーション" });
            RefreshList(_apps.Count - 1);
            _name.Focus();
            _name.SelectAll();
        }

        private void RemoveApp()
        {
            int index = _list.SelectedIndex;
            if (index < 0)
            {
                return;
            }
            _apps.RemoveAt(index);
            RefreshList(Math.Min(index, _apps.Count - 1));
        }

        private void MoveApp(int delta)
        {
            int index = _list.SelectedIndex;
            int target = index + delta;
            if (index < 0 || target < 0 || target >= _apps.Count)
            {
                return;
            }
            ExternalApp app = _apps[index];
            _apps.RemoveAt(index);
            _apps.Insert(target, app);
            RefreshList(target);
        }

        private void BrowseExe()
        {
            using (var dialog = new OpenFileDialog { Title = "実行ファイルを選択", Filter = "実行ファイル (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|すべてのファイル (*.*)|*.*" })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _exe.Text = dialog.FileName;
                    if (_name.Text.Length == 0 || _name.Text == "新しいアプリケーション")
                    {
                        _name.Text = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);
                    }
                }
            }
        }

        private void BrowseWork()
        {
            using (var dialog = new FolderBrowserDialog { Description = "作業フォルダを選択" })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _work.Text = dialog.SelectedPath;
                }
            }
        }

        /// <summary>OK: すべての登録を調べ、誤りがあれば、その登録を選んで閉じない。問題なければ確定して閉じる。</summary>
        private void OnOk()
        {
            for (int i = 0; i < _apps.Count; i++)
            {
                string error = ExternalAppLauncher.Validate(_apps[i]);
                if (error != null)
                {
                    _list.SelectedIndex = i;
                    _message.Text = error;
                    return;
                }
            }
            DialogResult = DialogResult.OK;
        }
    }
}
