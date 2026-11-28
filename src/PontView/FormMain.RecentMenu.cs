using System;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// メニュー「ファイル → 最近開いた場所」（F79）と、設定画面の分類「履歴」（F9）。
    /// 履歴の中身と保存は FormMain.History.cs。
    /// </summary>
    public partial class FormMain
    {
        private const int RecentMenuTextMax = 80;   // メニューに出すパスの長さ。長いパスは途中を「…」にする（全体はツールチップ）

        /// <summary>「最近開いた場所」のサブメニューを作る。中身は開くたびに作り直す。InitFileMenu から呼ぶ。</summary>
        private ToolStripMenuItem CreateRecentPlacesMenu()
        {
            var menu = new ToolStripMenuItem("最近開いた場所(&J)");
            menu.DropDownItems.Add(new ToolStripMenuItem("..."));   // ▶ を出すための仮の項目
            menu.DropDown.ShowItemToolTips = true;
            menu.DropDownOpening += (s, e) => FillRecentPlacesMenu(menu);
            return menu;
        }

        /// <summary>サブメニューを、新しい順の最近開いた場所と「最近開いた場所を消す」で作り直す。</summary>
        private void FillRecentPlacesMenu(ToolStripMenuItem menu)
        {
            menu.DropDownItems.Clear();
            if (!AppSettings.Instance.RecordHistory)
            {
                menu.DropDownItems.Add(new ToolStripMenuItem("（履歴を記憶しない設定です）") { Enabled = false });
                return;
            }

            // 新しい順に並べる。1〜9 と 10 番目にはアクセスキーを付ける
            var places = _viewHistory.RecentPlaces;
            for (int i = 0; i < places.Count; i++)
            {
                string path = places[i].Path;
                string number = i < 9 ? $"&{i + 1}" : i == 9 ? "1&0" : (i + 1).ToString();
                var item = new ToolStripMenuItem($"{number} {ShortenForMenu(path).Replace("&", "&&")}") { ToolTipText = path };
                item.Click += (s, e) => OpenRecentPlace(path);
                menu.DropDownItems.Add(item);
            }
            if (places.Count == 0)
            {
                menu.DropDownItems.Add(new ToolStripMenuItem("（まだありません）") { Enabled = false });
            }

            menu.DropDownItems.Add(new ToolStripSeparator());
            var clear = new ToolStripMenuItem("最近開いた場所を消す(&C)...") { Enabled = places.Count > 0 };
            clear.Click += (s, e) => ConfirmClearRecentPlaces();
            menu.DropDownItems.Add(clear);
        }

        /// <summary>長いパスの途中を「…」にする（先頭と、名前のある末尾を残す）。サロゲートペアの途中では切らない。</summary>
        private static string ShortenForMenu(string path)
        {
            if (path.Length <= RecentMenuTextMax)
            {
                return path;
            }
            int headLength = 24;
            int tailStart = path.Length - (RecentMenuTextMax - headLength - 1);
            if (char.IsLowSurrogate(path[headLength]))
            {
                headLength--;
            }
            if (char.IsLowSurrogate(path[tailStart]))
            {
                tailStart++;
            }
            return path.Substring(0, headLength) + "…" + path.Substring(tailStart);
        }

        /// <summary>最近開いた場所を開く。本棚表示・検索表示なら、フォルダ表示へ切り替えてから開く（アドレスバーと同じ）。</summary>
        private void OpenRecentPlace(string path)
        {
            _statusLabel.Text = "";
            if (_searchView)
            {
                LeaveSearchViewForOpen();
            }
            else
            {
                SwitchToFolderViewForOpen();
            }
            OpenLocation(path, null);   // 移動できなければ、ステータスバーに知らせる（FormMain.Drop.cs）
            if (_location == null)
            {
                ShowActiveTreeSelection();   // 検索表示から戻って、ツリーで同じ場所を選んでいて選択の通知が来なかった
            }
        }

        private void ConfirmClearRecentPlaces()
        {
            if (MessageBox.Show(this, "最近開いた場所の一覧を消しますか？", "最近開いた場所を消す", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            _viewHistory.RecentPlaces.Clear();
            TrySaveHistory();
        }

        // ---- 設定画面の分類「履歴」 ----

        /// <summary>分類「履歴」（F9・F23）。</summary>
        private SettingsPage BuildHistoryPage()
        {
            var st = AppSettings.Instance;
            var page = new SettingsPage { Name = "履歴" };
            page.Items.Add(new CheckSetting
            {
                Title = "履歴を記憶する",
                Description = "最近開いた場所（メニュー「ファイル」）・検索の文字・前回の画像を記録します。切っても、前回終了したときの場所には戻ります。履歴は、この PC のこの Windows ユーザーだけが読める形で保存します。",
                Get = () => st.RecordHistory,
                Set = SetRecordHistory
            });
            page.Items.Add(new CheckSetting
            {
                Title = "再起動後も記憶する",
                Description = "切ると、履歴は PontView を終了するまでだけ覚えます（前回の場所は覚えます）。切ったときに、保存してある履歴も消します。",
                Enabled = () => st.RecordHistory,
                Get = () => st.KeepHistoryAfterRestart,
                Set = SetKeepHistoryAfterRestart
            });
            page.Items.Add(new CheckSetting
            {
                Title = "起動時に前回の画像を表示する",
                Description = "前回終了したときに表示していた画像（書庫の中も）を、起動時に表示します。無くなっていたら最初の画像を表示します。",
                Enabled = () => st.RecordHistory && st.KeepHistoryAfterRestart,
                Get = () => st.ShowLastImageAtStartup,
                Set = v => st.ShowLastImageAtStartup = v
            });
            page.Items.Add(new NumberSetting
            {
                Title = "最近開いた場所の件数",
                Unit = "件", Min = 1, Max = HistoryData.MaxRecentPlaceLimit,
                Description = "メニュー「ファイル → 最近開いた場所」に残す数。減らすと、古いものからすぐ消します。",
                Enabled = () => st.RecordHistory,
                Get = () => RecentPlaceLimit,
                Set = v => { st.RecentPlaceLimit = v; ApplyHistoryLimits(); }
            });
            page.Items.Add(new NumberSetting
            {
                Title = "検索の文字の件数",
                Unit = "件", Min = 1, Max = HistoryData.MaxSearchTextLimit,
                Description = "検索欄の ▼ に残す数。減らすと、古いものからすぐ消します。",
                Enabled = () => st.RecordHistory,
                Get = () => SearchTextLimit,
                Set = v => { st.SearchTextLimit = v; ApplyHistoryLimits(); }
            });
            var clear = new ActionSetting
            {
                Title = "履歴を消す",
                Description = "最近開いた場所・検索の文字・前回の画像・前回の場所をすべて消します。",
                Status = () => $"最近開いた場所 {_viewHistory.RecentPlaces.Count} 件・検索の文字 {_viewHistory.SearchTexts.Count} 件"
            };
            clear.Buttons.Add(new System.Collections.Generic.KeyValuePair<string, Action>("履歴を消す...", ConfirmClearAllHistory));
            page.Items.Add(clear);
            return page;
        }

        /// <summary>
        /// 「履歴を記憶する」を切り替える。ON → OFF で履歴があれば、消すか確かめる（要件 D15）。
        /// 「いいえ」でも以後は記録しない（ファイルの中の履歴は使わずに残す）。
        /// </summary>
        private void SetRecordHistory(bool on)
        {
            AppSettings.Instance.RecordHistory = on;
            bool hasHistory = _viewHistory.RecentPlaces.Count > 0 || _viewHistory.SearchTexts.Count > 0 || _viewHistory.LastImage.Length > 0;
            if (!on && hasHistory)
            {
                IWin32Window owner = Form.ActiveForm ?? this;
                if (MessageBox.Show(owner, "今までの履歴（最近開いた場所・検索の文字・前回の画像）を消しますか？\n「いいえ」でも、これからは記録しません。",
                    "履歴を記憶する", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    _viewHistory.ClearHistory();
                }
            }
            TrySaveHistory();
            RefreshSearchHistory();
        }

        /// <summary>「再起動後も記憶する」を切り替える。OFF にしたら、ファイルを前回の場所だけにする（起動中の履歴はメモリに残す。要件 D5）。</summary>
        private void SetKeepHistoryAfterRestart(bool on)
        {
            AppSettings.Instance.KeepHistoryAfterRestart = on;
            TrySaveHistory();
        }

        /// <summary>確かめてから、履歴をすべて消し、ファイルも消す（要件 D14）。今の場所は、次の終了時にまた前回の場所として書く。</summary>
        private void ConfirmClearAllHistory()
        {
            IWin32Window owner = Form.ActiveForm ?? this;
            if (MessageBox.Show(owner, "最近開いた場所・検索の文字・前回の画像・前回の場所を、すべて消しますか？",
                "履歴を消す", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            _viewHistory.ClearHistory();
            _viewHistory.LastLocation = "";
            try
            {
                HistoryStore.Delete();
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Error("FormMain.RecentMenu", "履歴のファイルを消せません", ex);
                MessageBox.Show(owner, $"履歴のファイルを消せません: {ex.Message}", "履歴を消す", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshSearchHistory();
        }
    }
}
