using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    public partial class FormMain : Form
    {
        private readonly BusyCursor _busy;   // 時間のかかる処理の間の待ちカーソル（F54）

        public FormMain()
        {
            InitializeComponent();
            Icon = AppIcon.Shared ?? Icon;   // アプリのアイコン（F42）
            SetTitle("");   // 場所を開く前は「PontView 0.1.0」だけ（デザイナの「Form1」を出さない。F55）
            _busy = new BusyCursor(this);
            InitFilerPanels();   // フォルダ・本棚・検索のパネル（FormMain.FilerPanels.cs。T22）

            // 一覧の並べ替えは、行のモデル（ListRow）の配列で行う（T13、FormMain.ListRows.cs）。ListView の Sort は使わない
            ForEachListView(view => view.HandleCreated += ListView1_HandleCreated);
            InitSortPaging();   // 並べ替え・ページ送りのメニューとイベント（FormMain.SortPaging.cs）
            InitImageCache();   // 画像の読み込みとキャッシュ（FormMain.ImageCache.cs。T21）
            InitStatusInfo();   // ステータスバーの情報の欄（FormMain.StatusInfo.cs。F47）
            InitDamageCount();  // ステータスバーの破損の枚数（FormMain.ImageCheckCount.cs。F69）
            InitArchiveProgress();   // 書庫の展開の進捗バー（FormMain.ArchiveProgress.cs。F65）
            InitFolderTree();   // フォルダ表示のツリー（FormMain.FolderTree.cs。T16）
            InitStartup();      // 起動時の前回の場所の復元（FormMain.Startup.cs）
            InitLog();          // 異常の記録の知らせ・メニュー（FormMain.Log.cs。F52）
            InitAddressBar();   // アドレスバーの Enter・全選択（FormMain.AddressBar.cs）
            InitMenu();         // 未実装のメニュー項目をグレーにする（FormMain.Menu.cs）
            InitRefresh();      // 外部の変更の検知（FormMain.Refresh.cs）
            InitAutoShow();     // 開いたとき最初の画像を表示（FormMain.AutoShow.cs）
            InitDrop();         // ドロップで開く（FormMain.Drop.cs）
            InitToolbars();     // メインバー・イメージバー・移動の履歴（FormMain.Toolbar.cs）
            InitPageSeek();     // ページのシークバー（FormMain.PageSeek.cs。F53）
            InitMenuBar();      // メニューバーの自動非表示（FormMain.MenuBar.cs）
            InitPaneLayout();       // ペインの配分・ウィンドウの記憶・アドレスバーの幅（FormMain.Layout.cs）
            InitListColumns();  // 一覧の列幅（FormMain.ListColumns.cs）
            InitExternalApps(); // 外部アプリの登録・一時フォルダの片づけ（FormMain.ExternalApps.cs）
            InitListMenu();     // 一覧の右クリックメニュー・切り取り/コピー/貼り付け（FormMain.ListMenu.cs）
            InitFileMenu();     // メニュー「ファイル」（FormMain.FileMenu.cs）
            InitShelf();        // 本棚（FormMain.Shelf.cs・FormMain.ShelfMenu.cs）
            InitSearch();       // Everything を使った検索（FormMain.Search.cs。F38）
            InitHistory();      // 履歴の読み込み・前回の場所の移し替え（FormMain.History.cs。F9）。検索の後
            InitRightPane();    // 右ペイン・本棚と検索の置き場所（FormMain.RightPane.cs。F56）
            InitRightSelect();  // 右の一覧で選んだら左を動かす（FormMain.RightSelect.cs。F56）
            InitPlayback();     // アニメ画像の再生・再生バー・メニュー「再生」（FormMain.Playback.cs）
            InitSettings();     // 設定画面（FormMain.Settings.cs）
            InitLoupe();        // ルーペ（FormMain.Loupe.cs。F62）。メニューは「画面にページ送りのボタンを出す」の下
            InitRaw();          // カメラの RAW のプレビューの設定・「元画像を表示」（FormMain.Raw.cs。F67）
            InitZoom();         // 表示モード・拡大縮小（FormMain.Zoom.cs。F61）。メニューは RAW の下
            InitFullScreen();   // 全画面表示（FormMain.FullScreen.cs。F61）。メニューは実サイズの下
            InitTile();         // タイル表示（FormMain.Tile.cs。F90）。メニューは全画面表示の下
            pictureBox1.MeasurePaint = PerfLog.Enabled;   // 処理時間の記録の描画の時間（T7）
            InitImageCheck();   // まとめての破損のチェック（FormMain.ImageCheckAll.cs。F8）
            InitAutoHide();     // 自動的に隠すペイン（FormMain.AutoHide.cs。F57）。右ペイン・全画面の後に呼ぶ
        }

        private void FormMain_Load(object sender, EventArgs e)
        {
            // 前回の場所の復元はウィンドウの表示後に行う（InitStartup、FormMain.Startup.cs）。
            // ここで移動するとネットワークの応答待ちでウィンドウが出ない（B19）
            toolStripTextBoxPath.Text = _viewHistory.LastLocation;   // 前回の場所は履歴から（F9）
        }

        private void toolStripButtonMoveDir_Click(object sender, EventArgs e)
        {
            NavigateToAddress();   // Enter キーと同じ処理（FormMain.AddressBar.cs）
        }

        string DateTimeFormat = "yyyy/MM/dd HH:mm:ss";   // 24 時間制（B13）

        private void ListView1_HandleCreated(object sender, EventArgs e)
        {
            SetListImageList(_folderTree.Icons.SmallImageList);   // ツリーと同じシステムのイメージリスト（FormMain.ListRows.cs）
            // ハンドルが作り直されると（DPI の変更など）、列見出しの並べ替えの印が消えるので付け直す。
            // 隠れている一覧は、その表示に切り替えたときに ApplySortCore が付ける
            if (ReferenceEquals(sender, listView1))
            {
                ListSortSettings sort = GetSortSettings();
                SortGlyph.Set(listView1, ColumnIndexOf(sort.Column), sort.Descending ? SortOrder.Descending : SortOrder.Ascending);
            }
        }

        /// <summary>
        /// リストビューの項目選択時
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void listView1_DoubleClick(object sender, EventArgs e)
        {
            List<ListRow> selected = SelectedRows();
            if (selected.Count == 0)
            {
                return;
            }
            if (selected[0].Tag is SearchHit hit)
            {
                OpenSearchHit(hit);   // 検索の結果（F38、FormMain.Search.cs）
                return;
            }
            if (selected[0].Tag is ShelfEntry entry)
            {
                OpenShelfListEntry(entry);   // 本棚の一覧（F40、FormMain.ShelfList.cs）
                return;
            }
            if (!(selected[0].Tag is ViewItem item))
            {
                return;
            }
            if (item.IsContainer)
            {
                GoToLocation(item);   // 書庫ファイル・書庫内フォルダも開く（B4）。本棚表示なら本棚ツリーの中で（F32）
            }
            else if (AppSettings.Instance.IsShowable(item.Extension.ToLowerInvariant()))
            {
                ShowPicture(item);   // 画像（動画）の表示
            }
        }

        /// <summary>
        /// Delete キー: 選んだ項目をシェルで削除する（ごみ箱へ移すか・確認の画面は、エクスプローラの設定どおり）。
        /// 書庫の中・シェルの仮想フォルダの中は、シェルで消せないので何もしない。
        /// </summary>
        private void listView1_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Delete || !DeleteKeyDeletes || _location == null || _location.Kind != ViewItemKind.Folder)   // 設定で切れる（F51）
            {
                return;
            }
            List<ViewItem> selected = SelectedListItems();
            if (selected.Count == 0 || RefuseListDeleteInTile())   // タイル表示の間は消さない（F90）
            {
                return;
            }
            try
            {
                ShellMenuHost.InvokeVerb(this, selected, "delete");   // 消えた行は、外での変更の見張り（B24）で一覧から外れる
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain", "削除できません", ex);
                _statusLabel.Text = $"削除できません: {ex.Message}";
            }
        }

        private void listView1_MouseDown(object sender, MouseEventArgs e)
        {

        }

        private void listView1_MouseLeave(object sender, EventArgs e)
        {

        }

        private void listView1_MouseUp(object sender, MouseEventArgs e)
        {

        }


        #region "       名前の変更（一覧の F2）"

        /// <summary>名前の編集を始めてよいか。ディスク上のフォルダ・ファイル・書庫だけ（書庫の中・ドライブ・シェルの項目・検索の結果は不可）。</summary>
        private void listView1_BeforeLabelEdit(object sender, LabelEditEventArgs e)
        {
            if (RowAt(e.Item)?.Tag is ShelfEntry)
            {
                e.CancelEdit = true;   // 本棚の一覧の登録項目は、名前を変えない（表示名だけが変わって紛らわしい。B56）
                return;
            }
            if (RowAt(e.Item)?.Tag is SearchHit hit)
            {
                e.CancelEdit = !CanRenameSearchHit(hit);   // 検索の結果も、ディスクにあれば変えられる（F81）
                return;
            }
            if (!(RowAt(e.Item)?.Tag is ViewItem item) || !ItemOperations.CanRename(item))
            {
                System.Media.SystemSounds.Beep.Play();
                e.CancelEdit = true;   // 名前を変えられない項目
            }
        }

        /// <summary>
        /// 名前の編集を確定した。.NET の API で変える（ItemOperations。260 文字を超えるパスでも動く）。
        /// 失敗したら理由をステータスバーに出し、編集を取りやめる。
        /// </summary>
        private void listView1_AfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            if (RowAt(e.Item)?.Tag is ShelfEntry)
            {
                e.CancelEdit = true;   // 始めないので来ないはずだが、来ても変えない（B56）
                return;
            }
            if (RowAt(e.Item)?.Tag is SearchHit hit)
            {
                RenameSearchHit(hit, e);   // FormMain.SearchMenu.cs（F81）
                return;
            }
            if (!(RowAt(e.Item)?.Tag is ViewItem item) || string.IsNullOrEmpty(e.Label))
            {
                return;   // 取りやめ（Esc）・何も打たなかった
            }
            try
            {
                ViewItem renamed;
                _folderTree.ReleaseWatchersUnder(item.FullPath);   // ツリーが下を見張ったままだと変えられない（B49）
                try
                {
                    renamed = ItemOperations.Rename(item, e.Label);
                }
                finally
                {
                    _folderTree.ResyncWatchers();
                }
                // 仮想モードでは、行は行のモデルから描かれるので、新しい名前にしておく（外での変更の見張り〔B24〕で、新しい項目の行に作り直されるまで）
                RowAt(e.Item).Name = renamed.Name;
                RefreshRowItems();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                e.CancelEdit = true;
                System.Media.SystemSounds.Beep.Play();
                _statusLabel.Text = $"名前を変えられません: {ex.Message}";
            }
        }
        #endregion

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (HandleMenuBarMessage(ref m))
            {
                return;   // システムメニューの「メニューバーを表示」（F29）
            }
            base.WndProc(ref m);
        }

        private void FormMain_FormClosed(object sender, FormClosedEventArgs e)
        {
            SaveLayout();   // ペイン・ウィンドウの大きさを設定へ（FormMain.Layout.cs）
            string lastLocation = FolderViewLocation() ?? "";   // 本棚表示のときも、フォルダ表示の場所を残す（F32）
            SaveShelfViewState();   // 表示（フォルダ／本棚）と、選んでいた本棚・登録項目の番号（F32）
            if (_unrestoredPath != null)
            {
                lastLocation = _unrestoredPath;   // 復元できなかった前回の場所を残す（B19）
            }
            SaveHistoryOnExit(lastLocation);   // 前回の場所・前回の画像は、暗号化した履歴へ（F9・F23、FormMain.History.cs）
            AppSettings.SaveFile();
        }

        public System.Drawing.Image CreateImage(string filename)
        {
            System.Drawing.Image img = null;
            using (System.IO.FileStream fs = new System.IO.FileStream(
                filename,
                System.IO.FileMode.Open,
                System.IO.FileAccess.Read))
            {
                img = System.Drawing.Image.FromStream(fs);
            }
            return img;
        }
        //SevenZipExtractor extractor = new SevenZipExtractor("archive.7z");

        //foreach (var finfo in extractor.ArchiveFileData)
        //{
        //    if (finfo.IsDirectory) continue;//サブフォルダがある場合
        //    //Console.WriteLine(finfo.FileName);

        //    using (var ms = new MemoryStream())
        //    using (var sr = new StreamReader(ms))
        //    {
        //        extractor.ExtractFile(finfo.FileName, ms);
        //        ms.Position = 0;//Positionが最後に行っているので最初に戻す
        //        var str = sr.ReadToEnd();
        //        //Console.WriteLine(str);
        //    }
        //}
    }
}
