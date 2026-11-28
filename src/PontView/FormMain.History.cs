using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 履歴のつなぎ（F9・F23・F79・F80）。起動時に履歴を読み、古い設定の前回の場所を移す。
    /// 起動中は、開いた場所と検索の文字をメモリに記録し、終了時・設定の切り替え時・削除時に保存する（移動のたびには書かない。要件 D12）。
    /// </summary>
    public partial class FormMain
    {
        private HistoryData _viewHistory = new HistoryData();

        /// <summary>履歴を読み、検索欄に検索の文字を渡す。InitSearch の後・表示の前に呼ぶ。</summary>
        private void InitHistory()
        {
            _viewHistory = HistoryStore.Load(out string problem);
            _viewHistory.TrimTo(RecentPlaceLimit, SearchTextLimit);   // 設定の件数に収める（手で減らした・古い版の上限など）
            if (problem != null)
            {
                Shown += (s, e) => _statusLabel.Text = problem;   // 読めなかったことを一度知らせる（要件 D11）
            }
            MigrateLastImagePath();
            _searchPanel.SearchRequested += (s, e) => RecordSearchText();   // Enter・「検索」ボタン（入力待ちの自動検索は記録しない）
            RefreshSearchHistory();
        }

        /// <summary>
        /// 古い版の settings.xml にある前回の場所（平文）を履歴へ移し、settings.xml から消す（要件 D8）。
        /// 履歴を保存できなければ、settings.xml に残す（次の起動で移し直す）。
        /// </summary>
        private void MigrateLastImagePath()
        {
            AppSettings settings = AppSettings.Instance;
            if (string.IsNullOrEmpty(settings.LastImagePath))
            {
                return;
            }
            if (string.IsNullOrEmpty(_viewHistory.LastLocation))
            {
                _viewHistory.LastLocation = settings.LastImagePath;
            }
            if (!TrySaveHistory())
            {
                return;
            }
            settings.LastImagePath = "";
            AppSettings.SaveFile();
            AppLog.Info("FormMain.History", "前回の場所を settings.xml から履歴のファイルへ移した");
        }

        /// <summary>
        /// 履歴を保存する。「再起動後も記憶する」が OFF なら前回の場所だけを書く（要件 D5）。
        /// 失敗したらログに残し、ステータスバーで知らせて false。
        /// </summary>
        private bool TrySaveHistory()
        {
            HistoryData data = AppSettings.Instance.KeepHistoryAfterRestart ? _viewHistory : _viewHistory.LocationOnly();
            try
            {
                HistoryStore.Save(data);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException)
            {
                AppLog.Error("FormMain.History", "履歴を保存できません", ex);
                if (!IsDisposed)
                {
                    _statusLabel.Text = $"履歴を保存できません: {ex.Message}";
                }
                return false;
            }
        }

        /// <summary>
        /// 終了時に、前回の場所と前回の画像（F23）を記録して保存する。lastLocation は空なら「戻らない」。
        /// 前回の場所の復元が済んでいない（ネットワークの確認中など）ときは、前回の画像を前のまま残す。
        /// </summary>
        private void SaveHistoryOnExit(string lastLocation)
        {
            _viewHistory.LastLocation = lastLocation ?? "";
            if (AppSettings.Instance.RecordHistory && _unrestoredPath == null)
            {
                _viewHistory.LastImage = CurrentImageForHistory() ?? "";
            }
            TrySaveHistory();
        }

        /// <summary>前回の画像として覚える画像。フォルダ表示で、今の場所の直下の画像を表示しているときだけ（要件 D16）。</summary>
        private string CurrentImageForHistory()
        {
            if (_shelfView || _searchView || _location == null || string.IsNullOrEmpty(_shownPath))
            {
                return null;
            }
            return IsDirectChild(_shownPath, _location.FullPath) ? _shownPath : null;
        }

        /// <summary>
        /// 起動時、前回の場所へ移る前に呼ぶ。前回の画像をその場所の自動表示に渡す（F23）。
        /// 本棚表示で起動したときは、隠れているフォルダ表示の場所を戻すだけなので渡さない（要件 D16）。
        /// </summary>
        private void PrepareLastImage(string location)
        {
            AppSettings settings = AppSettings.Instance;
            if (!settings.RecordHistory || !settings.ShowLastImageAtStartup || _shelfView)
            {
                return;
            }
            string image = _viewHistory.LastImage;
            if (!string.IsNullOrEmpty(image) && IsDirectChild(image, location))
            {
                _selectAfterNavigate = image;   // 自動表示（FormMain.AutoShow.cs）が、見つかればこの画像を、無ければ先頭を選ぶ
            }
        }

        /// <summary>path が folder の直下か。書庫の中のパス（「書庫\中のパス」）も同じ形で比べる。末尾の \ は無視する。</summary>
        private static bool IsDirectChild(string path, string folder)
        {
            string trimmed = path.TrimEnd('\\');
            int cut = trimmed.LastIndexOf('\\');
            if (cut < 0 || string.IsNullOrEmpty(folder))
            {
                return false;
            }
            return string.Equals(trimmed.Substring(0, cut).TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 一覧に出した場所を、最近開いた場所に入れる（F79）。フォルダ・書庫・書庫の中のフォルダだけ。
        /// シェルの特別な場所（PC・ネットワーク・「::{GUID}」）は入れない（要件 D13）。
        /// </summary>
        private void RecordRecentPlace(ViewItem location)
        {
            if (!AppSettings.Instance.RecordHistory || location == null)
            {
                return;
            }
            if (location.Kind != ViewItemKind.Folder && location.Kind != ViewItemKind.Archive && location.Kind != ViewItemKind.ArchiveFolder)
            {
                return;
            }
            string path = location.FullPath;
            if (string.IsNullOrEmpty(path) || path.StartsWith("::", StringComparison.Ordinal))
            {
                return;
            }
            _viewHistory.AddRecentPlace(path, DateTime.Now, RecentPlaceLimit);
        }

        /// <summary>検索欄の文字を検索の履歴に入れる（F80）。Enter・「検索」ボタン・結果を開いたときに呼ぶ。</summary>
        private void RecordSearchText()
        {
            if (!AppSettings.Instance.RecordHistory)
            {
                return;
            }
            string text = _searchPanel.QueryText;
            if (text.Length == 0)
            {
                return;
            }
            _viewHistory.AddSearchText(text, SearchTextLimit);
            RefreshSearchHistory();
        }

        /// <summary>検索欄の ▼ の中身を、今の検索の履歴に合わせる。記録しない設定なら空にする。</summary>
        private void RefreshSearchHistory()
        {
            IReadOnlyList<string> texts = AppSettings.Instance.RecordHistory ? _viewHistory.SearchTexts : Array.Empty<string>();
            _searchPanel.SetQueryHistory(texts, SearchTextLimit);
        }

        /// <summary>最近開いた場所の件数（設定。範囲の外は収める。要件 D19）。</summary>
        private static int RecentPlaceLimit => Math.Clamp(AppSettings.Instance.RecentPlaceLimit, 1, HistoryData.MaxRecentPlaceLimit);

        /// <summary>検索の文字の件数（設定。範囲の外は収める）。</summary>
        private static int SearchTextLimit => Math.Clamp(AppSettings.Instance.SearchTextLimit, 1, HistoryData.MaxSearchTextLimit);

        /// <summary>件数の設定を変えたとき: すぐ古いものから捨て、ファイルにも書く（要件 D18）。</summary>
        private void ApplyHistoryLimits()
        {
            _viewHistory.TrimTo(RecentPlaceLimit, SearchTextLimit);
            TrySaveHistory();
            RefreshSearchHistory();
        }
    }
}
