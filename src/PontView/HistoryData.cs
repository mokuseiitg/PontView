using System;
using System.Collections.Generic;

namespace PontView
{
    /// <summary>最近開いた場所の 1 件（F79）。パスはアドレスバーと同じ形（書庫の中は「書庫のパス\中のパス」）。</summary>
    public sealed class RecentPlace
    {
        public string Path { get; set; } = "";
        public DateTime Opened { get; set; }
    }

    /// <summary>
    /// 履歴の中身（F9）。前回の場所・前回の画像（F23）・最近開いた場所（F79）・検索の文字（F80）。
    /// 保存は HistoryStore が、暗号化したファイル（config/history.dat）に行う。
    /// </summary>
    public sealed class HistoryData
    {
        /// <summary>最近開いた場所の件数の既定と、設定できる最大（要件 D3・D17）。件数そのものは設定（AppSettings）が持つ。</summary>
        public const int DefaultRecentPlaceLimit = 30;
        public const int MaxRecentPlaceLimit = 100;

        /// <summary>検索の文字の件数の既定と、設定できる最大（要件 D7・D17）。</summary>
        public const int DefaultSearchTextLimit = 10;
        public const int MaxSearchTextLimit = 30;

        /// <summary>前回終了したときの、フォルダ表示の場所。履歴を記憶しない設定でも覚える（要件 D4）。</summary>
        public string LastLocation { get; set; } = "";

        /// <summary>前回終了したときに表示していた画像（F23）。前回の場所の直下の画像だけ。</summary>
        public string LastImage { get; set; } = "";

        /// <summary>新しい順。</summary>
        public List<RecentPlace> RecentPlaces { get; set; } = new List<RecentPlace>();

        /// <summary>新しい順。</summary>
        public List<string> SearchTexts { get; set; } = new List<string>();

        /// <summary>最近開いた場所の先頭に入れる。同じ場所（大文字小文字を区別しない）は先頭へ移し、limit 件を超えた古いものは捨てる。</summary>
        public void AddRecentPlace(string path, DateTime opened, int limit)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            RecentPlaces.RemoveAll(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
            RecentPlaces.Insert(0, new RecentPlace { Path = path, Opened = opened });
            TrimToLimit(RecentPlaces, limit);
        }

        /// <summary>検索の文字の先頭に入れる。同じ文字は先頭へ移し、limit 件を超えた古いものは捨てる。</summary>
        public void AddSearchText(string text, int limit)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }
            SearchTexts.RemoveAll(t => string.Equals(t, text, StringComparison.Ordinal));
            SearchTexts.Insert(0, text);
            TrimToLimit(SearchTexts, limit);
        }

        /// <summary>前回の場所のほか（最近開いた場所・検索の文字・前回の画像）を消す。</summary>
        public void ClearHistory()
        {
            RecentPlaces.Clear();
            SearchTexts.Clear();
            LastImage = "";
        }

        /// <summary>前回の場所だけを持つ複製（「再起動後も記憶する」が OFF のときに保存する中身。要件 D5）。</summary>
        public HistoryData LocationOnly()
        {
            return new HistoryData { LastLocation = LastLocation };
        }

        /// <summary>件数を減らしたとき・読み込んだときに、古いものから捨てて件数に収める（要件 D18）。</summary>
        public void TrimTo(int placeLimit, int textLimit)
        {
            TrimToLimit(RecentPlaces, placeLimit);
            TrimToLimit(SearchTexts, textLimit);
        }

        /// <summary>手で書き換えた・古い版のファイルの欠け（null・空のパス）を補う。件数は TrimTo で収める。</summary>
        public void Normalize()
        {
            LastLocation ??= "";
            LastImage ??= "";
            RecentPlaces ??= new List<RecentPlace>();
            RecentPlaces.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Path));
            SearchTexts ??= new List<string>();
            SearchTexts.RemoveAll(string.IsNullOrWhiteSpace);
        }

        private static void TrimToLimit<T>(List<T> list, int limit)
        {
            if (list.Count > limit)
            {
                list.RemoveRange(limit, list.Count - limit);
            }
        }
    }
}
