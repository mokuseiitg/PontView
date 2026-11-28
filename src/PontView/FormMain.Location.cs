using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PontView.Items;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 場所（閲覧項目）を開いて一覧を作る（T16 段階 3）。中身は背景で読み（フォルダは .NET、書庫は目録）、UI スレッドを止めない。
    /// 行の値（サイズ・日時・アイコン）は読んだときに入れる。項目ごとに違うアイコン（.exe など）だけ、見えている行を背景で聞く。
    /// </summary>
    public partial class FormMain
    {
        private const int LoadingNoticeDelayMs = 200;   // 読み込みがこれより長く続いたら、ステータスバーに知らせる
        private const string LoadingNotice = "読み込み中…";

        private ViewItem _location;                 // 一覧に出している場所。本棚の一覧・検索の表示では null
        private CancellationTokenSource _listCts;   // 読み込み中の列挙。場所が変わったら取り消す

        /// <summary>フォルダ表示のツリーで場所が選ばれた。</summary>
        private void OnTreeLocationSelected(ViewItem location)
        {
            if (_shelfView || _searchView)
            {
                return;   // 本棚表示・検索表示の間は、隠れているフォルダ表示のツリーの選択（復元・シェルの通知など）で、一覧を変えない（F32・F38）
            }
            if (TakeRenameRelocation(location))
            {
                return;   // 親の一覧で、書庫の名前を変えた。書庫の中の同じ所へ移り直す（F83、FormMain.ParentListMenu.cs）
            }

            ShowLocation(location);
        }

        /// <summary>
        /// 場所を一覧に出す。フォルダ表示のツリー・本棚のツリー（F32）で場所を選んだときに呼ぶ。
        /// 一覧はすぐ空にし（前の場所の行と取り違えないため）、中身を背景で読んでから行を出す。画像は前の場所のまま（自動表示で替わる）。
        /// 読む間に別の場所が選ばれたら、後半（並べ替え・履歴・見張り・自動表示）は行わない。
        /// </summary>
        private async void ShowLocation(ViewItem location)
        {
            toolStripTextBoxPath.Text = LocationName(location);
            OnNavigatedByUser();   // 復元の確認中に別の場所へ移動したら、復元は取りやめる
            CancelPendingRefresh();   // 予約済みの一覧の作り直し（B24）は、場所が変わったら不要
            if (ReferenceEquals(_location, location))
            {
                return;   // 同じ項目（同じノードの選び直し）
            }
            // 書庫を開いた直後か（直前の場所が、その書庫の中でない）。F21 で、画像のある最初のフォルダまで自動で展開する
            bool justOpenedArchive = location.Kind == ViewItemKind.Archive && !IsSameOrUnder(_location, location);
            _location = location;
            SyncParentList(location);   // 親の一覧の行を選び直す・親が替われば読み直す（F83、FormMain.ParentList.cs）
            StopImageCheckForMove();   // まとめての破損のチェック（F8）は、場所を移ったらやめる
            StopWatching();   // 前の場所の見張り（B24）は、読み終えてから新しい場所で始め直す
            ClearFolderRows();
            UpdateTitle();   // タイトルは名前だけ（F44、FormMain.Title.cs）

            var watch = Stopwatch.StartNew();   // 一覧の時間の計測（T13 段階 0 から。暫定）
            (List<ListRow> rows, OmittedFiles omitted) = await LoadRowsAsync(location, listEmpty: true);   // 一覧は空にしたので、読み終えるまで一覧の上は「待ち状態」（F54）
            if (rows == null)
            {
                return;   // 取り消された（別の場所へ移った）
            }
            long loadMs = watch.ElapsedMilliseconds;
            if (IsProgressiveLocation(location) && _folderList.Count > 0)
            {
                MergeFolderRows(location, rows);   // 届いた順に出した行と、その選択を保つ（T20、FormMain.LocationProgressive.cs）
            }
            else
            {
                ReplaceRows(_folderList, rows, omitted);
                ApplySort(location);   // 場所の種類（フォルダ／書庫内）に応じた並び設定を適用し、一覧に出す
            }
            Debug.WriteLine($"[T13] 場所の一覧: {_folderList.Count} 件・読み込み {loadMs} ms・並べ替えと表示 {watch.ElapsedMilliseconds - loadMs} ms");
            RecordOpen(location, _folderList.Count, loadMs, watch.ElapsedMilliseconds);   // 処理時間の記録（T7）
            InvalidateStatusTotals();   // ファイル総数・合計（F47）
            RecordHistory(location);   // 戻る・進むの履歴（F30、FormMain.Toolbar.cs）
            RecordRecentPlace(location);   // 最近開いた場所（F79、FormMain.History.cs）
            StartWatching(location);   // 外部の変更を見張る（B24、FormMain.Refresh.cs）
            if (!SelectUpFromRow(location))   // 「上へ」なら元の場所の行を選び、自動表示はしない（F43、FormMain.SelectAfterUp.cs）
            {
                RequestAutoShow(justOpenedArchive);   // 開いたとき、最初の画像を表示する（F16・F21、FormMain.AutoShow.cs）
            }
        }

        /// <summary>
        /// 場所の中身を背景で読み、一覧の行を作る（フォルダ・書庫と、表示できる拡張子のファイル）。ツリーの展開の印も中身に合わせる（B47）。
        /// 前の読み込みは取り消す。取り消されたら行は null。読めないとき（権限・届かない・壊れた書庫）は理由を出し、空の行を返す。
        /// 行にしなかったファイル（表示できない拡張子）の数と合計も返す（ファイル総数に足す。F66）。
        /// listEmpty なら、一覧は空で操作できないので、読む間は一覧の上を「待ち状態」にする（F54）。
        /// </summary>
        private async Task<(List<ListRow> Rows, OmittedFiles Omitted)> LoadRowsAsync(ViewItem location, bool listEmpty = false)
        {
            // 読み終える・取り消す・失敗するまで待ちカーソル（F54）。前の読み込みを取り消す前に始め、カーソルを途切れさせない
            using IDisposable busy = _busy.Begin("場所の一覧 " + location.DisplayName, listEmpty ? _folderList.View : null);
            _listCts?.Cancel();
            var cts = new CancellationTokenSource();
            _listCts = cts;
            using CancellationTokenRegistration endOnCancel = cts.Token.Register(busy.Dispose);   // 書庫の目録は途中で止まらないので、取り消したらすぐ終える
            ShowLoadingNoticeLater(cts);
            if (_statusLabel.Text.StartsWith("書庫を開けません") || _statusLabel.Text.StartsWith("開けません"))
            {
                _statusLabel.Text = "";   // 前の場所の失敗の知らせを残さない
            }
            try
            {
                var watch = Stopwatch.StartNew();
                // 空の一覧に出すネットワークの場所は、届いた子から順に出し、最初の子で待ちカーソルを戻す（T20）
                long firstMs = -1;
                IProgress<IReadOnlyList<ViewItem>> partial = listEmpty && IsProgressiveLocation(location)
                    ? new Progress<IReadOnlyList<ViewItem>>(found =>
                    {
                        if (ShowPartialRows(location, cts, found) && firstMs < 0)
                        {
                            firstMs = watch.ElapsedMilliseconds;
                            busy.Dispose();
                        }
                    })
                    : null;
                IReadOnlyList<ViewItem> children = await location.GetChildrenAsync(ChildFilter.All | ChildFilter.Hidden, partial, cts.Token);
                long enumMs = watch.ElapsedMilliseconds;
                if (firstMs >= 0)
                {
                    Debug.WriteLine($"[T20] 届いた順に出す {location.DisplayName}: 最初の子 {firstMs} ms・終わり {enumMs} ms");
                }
                bool showHidden = _folderTree.ShowHiddenFolders;
                IconCache icons = _folderTree.Icons;
                int firstSeq = _rowSeq;
                _rowSeq += children.Count;
                (List<ListRow> rows, bool hasContainers, OmittedFiles omitted) = await Task.Run(() => MakeRows(children, firstSeq, icons, showHidden), cts.Token);
                if (cts.IsCancellationRequested)
                {
                    return (null, default);
                }
                if (!_listImageListSet && _folderList.View.IsHandleCreated)
                {
                    SetListImageList(icons.SmallImageList);   // 起動のときに得られなかったイメージリストを付け直す
                }
                _folderTree.UpdateGlyph(location.FullPath, hasContainers);   // ツリーのその場所の展開の印を、一覧の中身に合わせる（B47）
                UpdateShelfGlyph(location, hasContainers);
                Debug.WriteLine($"[T13] 列挙: {children.Count} 件・列挙 {enumMs} ms・行の作成 {watch.ElapsedMilliseconds - enumMs} ms");
                return (rows, omitted);
            }
            catch (Exception ex)
            {
                if (cts.IsCancellationRequested)
                {
                    return (null, default);
                }
                AppLog.Error("FormMain.Location", $"場所を読めません: {location.FullPath}", ex);
                bool archive = location.Kind == ViewItemKind.Archive || location.IsInArchive;
                _statusLabel.Text = $"{(archive ? "書庫を開けません" : "開けません")}: {location.DisplayName}（{ex.Message}）";
                return (new List<ListRow>(), default);
            }
            finally
            {
                if (ReferenceEquals(_listCts, cts))
                {
                    _listCts = null;
                    if (_statusLabel.Text == LoadingNotice)
                    {
                        _statusLabel.Text = "";
                    }
                }
            }
        }

        /// <summary>
        /// 本棚表示なら、選んでいる本棚のノードの展開の印も、一覧の中身に合わせる（B47 と同じ。背景で印を確かめない
        /// ネットワーク越しの場所などで、子が無いのに印が残らないように）。
        /// </summary>
        private void UpdateShelfGlyph(ViewItem location, bool hasContainers)
        {
            FolderNode node = _shelfView ? _shelfTree?.SelectedNode : null;
            string path = ShelfTree.PathOf(node);
            if (path != null && string.Equals(path.TrimEnd('\\'), location.FullPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                _shelfTree.Tree.UpdateGlyph(node, hasContainers);
            }
        }

        /// <summary>
        /// 子から行を作る（背景のスレッドで）。入れ物はすべて、ファイルは表示できる拡張子だけ。ツリーに出る子があるかも返す。
        /// 行にしなかったファイルは、数とサイズの合計だけを返す（ファイル総数に足す。F66）。
        /// </summary>
        private static (List<ListRow> Rows, bool HasContainers, OmittedFiles Omitted) MakeRows(IReadOnlyList<ViewItem> children, int firstSeq, IconCache icons, bool showHidden)
        {
            var rows = new List<ListRow>(children.Count);
            bool hasContainers = false;
            int omittedCount = 0, omittedUnknown = 0;
            long omittedSize = 0;
            foreach (ViewItem child in children)
            {
                if (child.IsContainer)
                {
                    hasContainers |= showHidden || (child.Info.Attributes & FileAttributes.Hidden) == 0;
                }
                else if (!AppSettings.Instance.IsShowable(child.Extension.ToLowerInvariant()))
                {
                    // 一覧に出ないファイル（テキストなど）は数えるだけ
                    omittedCount++;
                    if (child.Info.Size >= 0)
                    {
                        omittedSize += child.Info.Size;
                    }
                    else
                    {
                        omittedUnknown++;
                    }
                    continue;
                }
                rows.Add(MakeRow(child, firstSeq + rows.Count, icons));
            }
            return (rows, hasContainers, new OmittedFiles(omittedCount, omittedSize, omittedUnknown));
        }

        /// <summary>項目から行を作る。値は列挙で取れたもの。アイコンは拡張子ごと（ファイルを読まない）。</summary>
        private static ListRow MakeRow(ViewItem item, int seq, IconCache icons)
        {
            bool folder = item.IsContainer && item.Kind != ViewItemKind.Archive;
            bool driveRoot = item.Kind == ViewItemKind.Folder && item.FullPath.Length <= 3;   // "D:\"。日時は出さない（今までと同じ）
            return new ListRow(item, seq)
            {
                Name = item.DisplayName,
                TypeName = icons.GetTypeName(item),
                IsFolder = folder,
                IsArchive = item.Kind == ViewItemKind.Archive,
                Size = folder ? -1 : item.Info.Size,
                Modified = driveRoot ? null : item.Info.Modified,
                Created = driveRoot ? null : item.Info.Created,
                ImageIndex = icons.GetQuick(item).Index,
            };
        }

        /// <summary>読み込みが長く続いたら（同じ読み込みの最中なら）、ステータスバーに「読み込み中…」を出す。消すのは読み込みの終わり。</summary>
        private async void ShowLoadingNoticeLater(CancellationTokenSource cts)
        {
            await Task.Delay(LoadingNoticeDelayMs);
            if (ReferenceEquals(_listCts, cts) && !IsDisposed)
            {
                _statusLabel.Text = LoadingNotice;
            }
        }

        /// <summary>
        /// 見えている行のアイコンを、項目ごとに聞く必要があれば（.exe・.lnk・desktop.ini のフォルダ・PC の下の項目）背景で聞き、届いたら描き直す。
        /// 行を描くとき（RetrieveVirtualItem）に呼ぶ。1 行につき 1 回だけ。list は行のある一覧（省くとフォルダの一覧。親の一覧は F83）。
        /// </summary>
        private async void QueryRowIcon(ListRow row, RowList list = null)
        {
            list ??= _folderList;
            if (row == null || row.IconRequested || !(row.Tag is ViewItem item))
            {
                return;
            }
            row.IconRequested = true;
            IconCache icons = _folderTree.Icons;
            if (!icons.NeedsItemQuery(item))
            {
                return;
            }
            await Task.Yield();   // 描画の知らせの中で描き直さない（覚えていれば、すぐ結果が返るため）
            try
            {
                ItemIconResult result = await icons.QueryItemAsync(item, false, CancellationToken.None);
                int index = list.IndexOf(row);
                if (result.Icon.Index >= 0 && result.Icon.Index != row.ImageIndex)
                {
                    row.ImageIndex = result.Icon.Index;
                    if (index >= 0)
                    {
                        list.View.RedrawItems(index, index, true);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.Location", $"アイコンを得られない: {item.FullPath} / {ex.Message}");   // 拡張子ごとのアイコンのまま
            }
        }

        /// <summary>アドレスバーに出す場所の名前。シェルの仮想フォルダ（::{GUID}）は表示名。</summary>
        private static string LocationName(ViewItem item)
        {
            return item.FullPath.StartsWith("::", StringComparison.Ordinal) ? item.DisplayName : item.FullPath;
        }
    }
}
