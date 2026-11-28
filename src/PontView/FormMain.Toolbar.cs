using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// ツールバー（F30）。メインバー（フォルダの移動・更新・並び順・ペインの表示・設定）と、
    /// イメージバー（画像表示部の上端。ページ送り・位置表示・フィット・表示を戻す・全画面・コピー）。アイコンのみ、ツールチップにキーを併記する。
    /// フィットのボタンは表示モードのメニュー（F61。FormMain.Zoom.cs）、全画面のボタンは FormMain.FullScreen.cs。
    /// </summary>
    public partial class FormMain
    {
        private ToolStrip _mainBar;
        private ToolStrip _imageBar;
        private ToolStripSplitButton _backButton, _forwardButton;
        private ToolStripButton _upButton, _prevFolderButton, _nextFolderButton;
        private ToolStripButton _treePaneButton, _listPaneButton;
        private ToolStripButton _folderViewButton, _shelfViewButton;   // フォルダ表示・本棚表示の切り替え（F32）
        private ToolStripMenuItem _treePaneItem, _listPaneItem;
        private ToolStripLabel _positionLabel;
        private ToolStripButton _firstButton, _prevPageButton, _nextPageButton, _lastButton;

        // 移動の履歴（戻る・進む）
        private const int HistoryMax = 50;
        private const int HistoryMenuMax = 15;
        private readonly List<string> _history = new List<string>();
        private readonly List<string> _historyNames = new List<string>();   // メニューに出す名前（履歴の並行リスト）
        private readonly List<ViewItem> _historyItems = new List<ViewItem>();  // 場所そのもの（デスクトップなど、パスの文字列では移動できない場所のため）
        private int _historyIndex = -1;
        private bool _historyNavigating;   // 履歴からの移動中（履歴に足さない）

        /// <summary>メインバーとイメージバーを作る。メニュー「表示」の作成（InitSortPaging）の後、InitPaneLayout の前に呼ぶ。</summary>
        private void InitToolbars()
        {
            BuildMainBar();
            BuildImageBar();

            // キー: Alt+←・→・↑（エクスプローラと同じ、戻る・進む・上へ）
            KeyDown += (s, e) =>
            {
                if (!e.Alt || e.Control || e.Shift)
                {
                    return;
                }
                if (e.KeyCode == Keys.Left) { e.Handled = true; e.SuppressKeyPress = true; GoHistoryStep(-1); }
                else if (e.KeyCode == Keys.Right) { e.Handled = true; e.SuppressKeyPress = true; GoHistoryStep(+1); }
                else if (e.KeyCode == Keys.Up) { e.Handled = true; e.SuppressKeyPress = true; GoUp(); }
            };

            // ペインの表示（メニュー「表示」のチェックを正とし、ボタンは同じ状態を示す）
            _treePaneItem = new ToolStripMenuItem("ツリーを表示(&T)") { CheckOnClick = true, Checked = AppSettings.Instance.ShowTreePane };
            _listPaneItem = new ToolStripMenuItem("一覧を表示(&I)") { CheckOnClick = true, Checked = AppSettings.Instance.ShowListPane };
            _treePaneItem.CheckedChanged += (s, e) => OnPaneItemChanged();
            _listPaneItem.CheckedChanged += (s, e) => OnPaneItemChanged();
            _viewMenu.DropDownItems.Add(new ToolStripSeparator());
            _viewMenu.DropDownItems.Add(_treePaneItem);
            _viewMenu.DropDownItems.Add(_listPaneItem);
            InitParentListToggle();   // ツリーの代わりに親フォルダの一覧（FormMain.ParentList.cs。F83）
            ApplyPaneVisibility();
            UpdateNavButtons();
            UpdateImageBar();
            InitHistoryInput();   // Backspace・マウスの戻る／進むボタン（F48、FormMain.HistoryInput.cs）
        }

        private void BuildMainBar()
        {
            _mainBar = new ToolStrip
            {
                GripStyle = ToolStripGripStyle.Hidden,
                Stretch = true,
                RenderMode = ToolStripRenderMode.System,
                ImageScalingSize = new Size(16, 16)
            };

            _backButton = new ToolStripSplitButton(ToolGlyphs.Back) { Font = ToolGlyphs.IconFont, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "戻る (Alt+←)", AccessibleName = "戻る (Alt+←)", AutoToolTip = false };   // 読み上げ名は B33
            _backButton.ButtonClick += (s, e) => GoHistoryStep(-1);
            _backButton.DropDownOpening += (s, e) => FillHistoryMenu(_backButton, -1);
            _forwardButton = new ToolStripSplitButton(ToolGlyphs.Forward) { Font = ToolGlyphs.IconFont, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "進む (Alt+→)", AccessibleName = "進む (Alt+→)", AutoToolTip = false };
            _forwardButton.ButtonClick += (s, e) => GoHistoryStep(+1);
            _forwardButton.DropDownOpening += (s, e) => FillHistoryMenu(_forwardButton, +1);
            _backButton.DropDownItems.Add(new ToolStripMenuItem("..."));
            _forwardButton.DropDownItems.Add(new ToolStripMenuItem("..."));

            _upButton = ToolGlyphs.Button(ToolGlyphs.Up, "ひとつ上の階層へ (Alt+↑)");
            _upButton.Click += (s, e) => GoUp();
            var refresh = ToolGlyphs.Button(ToolGlyphs.Refresh, "最新の情報に更新 (F5)");   // F5 は一覧で（B53）
            refresh.Click += (s, e) => RefreshParentAndList();   // 親フォルダの一覧も読み直す（F83）
            _prevFolderButton = ToolGlyphs.Button(ToolGlyphs.PrevFolder, "前のフォルダ／書庫（ツリーの↑キーと同じ）");
            _prevFolderButton.Click += (s, e) => MoveTreeSelection(-1);
            _nextFolderButton = ToolGlyphs.Button(ToolGlyphs.NextFolder, "次のフォルダ／書庫（ツリーの↓キーと同じ）");
            _nextFolderButton.Click += (s, e) => MoveTreeSelection(+1);

            // フォルダ表示・本棚表示（Leeyes のメインバーと同じく、押した状態で今の表示が分かる。F32）
            _folderViewButton = ToolGlyphs.Button(ToolGlyphs.FolderView, "フォルダ表示");
            _folderViewButton.Checked = true;
            _folderViewButton.Click += (s, e) => OnFolderViewClicked();   // F70
            _shelfViewButton = ToolGlyphs.Button(ToolGlyphs.ShelfView, "本棚表示");
            _shelfViewButton.Click += (s, e) => OnShelfViewClicked();

            // 並べ替え: 開くたびに、今の並び設定のチェックつきで作る（メニュー「表示」の並べ替えと同じ内容）
            var sort = new ToolStripDropDownButton(ToolGlyphs.Sort) { Font = ToolGlyphs.IconFont, DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "並べ替え", AccessibleName = "並べ替え", AutoToolTip = false, ShowDropDownArrow = true };
            sort.DropDownItems.Add(new ToolStripMenuItem("..."));
            sort.DropDownOpening += (s, e) =>
            {
                sort.DropDownItems.Clear();
                foreach (ToolStripItem item in BuildSortSubMenu().DropDownItems.Cast<ToolStripItem>().ToList())
                {
                    sort.DropDownItems.Add(item);
                }
            };

            _treePaneButton = ToolGlyphs.Button(ToolGlyphs.TreePane, "ツリーの表示・非表示");
            _treePaneButton.CheckOnClick = true;
            _treePaneButton.Click += (s, e) => _treePaneItem.Checked = _treePaneButton.Checked;
            _listPaneButton = ToolGlyphs.Button(ToolGlyphs.ListPane, "一覧の表示・非表示");
            _listPaneButton.CheckOnClick = true;
            _listPaneButton.Click += (s, e) => _listPaneItem.Checked = _listPaneButton.Checked;

            var settings = ToolGlyphs.Button(ToolGlyphs.Settings, "設定 (Ctrl+,)");
            settings.Click += (s, e) => OpenSettings();   // FormMain.Settings.cs

            _mainBar.Items.AddRange(new ToolStripItem[]
            {
                _backButton, _forwardButton, _upButton, refresh,
                new ToolStripSeparator(),
                _folderViewButton, _shelfViewButton,
                new ToolStripSeparator(),
                _prevFolderButton, _nextFolderButton,
                new ToolStripSeparator(),
                sort,
                new ToolStripSeparator(),
                _treePaneButton, _listPaneButton,
                new ToolStripSeparator(),
                settings
            });
            toolStripContainer1.TopToolStripPanel.Join(_mainBar, 0);
        }

        private void BuildImageBar()
        {
            _imageBar = new ToolStrip
            {
                GripStyle = ToolStripGripStyle.Hidden,
                Dock = DockStyle.Top,
                RenderMode = ToolStripRenderMode.System
            };
            _firstButton = ToolGlyphs.Button(ToolGlyphs.First, "最初の画像 (Home)");
            _firstButton.Click += (s, e) => Page(PageCommand.First);
            _prevPageButton = ToolGlyphs.Button(ToolGlyphs.PrevPage, "前の画像 (←)");
            _prevPageButton.Click += (s, e) => Page(PageCommand.Prev);
            _positionLabel = new ToolStripLabel("- / -") { AutoSize = false, Width = 90, TextAlign = ContentAlignment.MiddleCenter, ToolTipText = "表示中の画像の位置 / 画像の数" };
            _nextPageButton = ToolGlyphs.Button(ToolGlyphs.NextPage, "次の画像 (→)");
            _nextPageButton.Click += (s, e) => Page(PageCommand.Next);
            _lastButton = ToolGlyphs.Button(ToolGlyphs.Last, "最後の画像 (End)");
            _lastButton.Click += (s, e) => Page(PageCommand.Last);

            ToolStripDropDownButton fit = NewFitButton();   // 表示モード（FormMain.Zoom.cs。F61）
            ToolStripButton resetView = NewResetViewButton();     // 表示を戻す（FormMain.Zoom.cs。F61 の D19）
            ToolStripButton fullScreen = NewFullScreenButton();   // 表示モードの右（FormMain.FullScreen.cs。F61 の D18）
            var copy = ToolGlyphs.Button(ToolGlyphs.Copy, "表示中の画像をクリップボードにコピー");
            copy.Click += (s, e) => CopyShownImage();

            _imageBar.Items.AddRange(new ToolStripItem[]
            {
                _firstButton, _prevPageButton, _positionLabel, _nextPageButton, _lastButton,
                new ToolStripSeparator(),
                fit
            });
            _imageBar.Items.AddRange(NewTileButtons());   // 表示モードの右（FormMain.Tile.cs。F90）
            _imageBar.Items.AddRange(new ToolStripItem[]
            {
                resetView, fullScreen, copy
            });
            splitContainer1.Panel2.Controls.Add(_imageBar);   // 画像表示部（Fill）の上端に置く
        }

        // ---- 移動の履歴・上へ・前後のフォルダ ----

        /// <summary>場所を移動したとき、履歴に足す（履歴からの移動中は足さない）。進む側の履歴は捨てる。</summary>
        private void RecordHistory(ViewItem location)
        {
            if (_historyNavigating || location == null)
            {
                return;
            }
            string path = location.FullPath;
            if (string.IsNullOrEmpty(path) || (_historyIndex >= 0 && string.Equals(_history[_historyIndex], path, StringComparison.OrdinalIgnoreCase)))
            {
                UpdateNavButtons();
                return;
            }
            if (_historyIndex < _history.Count - 1)
            {
                _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
                _historyNames.RemoveRange(_historyIndex + 1, _historyNames.Count - _historyIndex - 1);
                _historyItems.RemoveRange(_historyIndex + 1, _historyItems.Count - _historyIndex - 1);
            }
            _history.Add(path);
            _historyNames.Add(location.DisplayName);
            _historyItems.Add(location);
            if (_history.Count > HistoryMax)
            {
                _history.RemoveAt(0);
                _historyNames.RemoveAt(0);
                _historyItems.RemoveAt(0);
            }
            _historyIndex = _history.Count - 1;
            UpdateNavButtons();
        }

        /// <summary>
        /// 「戻る」の行き先。検索表示（F38）は履歴に積まないので、検索中の今の位置は検索の前の場所。
        /// 検索中は、そこへ戻る（B44）。それ以外は、今の位置の 1 つ前。
        /// </summary>
        private int BackTarget()
        {
            return _searchView ? _historyIndex : _historyIndex - 1;
        }

        /// <summary>
        /// 履歴の index 番目の場所へ移動する（▾の一覧から選んだとき。無い場所でも飛ばさない）。検索表示なら、検索の前の表示に戻してから移る（B44）。
        /// 戻る・進むのボタン・キーは、無い場所を飛ばす GoHistoryStep（F88、FormMain.HistorySkip.cs）。
        /// </summary>
        private async void GoHistory(int index)
        {
            if (_searchView && index == _historyIndex)
            {
                SetShelfView(_shelfBeforeSearch);   // 検索の前の場所へは、表示を戻すだけ（履歴が空でも戻れる）
                return;
            }
            if (index < 0 || index >= _history.Count)
            {
                return;
            }
            _historyMoveSerial++;   // 飛ばしながら試している途中の移動があれば、そちらは続きを試さない
            string shown = _history[index];
            if (!await TryGoHistoryAsync(index, _location))
            {
                _statusLabel.Text = $"移動できません: {shown}";
            }
        }

        /// <summary>
        /// 履歴の index 番目の場所へ 1 回だけ移る（知らせは出さない）。移れたら true で、履歴の位置をそこにする。
        /// 無い場所（LooksNavigable でない）は、表示を切り替えずに false。from はさっきまでの場所（着いた一覧でその行を選ぶ。F85）。
        /// </summary>
        private async Task<bool> TryGoHistoryAsync(int index, ViewItem from)
        {
            if (index < 0 || index >= _history.Count)
            {
                return false;
            }
            string path = _historyItems[index]?.FullPath ?? _history[index];
            if (!LooksNavigable(path))
            {
                return false;
            }
            _historyNavigating = true;
            bool moved = false;
            try
            {
                if (_searchView)
                {
                    SetShelfView(_shelfBeforeSearch);   // 隠れたツリーで移っても一覧に出ないので、先に検索表示をやめる
                }
                // 本棚表示は場所を持たないので、フォルダ表示へ切り替えて移る（T22）。
                // フォルダ表示のツリーの移動は背景で経路を調べるので、終わりを待つ（その間の選択の通知を履歴に残さないため。T16）
                if (_shelfView)
                {
                    SetShelfView(false);
                }
                RememberHistoryFrom(from, path);   // 着いた一覧で、さっきまでの場所の行を選ぶ（F85、FormMain.SelectAfterUp.cs）
                moved = await NavigateToPathAsync(path);
                if (moved)
                {
                    _historyIndex = index;
                }
                else
                {
                    ForgetUpFrom();
                }
            }
            finally
            {
                _historyNavigating = false;
            }
            UpdateNavButtons();
            return moved;
        }

        /// <summary>戻る・進むのボタンの▾の一覧を、履歴から作る（近い順、最大 15 件）。direction は -1（戻る側）か +1（進む側）。</summary>
        private void FillHistoryMenu(ToolStripSplitButton button, int direction)
        {
            button.DropDownItems.Clear();
            int count = 0;
            int start = _searchView && direction < 0 ? _historyIndex : _historyIndex + direction;   // 検索中の戻る側は、検索の前の場所から（B44）
            for (int i = start; i >= 0 && i < _history.Count && count < HistoryMenuMax; i += direction, count++)
            {
                int target = i;
                string path = _history[i];
                var item = new ToolStripMenuItem(ShortenPath(_historyNames[i], path)) { ToolTipText = path };
                item.Click += (s, e) => GoHistory(target);
                button.DropDownItems.Add(item);
            }
            if (count == 0)
            {
                button.DropDownItems.Add(new ToolStripMenuItem("（履歴なし）") { Enabled = false });
            }
        }

        /// <summary>履歴のメニューの表示。名前（デスクトップなど）と、長いパスは末尾を残して省略したパス。</summary>
        private static string ShortenPath(string name, string path)
        {
            const int max = 60;
            string shown = path.StartsWith("::") ? "" : (path.Length <= max ? path : "..." + path.Substring(path.Length - (max - 3)));
            return shown.Length == 0 ? name : $"{name}    {shown}";
        }

        /// <summary>ひとつ上の階層（親のフォルダ。書庫の最上位は、書庫のあるフォルダ）へ移動する。</summary>
        private void GoUp()
        {
            if (_shelfView)
            {
                GoUpInShelf();   // 本棚ツリーの親のノードへ（登録項目の上は本棚。F32）
                return;
            }
            ViewItem parent = _location?.Parent;
            if (parent != null)
            {
                RememberUpFrom(_location);   // 親の一覧で、今の場所の行を選ぶ（F43、FormMain.SelectAfterUp.cs）
                if (!NavigateToPath(parent.FullPath))
                {
                    ForgetUpFrom();
                }
            }
        }

        /// <summary>
        /// ツリーの上のノード（direction=-1）・下のノード（+1）へ移動する。ツリーにフォーカスがあるときの↑・↓キーと同じで、
        /// 見えているノードを、ツリーの表示順に 1 つずつ進む（展開中のフォルダ・書庫は、中の子から）。
        /// </summary>
        private void MoveTreeSelection(int direction)
        {
            if (!_shelfView && !_searchView)
            {
                if (ParentListShown)
                {
                    MoveParentSelection(direction);   // 親フォルダの一覧の並びで（F83 の D8）
                    return;
                }
                _folderTree.SelectAdjacent(direction);   // フォルダ表示のツリー（T16）
                return;
            }
            if (ShelfTreeActive)
            {
                _shelfTree.Tree.SelectAdjacent(direction);   // 本棚表示なら本棚ツリー（F32）
            }
        }

        /// <summary>戻る・進む・上へ・前後のフォルダの、使える・使えないを更新する。</summary>
        private void UpdateNavButtons()
        {
            if (_backButton == null)
            {
                return;
            }
            _backButton.Enabled = _searchView || _historyIndex > 0;   // 検索中は、検索の前の表示へいつでも戻れる（B44）
            _forwardButton.Enabled = _historyIndex >= 0 && _historyIndex < _history.Count - 1;
            ViewItem current = _location;
            FolderNode selected = ShelfTreeActive ? _shelfTree.SelectedNode : null;
            _upButton.Enabled = _shelfView ? selected?.Parent != null : current?.Parent != null;
            if (_shelfView || _searchView)
            {
                _prevFolderButton.Enabled = ShelfTreeActive && _shelfTree.Tree.HasAdjacent(-1);
                _nextFolderButton.Enabled = ShelfTreeActive && _shelfTree.Tree.HasAdjacent(+1);
            }
            else if (ParentListShown && _parentList != null)
            {
                _prevFolderButton.Enabled = CanMoveParent(-1);   // 親フォルダの一覧（F83 の D8）
                _nextFolderButton.Enabled = CanMoveParent(+1);
            }
            else
            {
                _prevFolderButton.Enabled = _folderTree.HasAdjacent(-1);   // フォルダ表示のツリー（T16）
                _nextFolderButton.Enabled = _folderTree.HasAdjacent(+1);
            }
            UpdateImageCheckCommands();   // 破損のチェックのボタン（F8。本棚の一覧では使えない）
        }

        // ---- ペインの表示 ----

        /// <summary>メニューのチェックが変わった。ボタンの状態を合わせ、設定へ記録して、ペインを反映する。</summary>
        private void OnPaneItemChanged()
        {
            AppSettings.Instance.ShowTreePane = _treePaneItem.Checked;
            AppSettings.Instance.ShowListPane = _listPaneItem.Checked;
            ApplyPaneVisibility();
        }

        /// <summary>ツリー・一覧の表示を、設定どおりにする。両方隠れるときは、左のペインごと隠して画像表示部を広げる。</summary>
        private void ApplyPaneVisibility()
        {
            bool tree = AppSettings.Instance.ShowTreePane;
            bool list = AppSettings.Instance.ShowListPane;
            _treePaneButton.Checked = tree;
            _listPaneButton.Checked = list;
            splitContainer1.Panel1Collapsed = (!tree && !list) || LeftAutoHide;   // 自動的に隠すときは、左ペインは重ねて出す（F57）
            if (tree || list)
            {
                // 片方だけのときは、その 1 つが左ペインを使う（SplitContainer は両方の折りたたみを同時にできない）
                foreach (FilerPanel panel in FilerPanels)   // 左ペインのパネルに同じく当てる（T22 の D7・F56 の D13）
                {
                    if (panel.Parent != _leftHost)
                    {
                        panel.Split.Panel1Collapsed = false;   // 右ペインのパネルは、いつも上と一覧の両方を出す
                        panel.Split.Panel2Collapsed = false;
                        continue;
                    }
                    panel.Split.Panel2Collapsed = false;
                    panel.Split.Panel1Collapsed = !tree;
                    panel.Split.Panel2Collapsed = !list;
                }
            }
            ApplyParentListVisibility();   // 上はツリーか親フォルダの一覧か（F83）
            ApplyLeftEdgeTab(tree || list);   // 左の端のタブ（F57。FormMain.AutoHide.cs）
            ApplyLayout();
        }

        // ---- イメージバー ----

        /// <summary>イメージバーの、位置表示（n / m）とボタンの使える・使えないを更新する。</summary>
        private void UpdateImageBar()
        {
            UpdateStatusInfo();   // ステータスバーの情報の欄も、同じ時に更新する（F47）
            UpdatePageSeek();     // ページのシークバーも（F53）
            if (_imageBar == null)
            {
                return;
            }
            List<ListRow> items = GetPageItems();
            int index = -1;
            if (_currentRow != null)
            {
                index = GetCurrentIndex();
            }
            _positionLabel.Text = PagePositionText(items.Count, index);   // タイル表示の間は範囲（F90）
            bool any = items.Count > 0;
            _firstButton.Enabled = _prevPageButton.Enabled = _nextPageButton.Enabled = _lastButton.Enabled = any;
        }

        /// <summary>表示中の画像を、クリップボードへコピーする。</summary>
        private void CopyShownImage()
        {
            if (_tileMode)
            {
                CopyTiles();   // 並べた絵を 1 枚で（F90。FormMain.TileLoad.cs）
                return;
            }
            Image video = TakeVideoFrame(out bool isVideo);   // 動画は表示中のフレーム（FormMain.Playback.cs）
            if (isVideo && video == null)
            {
                _statusLabel.Text = "この動画の画像はコピーできません";
                return;
            }
            Image image = video ?? pictureBox1.Image;
            if (image == null)
            {
                return;
            }
            try
            {
                using (var copy = new Bitmap(image))
                {
                    Clipboard.SetImage(copy);
                }
                _statusLabel.Text = "表示中の画像をコピーしました";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"画像をコピーできません: {ex.Message}";
            }
            finally
            {
                video?.Dispose();   // 動画のフレームは、コピーのために作ったもの
            }
        }
    }
}
