using System;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 自動的に隠すペイン（F57）。左ペイン・右ペインごとに「自動的に隠す」を持ち（ピンのボタンとメニュー「表示」のチェック）、
    /// 隠している間はウィンドウの端に細いタブだけを残す。タブにマウスを乗せて少し待つか、クリックすると、ペインを画像の上に重ねて出し
    /// （画像表示部の大きさは変えない）、マウスが離れてフォーカスもペインの外になったら隠す。出し入れにアニメーションは使わない。
    /// </summary>
    public partial class FormMain
    {
        private const int EdgeTabWidth = 22;        // 端のタブの幅（96dpi 基準。D2）
        private const int AutoHideDelayMs = 500;    // マウスが離れてから隠すまで（D4）
        private const int AutoHideTickMs = 100;

        private Panel _leftHost;                    // 左ペインの中身（パネル・見出しの帯・左に置いたアドレスバー）。固定なら splitContainer1 の左、隠すなら画像の上
        private ToolStrip _leftHeader;              // 左ペインの見出しの帯（D1）
        private ToolStripLabel _leftHeaderLabel, _rightHeaderLabel;
        private ToolStripButton _leftPinButton, _rightPinButton;
        private PaneEdgeTab _leftEdgeTab, _rightEdgeTab;
        private ToolStripMenuItem _leftAutoHideItem, _rightAutoHideItem;
        private Timer _autoHideTimer;
        private bool _leftShown, _rightShown;       // 隠す設定のペインを、重ねて出しているか
        private int _leftIdleMs, _rightIdleMs;      // マウスもフォーカスも外にある時間

        private bool LeftAutoHide => AppSettings.Instance.LeftPaneAutoHide;
        private bool RightAutoHide => AppSettings.Instance.RightPaneAutoHide;

        /// <summary>見出しの帯・ピン・端のタブ・メニューを作る。InitRightPane・InitFullScreen の後に呼ぶ。</summary>
        private void InitAutoHide()
        {
            Control content = splitContainer1.Parent;
            _leftPinButton = MakePinButton(() => SetAutoHide(true, !LeftAutoHide));
            _leftHeaderLabel = new ToolStripLabel("フォルダ");
            _leftHeader = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, CanOverflow = false, Name = "leftHeader" };
            _leftHeader.Items.AddRange(new ToolStripItem[] { _leftHeaderLabel, _treeViewButton, _parentListButton, _parentArchiveButton, _leftPinButton });   // 「フォルダ」の右に、ツリーと親の一覧の切り替え・書庫の中も開く（F83）
            _leftHost.Controls.Add(_leftHeader);   // パネル（Fill）の後に足した Top が、先に上端へ付く
            KeepAddressBarOnTop();

            _rightPinButton = MakePinButton(() => SetAutoHide(false, !RightAutoHide));
            _rightHeaderLabel = new ToolStripLabel("");
            _rightTabs.Items.Insert(0, _rightHeaderLabel);
            _rightTabs.Items.Add(_rightPinButton);
            _rightTabs.Visible = true;   // 右ペインの上端の帯は、片方だけ右のときも出す（見出しの名前とピン。D1）
            ShowRightTab(RightTabFiler(), false);

            _leftEdgeTab = new PaneEdgeTab { Dock = DockStyle.Left, Width = Dpi(EdgeTabWidth), Visible = false, Name = "leftEdgeTab", AccessibleName = "左ペインのタブ" };
            _leftEdgeTab.Reveal += (s, tag) => RevealLeft(false);
            _rightEdgeTab = new PaneEdgeTab { Dock = DockStyle.Right, Width = Dpi(EdgeTabWidth), Visible = false, Name = "rightEdgeTab", AccessibleName = "右ペインのタブ" };
            _rightEdgeTab.Reveal += (s, tag) =>
            {
                ShowRightTab(tag as FilerPanel, false);
                RevealRight(false);
            };
            content.Controls.Add(_leftEdgeTab);
            content.Controls.Add(_rightEdgeTab);   // 末尾の子が先に並ぶので、端のタブがいちばん外になる
            content.Controls.SetChildIndex(splitContainer1, 0);
            content.SizeChanged += (s, e) => LayoutOverlays();

            // 隠したまま起動しても、一覧のハンドルを作っておく（無いと、開いた場所の最初の画像の自動表示〔F16〕が選択で起きない）
            Load += (s, e) =>
            {
                foreach (RowList list in AllLists)
                {
                    _ = list.View.Handle;
                }
            };            _autoHideTimer = new Timer { Interval = AutoHideTickMs };
            _autoHideTimer.Tick += (s, e) => WatchAutoHide();
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && !IsFullScreen && (_leftShown || _rightShown))
                {
                    HideOverlays();   // Esc で隠す（D4）
                    e.Handled = true;
                }
            };

            // メニュー「表示」の置き場所の次に、自動的に隠す（切り替え式の設定はメニューのチェックを正とする）
            _leftAutoHideItem = new ToolStripMenuItem("左ペインを自動的に隠す(&A)");
            _leftAutoHideItem.Click += (s, e) => SetAutoHide(true, !LeftAutoHide);
            _rightAutoHideItem = new ToolStripMenuItem("右ペインを自動的に隠す(&U)");
            _rightAutoHideItem.Click += (s, e) => SetAutoHide(false, !RightAutoHide);
            int at = _viewMenu.DropDownItems.IndexOf(_searchViewItem) + 3;   // 検索・本棚の置き場所・検索の置き場所の次
            _viewMenu.DropDownItems.Insert(at, _rightAutoHideItem);
            _viewMenu.DropDownItems.Insert(at, _leftAutoHideItem);
            ApplyAutoHide();
        }

        /// <summary>ピンのボタン（帯の右端）。</summary>
        private static ToolStripButton MakePinButton(Action toggle)
        {
            ToolStripButton button = ToolGlyphs.Button(ToolGlyphs.Pinned, "自動的に隠す");
            button.Alignment = ToolStripItemAlignment.Right;
            button.Click += (s, e) => toggle();
            return button;
        }

        /// <summary>左（left=true）か右のペインの「自動的に隠す」を変える。設定に覚えて、すぐ反映する。</summary>
        private void SetAutoHide(bool left, bool on)
        {
            if (left)
            {
                AppSettings.Instance.LeftPaneAutoHide = on;
            }
            else
            {
                AppSettings.Instance.RightPaneAutoHide = on;
            }
            ApplyAutoHide();
        }

        /// <summary>設定どおりに、左右のペインを固定か自動的に隠すかにする（ピン・メニュー・端のタブも合わせる）。</summary>
        private void ApplyAutoHide()
        {
            if (_leftHeader == null)
            {
                return;
            }
            Control content = splitContainer1.Parent;
            if (LeftAutoHide && _leftHost.Parent != content)
            {
                _leftShown = false;
                _leftHost.Visible = false;
                _leftHost.Dock = DockStyle.None;
                content.Controls.Add(_leftHost);   // 画像の上に重ねて出す所へ
            }
            else if (!LeftAutoHide && _leftHost.Parent != splitContainer1.Panel1)
            {
                _leftShown = false;
                splitContainer1.Panel1.Controls.Add(_leftHost);
                _leftHost.Dock = DockStyle.Fill;
                _leftHost.Visible = true;
            }
            if (!RightAutoHide)
            {
                if (_rightPane.Dock != DockStyle.Right)
                {
                    _rightShown = false;
                    _rightPane.Dock = DockStyle.Right;
                    // 重ねて出したときの BringToFront で、右ペインが子の並びの先頭（いちばん内側に付く）になっている。
                    // ドッキングは末尾の子から付けるので、右ペインを末尾（いちばん外）、境をそのすぐ前（内側）へ戻す
                    Control.ControlCollection children = content.Controls;
                    children.SetChildIndex(_rightPane, children.Count - 1);
                    children.SetChildIndex(_rightSplitter, children.Count - 2);
                }
            }
            else if (_rightPane.Dock != DockStyle.None)
            {
                _rightShown = false;
                _rightPane.Dock = DockStyle.None;
            }
            UpdatePinButton(_leftPinButton, LeftAutoHide);
            UpdatePinButton(_rightPinButton, RightAutoHide);
            _leftAutoHideItem.Checked = LeftAutoHide;
            _rightAutoHideItem.Checked = RightAutoHide;
            ApplyPaneVisibility();    // 左ペインの折りたたみ（FormMain.Toolbar.cs）。端のタブもそこで合わせる
            ApplyRightPaneVisible();  // 右ペイン（FormMain.RightPane.cs）
        }

        private static void UpdatePinButton(ToolStripButton button, bool autoHide)
        {
            button.Text = autoHide ? ToolGlyphs.Pin : ToolGlyphs.Pinned;
            button.ToolTipText = autoHide ? "固定する（ピン止め）" : "自動的に隠す";
            button.AccessibleName = button.ToolTipText;   // 読み上げ・UI オートメーションの名前（記号の文字ではなく）
        }

        /// <summary>左の端のタブを、左を隠す設定で、ツリーか一覧を出す設定のときだけ出す（D2・D11）。全画面の間は出さない（D7）。</summary>
        private void ApplyLeftEdgeTab(bool anyPane)
        {
            if (_leftEdgeTab == null)
            {
                return;
            }
            bool show = LeftAutoHide && anyPane && !IsFullScreen;
            _leftEdgeTab.Visible = show;
            if (!show)
            {
                HideLeft();
            }
            _leftEdgeTab.SetItems(new[] { (LeftPaneName(), (object)"left") });
            LayoutOverlays();
        }

        /// <summary>右の端のタブを、右を隠す設定で、右に何か置いているときだけ出す。見出しは右に置いたパネル。</summary>
        private void ApplyRightEdgeTab(bool anyRight)
        {
            if (_rightEdgeTab == null)
            {
                return;
            }
            bool show = RightAutoHide && anyRight && !IsFullScreen;
            _rightEdgeTab.Visible = show;
            if (!show)
            {
                _rightShown = false;
            }
            var items = new System.Collections.Generic.List<(string, object)>();
            if (ShelfOnRight)
            {
                items.Add(("本棚", _shelfFiler));
            }
            if (SearchOnRight)
            {
                items.Add(("検索", _searchFiler));
            }
            _rightEdgeTab.SetItems(items);
            LayoutOverlays();
        }

        /// <summary>左ペインに出しているパネルの名前（見出しの帯・端のタブ）。</summary>
        private string LeftPaneName()
        {
            return _searchView ? "検索" : _shelfView ? "本棚" : "フォルダ";
        }

        /// <summary>重ねて出すペインの位置と大きさ（幅は固定のときの幅。D6）。</summary>
        private void LayoutOverlays()
        {
            if (_leftHost == null || _rightEdgeTab == null)
            {
                return;
            }
            Size area = splitContainer1.Parent.ClientSize;
            int leftEdge = _leftEdgeTab.Visible ? _leftEdgeTab.Width : 0;
            int rightEdge = _rightEdgeTab.Visible ? _rightEdgeTab.Width : 0;
            if (_leftHost.Dock == DockStyle.None)
            {
                int width = Math.Max(Dpi(LeftMin), Math.Min(_preferredLeft, area.Width - leftEdge - rightEdge));
                _leftHost.Bounds = new Rectangle(leftEdge, 0, width, area.Height);
            }
            if (_rightPane.Dock == DockStyle.None)
            {
                int width = Math.Max(Dpi(RightPaneMin), Math.Min(_preferredRight, area.Width - leftEdge - rightEdge));
                _rightPane.Bounds = new Rectangle(area.Width - rightEdge - width, 0, width, area.Height);
            }
        }

        /// <summary>左ペインを画像の上に重ねて出す。focus なら、出したパネルの一覧へフォーカスを移す（D5）。</summary>
        private void RevealLeft(bool focus)
        {
            if (!LeftAutoHide || _leftEdgeTab == null || !_leftEdgeTab.Visible)
            {
                return;
            }
            LayoutOverlays();
            _leftHost.Visible = true;
            _leftHost.BringToFront();
            _leftShown = true;
            _leftIdleMs = 0;
            ApplyLayout();   // パネルの上の高さを当て直す（F25）
            _autoHideTimer.Start();
            if (focus)
            {
                LeftList.View.Focus();
            }
        }

        /// <summary>右ペインを画像の上に重ねて出す。</summary>
        private void RevealRight(bool focus)
        {
            if (!RightAutoHide || _rightEdgeTab == null || !_rightEdgeTab.Visible)
            {
                return;
            }
            LayoutOverlays();
            _rightPane.Visible = true;
            _rightPane.BringToFront();
            _rightShown = true;
            _rightIdleMs = 0;
            ApplyLayout();
            _autoHideTimer.Start();
        }

        private void HideLeft()
        {
            if (!_leftShown)
            {
                return;
            }
            bool hadFocus = _leftHost.ContainsFocus;
            _leftShown = false;
            _leftHost.Visible = false;
            if (hadFocus)
            {
                pictureBox1.Focus();   // 隠れたペインにフォーカスを残さない
            }
        }

        private void HideRight()
        {
            if (!_rightShown)
            {
                return;
            }
            bool hadFocus = _rightPane.ContainsFocus;
            _rightShown = false;
            _rightPane.Visible = false;
            if (hadFocus)
            {
                pictureBox1.Focus();
            }
        }

        private void HideOverlays()
        {
            HideLeft();
            HideRight();
        }

        /// <summary>重ねて出したペインを見張り、マウスが離れてフォーカスも外にある状態が続いたら隠す（D4）。</summary>
        private void WatchAutoHide()
        {
            if (!_leftShown && !_rightShown)
            {
                _autoHideTimer.Stop();
                return;
            }
            bool menuOpen = (_listMenu?.Visible ?? false) || (_shelfMenu?.Visible ?? false);   // 右クリックメニューを出している間は隠さない
            if (_leftShown)
            {
                _leftIdleMs = IsInUse(_leftHost, _leftEdgeTab) || menuOpen ? 0 : _leftIdleMs + AutoHideTickMs;
                if (_leftIdleMs >= AutoHideDelayMs)
                {
                    HideLeft();
                }
            }
            if (_rightShown)
            {
                _rightIdleMs = IsInUse(_rightPane, _rightEdgeTab) || menuOpen ? 0 : _rightIdleMs + AutoHideTickMs;
                if (_rightIdleMs >= AutoHideDelayMs)
                {
                    HideRight();
                }
            }
        }

        /// <summary>ペインか端のタブの上にマウスがあるか、ペインにフォーカスがあるか。</summary>
        private static bool IsInUse(Control pane, Control edgeTab)
        {
            Point mouse = Control.MousePosition;
            return pane.ContainsFocus
                || pane.RectangleToScreen(pane.ClientRectangle).Contains(mouse)
                || (edgeTab.Visible && edgeTab.RectangleToScreen(edgeTab.ClientRectangle).Contains(mouse));
        }

        /// <summary>「本棚表示」のボタン・メニュー。本棚を左に置いていて、左を自動的に隠しているなら出す（D5）。</summary>
        private void OnShelfViewClicked()
        {
            SetShelfView(true);
            if (!ShelfOnRight)
            {
                RevealLeft(false);
            }
        }

        /// <summary>左に置いたアドレスバー（F28）を、見出しの帯より上に保つ（末尾の子が先に上端へ付く）。</summary>
        private void KeepAddressBarOnTop()
        {
            if (toolStrip1.Parent == _leftHost)
            {
                _leftHost.Controls.SetChildIndex(toolStrip1, _leftHost.Controls.Count - 1);
            }
        }
    }
}
