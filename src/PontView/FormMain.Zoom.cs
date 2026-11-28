using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 表示モード・拡大縮小（F61 段階 1）のつなぎ。メニュー「表示」の「表示モード」「小さい画像は拡大しない」「拡大」「縮小」「実サイズ」、
    /// イメージバーのフィットのボタン（押すと表示モードのメニュー）、ステータスバーの倍率、設定（D2・D17）。
    /// キー（+・-・0）は画像表示部が受ける（ツリーの +・- と重ならないように）。
    /// </summary>
    public partial class FormMain
    {
        private static readonly int[] ZoomPercents = { 25, 50, 75, 100, 150, 200, 300, 400, 800 };

        private ToolStripMenuItem _fitModeMenu;
        private ToolStripMenuItem _noEnlargeItem;
        private ToolStripMenuItem _actualSizeItem;
        private ToolStripDropDownButton _fitButton;
        private ToolStripButton _resetViewButton;   // 表示を戻す（D19）
        private ToolStripStatusLabel _infoZoom;

        /// <summary>設定を画像表示部へ渡し、メニュー・ステータスバーの欄を作る。InitRaw・InitStatusInfo の後に呼ぶ。</summary>
        private void InitZoom()
        {
            var st = AppSettings.Instance;
            pictureBox1.SetFitMode(st.ViewFitMode, Math.Clamp(st.ViewPercent, 1, 800));
            pictureBox1.NoEnlarge = st.ViewNoEnlarge;
            pictureBox1.KeepZoom = st.KeepZoom;

            // メニュー「表示」の、RAW の下に区切りを入れて並べる
            _fitModeMenu = new ToolStripMenuItem("表示モード(&Z)");
            _fitModeMenu.DropDownItems.Add(new ToolStripMenuItem("..."));   // 開くたびに作り直す
            _fitModeMenu.DropDownOpening += (s, e) => FillFitModeItems(_fitModeMenu.DropDownItems);
            _noEnlargeItem = new ToolStripMenuItem("小さい画像は拡大しない(&E)") { CheckOnClick = true, Checked = st.ViewNoEnlarge };
            _noEnlargeItem.CheckedChanged += (s, e) =>
            {
                st.ViewNoEnlarge = _noEnlargeItem.Checked;
                pictureBox1.NoEnlarge = _noEnlargeItem.Checked;
            };
            var zoomIn = new ToolStripMenuItem("拡大(&I)") { ShortcutKeyDisplayString = "+" };
            zoomIn.Click += (s, e) => pictureBox1.ZoomStep(true);
            var zoomOut = new ToolStripMenuItem("縮小(&O)") { ShortcutKeyDisplayString = "-" };
            zoomOut.Click += (s, e) => pictureBox1.ZoomStep(false);
            _actualSizeItem = new ToolStripMenuItem("実サイズ(&1)") { ShortcutKeyDisplayString = "0" };
            _actualSizeItem.Click += (s, e) => pictureBox1.ToggleActualSize();
            int index = _viewMenu.DropDownItems.IndexOf(_rawPreviewItem) + 1;
            _viewMenu.DropDownItems.Insert(index, new ToolStripSeparator());
            _viewMenu.DropDownItems.Insert(index + 1, _fitModeMenu);
            _viewMenu.DropDownItems.Insert(index + 2, _noEnlargeItem);
            _viewMenu.DropDownItems.Insert(index + 3, zoomIn);
            _viewMenu.DropDownItems.Insert(index + 4, zoomOut);
            _viewMenu.DropDownItems.Insert(index + 5, _actualSizeItem);
            _viewMenu.DropDownOpening += (s, e) =>
            {
                bool image = pictureBox1.Image != null;
                zoomIn.Enabled = zoomOut.Enabled = _actualSizeItem.Enabled = image;
                _actualSizeItem.Checked = pictureBox1.IsActualSize;
            };

            // ステータスバーの倍率（画素の大きさの右）
            // 大きさは見本の文字で決めてから固定する（文字の前に AutoSize を切ると既定の高さになり、ステータスバーが高くなる）
            _infoZoom = NewInfoLabel("表示の倍率（持っている画像に対して）");
            statusStrip1.Items.Insert(statusStrip1.Items.IndexOf(_infoPixels) + 1, _infoZoom);
            _infoZoom.Text = "800%";
            _infoZoom.AutoSize = false;
            _infoZoom.Width = _infoZoom.GetPreferredSize(Size.Empty).Width + 12 * statusStrip1.DeviceDpi / 96;
            pictureBox1.ViewChanged += (s, e) => OnPictureViewChanged();
            UpdateZoomStatus();
        }

        /// <summary>イメージバーのフィットのボタン。押すと表示モードのメニューを出す（BuildImageBar から呼ぶ）。</summary>
        private ToolStripDropDownButton NewFitButton()
        {
            _fitButton = new ToolStripDropDownButton(ToolGlyphs.FitWindow)
            {
                Font = ToolGlyphs.IconFont,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                ToolTipText = "表示モード（全体・幅・高さに合わせる・倍率）",
                AccessibleName = "表示モード",
                AutoToolTip = false,
                ShowDropDownArrow = true
            };
            _fitButton.DropDownItems.Add(new ToolStripMenuItem("..."));
            _fitButton.DropDownOpening += (s, e) => FillFitModeItems(_fitButton.DropDownItems);
            return _fitButton;
        }

        /// <summary>イメージバーの「表示を戻す」のボタン（D19。BuildImageBar から呼ぶ）。変えていないときは押せない。</summary>
        private ToolStripButton NewResetViewButton()
        {
            _resetViewButton = ToolGlyphs.Button(ToolGlyphs.ResetView, "表示を戻す（拡大縮小・スクロールをやめ、開いたときの倍率と位置にする）");
            _resetViewButton.Enabled = false;
            _resetViewButton.Click += (s, e) => pictureBox1.RestoreView();
            return _resetViewButton;
        }

        /// <summary>表示モードの選択肢を、今のモードにチェックを付けて作り直す（メニューとフィットのボタンで同じもの）。</summary>
        private void FillFitModeItems(ToolStripItemCollection items)
        {
            items.Clear();
            ViewFitMode mode = pictureBox1.FitMode;
            int percent = (int)Math.Round(pictureBox1.FixedPercent);
            items.Add(FitModeItem("全体に合わせる(&W)", mode == ViewFitMode.Whole, () => SetFitMode(ViewFitMode.Whole, percent)));
            items.Add(FitModeItem("幅に合わせる(&H)", mode == ViewFitMode.Width, () => SetFitMode(ViewFitMode.Width, percent)));
            items.Add(FitModeItem("高さに合わせる(&V)", mode == ViewFitMode.Height, () => SetFitMode(ViewFitMode.Height, percent)));
            items.Add(new ToolStripSeparator());
            bool listed = false;
            foreach (int value in ZoomPercents)
            {
                bool on = mode == ViewFitMode.Percent && percent == value;
                listed |= on;
                int v = value;
                items.Add(FitModeItem(value.ToString(CultureInfo.InvariantCulture) + "%", on, () => SetFitMode(ViewFitMode.Percent, v)));
            }
            string custom = mode == ViewFitMode.Percent && !listed ? $"倍率を指定（{percent}%）(&C)..." : "倍率を指定(&C)...";
            items.Add(FitModeItem(custom, mode == ViewFitMode.Percent && !listed, ChoosePercent));
        }

        private static ToolStripMenuItem FitModeItem(string text, bool on, Action action)
        {
            var item = new ToolStripMenuItem(text) { Checked = on };
            item.Click += (s, e) => action();
            return item;
        }

        /// <summary>表示モードを変えて保存する（D17）。</summary>
        private void SetFitMode(ViewFitMode mode, int percent)
        {
            pictureBox1.SetFitMode(mode, percent);
        }

        /// <summary>「倍率を指定...」: 1〜800% を入力させて、そのモードにする。</summary>
        private void ChoosePercent()
        {
            int current = (int)Math.Round(pictureBox1.Image != null ? pictureBox1.CurrentPercent : pictureBox1.FixedPercent);
            using var form = new FormZoomPercent(Math.Clamp(current, 1, 800));
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                SetFitMode(ViewFitMode.Percent, form.Percent);
            }
        }

        /// <summary>倍率・モードが変わった: モードを設定に写し（「倍率を保つ」の拡大縮小でも変わる）、ステータスバーを直す。</summary>
        private void OnPictureViewChanged()
        {
            var st = AppSettings.Instance;
            st.ViewFitMode = pictureBox1.FitMode;
            st.ViewPercent = Math.Clamp((int)Math.Round(pictureBox1.FixedPercent), 1, 800);
            if (_resetViewButton != null)
            {
                _resetViewButton.Enabled = pictureBox1.IsViewChanged;
            }
            UpdateZoomStatus();
        }

        /// <summary>ステータスバーの倍率の欄（画像を表示しているときだけ。本棚の一覧では隠す）。UpdateStatusInfo からも呼ぶ。</summary>
        private void UpdateZoomStatus()
        {
            if (_infoZoom == null)
            {
                return;
            }
            _infoZoom.Visible = true;   // 本棚のパネルの間も、表示中の画像について出す（T22 の D5）
            float percent = pictureBox1.CurrentPercent;
            _infoZoom.Text = percent <= 0 ? "" : percent >= 10 ? $"{percent:0}%" : $"{percent:0.#}%";
        }

        /// <summary>分類「表示」に、「小さい画像は拡大しない」と「倍率を保つ」を足す（D2）。</summary>
        private void AddZoomSettings(SettingsPage display)
        {
            var st = AppSettings.Instance;
            display.Items.Add(MenuCheck(_noEnlargeItem, "小さい画像は拡大しない",
                "表示部より小さい画像は、全体・幅・高さに合わせるモードでも実サイズで中央に出します。"));
            display.Items.Add(new CheckSetting
            {
                Title = "拡大縮小した倍率を、次の画像でも保つ",
                Description = "切ると、拡大縮小（+・-・Ctrl+ホイール）は今の画像だけで、次の画像では表示モードに戻ります。"
                    + "入れると、拡大縮小した倍率を「倍率を指定」の表示モードとして保ちます。",
                Get = () => st.KeepZoom,
                Set = v => { st.KeepZoom = v; pictureBox1.KeepZoom = v; }
            });
        }
    }
}
