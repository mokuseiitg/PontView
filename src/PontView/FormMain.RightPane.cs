using System;
using System.Windows.Forms;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 右ペイン（F56）。本棚・検索のパネルは、それぞれ左右に置ける（メニュー「表示」）。右に置いたパネルは、
    /// 画像表示部の右の右ペインに出し、両方を右に置いたら上端のタブで切り替える。左ペインはフォルダのパネル（と左に置いたほう）。
    /// 右ペインは splitContainer1 の外（ウィンドウの右端）に足すので、画像表示部を使う再生・全画面のコードは変わらない（D2）。
    /// </summary>
    public partial class FormMain
    {
        private const int RightPaneMin = 180;   // 右ペインの最小幅（96dpi 基準。左ペインと同じ。D12）

        private Panel _rightPane;          // 右ペイン（本棚・検索を右に置いたときだけ出す）
        private Panel _rightHost;          // 右ペインの中の、パネルを置く所（タブの下）
        private Splitter _rightSplitter;   // 画像表示部と右ペインの境
        private ToolStrip _rightTabs;      // 両方を右に置いたときの見出し（D3）
        private ToolStripButton _shelfTabButton, _searchTabButton;
        private ToolStripMenuItem _shelfLeftItem, _shelfRightItem, _searchLeftItem, _searchRightItem;
        private int _preferredRight;       // ユーザーが最後に決めた右ペインの幅（希望幅）
        private bool _rightDragging;       // 境を押している間（配分で、右ペインの今の幅を希望幅として扱う）

        /// <summary>本棚のパネルを右に置いているか。</summary>
        private bool ShelfOnRight => AppSettings.Instance.ShelfPanelRight;

        /// <summary>検索のパネルを右に置いているか。</summary>
        private bool SearchOnRight => AppSettings.Instance.SearchPanelRight;

        /// <summary>本棚のパネルが働いているか（左に出している・右に置いている）。</summary>
        private bool ShelfShown => ShelfTreeActive || ShelfOnRight;

        /// <summary>検索のパネルが働いているか（左に出している・右に置いている）。</summary>
        private bool SearchShown => _searchView || SearchOnRight;

        /// <summary>右ペイン・タブ・境・置き場所のメニューを作る。InitSearch・InitPaneLayout の後に呼ぶ。</summary>
        private void InitRightPane()
        {
            _shelfTabButton = new ToolStripButton("本棚") { Name = "shelfTab" };
            _shelfTabButton.Click += (s, e) => ShowRightTab(_shelfFiler, true);
            _searchTabButton = new ToolStripButton("検索") { Name = "searchTab" };
            _searchTabButton.Click += (s, e) => ShowRightTab(_searchFiler, true);
            _rightTabs = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, CanOverflow = false, Visible = false };
            _rightTabs.Items.AddRange(new ToolStripItem[] { _shelfTabButton, _searchTabButton });
            _rightHost = new Panel { Dock = DockStyle.Fill, Name = "rightHost" };
            _rightPane = new Panel { Dock = DockStyle.Right, Name = "rightPane", Visible = false };
            _rightPane.Controls.Add(_rightHost);
            _rightPane.Controls.Add(_rightTabs);   // Fill の後に足した Top が、先に上端へ付く
            _rightSplitter = new Splitter { Dock = DockStyle.Right, Visible = false, MinSize = Dpi(RightPaneMin), MinExtra = Dpi(LeftMin + RightMin) };
            // 境は、確定すると右ペインの幅を変えてから SplitterMoved を出す。幅が変わると画像表示部の大きさも変わり、
            // その SizeChanged で配分が走るので、押している間は今の幅を希望幅にする（古い希望幅へ戻さない）
            _rightSplitter.MouseDown += (s, e) => _rightDragging = true;
            _rightSplitter.MouseUp += (s, e) => BeginInvoke(() => _rightDragging = false);   // MouseUp は確定より先に来るので、確定のあとで下ろす
            _rightSplitter.SplitterMoved += (s, e) =>
            {
                _rightDragging = false;
                if (!_layoutAdjusting)
                {
                    _preferredRight = _rightPane.Width;   // ドラッグで決めた幅を希望幅にする（F25 と同じ考え）
                    ApplyLayout();
                }
            };
            Control parent = splitContainer1.Parent;
            parent.Controls.Add(_rightSplitter);
            parent.Controls.Add(_rightPane);
            parent.Controls.SetChildIndex(splitContainer1, 0);   // Fill は最後に並べる（右ペイン → 境 → 残りを画像表示部側）
            int saved = AppSettings.Instance.RightPaneWidth;
            _preferredRight = saved > 0 ? saved : Dpi(300);

            // メニュー「表示」の「検索」の次に、置き場所（左／右）
            (_shelfLeftItem, _shelfRightItem, ToolStripMenuItem shelfSide) = MakeSideMenu("本棚の置き場所(&O)", right => SetPanelSide(true, right));
            (_searchLeftItem, _searchRightItem, ToolStripMenuItem searchSide) = MakeSideMenu("検索の置き場所(&E)", right => SetPanelSide(false, right));
            int at = _viewMenu.DropDownItems.IndexOf(_searchViewItem) + 1;
            _viewMenu.DropDownItems.Insert(at, searchSide);
            _viewMenu.DropDownItems.Insert(at, shelfSide);
            ApplyPanelPlacement();
        }

        /// <summary>「左」「右」を選ぶ下位メニューを作る（ラジオのように、どちらか一方にチェック）。</summary>
        private static (ToolStripMenuItem Left, ToolStripMenuItem Right, ToolStripMenuItem Menu) MakeSideMenu(string text, Action<bool> choose)
        {
            var left = new ToolStripMenuItem("左ペイン(&L)");
            var right = new ToolStripMenuItem("右ペイン(&R)");
            left.Click += (s, e) => choose(false);
            right.Click += (s, e) => choose(true);
            var menu = new ToolStripMenuItem(text);
            menu.DropDownItems.Add(left);
            menu.DropDownItems.Add(right);
            return (left, right, menu);
        }

        /// <summary>本棚（shelf=true）か検索の置き場所を変える（D1・D11）。すぐに反映し、設定に覚える。</summary>
        private void SetPanelSide(bool shelf, bool right)
        {
            AppSettings st = AppSettings.Instance;
            if ((shelf ? st.ShelfPanelRight : st.SearchPanelRight) == right)
            {
                return;
            }
            // 左に出しているパネルを右へ移すなら、左ペインはフォルダのパネルにする（D11）
            if (right && (shelf ? ShelfTreeActive : _searchView))
            {
                SetShelfView(false);
            }
            if (shelf)
            {
                st.ShelfPanelRight = right;
            }
            else
            {
                st.SearchPanelRight = right;
            }
            st.RightPaneTab = right ? (shelf ? "Shelf" : "Search") : st.RightPaneTab;   // 右へ移したほうを見せる
            ApplyPanelPlacement();
            if (right)
            {
                ShowRightTab(shelf ? _shelfFiler : _searchFiler, false);
            }
        }

        /// <summary>
        /// 設定どおりに、本棚・検索のパネルを左右のペインへ付け替え、右ペイン・タブ・メニューのチェックを合わせる。
        /// 付け替えても、一覧の中身・選択はパネルが持ったまま（D11）。
        /// </summary>
        private void ApplyPanelPlacement()
        {
            PlaceFiler(_shelfFiler, ShelfOnRight);
            PlaceFiler(_searchFiler, SearchOnRight);
            _shelfLeftItem.Checked = !ShelfOnRight;
            _shelfRightItem.Checked = ShelfOnRight;
            _searchLeftItem.Checked = !SearchOnRight;
            _searchRightItem.Checked = SearchOnRight;
            bool both = ShelfOnRight && SearchOnRight;
            _shelfTabButton.Visible = _searchTabButton.Visible = both;   // 両方右のときだけタブ（D3）。片方なら見出しの名前（F57 の D1）
            _rightTabs.Visible = both || _rightPinButton != null;
            if (ShelfOnRight)
            {
                OnShelfNodeSelected(_shelfTree.SelectedNode);   // 右に置いた本棚の一覧を、本棚のツリーの選択に合わせる
            }
            if (SearchOnRight && string.IsNullOrEmpty(_searchPanel.LocationPath))
            {
                _searchPanel.LocationPath = SearchLocationOf(_location);   // 「この場所の下」の初めは、左の場所（D10）
            }
            ShowRightTab(RightTabFiler(), false);
            ApplyRightPaneVisible();
            ApplyFilerPanels();   // 左ペインのパネルとチェック
            ApplyPaneVisibility();
        }

        /// <summary>パネルを左ペインか右ペインへ付け替える。</summary>
        private void PlaceFiler(FilerPanel panel, bool right)
        {
            Control host = right ? _rightHost : _leftHost;
            if (panel.Parent == host)
            {
                return;
            }
            _ = host.Handle;   // 付け替え先のハンドルを先に作る（中の一覧のハンドルを作り直させない）
            host.Controls.Add(panel);
            if (!right)
            {
                // Fill のパネルは最後に並べる（見出しの帯・左に置いたアドレスバー〔F28〕の上端のドッキングを先にする）
                _leftHost.Controls.SetChildIndex(panel, 0);
            }
        }

        /// <summary>右ペインに出すパネル（両方右ならタブで選んだほう。右に何も無ければ null）。</summary>
        private FilerPanel RightTabFiler()
        {
            if (ShelfOnRight && SearchOnRight)
            {
                return AppSettings.Instance.RightPaneTab == "Search" ? _searchFiler : _shelfFiler;
            }
            return ShelfOnRight ? _shelfFiler : SearchOnRight ? _searchFiler : null;
        }

        /// <summary>右ペインで panel を出す（タブを切り替える）。focus なら、本棚はツリーへ・検索は検索欄へフォーカスを移す（D8）。</summary>
        private void ShowRightTab(FilerPanel panel, bool focus)
        {
            if (panel == null || panel.Parent != _rightHost)
            {
                return;
            }
            AppSettings.Instance.RightPaneTab = panel == _searchFiler ? "Search" : "Shelf";
            panel.Visible = true;
            foreach (Control other in _rightHost.Controls)
            {
                if (other != panel)
                {
                    other.Visible = false;
                }
            }
            _shelfTabButton.Checked = panel == _shelfFiler;
            _searchTabButton.Checked = panel == _searchFiler;
            if (_rightHeaderLabel != null)
            {
                _rightHeaderLabel.Text = ShelfOnRight && SearchOnRight ? "" : panel == _searchFiler ? "検索" : "本棚";
            }
            ApplyFilerPanels();   // ボタン・メニューのチェック（右で出しているほうにも付ける）
            ApplyLayout();
            if (focus)
            {
                RevealRight(true);   // 自動的に隠しているなら出す（F57 の D5）
                if (panel == _searchFiler)
                {
                    _searchPanel.FocusQuery();
                }
                else
                {
                    _shelfTree.Focus();
                }
            }
        }

        /// <summary>右ペインに出しているか（右に置いていて、そのタブを選んでいる）。</summary>
        private bool IsShownOnRight(FilerPanel panel)
        {
            return panel.Parent == _rightHost && _rightPane.Visible && panel.Visible;
        }

        /// <summary>右ペインと境を、右に何か置いているときだけ出す（全画面の間は出さない。D14）。</summary>
        private void ApplyRightPaneVisible()
        {
            bool any = ShelfOnRight || SearchOnRight;
            if (RightAutoHide && _rightEdgeTab != null)
            {
                // 自動的に隠す（F57）: 境は出さず、右ペインは重ねて出している間だけ
                _rightSplitter.Visible = false;
                _rightPane.Visible = _rightShown && any && !IsFullScreen;
            }
            else
            {
                bool show = any && !IsFullScreen;
                _rightPane.Visible = show;
                _rightSplitter.Visible = show;
            }
            ApplyRightEdgeTab(any);   // 端のタブ（FormMain.AutoHide.cs）
            ApplyLayout();
        }

        /// <summary>
        /// 右ペインの幅を決める（D12）。希望幅を使い、画像表示部と左ペインの最小幅を守れないときは、右 → 左の順に最小幅まで狭める。
        /// それでも守れないときは、3 つを等分する。ApplyLayout から、左ペインの配分の前に呼ぶ。
        /// </summary>
        private void LayoutRightPane()
        {
            if (_rightPane == null || !_rightPane.Visible || _rightPane.Dock != DockStyle.Right)
            {
                return;   // 出していない・自動的に隠していて重ねて出している（幅は LayoutOverlays）
            }
            if (_rightDragging)
            {
                _preferredRight = _rightPane.Width;   // 境で動かした幅（SplitterMoved より先にここへ来る）
            }
            int total = splitContainer1.Parent.ClientSize.Width - _rightSplitter.Width - splitContainer1.SplitterWidth;
            int leftMin = Dpi(LeftMin), imageMin = Dpi(RightMin), rightMin = Dpi(RightPaneMin);
            int width;
            if (total < leftMin + imageMin + rightMin)
            {
                width = Math.Max(1, total / 3);   // どの最小幅も守れない: 等分
            }
            else
            {
                int room = total - Math.Max(leftMin, Math.Min(_preferredLeft, total)) - imageMin;   // 左の希望幅と画像の最小を残した余り
                width = Math.Max(rightMin, Math.Min(_preferredRight, room));
                width = Math.Min(width, total - leftMin - imageMin);   // 左を最小まで狭めても足りない分だけ、右も狭める
            }
            if (_rightPane.Width != width)
            {
                _rightPane.Width = width;
            }
        }

        /// <summary>終了時に、右ペインの幅を設定へ書く（パスは入れない）。</summary>
        private void SaveRightPaneLayout()
        {
            AppSettings.Instance.RightPaneWidth = _preferredRight;
        }
    }
}
