using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 検索の実行と結果の一覧（F38）。Everything への問い合わせは背景で行い、結果は行のモデル（ListRow、T13）にして一覧へ出す。
    /// 入力中の自動検索（要件 11 章）と、検索のオプション（12 章。Everything の修飾子として利用者の文字だけに付ける）もここ。
    /// </summary>
    public partial class FormMain
    {
        private const int CreatedFillMax = 1000;     // 作成日時をあとから求める件数の上限（多いと数秒かかり、次の検索を待たせる）

        private string _lastRunQuery;   // 最後に問い合わせた Everything の検索の文字（自動検索で同じ検索をくり返さない）

        // ---- 自動検索のきっかけ ----

        /// <summary>検索欄の入力が止まった。自動検索が ON で、最小の文字数以上なら検索する（短いときは、結果をそのまま残す）。</summary>
        private void OnSearchQueryIdle()
        {
            if (!AppSettings.Instance.SearchAutoRun || !IsLongEnoughForAutoSearch(_searchPanel.QueryText))
            {
                return;
            }
            if (_searchPanel.UnderLocation && _searchPanel.LocationPath.Length == 0)
            {
                return;   // 場所を入れている途中
            }
            if (BuildEverythingQuery(_searchPanel.QueryText, _searchPanel.UnderLocation ? _searchPanel.LocationPath : null) == _lastRunQuery)
            {
                return;   // 同じ検索（空白を足しただけなど）
            }
            _ = RunSearchAsync();
        }

        /// <summary>検索場所・対象・オプションが変わった。自動検索が ON で、文字が足りていれば検索し直す。</summary>
        private void OnSearchOptionsChanged()
        {
            if (_settingShelfSearch)
            {
                return;   // 「名前で検索」（F72）が条件を入れている最中。検索はそのあと 1 回だけ行う
            }
            if (AppSettings.Instance.SearchAutoRun && IsLongEnoughForAutoSearch(_searchPanel.QueryText))
            {
                _searchPanel.CancelIdle();
                _ = RunSearchAsync();
            }
        }

        /// <summary>自動で検索してよい長さか。見た目の文字（𠮷・絵文字も 1 文字）で数える。</summary>
        private static bool IsLongEnoughForAutoSearch(string text)
        {
            int min = Math.Clamp(AppSettings.Instance.SearchAutoMinLength, 1, 5);
            return new StringInfo(text).LengthInTextElements >= min;
        }

        // ---- 検索の実行 ----

        /// <summary>
        /// 検索ペインの条件で Everything に問い合わせ、結果を一覧に出す。問い合わせは背景で行い、UI は待たない。
        /// 新しい検索を頼んだら、前の検索の結果は出さない。
        /// </summary>
        private async Task RunSearchAsync()
        {
            string text = _searchPanel.QueryText;
            if (text.Length == 0)
            {
                _searchPanel.SetStatus("検索する文字を入れてください");
                return;
            }
            if (!_searchPanel.SearchPictures && !_searchPanel.SearchArchives && !_searchPanel.SearchFolders)
            {
                _searchPanel.SetStatus("対象を 1 つ以上選んでください");
                return;
            }
            if (_searchPanel.Regex && text.Contains('"'))
            {
                _searchPanel.SetStatus("正規表現に \" は使えません");
                return;
            }
            string location = null;
            if (_searchPanel.UnderLocation)
            {
                location = _searchPanel.LocationPath;
                if (location.Length == 0)
                {
                    _searchPanel.SetStatus("検索する場所を入れてください");
                    return;
                }
            }
            string query = BuildEverythingQuery(text, location);
            _lastRunQuery = query;

            using IDisposable busy = _busy.Begin("検索");   // 問い合わせの間は待ちカーソル（F54）。前の検索を取り消す前に始め、途切れさせない
            _searchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _searchCts = cts;
            using CancellationTokenRegistration endOnCancel = cts.Token.Register(busy.Dispose);   // 取り消したら、Everything の応答を待たずに終える
            int seq = ++_searchSeq;
            _searchPanel.SetStatus("検索中…");
            string[] archiveExtensions = AppSettings.Instance.ArchveExtentions.ToArray();
            EverythingResult result;
            try
            {
                Task<EverythingResult> work = Task.Run(() => EverythingClient.Search(query, SearchMax, archiveExtensions, cts.Token));
                if (await Task.WhenAny(work, Task.Delay(SearchNoReplyMilliseconds)) != work && seq == _searchSeq)
                {
                    _searchPanel.SetStatus("Everything の応答がありません（待っています）");
                }
                result = await work;
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.SearchRun", "検索に失敗", ex);
                if (seq == _searchSeq && !IsDisposed)
                {
                    _searchPanel.SetStatus($"検索できません: {ex.Message}");
                }
                return;
            }
            if (seq != _searchSeq || IsDisposed || result.Status == EverythingStatus.Canceled)
            {
                return;   // 新しい検索がある
            }
            ApplySearchResult(text, query, result, seq, cts.Token);
        }

        /// <summary>
        /// Everything の検索の文字を作る。PontView が足す条件（場所・対象）は前に置き、利用者の文字には、オプションを
        /// Everything の修飾子（case: ww: path: diacritics: regex:）として付ける。SDK の全体のスイッチは使わない
        /// （正規表現のスイッチは、足した条件まで正規表現にしてしまう。要件 12.1）。
        /// </summary>
        private string BuildEverythingQuery(string text, string location)
        {
            var targets = new List<string>();
            var extensions = new List<string>();
            AppSettings settings = AppSettings.Instance;
            if (_searchPanel.SearchPictures)
            {
                extensions.AddRange(settings.ViewExtentions);
                extensions.AddRange(settings.VideoExtentions);
            }
            if (_searchPanel.SearchArchives)
            {
                extensions.AddRange(settings.ArchveExtentions);
            }
            List<string> names = extensions.Select(e => e.TrimStart('.')).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count > 0)
            {
                targets.Add("ext:" + string.Join(";", names));
            }
            if (_searchPanel.SearchFolders)
            {
                targets.Add("folder:");
            }

            var query = new StringBuilder();
            if (location != null)
            {
                // \ を含む語は、Everything がフルパスと照らし合わせる。末尾に \ を付け、その場所の「下」だけにする
                query.Append('"').Append(location.TrimEnd('\\')).Append("\\\" ");
            }
            query.Append('<').Append(string.Join(" | ", targets)).Append("> ");

            // オプションの修飾子。正規表現は、空白も含めて 1 つの式として引用符で渡す。そうでなければ < > でまとめて付ける
            var modifiers = new StringBuilder();
            if (_searchPanel.MatchCase) modifiers.Append("case:");
            if (_searchPanel.WholeWord) modifiers.Append("ww:");
            if (_searchPanel.MatchPath) modifiers.Append("path:");
            if (_searchPanel.Diacritics) modifiers.Append("diacritics:");
            if (_searchPanel.Regex)
            {
                query.Append(modifiers).Append("regex:\"").Append(text).Append('"');
            }
            else if (modifiers.Length > 0)
            {
                query.Append(modifiers).Append('<').Append(text).Append('>');
            }
            else
            {
                query.Append(text);
            }
            return query.ToString();
        }

        /// <summary>問い合わせの結果を、状態の行と一覧に反映する。結果が少なければ、作成日時を背景で求めて列を埋める。</summary>
        private void ApplySearchResult(string text, string query, EverythingResult result, int seq, CancellationToken token)
        {
            switch (result.Status)
            {
                case EverythingStatus.Ok:
                    break;
                case EverythingStatus.NotRunning:
                    ShowEverythingMissing();
                    return;
                default:
                    _searchPanel.SetStatus(result.Message);
                    return;
            }

            _searchHits = result.Hits;
            _searchTitle = text;
            double seconds = result.Elapsed.TotalSeconds;
            _searchSummary = result.Total > result.Hits.Length
                ? $"上位 {result.Hits.Length:N0} 件（全 {result.Total:N0} 件）・検索 {seconds:0.00} 秒"
                : $"{result.Hits.Length:N0} 件・検索 {seconds:0.00} 秒";
            if (result.Hits.Length > CreatedFillMax)
            {
                _searchSummary += $"（作成日時は {CreatedFillMax:N0} 件以下のときに表示します）";
            }
            if (SearchShown)
            {
                ShowSearchHits(true);
            }
            if (result.Hits.Length > 0 && result.Hits.Length <= CreatedFillMax)
            {
                _ = FillCreatedAsync(query, seq, token);
            }
        }

        /// <summary>Everything が見つからないときの知らせ。入っていれば「Everything を起動」のボタンも出す。</summary>
        private void ShowEverythingMissing()
        {
            if (EverythingLauncher.FindExe() != null)
            {
                _searchPanel.SetStatus("Everything が起動していません。", true);
            }
            else
            {
                _searchPanel.SetStatus("Everything が見つかりません。voidtools の Everything 1.4 を入れて起動してください"
                    + "（Everything 1.5 の試用版は、別の名前で動くため見つけられません）");
            }
        }

        /// <summary>「Everything を起動」: 起動して、少し待ってから検索し直す。</summary>
        private async void StartEverything()
        {
            string exe = EverythingLauncher.FindExe();
            if (exe == null)
            {
                ShowEverythingMissing();
                return;
            }
            string error = EverythingLauncher.Start(exe);
            if (error != null)
            {
                _searchPanel.SetStatus($"Everything を起動できません: {error}");
                return;
            }
            _searchPanel.SetStatus("Everything を起動しました。準備ができたら検索します…");
            await Task.Delay(2000);   // Everything が窓（問い合わせの窓口）を作るまで待つ
            if (!IsDisposed && _searchPanel.QueryText.Length > 0)
            {
                await RunSearchAsync();
            }
            else if (!IsDisposed)
            {
                _searchPanel.SetStatus("Everything を起動しました");
            }
        }

        /// <summary>
        /// 作成日時を背景で求め、結果と一覧の列を埋める（作成日時を最初の問い合わせで求めると、検索が 20 倍ほど遅くなるため）。
        /// </summary>
        private async Task FillCreatedAsync(string query, int seq, CancellationToken token)
        {
            Dictionary<string, DateTime> created;
            try
            {
                created = await Task.Run(() => EverythingClient.SearchCreated(query, SearchMax, token));
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.SearchRun", "作成日時を求められません", ex);
                return;
            }
            if (created == null || seq != _searchSeq || IsDisposed)
            {
                return;
            }
            foreach (SearchHit hit in _searchHits)
            {
                if (created.TryGetValue(hit.FullPath, out DateTime value))
                {
                    hit.Created = value;
                }
            }
            if (!SearchShown)
            {
                return;
            }
            foreach (ListRow row in _searchList.Rows)
            {
                if (row.Tag is SearchHit hit)
                {
                    row.Created = hit.Created;
                }
            }
            _searchList.View.Invalidate();
            if (GetSortSettings(SortContext.Search).Column == SortColumn.Created)
            {
                ApplySortCore(_searchList);   // 作成日時で並べているなら、埋まった値で並べ直す
            }
        }

        // ---- 結果の一覧 ----

        /// <summary>
        /// 前回の検索の結果を一覧に出す（今の検索用の並び設定で並べる）。行のモデル（T13）を作って一度に出す。
        /// keepPicture なら、表示中の画像を消さず、新しい結果に同じファイルがあれば選んだままにする（要件 11.2 の 6）。
        /// </summary>
        private void ShowSearchHits(bool keepPicture)
        {
            var watch = Stopwatch.StartNew();
            bool left = _searchView;   // 右ペインの検索（F56）は、左の画像・タイトルに触らない（D10）
            string shown = left && keepPicture ? _shownPath : null;
            if (left && keepPicture)
            {
                _currentRow = null;   // 前の一覧の行は使えない（画像はそのまま）
                _currentIndex = -2;
            }
            else if (left)
            {
                ClearPicture();
            }
            var rows = new List<ListRow>(_searchHits.Length);
            foreach (SearchHit hit in _searchHits)
            {
                rows.Add(MakeSearchRow(hit));
            }
            ReplaceRows(_searchList, rows);
            ApplySortCore(_searchList);   // 並べて一覧に出す・並べ替えの記号・ページ送りの対象の作り直し
            if (left)
            {
                SetTitle(_searchTitle.Length > 0 ? $"検索: {_searchTitle}" : "検索");
            }
            if (_searchList.Count > 0)
            {
                _searchList.View.Items[0].Focused = true;
                _searchList.View.EnsureVisible(0);
            }
            SelectShownRow(shown);
            FinishSearchRows(watch);
        }

        /// <summary>一覧へ入れ終えた。状態の行に件数と時間を出す。</summary>
        private void FinishSearchRows(Stopwatch watch)
        {
            Debug.WriteLine($"検索結果の一覧: {_searchList.Count} 件 {watch.ElapsedMilliseconds} ms");
            _searchPanel.SetStatus(_searchSummary.Length > 0 ? $"{_searchSummary}・表示 {watch.Elapsed.TotalSeconds:0.00} 秒" : "");
        }

        /// <summary>表示中の画像の行が一覧にあれば、表示し直さずに選ぶ（イメージバーの位置も合わせる）。</summary>
        private void SelectShownRow(string shown)
        {
            if (shown == null)
            {
                return;
            }
            ListRow row = _searchList.Rows.FirstOrDefault(r => r.Tag is SearchHit h && string.Equals(h.FullPath, shown, StringComparison.OrdinalIgnoreCase));
            if (row == null)
            {
                return;
            }
            _suppressSelectionShow = true;   // 同じ画像なので、読み込み直さない
            try
            {
                _searchList.SelectRow(row, false, true, true);
            }
            finally
            {
                _suppressSelectionShow = false;
            }
            _currentRow = row;
            _currentIndex = -2;
            UpdateImageBar();
        }

        /// <summary>結果の 1 件の行。値はすべて SearchHit から（ディスクを読まない）。</summary>
        private ListRow MakeSearchRow(SearchHit hit)
        {
            ListRow row = NewRow(hit);
            var kind = _fileKinds.Get(hit.IsFolder, Path.GetExtension(hit.Name));
            row.Name = hit.Name;
            row.ImageIndex = kind.Icon;
            row.TypeName = kind.TypeName;
            row.Size = !hit.IsFolder && hit.Size >= 0 ? hit.Size : -1;   // 空欄は、並べ替えで 0 として比べる（フォルダ表示と同じ）
            row.Modified = hit.Modified != DateTime.MinValue ? hit.Modified : (DateTime?)null;
            row.Created = hit.Created;
            row.Location = hit.Directory;
            row.IsFolder = hit.IsFolder;
            row.IsArchive = hit.IsArchive;
            return row;
        }

        /// <summary>検索欄で ↓: 結果の一覧へ（選んでいなければ先頭を選ぶ）。</summary>
        private void FocusSearchResults()
        {
            if (_searchList.Count == 0)
            {
                return;
            }
            _searchList.View.Focus();
            if (_searchList.View.SelectedIndices.Count == 0)
            {
                ListRow first = _searchList.TopRow ?? _searchList.Rows[0];
                _searchList.SelectRow(first, false, true, false);
            }
        }

        // ---- 設定画面 ----

        /// <summary>設定画面の分類「検索」（F38 の 11 章）。</summary>
        private SettingsPage BuildSearchPage()
        {
            var st = AppSettings.Instance;
            var page = new SettingsPage { Name = "検索" };
            page.Items.Add(new CheckSetting
            {
                Title = "入力中に自動で検索する",
                Description = "検索欄に打って、0.4 秒止まると検索します。切ると、Enter か「検索」ボタンで検索します（自動で検索するときも、Enter・ボタンはすぐ検索します）。",
                Get = () => st.SearchAutoRun,
                Set = v => st.SearchAutoRun = v
            });
            page.Items.Add(new NumberSetting
            {
                Title = "自動で検索する最小の文字数",
                Unit = "文字", Min = 1, Max = 5,
                Description = "これより短いときは、自動では検索しません（1 文字の検索は結果がとても多く、一覧に出すのに時間がかかるため）。Enter・「検索」ボタンなら 1 文字でも検索します。",
                Get = () => Math.Clamp(st.SearchAutoMinLength, 1, 5),
                Set = v => st.SearchAutoMinLength = v
            });
            return page;
        }
    }
}
