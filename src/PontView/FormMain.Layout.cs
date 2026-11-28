using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 画面レイアウト（F25・F28）。ウィンドウの大きさを変えたときのペインの配分（左ペインの幅・パネルの上の高さは固定、
    /// 最小幅を守り、守れないときは 50:50）、ペインとウィンドウの大きさの記憶、アドレスバーの幅。
    /// 上の高さは、フォルダ・本棚・検索のパネルごとに持つ（T22）。
    /// </summary>
    public partial class FormMain
    {
        // 最小幅・最小高さ（96dpi 基準。DeviceDpi に合わせて拡大する）
        private const int LeftMin = 180;     // 左ペイン（ツリー・一覧）の最小幅
        private const int RightMin = 320;    // 右ペイン（画像表示部）の最小幅
        private const int TreeMin = 120;     // ツリーの最小高さ
        private const int ListMin = 120;     // 一覧の最小高さ
        private const int AddressBoxMin = 40;   // アドレスバーのテキストボックスの最小幅

        private int _preferredLeft;     // ユーザーが最後にドラッグした左ペインの幅（希望幅）。上の高さは FilerPanel.PreferredTop
        private bool _userMovingSplitter;   // ユーザーがスプリッタを動かしている（SplitterMoving の後、SplitterMoved まで）
        private bool _layoutAdjusting;  // 配分の計算中（スプリッタの移動イベントを希望幅として扱わない）
        private ToolStripMenuItem _addressInLeftItem;
        private ToolStripMenuItem _addressBarItem;   // アドレスバーの表示・非表示（F58）

        /// <summary>
        /// ペインの配分・ウィンドウの大きさの復元・アドレスバーの幅を登録する。InitSortPaging の後（メニュー「表示」の作成後）に呼ぶ。
        /// </summary>
        private void InitPaneLayout()
        {
            AppSettings st = AppSettings.Instance;

            // ウィンドウの位置・大きさ（保存した位置が画面の外なら既定のまま）
            if (st.WindowWidth > 0 && st.WindowHeight > 0)
            {
                var saved = new Rectangle(st.WindowX, st.WindowY, st.WindowWidth, st.WindowHeight);
                if (IsVisibleOnAnyScreen(saved))
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = saved;
                    if (st.WindowMaximized)
                    {
                        WindowState = FormWindowState.Maximized;
                    }
                }
            }

            // 左ペインは幅、ツリーは高さを固定にして、ウィンドウの変化を右・下のペインが受ける
            splitContainer1.FixedPanel = FixedPanel.Panel1;
            _preferredLeft = st.LeftPaneWidth > 0 ? st.LeftPaneWidth : splitContainer1.SplitterDistance;
            // 上の高さはパネルごと（T22 の D6）。本棚・検索の高さが無ければ（初めて）、フォルダの高さから始める（今までと同じ見た目）
            _folderFiler.PreferredTop = st.TreeHeight > 0 ? st.TreeHeight : _folderFiler.Split.SplitterDistance;
            _shelfFiler.PreferredTop = st.ShelfTreeHeight > 0 ? st.ShelfTreeHeight : _folderFiler.PreferredTop;
            _searchFiler.PreferredTop = st.SearchTopHeight > 0 ? st.SearchTopHeight : _folderFiler.PreferredTop;

            splitContainer1.SizeChanged += (s, e) => ApplyLayout();   // ウィンドウの大きさが変わると、必ず変わる（左ペイン内の分割の大きさの変化には反応しない）
            // SplitterMoving はユーザーのドラッグ・キー操作のときだけ起きる。ウィンドウの大きさの変化による位置の変更は、希望幅にしない
            splitContainer1.SplitterMoving += (s, e) => _userMovingSplitter = true;
            splitContainer1.SplitterMoved += (s, e) => OnSplitterMoved(null);
            foreach (FilerPanel panel in FilerPanels)
            {
                FilerPanel target = panel;
                panel.Split.SplitterMoving += (s, e) => _userMovingSplitter = true;
                panel.Split.SplitterMoved += (s, e) => OnSplitterMoved(target);
            }
            Load += (s, e) => ApplyLayout();   // 表示の前に、保存した幅・高さを反映する

            // アドレスバー: ツールバーの幅に合わせてテキストボックスを伸ばす。メニューで左ペインの幅に切り替える
            toolStrip1.GripStyle = ToolStripGripStyle.Hidden;
            toolStripTextBoxPath.AutoSize = false;   // 幅は FitAddressBox が決める（AutoSize のままだと元の幅へ戻される）
            toolStrip1.SizeChanged += (s, e) => FitAddressBox();
            _addressInLeftItem = new ToolStripMenuItem("アドレスバーを左ペインの幅にする(&B)")
            {
                CheckOnClick = true,
                Checked = st.AddressBarInLeftPane
            };
            _addressInLeftItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.AddressBarInLeftPane = _addressInLeftItem.Checked;
                PlaceAddressBar();
            };
            // アドレスバーの表示・非表示（F58）。「左ペインの幅にする」のすぐ上に置く
            _addressBarItem = new ToolStripMenuItem("アドレスバー(&D)")
            {
                CheckOnClick = true,
                Checked = st.ShowAddressBar
            };
            _addressBarItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.ShowAddressBar = _addressBarItem.Checked;
                ApplyAddressBarVisible();
            };
            _viewMenu.DropDownItems.Add(new ToolStripSeparator());
            _viewMenu.DropDownItems.Add(_addressBarItem);
            _viewMenu.DropDownItems.Add(_addressInLeftItem);
            PlaceAddressBar();
            ApplyAddressBarVisible();   // ウィンドウを出す前に決める（起動の途中で一瞬出ないように）
        }

        /// <summary>
        /// アドレスバーの表示・非表示を設定に合わせる（F58）。隠すと、その分だけ画像表示部（ウィンドウの幅のとき）か
        /// ツリー（左ペインのとき）が広がる。隠している間は「左ペインの幅にする」を灰色にする（値は覚えたまま）。
        /// 隠している間も、入力欄のパスは場所を移るたびに書くので、表示に戻すとすぐ今の場所が出る。
        /// </summary>
        private void ApplyAddressBarVisible()
        {
            bool show = AppSettings.Instance.ShowAddressBar;
            toolStrip1.Visible = show;
            _addressInLeftItem.Enabled = show;
            if (show)
            {
                FitAddressBox();   // 隠している間に変わった幅に合わせる
            }
        }

        /// <summary>
        /// 保存した位置が、今の画面のどれかに十分かかっているか（モニタを外したあとで画面の外に出ないように）。
        /// </summary>
        private static bool IsVisibleOnAnyScreen(Rectangle bounds)
        {
            // タイトルバー付近（上端の 200×30）が、画面に収まっていれば見えるとみなす
            var grab = new Rectangle(bounds.X, bounds.Y, Math.Min(bounds.Width, 200), 30);
            return Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(grab));
        }

        /// <summary>96dpi 基準の値を、現在の DPI に合わせる。</summary>
        private int Dpi(int px)
        {
            return (int)Math.Round(px * DeviceDpi / 96.0);
        }

        /// <summary>
        /// 全体の長さ total を、前のペイン（最小 minA）と後ろのペイン（最小 minB）に配分した、前のペインの長さを返す。
        /// 希望の長さ preferred を、後ろのペインの最小を守る範囲で使い、前のペインの最小までなら狭める。
        /// どちらの最小も守れない（total が小さい）ときは 50:50 にする。
        /// </summary>
        internal static int DistributeLength(int total, int preferred, int minA, int minB)
        {
            if (total < minA + minB)
            {
                return total / 2;
            }
            int value = Math.Min(preferred, total - minB);
            return Math.Max(value, minA);
        }

        /// <summary>
        /// 希望幅・希望高さから、2 つのスプリッタの位置を計算して反映する。ウィンドウの大きさが変わったときに呼ぶ。
        /// </summary>
        private void ApplyLayout()
        {
            if (_layoutAdjusting || WindowState == FormWindowState.Minimized || _preferredLeft == 0)
            {
                return;
            }
            _layoutAdjusting = true;
            try
            {
                LayoutRightPane();   // 右ペイン（F56）の幅を先に決め、残りを左ペインと画像表示部で分ける（FormMain.RightPane.cs）
                SetSplitter(splitContainer1, true, _preferredLeft, Dpi(LeftMin), Dpi(RightMin));
                // ウィンドウを広げた直後は、パネルの中身（左ペインの分割）が新しい幅へ置き直されないことがあるので、明示的に配置する
                splitContainer1.Panel1.PerformLayout();
                FilerPanel filer = ActiveFiler;   // 隠れているパネルは大きさが古いので、見せたときに当てる（ShowActiveFiler）
                SetSplitter(filer.Split, false, filer.PreferredTop, Dpi(TreeMin), Dpi(ListMin));
                filer.Split.PerformLayout();
                FilerPanel right = _rightPane != null && _rightPane.Visible ? RightTabFiler() : null;   // 右ペインのパネルも、上を固定（F56）
                if (right != null && right.Visible)
                {
                    right.Split.PerformLayout();
                    SetSplitter(right.Split, false, right.PreferredTop, Dpi(TreeMin), Dpi(ListMin));
                }
            }
            finally
            {
                _layoutAdjusting = false;
            }
        }

        /// <summary>
        /// スプリッタを、配分の規則に従う位置へ動かす。SplitContainer の最小サイズ（既定 25）を割る場合は何もしない。
        /// </summary>
        private static void SetSplitter(SplitContainer sc, bool vertical, int preferred, int minA, int minB)
        {
            if (sc.Panel1Collapsed || sc.Panel2Collapsed)
            {
                return;   // ペインを隠しているとき（F30）は、分割の位置を持たない
            }
            int total = (vertical ? sc.Width : sc.Height) - sc.SplitterWidth;
            if (total < sc.Panel1MinSize + sc.Panel2MinSize)
            {
                return;   // コントロールが小さすぎる（最小化・初期化中）
            }
            int distance = DistributeLength(total, preferred, minA, minB);
            distance = Math.Max(sc.Panel1MinSize, Math.Min(distance, total - sc.Panel2MinSize));
            if (sc.SplitterDistance != distance)
            {
                sc.SplitterDistance = distance;
            }
        }

        /// <summary>
        /// ユーザーがスプリッタをドラッグした。最小幅の範囲に収めて、希望幅・希望高さとして覚える。
        /// panel が null なら左ペインの幅、そうでなければそのパネルの上の高さ。
        /// </summary>
        private void OnSplitterMoved(FilerPanel panel)
        {
            bool vertical = panel == null;
            bool byUser = _userMovingSplitter;
            _userMovingSplitter = false;
            if (_layoutAdjusting || !byUser)
            {
                return;
            }
            if (vertical)
            {
                _preferredLeft = splitContainer1.SplitterDistance;
            }
            else
            {
                panel.PreferredTop = panel.Split.SplitterDistance;
            }
            ApplyLayout();   // 最小幅を下回る位置へ動かされていたら戻す（ペインが消えない）
            // 最小幅の範囲に収まった結果を、希望として残す
            if (vertical)
            {
                _preferredLeft = splitContainer1.SplitterDistance;
            }
            else if (panel.Visible)
            {
                panel.PreferredTop = panel.Split.SplitterDistance;
            }
        }

        /// <summary>
        /// アドレスバーのテキストボックスを、ツールバーの幅いっぱいに伸ばす（右端に「移動」ボタン）。
        /// </summary>
        private void FitAddressBox()
        {
            int others = toolStrip1.Padding.Horizontal + toolStripButtonMoveDir.Width + toolStripButtonMoveDir.Margin.Horizontal
                         + toolStripTextBoxPath.Margin.Horizontal + 2;
            int width = toolStrip1.Width - others;
            toolStripTextBoxPath.Width = Math.Max(Dpi(AddressBoxMin), width);
        }

        /// <summary>
        /// アドレスバーの置き場所を、設定に合わせる。
        /// 既定はウィンドウ幅いっぱい（ツールバーの上段）。ON のときは左ペインの上端に置き、画像表示部をメニューの直下まで広げる。
        /// </summary>
        private void PlaceAddressBar()
        {
            bool inLeft = AppSettings.Instance.AddressBarInLeftPane;
            SuspendLayout();
            try
            {
                if (inLeft)
                {
                    toolStripContainer1.TopToolStripPanel.Controls.Remove(toolStrip1);
                    toolStrip1.Dock = DockStyle.Top;
                    toolStrip1.Stretch = false;
                    _leftHost.Controls.Add(toolStrip1);   // 後から足した Top のドッキングが先に処理され、残りをパネル（T22）が使う
                    _leftHost.Controls.SetChildIndex(toolStrip1, _leftHost.Controls.Count - 1);
                }
                else
                {
                    _leftHost.Controls.Remove(toolStrip1);
                    toolStrip1.Dock = DockStyle.None;
                    toolStrip1.Stretch = true;
                    toolStripContainer1.TopToolStripPanel.Join(toolStrip1, 1);   // メインバーの下の段（F30）
                }
            }
            finally
            {
                ResumeLayout(true);
            }
            FitAddressBox();
            // 置き場所を変えた直後は、ツールバーの幅がまだ新しい値になっていないことがある。配置が終わってからも、幅を合わせ直す
            // （起動時の最初の配置は、ハンドルがまだ無い。そのときは、ツールバーの SizeChanged が合わせる）
            if (IsHandleCreated)
            {
                BeginInvoke(new Action(() =>
                {
                    toolStrip1.PerformLayout();
                    FitAddressBox();
                }));
            }
        }

        /// <summary>
        /// 終了時に、ペインとウィンドウの大きさを設定へ書く。保存は AppSettings.SaveFile が行う。
        /// </summary>
        private void SaveLayout()
        {
            AppSettings st = AppSettings.Instance;
            st.LeftPaneWidth = _preferredLeft;
            st.TreeHeight = _folderFiler.PreferredTop;   // フォルダのパネル（今までと同じ設定の名前）
            st.ShelfTreeHeight = _shelfFiler.PreferredTop;
            st.SearchTopHeight = _searchFiler.PreferredTop;
            SaveRightPaneLayout();   // 右ペインの幅（F56。FormMain.RightPane.cs）
            Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            st.WindowX = bounds.X;
            st.WindowY = bounds.Y;
            st.WindowWidth = bounds.Width;
            st.WindowHeight = bounds.Height;
            st.WindowMaximized = WindowState == FormWindowState.Maximized;
        }
    }
}
