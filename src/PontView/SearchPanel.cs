using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 検索ペイン（F38）。左ペインのツリーの場所に、フォルダ表示・本棚表示と重ねて置く。
    /// 検索欄・検索場所・対象・オプション・状態の行・書き方の説明を持ち、検索の実行と結果の表示は FormMain（FormMain.Search.cs）が行う。
    /// </summary>
    public sealed class SearchPanel : UserControl
    {
        private const string SyntaxUrl = "https://www.voidtools.com/support/everything/searching/";

        // 打ち込める ComboBox。▼ で前に使った検索の文字を選べる（F80）
        private readonly ComboBox _queryBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, MaxDropDownItems = HistoryData.DefaultSearchTextLimit };
        private readonly Button _searchButton = new Button { Text = "検索", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        private readonly Button _presetButton = new Button { Text = "プリセット ▾", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AccessibleName = "プリセット" };   // F86
        private readonly RadioButton _allRadio = new RadioButton { Text = "すべて", AutoSize = true, Checked = true };
        private readonly RadioButton _underRadio = new RadioButton { Text = "この場所の下:", AutoSize = true };
        private readonly TextBox _locationBox = new TextBox();
        private readonly CheckBox _picturesCheck = new CheckBox { Text = "画像・動画", AutoSize = true, Checked = true };
        private readonly CheckBox _archivesCheck = new CheckBox { Text = "書庫", AutoSize = true, Checked = true };
        private readonly CheckBox _foldersCheck = new CheckBox { Text = "フォルダ", AutoSize = true, Checked = true };
        private readonly CheckBox _caseCheck = new CheckBox { Text = "大文字と小文字を区別する", AutoSize = true };
        private readonly CheckBox _wordCheck = new CheckBox { Text = "単語単位で探す", AutoSize = true };
        private readonly CheckBox _pathCheck = new CheckBox { Text = "フォルダ名も含めたパスで探す", AutoSize = true };
        private readonly CheckBox _regexCheck = new CheckBox { Text = "正規表現", AutoSize = true };
        private readonly CheckBox _diacriticsCheck = new CheckBox { Text = "濁点・アクセントを区別する", AutoSize = true };
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Timer _idleTimer = new Timer { Interval = 400 };   // 入力が止まってから自動で検索するまでの待ち（11 章）
        private readonly Label _statusLabel = new Label { AutoSize = true, Padding = new Padding(0, 4, 0, 4) };
        private readonly Button _startButton = new Button { Text = "Everything を起動", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false };
        private readonly LinkLabel _help = MakeHelp();

        /// <summary>検索を頼まれた（Enter・「検索」ボタン）。</summary>
        public event EventHandler SearchRequested;

        /// <summary>「Everything を起動」が押された。</summary>
        public event EventHandler StartEverythingRequested;

        /// <summary>検索欄で ↓ が押された（結果の一覧へ移る）。</summary>
        public event EventHandler MoveToResultsRequested;

        /// <summary>検索場所・対象・オプションが変わった（設定へ覚え、自動検索なら検索し直す）。</summary>
        public event EventHandler OptionsChanged;

        /// <summary>検索欄の入力が 0.4 秒止まった（自動検索のきっかけ。検索するかは受け手が決める）。</summary>
        public event EventHandler QueryIdle;

        /// <summary>「プリセット ▾」が押された（F86。メニューは FormMain が出す）。</summary>
        public event EventHandler PresetRequested;

        public SearchPanel()
        {
            Name = "SearchPanel";   // UI Automation の AutomationId
            Dock = DockStyle.Fill;
            AutoScroll = true;
            BackColor = SystemColors.Window;

            // 上から順に、1 列の表へ積む（行の高さは中身に合わせ、幅はペインに合わせる）
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Padding = new Padding(4)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.Controls.Add(MakeQueryRow());
            table.Controls.Add(MakeFlow(_presetButton));   // 検索欄のすぐ下（F86 の D2）
            table.Controls.Add(MakeFlow(_statusLabel, _startButton));   // 件数・知らせは検索欄のすぐ下（ペインが低くてスクロールしても見える位置）
            table.Controls.Add(MakeGroup("検索場所", MakeLocationRows()));
            table.Controls.Add(MakeGroup("対象", MakeFlow(_picturesCheck, _archivesCheck, _foldersCheck)));
            // オプションは縦に並べる（横に並べて折り返すと、枠の高さが 1 行ぶんのままで、折り返した分が隠れる）
            var options = MakeFlow(_caseCheck, _wordCheck, _pathCheck, _regexCheck, _diacriticsCheck);
            options.FlowDirection = FlowDirection.TopDown;
            options.WrapContents = false;
            table.Controls.Add(MakeGroup("オプション", options));
            table.Controls.Add(_help);
            Controls.Add(table);

            _queryBox.KeyDown += OnQueryKeyDown;
            _searchButton.Click += (s, e) =>
            {
                _idleTimer.Stop();
                SearchRequested?.Invoke(this, EventArgs.Empty);
            };
            _startButton.Click += (s, e) => StartEverythingRequested?.Invoke(this, EventArgs.Empty);
            _presetButton.Click += (s, e) => PresetRequested?.Invoke(this, EventArgs.Empty);
            _underRadio.CheckedChanged += (s, e) =>
            {
                _locationBox.Enabled = _underRadio.Checked;
                OptionsChanged?.Invoke(this, EventArgs.Empty);
            };
            foreach (CheckBox check in new[] { _picturesCheck, _archivesCheck, _foldersCheck, _caseCheck, _wordCheck, _pathCheck, _regexCheck, _diacriticsCheck })
            {
                check.CheckedChanged += (s, e) => OptionsChanged?.Invoke(this, EventArgs.Empty);
            }
            _regexCheck.CheckedChanged += (s, e) => SetHelpText();
            _locationBox.Enabled = false;

            // 入力が止まったら知らせる（打つたびにタイマーをかけ直す）
            _queryBox.TextChanged += (s, e) =>
            {
                _idleTimer.Stop();
                _idleTimer.Start();
            };
            _idleTimer.Tick += (s, e) =>
            {
                _idleTimer.Stop();
                QueryIdle?.Invoke(this, EventArgs.Empty);
            };

            _toolTip.SetToolTip(_wordCheck, "空白や記号で区切られた語だけに当たります。「_」（アンダースコア）は単語の一部とみなされます。");
            _toolTip.SetToolTip(_pathCheck, "名前だけでなく、フォルダ名を含めたフルパスと照らし合わせます。");
            _toolTip.SetToolTip(_regexCheck, "検索欄の文字全体（空白も含む）を 1 つの正規表現として扱います。\" は使えません。");
            _toolTip.SetToolTip(_diacriticsCheck, "切ると「が」で「か」にも当たります（Everything の既定）。");
            SetHelpText();
        }

        // ---- 値（コードからだけ使う。デザイナーには出さない） ----

        public string QueryText => _queryBox.Text.Trim();

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool UnderLocation
        {
            get => _underRadio.Checked;
            set
            {
                _underRadio.Checked = value;
                _allRadio.Checked = !value;
            }
        }

        /// <summary>「この場所の下」の場所（前後の空白と引用符を除いたもの）。</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string LocationPath
        {
            get => _locationBox.Text.Trim().Trim('"');
            set => _locationBox.Text = value ?? "";
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SearchPictures { get => _picturesCheck.Checked; set => _picturesCheck.Checked = value; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SearchArchives { get => _archivesCheck.Checked; set => _archivesCheck.Checked = value; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SearchFolders { get => _foldersCheck.Checked; set => _foldersCheck.Checked = value; }

        // オプション（12 章）
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool MatchCase { get => _caseCheck.Checked; set => _caseCheck.Checked = value; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool WholeWord { get => _wordCheck.Checked; set => _wordCheck.Checked = value; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool MatchPath { get => _pathCheck.Checked; set => _pathCheck.Checked = value; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Regex { get => _regexCheck.Checked; set => _regexCheck.Checked = value; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Diacritics { get => _diacriticsCheck.Checked; set => _diacriticsCheck.Checked = value; }

        /// <summary>検索欄の文字を置き換える（F72）。入力待ちの自動検索は動かさない（呼び出し側がすぐ検索する）。</summary>
        public void SetQuery(string text)
        {
            _queryBox.Text = text ?? "";
            _idleTimer.Stop();
        }

        /// <summary>
        /// 検索欄の ▼ に出す検索の文字（新しい順）を入れ替える（F80）。打ちかけの文字と選択の位置は変えず、入力待ちの自動検索も起こさない。
        /// rows は ▼ に一度に出す行の数（設定の件数。F9 の D20）。
        /// </summary>
        public void SetQueryHistory(IReadOnlyList<string> texts, int rows)
        {
            _queryBox.MaxDropDownItems = Math.Clamp(rows, 1, 100);   // ComboBox が受け付けるのは 1〜100
            string text = _queryBox.Text;
            int start = _queryBox.SelectionStart;
            int length = _queryBox.SelectionLength;
            bool waiting = _idleTimer.Enabled;
            _queryBox.BeginUpdate();
            _queryBox.Items.Clear();
            foreach (string item in texts)
            {
                _queryBox.Items.Add(item);
            }
            _queryBox.EndUpdate();
            if (_queryBox.Text != text)
            {
                _queryBox.Text = text;
                if (!waiting)
                {
                    _idleTimer.Stop();   // 戻しただけで、打った文字ではない
                }
            }
            _queryBox.Select(start, length);
        }

        /// <summary>「プリセット ▾」のボタン（メニューをその下に出すため）。</summary>
        public Control PresetButton => _presetButton;

        /// <summary>今の条件すべてを、名前を付けたプリセットにする（F86）。</summary>
        public SearchPreset CaptureConditions(string name)
        {
            return new SearchPreset
            {
                Name = name,
                Query = QueryText,
                UnderLocation = UnderLocation,
                Location = LocationPath,
                Pictures = SearchPictures,
                Archives = SearchArchives,
                Folders = SearchFolders,
                MatchCase = MatchCase,
                WholeWord = WholeWord,
                MatchPath = MatchPath,
                Regex = Regex,
                Diacritics = Diacritics
            };
        }

        /// <summary>プリセットの条件すべてをパネルに入れる（F86）。検索はしない（呼び出し側がすぐ検索する）。</summary>
        public void ApplyConditions(SearchPreset preset)
        {
            LocationPath = preset.Location;   // 「この場所の下」に切り替える前に場所を入れる（切り替えの通知で、空の場所を見ないように）
            UnderLocation = preset.UnderLocation;
            SearchPictures = preset.Pictures;
            SearchArchives = preset.Archives;
            SearchFolders = preset.Folders;
            MatchCase = preset.MatchCase;
            WholeWord = preset.WholeWord;
            MatchPath = preset.MatchPath;
            Regex = preset.Regex;
            Diacritics = preset.Diacritics;
            SetQuery(preset.Query);
        }

        /// <summary>入力待ちのタイマーを止める（すぐ検索したとき、あとから同じ検索をもう一度しない）。</summary>
        public void CancelIdle()
        {
            _idleTimer.Stop();
        }

        /// <summary>状態の行を出す。showStart なら「Everything を起動」のボタンも出す。</summary>
        public void SetStatus(string text, bool showStart = false)
        {
            _statusLabel.Text = text;
            _startButton.Visible = showStart;
        }

        /// <summary>検索欄へフォーカスを移し、全選択する。</summary>
        public void FocusQuery()
        {
            _queryBox.Focus();
            _queryBox.SelectAll();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // 長い知らせ・説明は、ペインの幅で折り返す
            var max = new Size(Math.Max(ClientSize.Width - 16, 40), 0);
            _statusLabel.MaximumSize = max;
            _help.MaximumSize = max;
        }

        // ---- 作り ----

        private Control MakeQueryRow()
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 4) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _queryBox.Dock = DockStyle.Fill;
            _queryBox.AccessibleName = "検索する文字";
            row.Controls.Add(_queryBox, 0, 0);
            row.Controls.Add(_searchButton, 1, 0);
            return row;
        }

        private Control MakeLocationRows()
        {
            var rows = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rows.Controls.Add(MakeFlow(_allRadio, _underRadio));
            _locationBox.Dock = DockStyle.Fill;
            _locationBox.AccessibleName = "検索する場所";
            rows.Controls.Add(_locationBox);
            return rows;
        }

        private static Control MakeGroup(string title, Control content)
        {
            var group = new GroupBox { Text = title, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(4) };
            content.Dock = DockStyle.Fill;
            group.Controls.Add(content);
            return group;
        }

        private static FlowLayoutPanel MakeFlow(params Control[] controls)
        {
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            flow.Controls.AddRange(controls);
            return flow;
        }

        /// <summary>書き方の説明を、正規表現かどうかで切り替える。末尾の「Everything の検索の書き方」がリンク。</summary>
        private void SetHelpText()
        {
            const string link = "Everything の検索の書き方";
            _help.Text = _regexCheck.Checked
                ? "書き方: 正規表現です。空白も含めて 1 つの式として扱います。詳しくは " + link
                : "書き方: 空白で区切ると AND、| で OR、! で除外。* ? も使えます。詳しくは " + link;
            _help.LinkArea = new LinkArea(_help.Text.Length - link.Length, link.Length);
        }

        private static LinkLabel MakeHelp()
        {
            var help = new LinkLabel
            {
                AutoSize = true,
                Padding = new Padding(0, 4, 0, 0)
            };
            help.LinkClicked += (s, e) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(SyntaxUrl) { UseShellExecute = true })?.Dispose();
                }
                catch (Exception ex)
                {
                    AppLog.Warn("SearchPanel", "検索の書き方のページを開けません", ex);
                    MessageBox.Show($"ページを開けません: {ex.Message}", Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            return help;
        }

        private void OnQueryKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    e.SuppressKeyPress = true;   // 警告音を鳴らさない
                    _queryBox.DroppedDown = false;   // ▼ の一覧で選んでいたら、それで検索する（F80）
                    _idleTimer.Stop();
                    SearchRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case Keys.Escape:
                    e.SuppressKeyPress = true;
                    if (_queryBox.DroppedDown)
                    {
                        _queryBox.DroppedDown = false;   // ▼ の一覧を閉じるだけ（F80）
                        break;
                    }
                    _queryBox.Text = "";
                    break;
                case Keys.Down:
                    if (e.Alt || _queryBox.DroppedDown)
                    {
                        break;   // Alt+↓ で ▼ の一覧を開く・開いた一覧の中を動く（F80）
                    }
                    e.SuppressKeyPress = true;
                    MoveToResultsRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
    }
}
