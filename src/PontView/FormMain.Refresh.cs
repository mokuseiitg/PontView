using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 表示中のフォルダの外部からの変更（追加・削除・名前変更・更新）を検知して、一覧を作り直す（B24）。
    /// 検知には FileSystemWatcher を使う（シェルの変更通知は、数秒遅れて届くことがあったため）。
    /// 作り直しても、選択・フォーカス・スクロール位置・並び順を保ち、選択していた画像が消えたら次の画像を選ぶ。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>変化が続く間、作り直しを待つ時間（最後の変化から）。</summary>
        private const int RefreshDelayMs = 500;

        /// <summary>最初の変化から、これを超えて待たせない（コピーなどの連続した変化の最中も、ときどき更新する）。</summary>
        private const int RefreshMaxWaitMs = 2000;

        private Timer _refreshTimer;
        private DateTime _refreshFirstChange = DateTime.MinValue;
        private FileSystemWatcher _watcher;
        private bool _refreshing;   // 作り直しの最中は、変化を無視する（作り直しの途中の通知で、繰り返さない）

        /// <summary>
        /// 作り直しのタイマーを用意する。閉じるときに、監視とタイマーを解放する。
        /// </summary>
        private void InitRefresh()
        {
            _refreshTimer = new Timer { Interval = RefreshDelayMs };
            InitListLabelEditGuard();   // 名前の編集中は作り直さない（B45、FormMain.CreateFolder.cs）
            _refreshTimer.Tick += (s, e) =>
            {
                _refreshTimer.Stop();
                _refreshFirstChange = DateTime.MinValue;
                _ = RefreshListAsync(true);   // 見張りの変化は、今使っている一覧に関係なく、フォルダの一覧へ入れる（F81 の NG）
            };
            FormClosed += (s, e) =>
            {
                StopWatching();
                _refreshTimer.Dispose();
            };
        }

        /// <summary>
        /// 場所が変わったとき、新しい場所の監視を始める。ローカルの実フォルダだけが対象
        /// （書庫の中は外から変わらない。ネットワークの場所は、監視の信頼性と待ちの問題があるので、対象にしない）。
        /// </summary>
        private void StartWatching(ViewItem location)
        {
            StopWatching();
            if (!IsLocalFolder(location))
            {
                return;
            }
            string path = location.FullPath;
            try
            {
                if (!Directory.Exists(path))
                {
                    return;
                }
                _watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024   // 大量のコピーでも、あふれにくくする
                };
                // 通知は別のスレッドで届く。画面の操作は UI スレッドで行う
                FileSystemEventHandler onChanged = (s, e) => PostScheduleRefresh();
                _watcher.Created += onChanged;
                _watcher.Deleted += onChanged;
                _watcher.Changed += onChanged;
                _watcher.Renamed += (s, e) => PostScheduleRefresh();
                _watcher.Error += (s, e) => PostScheduleRefresh();   // バッファのあふれなど。作り直しで取り戻す
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                // 監視できない場所（権限・特殊なフォルダ）では、自動更新を行わない
                AppLog.Warn("FormMain.Refresh", $"フォルダの監視を始められません: {path}", ex);
                StopWatching();
            }
        }

        /// <summary>
        /// ローカルの実フォルダか（書庫・書庫の中・シェルの仮想フォルダ・ネットワーク越しを除く）。外での変更の見張り（B24）の対象。
        /// </summary>
        private static bool IsLocalFolder(ViewItem location)
        {
            if (location == null || location.Kind != ViewItemKind.Folder || location.IsRemote)
            {
                return false;
            }
            string path = location.FullPath;
            return !(string.IsNullOrEmpty(path) || path.StartsWith(":") || SlowLocation.IsNetworkNamespace(path) || SlowLocation.IsNetworkDrivePath(path));
        }

        private void StopWatching()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        private void PostScheduleRefresh()
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (!_refreshing && !IsDisposed)
                    {
                        ForgetImageBytes(_location);   // 変わった場所の画像のバイト列をキャッシュから捨てる（T21 の D6）
                        ScheduleRefresh();
                    }
                }));
            }
            catch (InvalidOperationException)
            {
                // ウィンドウが閉じられる最中
            }
        }

        /// <summary>
        /// 作り直しを予約する。変化が続く間は延ばし、最初の変化から一定時間を超えたら待たせない。
        /// </summary>
        private void ScheduleRefresh()
        {
            if (_refreshFirstChange == DateTime.MinValue)
            {
                _refreshFirstChange = DateTime.UtcNow;
            }
            double waited = (DateTime.UtcNow - _refreshFirstChange).TotalMilliseconds;
            _refreshTimer.Stop();
            _refreshTimer.Interval = (int)Math.Max(1, Math.Min(RefreshDelayMs, RefreshMaxWaitMs - waited));
            _refreshTimer.Start();
        }

        /// <summary>場所が変わったとき、予約済みの作り直しを取りやめる。</summary>
        private void CancelPendingRefresh()
        {
            _refreshTimer?.Stop();
            _refreshFirstChange = DateTime.MinValue;
        }

        /// <summary>一覧を作り直す（終わりを待たない呼び出し元のため）。</summary>
        private void RefreshList()
        {
            _ = RefreshListAsync();
        }

        /// <summary>
        /// 一覧を作り直す。中身は背景で読み直す（ShowLocation と同じ LoadRowsAsync）。作り直すと項目は別のものになるので、
        /// 選択・フォーカス・先頭・表示中の画像は、フルパスで同じ項目に戻す（ViewItem.Equals。T16 段階 3）。
        /// folderOnly は見張り（B24）から: 今使っている一覧が検索・本棚（右ペインに置いたときも）でも、フォルダの一覧を読み直す。
        /// </summary>
        private async Task RefreshListAsync(bool folderOnly = false)
        {
            if (PostponeRefreshWhileEditing())
            {
                return;   // 名前の編集中に作り直すと、編集が取りやめになる（B45）。編集が終わってから作り直す
            }
            // F5・更新のボタンは今使っている一覧を読み直す。見張りからは、検索し直し・本棚の確かめ直しをしない
            if (!folderOnly && _list == _searchList)
            {
                _ = RunSearchAsync();   // 検索の一覧では、検索し直す（F38。右ペインの検索も）
                return;
            }
            if (!folderOnly && _list == _shelfList)
            {
                RefreshShelfList(true);   // 本棚の一覧では、登録項目を確かめ直す（F40。右ペインの本棚も）
                return;
            }
            ViewItem location = _location;
            if (location == null || location.Kind == ViewItemKind.Archive || location.IsInArchive || _listCts != null || IsDisposed)
            {
                return;   // 書庫の中は外から変わらない。読み込み中なら、その読み込みが新しい中身を出す
            }
            var refreshWatch = Stopwatch.StartNew();   // 計測（T13 段階 0。暫定）
            _refreshing = true;
            try
            {
                _folderTree.RefreshPath(location.FullPath);   // ツリーの子（書庫のノードも）を読み直す（外での名前変更・作り直し。B36・T16）
                (List<ListRow> rows, OmittedFiles omitted) = await LoadRowsAsync(location);
                if (rows == null || !ReferenceEquals(location, _location) || IsDisposed)
                {
                    return;   // 読む間に場所が変わった
                }
                ApplyRefreshedRows(rows, omitted);
            }
            finally
            {
                _refreshing = false;
                Debug.WriteLine($"[T13] 作り直し（B24）: {_folderList.Rows.Count} 件・{refreshWatch.ElapsedMilliseconds} ms");
            }
        }

        /// <summary>
        /// 作り直した行に差し替え、選択・フォーカス・先頭・表示中の画像を戻す。選択していた画像が消えたとき（削除・別のフォルダへの移動）は、
        /// 次の画像（なければ前の画像）を選んで表示する。名前変更は、「消えた項目と増えた項目で、サイズと更新日時が同じなら、
        /// 同じファイルが名前を変えた」と見なして、選択を保つ。omitted は一覧に出ないファイルの数と合計（F66）。
        /// </summary>
        private void ApplyRefreshedRows(List<ListRow> rows, OmittedFiles omitted)
        {
            // 作り直す前の状態を記録する
            var selected = new HashSet<ViewItem>();
            foreach (ListRow row in _folderList.SelectedRows())
            {
                selected.Add((ViewItem)row.Tag);
            }
            ViewItem focused = _folderList.FocusedRow?.Tag as ViewItem;
            ViewItem top = _folderList.TopRow?.Tag as ViewItem;
            ViewItem current = _currentRow?.Tag as ViewItem;   // 表示中（選択中）の画像
            // 送りの一覧（PageList）が検索の結果のときもあるので、フォルダの一覧の画像の行から数える（F81 の NG）
            var oldImages = new List<ViewItem>();
            foreach (ListRow row in _folderList.Rows)
            {
                if (row.IsPage)
                {
                    oldImages.Add((ViewItem)row.Tag);
                }
            }
            // 消えた画像の次を選ぶのは、フォルダの一覧で送っているときだけ（左に検索を出している間は、その表示を変えない）
            bool pagingFolder = PageList == _folderList;
            ViewItem selectedImage = pagingFolder && selected.Count == 1 && oldImages.Contains(FirstOf(selected)) ? FirstOf(selected) : null;
            int selectedImageIndex = selectedImage == null ? -1 : oldImages.IndexOf(selectedImage);

            _folderList.View.BeginUpdate();
            try
            {
                ReplaceRows(_folderList, rows, omitted);
                ApplySortCore(_folderList);
            }
            finally
            {
                _folderList.View.EndUpdate();
            }

            // 新しい一覧の行を、項目（フルパス）から引けるようにする
            var map = new Dictionary<ViewItem, ListRow>();
            foreach (ListRow row in _folderList.Rows)
            {
                map[(ViewItem)row.Tag] = row;
            }
            Dictionary<ViewItem, ViewItem> renamed = FindRenamed(selected, current, map);
            ViewItem Resolve(ViewItem item)
            {
                return item != null && renamed.TryGetValue(item, out ViewItem to) ? to : item;
            }

            // 選択・フォーカス・先頭を戻す（選択の復元が、画像の再表示を起こさないようにする）
            _suppressSelectionShow = true;
            try
            {
                foreach (ViewItem item in selected)
                {
                    if (map.TryGetValue(Resolve(item), out ListRow row))
                    {
                        _folderList.SelectRow(row, false, false, false);
                    }
                }
                if (focused != null && map.TryGetValue(Resolve(focused), out ListRow f))
                {
                    _folderList.View.Items[_folderList.IndexOf(f)].Focused = true;
                }
                if (top != null && map.TryGetValue(Resolve(top), out ListRow t))
                {
                    _folderList.View.TopItem = _folderList.View.Items[_folderList.IndexOf(t)];
                }
            }
            finally
            {
                _suppressSelectionShow = false;
            }

            // 表示中の画像の項目を、新しい一覧の項目に付け替える（ページ送りの位置の基準）
            if (current != null && map.TryGetValue(Resolve(current), out ListRow cur))
            {
                _currentRow = cur;
                _currentIndex = -2;
            }
            UpdateImageBar();   // 位置表示（n / m）を、新しい一覧で数え直す（B35）
            InvalidateStatusTotals();   // ファイル総数・合計（F47）

            // 選択していた画像が消えたら（名前変更を除く）、次（なければ前）の画像を選ぶ
            if (selectedImage != null && !map.ContainsKey(Resolve(selectedImage)))
            {
                SelectNeighborImage(oldImages, selectedImageIndex, map);
            }
        }

        /// <summary>
        /// 消えた項目（選択と表示中の画像のうち、新しい一覧に無いもの）を、サイズ・更新日時が同じ新しい項目に対応づける（名前変更）。
        /// </summary>
        private static Dictionary<ViewItem, ViewItem> FindRenamed(HashSet<ViewItem> selected, ViewItem current, Dictionary<ViewItem, ListRow> map)
        {
            var renamed = new Dictionary<ViewItem, ViewItem>();
            var gone = new List<ViewItem>();
            foreach (ViewItem item in selected)
            {
                if (!map.ContainsKey(item))
                {
                    gone.Add(item);
                }
            }
            if (current != null && !map.ContainsKey(current) && !selected.Contains(current))
            {
                gone.Add(current);
            }
            if (gone.Count == 0)
            {
                return renamed;
            }

            // 消えたものは少ないので、新しい一覧を 1 回なめて、同じサイズ・更新日時の項目を探す
            var used = new HashSet<ViewItem>();
            foreach (ViewItem candidate in map.Keys)
            {
                foreach (ViewItem old in gone)
                {
                    if (!renamed.ContainsKey(old) && !used.Contains(candidate)
                        && candidate.Info.Size == old.Info.Size && candidate.Info.Modified == old.Info.Modified)
                    {
                        renamed[old] = candidate;
                        used.Add(candidate);
                        break;
                    }
                }
            }
            return renamed;
        }

        /// <summary>
        /// 消えた画像の位置から、後ろ、なければ前へ向かって、新しい一覧に残っている最初の画像を選ぶ。
        /// 1 枚も残っていなければ、選択なしにして、表示を消す。
        /// </summary>
        private void SelectNeighborImage(List<ViewItem> oldImages, int removedIndex, Dictionary<ViewItem, ListRow> map)
        {
            ListRow next = null;
            for (int i = removedIndex + 1; i < oldImages.Count && next == null; i++)
            {
                map.TryGetValue(oldImages[i], out next);
            }
            for (int i = removedIndex - 1; i >= 0 && next == null; i--)
            {
                map.TryGetValue(oldImages[i], out next);
            }

            if (next == null)
            {
                ClearPicture();
                return;
            }
            _folderList.SelectRow(next, false, true, true);   // 選択が、表示を起こす（B2）
        }

        private static ViewItem FirstOf(HashSet<ViewItem> set)
        {
            foreach (ViewItem item in set)
            {
                return item;
            }
            return null;
        }
    }
}
