using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// Everything を使った検索（F38）。左ペインの上を「検索表示」にすると、ツリーの代わりに検索ペインを出し、
    /// 結果を一覧に、今と同じ列（＋場所）で出す。結果の行（ListRow）の Tag は SearchHit（CShItem は作らない）。
    /// 結果の画像は一覧から選んで表示し、ページ送りは結果の中で行う。フォルダ・書庫はフォルダ表示へ切り替えて開く。
    /// ここは表示の切り替え・場所の列・結果を開く処理。検索の実行と結果の一覧は FormMain.SearchRun.cs。
    /// </summary>
    public partial class FormMain
    {
        private const int SearchMax = 10000;               // 結果の上限（全件数は別に出す）
        private const int SearchNoReplyMilliseconds = 5000;   // これを過ぎても Everything が応答しなければ知らせる

        private SearchPanel _searchPanel;
        private bool _searchView;            // 検索表示か
        private bool _shelfBeforeSearch;     // 検索表示にする前が本棚表示だったか（終了時に、その表示を残す）
        private ToolStripMenuItem _searchViewItem;
        private ToolStripMenuItem _sortLocationItem;
        private ToolStripButton _searchViewButton;
        private readonly FileKindCache _fileKinds = new FileKindCache();

        private SearchHit[] _searchHits = Array.Empty<SearchHit>();   // 前回の検索の結果（アプリを終了するまで残す。保存しない）
        private string _searchTitle = "";      // 結果の検索語（タイトルに出す）
        private string _searchSummary = "";    // 結果の件数と時間（状態の行に出す）
        private CancellationTokenSource _searchCts;
        private int _searchSeq;                // 最後に頼んだ検索の番号（古い結果を出さない）

        /// <summary>検索ペイン・メニュー・ボタンを作る。InitShelf・InitToolbars・InitSortPaging の後に呼ぶ。</summary>
        private void InitSearch()
        {
            AppSettings settings = AppSettings.Instance;
            _searchPanel = new SearchPanel();   // 見せる・隠すは、検索のパネルごと（T22）
            _searchPanel.UnderLocation = settings.SearchUnderLocation;
            _searchPanel.SearchPictures = settings.SearchPictures;
            _searchPanel.SearchArchives = settings.SearchArchives;
            _searchPanel.SearchFolders = settings.SearchFolders;
            _searchPanel.MatchCase = settings.SearchMatchCase;
            _searchPanel.WholeWord = settings.SearchWholeWord;
            _searchPanel.MatchPath = settings.SearchMatchPath;
            _searchPanel.Regex = settings.SearchRegex;
            _searchPanel.Diacritics = settings.SearchDiacritics;
            _searchPanel.SearchRequested += (s, e) => _ = RunSearchAsync();
            _searchPanel.QueryIdle += (s, e) => OnSearchQueryIdle();   // 入力中の自動検索（FormMain.SearchRun.cs）
            _searchPanel.StartEverythingRequested += (s, e) => StartEverything();
            _searchPanel.MoveToResultsRequested += (s, e) => FocusSearchResults();
            _searchPanel.OptionsChanged += (s, e) =>
            {
                settings.SearchUnderLocation = _searchPanel.UnderLocation;
                settings.SearchPictures = _searchPanel.SearchPictures;
                settings.SearchArchives = _searchPanel.SearchArchives;
                settings.SearchFolders = _searchPanel.SearchFolders;
                settings.SearchMatchCase = _searchPanel.MatchCase;
                settings.SearchWholeWord = _searchPanel.WholeWord;
                settings.SearchMatchPath = _searchPanel.MatchPath;
                settings.SearchRegex = _searchPanel.Regex;
                settings.SearchDiacritics = _searchPanel.Diacritics;
                OnSearchOptionsChanged();
            };
            _searchFiler.TopHost.Controls.Add(_searchPanel);
            InitSearchPresets();   // 検索欄の下の「プリセット ▾」（F86、FormMain.SearchPreset.cs）

            // メニュー「表示」の「フォルダ」「本棚」の次に「検索」、メインバーの「本棚表示」の次にボタン
            _searchViewItem = new ToolStripMenuItem("検索(&K)") { ShortcutKeys = Keys.Control | Keys.F };
            _searchViewItem.Click += (s, e) => SetSearchView();
            _viewMenu.DropDownItems.Insert(_viewMenu.DropDownItems.IndexOf(_shelfViewItem) + 1, _searchViewItem);
            _searchViewButton = ToolGlyphs.Button(ToolGlyphs.Search, "検索表示 (Ctrl+F)");
            _searchViewButton.Click += (s, e) => SetSearchView();
            _mainBar.Items.Insert(_mainBar.Items.IndexOf(_shelfViewButton) + 1, _searchViewButton);

            // メニュー「表示 → 並べ替え」の「種類」の次に「場所」（検索表示のときだけ見せる）
            ToolStripMenuItem typeItem = _sortColumnItems[_sortColumnItems.Length - 1];
            ToolStrip sortMenu = typeItem.Owner;
            _sortLocationItem = new ToolStripMenuItem("場所(&L)") { Visible = false };
            _sortLocationItem.Click += (s, e) => SetSortColumn(SortColumn.Location);
            sortMenu.Items.Insert(sortMenu.Items.IndexOf(typeItem) + 1, _sortLocationItem);

            // 一覧の Enter で結果を開く。Enter はダイアログ用のキーとして先に処理されるので、検索表示の間は入力のキーとして受ける
            _searchList.View.PreviewKeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.IsInputKey = true;
                }
            };
            _searchList.View.KeyDown += (s, e) =>
            {
                ListView view = _searchList.View;
                if (SearchShown && e.KeyCode == Keys.Enter && view.SelectedIndices.Count == 1 && _searchList.RowAt(view.SelectedIndices[0])?.Tag is SearchHit hit)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    OpenSearchHit(hit);
                }
            };
        }

        // ---- 表示の切り替え ----

        /// <summary>検索表示にする（すでに検索表示なら、検索欄へ）。一覧は前回の結果になる。</summary>
        private void SetSearchView()
        {
            if (_searchPanel == null)
            {
                return;
            }
            if (_rightPane != null && SearchOnRight)
            {
                // 検索を右に置いているときは、右ペインの検索へ（F56 の D8）。左の一覧と画像はそのまま（D10）
                if (string.IsNullOrEmpty(_searchPanel.LocationPath))
                {
                    _searchPanel.LocationPath = SearchLocationOf(_location);
                }
                ShowRightTab(_searchFiler, true);
                return;
            }
            if (_searchView)
            {
                _searchPanel.FocusQuery();
                return;
            }
            string here = SearchLocationOf(_location);   // 「この場所の下」の初期値は、切り替える前に表示していた場所
            _shelfBeforeSearch = _shelfView;
            _searchView = true;
            _shelfView = false;
            ApplyFilerPanels();
            RevealLeft(false);   // 自動的に隠しているなら出す（F57 の D5）
            if (here != null)
            {
                _searchPanel.LocationPath = here;
            }
            ClearLocation("検索");   // フォルダの一覧・画像を空にし、場所の監視も止める（FormMain.Shelf.cs）
            ShowSearchHits(false);   // 検索の一覧（場所の列・並びの種類は、検索の一覧のもの。T22）
            UpdateShelfBar();
            UpdateNavButtons();
            _searchPanel.FocusQuery();
        }

        /// <summary>検索表示をやめる（結果の一覧を片づけ、場所の列を外す）。表示の切り替えは呼び出し側で行う。</summary>
        private void LeaveSearchView()
        {
            if (!_searchView)
            {
                return;
            }
            _searchView = false;
            ClearLocation("");   // 場所が無いので、タイトルは「PontView 0.1.0」だけ（F55）
            // 場所の列・並びの種類は、検索の一覧が持ったまま（フォルダ・本棚の一覧は自分の設定で並ぶ。T22）
        }

        /// <summary>
        /// 検索表示から、フォルダ表示へ切り替える（結果からフォルダ・書庫・ファイルの場所を開く前）。
        /// 一覧は、続けて開く場所で作るので、ツリーの選択の場所では作らない。
        /// </summary>
        private void LeaveSearchViewForOpen()
        {
            LeaveSearchView();
            _shelfView = false;
            ApplyFilerPanels();
            UpdateShelfBar();
        }

        /// <summary>
        /// 「フォルダ表示」のボタン・メニュー（F70）。検索の結果の画像・動画を表示しているなら、その画像のフォルダを開いて同じ画像を選ぶ
        /// （結果の書庫を開いたときと同じ経路）。それ以外は、今までどおりフォルダ表示へ切り替える。
        /// </summary>
        private void OnFolderViewClicked()
        {
            if (!_searchView && !_shelfView)
            {
                RevealLeft(false);   // 自動的に隠しているなら出す（F57 の D5）
                _folderList.View.Focus();   // すでにフォルダ表示なら、左の一覧へ（F56 の D9）
                return;
            }
            if (_searchView && _currentRow?.Tag is SearchHit hit && hit.IsPicture)
            {
                Debug.WriteLine($"[F70] 検索の結果の画像のフォルダを開く: {hit.FullPath}");
                OpenFromSearch(hit.Directory, hit.FullPath, null);
                return;
            }
            SetShelfView(false);
        }

        /// <summary>フォルダ表示・本棚表示・検索表示のうち、今の表示だけを見せ、メニューとボタンのチェックを合わせる。</summary>
        private void ApplyFilerPanels()
        {
            bool folder = !_searchView && !_shelfView;
            // 本棚・検索のチェックは、左に出しているか、右ペインで出しているとき（F56 の D8）
            bool shelf = (!_searchView && _shelfView) || (_rightPane != null && IsShownOnRight(_shelfFiler));
            bool search = _searchView || (_rightPane != null && IsShownOnRight(_searchFiler));
            ShowActiveFiler();   // 今の表示のパネルだけを見せる（T22。FormMain.FilerPanels.cs）
            if (_leftHeaderLabel != null)
            {
                _leftHeaderLabel.Text = LeftPaneName();   // 左ペインの見出し（F57）
                _leftEdgeTab?.SetItems(new[] { (LeftPaneName(), (object)"left") });
            }
            if (_searchPanel != null)
            {
                _searchViewItem.Checked = _searchViewButton.Checked = search;
            }
            _folderViewItem.Checked = _folderViewButton.Checked = folder;
            _shelfViewItem.Checked = _shelfViewButton.Checked = shelf;
            UpdateSortMenu();   // 並べ替えの「場所」は検索表示のときだけ
            UpdateParentListActive();   // 親フォルダの一覧は、フォルダ表示のときだけ読む・見張る（F83）
        }

        /// <summary>「この場所の下」に入れる場所。書庫の中なら、書庫のあるフォルダ。フォルダでない場所（デスクトップの仮想フォルダなど）は null。</summary>
        private static string SearchLocationOf(ViewItem location)
        {
            ViewItem item = location;
            while (item != null && (item.Kind == ViewItemKind.Archive || item.IsInArchive))
            {
                item = item.Parent;   // 書庫の中 → 書庫 → 書庫のあるフォルダ
            }
            if (item == null || item.Kind != ViewItemKind.Folder || string.IsNullOrEmpty(item.FullPath) || item.FullPath.StartsWith(":"))
            {
                return null;
            }
            return item.FullPath;
        }

        // ---- 場所の列 ----

        private int DefaultLocationColumnWidth()
        {
            return Dpi(240);
        }

        // ---- 結果を開く ----

        /// <summary>結果を開く（ダブルクリック・Enter・右クリックの「開く」）。画像・動画は表示、フォルダ・書庫はフォルダ表示で開く。</summary>
        private void OpenSearchHit(SearchHit hit)
        {
            RecordSearchText();   // 結果を使った検索の文字を履歴へ（F80、FormMain.History.cs）
            if (!_searchView && SearchOnRight)
            {
                OpenFromRightNow(_searchList.RowOfTag(hit));   // 右の検索から開く: 左のフォルダのパネルで開く（F56 の D6）
                return;
            }
            if (hit.IsPicture)
            {
                ShowPicture(hit);
                return;
            }
            OpenFromSearch(hit.FullPath, "", null);
        }

        /// <summary>右クリックの「ファイルの場所を開く」: フォルダ表示で親フォルダを開き、その項目を選ぶ（画像なら表示）。</summary>
        private void OpenSearchHitLocation(SearchHit hit)
        {
            RecordSearchText();   // F80
            if (hit.IsPicture)
            {
                OpenFromSearch(hit.Directory, hit.FullPath, null);
            }
            else
            {
                OpenFromSearch(hit.Directory, "", hit.FullPath);   // フォルダ・書庫は表示しないので、行を見える所へ出すだけ
            }
        }

        /// <summary>
        /// 検索表示からフォルダ表示へ切り替えて、場所を開く（ドロップの「開く」と同じ経路）。select は自動表示で選ぶ画像（空なら先頭）。
        /// reveal は、開いたあとに見える所へ出す行のパス（フォルダ・書庫。選びはしない）。
        /// </summary>
        private void OpenFromSearch(string location, string select, string reveal)
        {
            _statusLabel.Text = "";
            LeaveSearchViewForOpen();
            OpenLocation(location, select);   // FormMain.Drop.cs
            if (_location == null)
            {
                ShowActiveTreeSelection();   // 移動できなかった・ツリーで同じ場所を選んでいて選択の通知が来なかった
            }
            if (reveal != null)
            {
                int index = IndexOfRow(_rows.FirstOrDefault(r => string.Equals((r.Tag as ViewItem)?.FullPath, reveal, StringComparison.OrdinalIgnoreCase)));
                if (index >= 0)
                {
                    listView1.Items[index].Focused = true;
                    listView1.EnsureVisible(index);
                }
            }
        }

        // 検索の結果の右クリックメニューとキーは FormMain.SearchMenu.cs（F81）

        // ---- 一覧の行（ViewItem か SearchHit か） ----

        /// <summary>一覧の行の Tag のパス（ViewItem・SearchHit）。それ以外は null。</summary>
        private static string PathOfTag(object tag)
        {
            switch (tag)
            {
                case ViewItem item: return item.FullPath;
                case SearchHit hit: return hit.FullPath;
                default: return null;
            }
        }
    }
}
