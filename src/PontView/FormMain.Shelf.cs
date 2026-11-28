using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚（F32）の表示まわり。左ペインのツリーを「フォルダ表示／本棚表示」で切り替える（どちらも FolderTree。T16）。
    /// フォルダ表示のツリーで開くのは、一覧に表示している場所（本棚から切り替えたときは、その場所までツリーを展開する）。
    /// 本棚ツリーは自分の選択を持ち、本棚表示へ切り替えると、一覧はその選択の場所になる。
    /// 本棚表示の間の移動（一覧のダブルクリック・上へ・戻る/進む など）は本棚ツリーの中で行い、無ければフォルダ表示へ切り替える。
    /// </summary>
    public partial class FormMain
    {
        private ShelfDocument _shelfDoc = new ShelfDocument();
        private ShelfTree _shelfTree;
        private Panel _shelfPanel;
        private bool _shelfView;   // 本棚表示か
        private ToolStripMenuItem _folderViewItem, _shelfViewItem;
        private readonly HashSet<Shelf> _checkingShelves = new HashSet<Shelf>();   // 存在の確認中の本棚
        private int _shelfOpenSeq;   // 本棚のツリーで選んだ場所を開く順番（選び直したら、前の結果は使わない）

        /// <summary>本棚を読み込み、本棚表示のツリーとメニューを作る。InitToolbars・InitFileMenu の後に呼ぶ。</summary>
        private void InitShelf()
        {
            _shelfDoc = ShelfStore.Load(out string error);
            if (error != null)
            {
                // 例外の文は長く、ステータスバーに収まらないと表示されないので、要点だけを出す（理由はデバッグ出力。ShelfStore.Load）
                AddStartupNotice("本棚（shelf.json）を読めません。空の本棚で始めます（元のファイルは shelf.json.bad）");   // 起動の復元の後に出す（B60）
            }

            _shelfTree = new ShelfTree(_items, _folderTree.Icons, Font) { ShowHiddenFolders = _folderTree.ShowHiddenFolders };
            _shelfTree.Load(_shelfDoc);
            _shelfTree.NodeSelected += OnShelfNodeSelected;
            _shelfTree.Tree.NodeActivated += (s, e) => OnShelfNodeActivated(e.Node);   // Enter・ダブルクリックで開く（T22 の D3。FormMain.ShelfOpen.cs）
            _shelfTree.ShelfExpanded += shelf => _ = CheckShelfAsync(shelf);
            _shelfTree.EntryNeedsProbe += node => _ = OpenNetworkEntryAsync(node, true, false);   // 展開だけ（開くのは Enter・ダブルクリック。T22）
            _shelfTree.Message += text => _statusLabel.Text = text;

            // 本棚のパネルの上に置く（T22）
            _shelfPanel = new Panel { Dock = DockStyle.Fill };   // 見せる・隠すは、本棚のパネルごと（T22）
            _shelfPanel.Controls.Add(_shelfTree.Tree);
            _shelfPanel.Controls.Add(BuildShelfBar());   // Fill の後に足した Top が、先に上端へ付く
            _shelfFiler.TopHost.Controls.Add(_shelfPanel);

            // メニュー「表示」の先頭に「フォルダ」「本棚」
            _folderViewItem = new ToolStripMenuItem("フォルダ(&F)") { Checked = true };
            _folderViewItem.Click += (s, e) => OnFolderViewClicked();   // 検索の結果の画像を表示中なら、そのフォルダを開く（F70。FormMain.Search.cs）
            _shelfViewItem = new ToolStripMenuItem("本棚(&H)");
            _shelfViewItem.Click += (s, e) => OnShelfViewClicked();
            _viewMenu.DropDownItems.Insert(0, _folderViewItem);
            _viewMenu.DropDownItems.Insert(1, _shelfViewItem);
            _viewMenu.DropDownItems.Insert(2, new ToolStripSeparator());

            InitShelfMenu();   // 右クリック・キー・ドラッグ＆ドロップ（FormMain.ShelfMenu.cs）
            InitShelfList();   // 本棚を選んだときの一覧（F40、FormMain.ShelfList.cs）
        }

        // ---- 表示の切り替え ----

        /// <summary>
        /// フォルダ表示（false）と本棚表示（true）を切り替え、一覧をその表示のツリーの選択の場所にする。
        /// 検索表示（F38）からも、これで戻る（一覧は検索の結果から、ツリーの選択の場所になる）。
        /// </summary>
        private void SetShelfView(bool shelf)
        {
            if (shelf && _rightPane != null && ShelfOnRight)
            {
                ShowRightTab(_shelfFiler, true);   // 本棚を右に置いているときは、右ペインの本棚へ（F56 の D8）
                return;
            }
            if (_shelfPanel == null || (_shelfView == shelf && !_searchView))
            {
                return;
            }
            bool treeHadFocus = _folderTree.ContainsFocus || _shelfPanel.ContainsFocus || (_searchPanel?.ContainsFocus ?? false);
            bool fromSearch = _searchView;
            LeaveSearchView();   // 検索表示なら、結果の一覧と場所の列を片づける（FormMain.Search.cs）
            _shelfView = shelf;
            ApplyFilerPanels();
            if (treeHadFocus)
            {
                FocusActiveTree();   // 隠れたツリーにフォーカスを残さない
            }
            if (!fromSearch && !shelf && _location != null)
            {
                // 本棚のパネルから戻った。フォルダのツリーと一覧は場所を持ったまま（本棚のパネルは場所を変えない。T22）。
                // タイトルだけ、場所の名前に戻す
                UpdateTitle();
            }
            else
            {
                ShowActiveTreeSelection();
            }
            UpdateShelfBar();
            UpdateNavButtons();
        }


        /// <summary>本棚ツリーを表示しているか（本棚表示で、検索表示ではない）。</summary>
        private bool ShelfTreeActive => _shelfView && !_searchView;

        /// <summary>表示中のツリー（本棚ツリーか、フォルダ表示のツリー）にフォーカスを移す。</summary>
        private void FocusActiveTree()
        {
            if (_searchView)
            {
                return;
            }
            if (_shelfView)
            {
                _shelfTree.Focus();
            }
            else
            {
                _folderTree.FocusTree();
            }
        }

        /// <summary>表示中のツリーで選んでいる場所を、一覧に出す。</summary>
        private void ShowActiveTreeSelection()
        {
            if (_shelfView)
            {
                OnShelfNodeSelected(_shelfTree.SelectedNode);
                return;
            }
            if (_folderTree.SelectedItem is ViewItem item)
            {
                ShowLocation(item);
            }
            else
            {
                ClearLocation("");   // 場所が無いので、タイトルは「PontView 0.1.0」だけ（F55）
            }
        }

        /// <summary>
        /// フォルダの一覧を空にし、画像の表示を消す（検索表示への切り替え・検索表示からの戻り・場所の無いとき）。
        /// 場所が無いので、外部の変更の監視（B24）も止める。title はタイトルの本体（末尾のアプリ名とバージョンは SetTitle が付ける）。
        /// 本棚の一覧は変えない（本棚のパネルは場所を持たない。T22）。
        /// </summary>
        private void ClearLocation(string title)
        {
            OnNavigatedByUser();
            CancelPendingRefresh();
            StopWatching();
            _listCts?.Cancel();   // 読み込み中の場所の列挙を止める（FormMain.Location.cs）
            _listCts = null;
            ClearFolderRows();
            _location = null;
            ClearPicture();
            InvalidatePageList();   // ページ送りの対象（キャッシュ）を捨て、位置表示を「- / -」にする
            toolStripTextBoxPath.Text = "";
            SetTitle(title);
        }

        // ---- 移動の経路 ----

        /// <summary>
        /// 場所へ移動する（一覧のダブルクリック・書庫の展開 F21・戻る/進む）。本棚表示なら本棚ツリーの中で探し、
        /// 見つからなければフォルダ表示へ切り替えて移動する。
        /// </summary>
        private bool GoToLocation(ViewItem item)
        {
            return item != null && GoToLocation(item.FullPath);
        }

        private bool GoToLocation(string path)
        {
            if (_searchView)
            {
                // 検索表示からは、フォルダ表示へ切り替えて移動する（F38）。ツリーで同じ場所を選んでいて選択の通知が来ないときは、その場所を出す
                LeaveSearchViewForOpen();
                _ = GoToFolderTreeLocationAsync(path);
                return true;
            }
            if (_shelfView)
            {
                SetShelfView(false);   // 本棚のパネルは場所を持たないので、フォルダのパネルで移動する（T22）
            }
            return NavigateToPath(path);
        }

        /// <summary>検索表示から、フォルダ表示のツリーで場所へ移動する。ツリーで同じ場所を選んでいて選択の通知が来ないときは、その場所を出す。</summary>
        private async Task GoToFolderTreeLocationAsync(string path)
        {
            if (!await NavigateToPathAsync(path))
            {
                _statusLabel.Text = $"移動できません: {path}";
            }
            if (_location == null)
            {
                ShowActiveTreeSelection();
            }
        }

        /// <summary>アドレスバー・ドロップ・「開く」での移動の前に呼ぶ。本棚表示なら、フォルダ表示へ切り替える（Leeyes と同じ）。</summary>
        private void SwitchToFolderViewForOpen()
        {
            SetShelfView(false);
        }

        /// <summary>本棚表示で、ひとつ上（ツリーの親のノード）へ。</summary>
        private void GoUpInShelf()
        {
            FolderNode from = _shelfTree.SelectedNode;
            FolderNode parent = from?.Parent;
            if (parent != null)
            {
                _shelfTree.Select(parent);   // 本棚の一覧は、その本棚の登録項目のまま、元の登録項目を選ぶ（OnShelfNodeSelected）
            }
        }

        // ---- 存在の確認 ----

        /// <summary>本棚の登録項目の存在を背景で確かめ、結果をツリーへ反映する（灰色）。同じ本棚の確認は重ねない。</summary>
        private async Task CheckShelfAsync(Shelf shelf)
        {
            if (shelf == null || !_checkingShelves.Add(shelf))
            {
                return;
            }
            try
            {
                List<ShelfEntry> entries = shelf.Entries.ToList();
                List<string> paths = entries.Select(e => e.Path).ToList();
                ShelfEntryState[] states = await Task.Run(() => ShelfEntryChecker.CheckAll(paths, CancellationToken.None));
                ApplyStates(shelf, entries, states);
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.Shelf", "本棚の確認に失敗", ex);
                _statusLabel.Text = $"本棚の項目を確かめられません: {ex.Message}";
            }
            finally
            {
                _checkingShelves.Remove(shelf);
            }
        }

        /// <summary>確認の結果を反映する。確かめている間に外された項目は除く。</summary>
        private void ApplyStates(Shelf shelf, List<ShelfEntry> entries, ShelfEntryState[] states)
        {
            if (IsDisposed)
            {
                return;
            }
            var current = new HashSet<ShelfEntry>(shelf.Entries);
            for (int i = 0; i < entries.Count; i++)
            {
                if (current.Contains(entries[i]) && states[i] != ShelfEntryState.Unknown)
                {
                    _shelfTree.SetState(entries[i], states[i]);
                }
            }
            UpdateShelfListStates();   // 本棚の一覧の灰色・種類も合わせる（F40）
        }

        // ---- 起動時の復元と終了時の保存（#5） ----

        /// <summary>
        /// 本棚表示で終了していたら、本棚表示にして、前回の本棚・登録項目を選ぶ（下の階層までは戻さない）。
        /// ネットワークの登録項目は自動では開かず、本棚を選ぶ。前回の場所の復元（RestoreLastLocationAsync）より先に呼ぶ。
        /// </summary>
        private void RestoreShelfView()
        {
            AppSettings settings = AppSettings.Instance;
            if (settings.FilerView != FilerView.Shelf || _shelfDoc.Shelves.Count == 0)
            {
                return;
            }
            int shelfIndex = settings.LastShelfIndex >= 0 && settings.LastShelfIndex < _shelfDoc.Shelves.Count ? settings.LastShelfIndex : 0;
            Shelf shelf = _shelfDoc.Shelves[shelfIndex];
            SetShelfView(true);
            FolderNode target = _shelfTree.FindShelfNode(shelf);
            _shelfTree.Expand(target);
            int entryIndex = shelfIndex == settings.LastShelfIndex ? settings.LastShelfEntryIndex : -1;
            string message = null;
            if (entryIndex >= 0 && entryIndex < shelf.Entries.Count)
            {
                ShelfEntry entry = shelf.Entries[entryIndex];
                if (ShelfEntryChecker.IsNetwork(entry.Path))
                {
                    message = $"前回の登録項目（ネットワーク）は自動では開きませんでした: {entry.DisplayName}";
                }
                else
                {
                    target = _shelfTree.FindEntryNode(entry);
                }
            }
            _shelfTree.Select(target);
            if (message != null)
            {
                _statusLabel.Text = message;
            }
        }

        /// <summary>終了時に、表示（フォルダ／本棚）と、本棚表示で選んでいた本棚・登録項目の番号を設定へ記録する（パスは入れない）。</summary>
        private void SaveShelfViewState()
        {
            AppSettings settings = AppSettings.Instance;
            bool shelfView = _searchView ? _shelfBeforeSearch : _shelfView;   // 検索表示は残さず、その前の表示で起動する（F38）
            settings.FilerView = shelfView ? FilerView.Shelf : FilerView.Folder;
            FolderNode selected = _shelfTree?.SelectedNode;
            Shelf shelf = ShelfTree.ShelfOf(selected);
            ShelfEntry entry = ShelfTree.EntryOf(ShelfTree.EntryNodeOf(selected));
            settings.LastShelfIndex = shelf != null ? _shelfDoc.Shelves.IndexOf(shelf) : -1;
            settings.LastShelfEntryIndex = shelf != null && entry != null ? shelf.Entries.IndexOf(entry) : -1;
        }

        /// <summary>前回の場所として保存する、フォルダ表示の場所（本棚表示のときは、隠れているフォルダ表示のツリーの選択）。</summary>
        private string FolderViewLocation()
        {
            return _shelfView || _searchView ? FolderTreeSelectedPath() : _location?.FullPath;
        }
    }
}
