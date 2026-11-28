using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// ツリーの子の読み込み・パスでの移動・見えている行の後埋め（アイコン・展開の印）。
    /// 読み込みは背景で行い、UI スレッドでは名前の辞書で合わせ込むだけにする（T16 の要件 4.4）。
    /// </summary>
    public sealed partial class FolderTree
    {
        private const int WaitCursorDelayMs = 200;   // 待ちカーソルを出すまでの遅れ（F54）。速い読み込みでちらつかないように
        private CancellationTokenSource _navigateCts;
        private int _waitingLoads;   // 「読み込み中…」の行が出ている読み込みの数（F54）

        /// <summary>展開する。子を読んでいなければ背景で読み始める。</summary>
        public void Expand(FolderNode node)
        {
            if (node == null || (!node.ShowsGlyph && node.LoadState == NodeLoadState.Loaded) || !_hooks.CanExpand(node))
            {
                return;   // 開けない（使う側が、確かめてから開き直す）
            }
            _toggledNode = node;
            _lastExpanded = node;
            _model.Expand(node);
            _toggledNode = null;   // 見えていなかったときは使われずに残るので消す
            _model.NotifyChanged(node);
            if (node.LoadState != NodeLoadState.Loaded && node.LoadState != NodeLoadState.Loading)
            {
                StartLoad(node);
            }
        }

        /// <summary>たたむ。選んでいるノードが中にあれば、たたんだノードを選ぶ（今の版・Leeyes と同じ。F33）。</summary>
        public void Collapse(FolderNode node)
        {
            if (node == null || !node.IsExpanded)
            {
                return;
            }
            bool selectionInside = false;
            for (FolderNode p = _selected?.Parent; p != null; p = p.Parent)
            {
                if (ReferenceEquals(p, node))
                {
                    selectionInside = true;
                    break;
                }
            }
            _toggledNode = node;
            _model.Collapse(node);
            _toggledNode = null;
            _model.NotifyChanged(node);
            if (selectionInside)
            {
                _selected = node;
                Select(node, raise: false);
                RaiseSelected(byUser: true);
            }
        }

        public void Toggle(FolderNode node)
        {
            if (node == null)
            {
                return;
            }
            if (node.IsExpanded)
            {
                Collapse(node);
            }
            else
            {
                Expand(node);
            }
        }

        /// <summary>子を読み直す（F5・変更通知）。今のノードは同じ場所なら作り直さない。</summary>
        public void RefreshNode(FolderNode node)
        {
            if (node != null)
            {
                StartLoad(node);
            }
        }

        /// <summary>子を背景で読み始める（終わりを待たない）。</summary>
        private async void StartLoad(FolderNode node)
        {
            await LoadAsync(node);
        }

        /// <summary>子を背景で読み、終わったら UI スレッドで合わせ込む。前の読み込みは取り消す。例外は中で記録して知らせる。</summary>
        private async Task LoadAsync(FolderNode node)
        {
            node.LoadCts?.Cancel();
            var cts = new CancellationTokenSource();
            node.LoadCts = cts;
            NodeLoadState before = node.LoadState;
            node.LoadState = NodeLoadState.Loading;
            _model.NotifyChanged(node);   // 「読み込み中…」を出す
            bool waiting = node.IsExpanded && node.Children.Count == 0;   // 「読み込み中…」の行が出ている（利用者が待っている。F54）
            if (waiting)
            {
                BeginWait();
            }
            var sw = Stopwatch.StartNew();
            long firstPartial = -1;
            try
            {
                ChildFilter filter = ChildFilter.Containers | (ShowHiddenFolders ? ChildFilter.Hidden : 0);
                // ネットワーク（「ネットワーク」・サーバー）は、届いた子から順に出す（T20）。最初の子が出たら待ちカーソルを戻す
                IProgress<IReadOnlyList<ViewItem>> partial = null;
                if (IsProgressive(node))
                {
                    partial = new Progress<IReadOnlyList<ViewItem>>(found =>
                    {
                        if (MergePartial(node, cts, found) && firstPartial < 0)
                        {
                            firstPartial = sw.ElapsedMilliseconds;
                            if (waiting)
                            {
                                waiting = false;
                                EndWait();
                            }
                        }
                    });
                }
                IReadOnlyList<ViewItem> items = await node.Item.GetChildrenAsync(filter, partial, cts.Token);
                long loaded = sw.ElapsedMilliseconds;
                List<ViewItem> ordered = node.Item.Kind == ViewItemKind.ShellRoot
                    ? items.ToList()   // シェルの仮想フォルダはシェルの順（エクスプローラと同じ）
                    : await Task.Run(() => SortContainers(items), cts.Token);
                await WaitRenameAsync();   // 名前の編集中に行を変えると、編集が取りやめになるため
                if (cts.IsCancellationRequested)
                {
                    return;
                }
                long sorted = sw.ElapsedMilliseconds;
                if (ReferenceEquals(node, _lastExpanded))
                {
                    _toggledNode = node;   // 利用者が開いたフォルダの子を足すときは、そのフォルダを目印にする
                }
                List<FolderNode> removed = _model.ReplaceChildren(node, ordered);
                _toggledNode = null;
                node.LoadState = NodeLoadState.Loaded;
                node.Glyph = ordered.Count > 0 ? GlyphState.Has : GlyphState.None;
                _model.NotifyChanged(node);
                QueueWatcherSync();
                MoveSelectionOutOf(removed, node);
                OnDiagnostic($"読み込み {node.Item.DisplayName}: {ordered.Count} 件・{(firstPartial >= 0 ? $"最初の子 {firstPartial} ms・" : "")}列挙 {loaded} ms・並べ替え {sorted - loaded} ms・合わせ込み {sw.ElapsedMilliseconds - sorted} ms");
            }
            catch (OperationCanceledException)
            {
                if (ReferenceEquals(node.LoadCts, cts))
                {
                    node.LoadState = before == NodeLoadState.Loading ? NodeLoadState.NotLoaded : before;
                    _model.NotifyChanged(node);
                }
            }
            catch (Exception ex)
            {
                node.LoadState = NodeLoadState.Failed;
                node.Glyph = GlyphState.None;
                _model.NotifyChanged(node);
                // 外で消えた場所（自身の見張りで読み直して失敗した）は失敗ではないので知らせず、親を読み直して行を消す（B62）
                if (IsGoneFromDisk(node.Item))
                {
                    Trace.WriteLine($"[FolderTree] {node.Item.FullPath} は消えている（読み直しをやめ、親を読み直す）: {ex.Message}");
                    QueueRefresh(node.Parent);
                    return;
                }
                // 読めない場所（権限・壊れた書庫・届かない共有）。記録し、使う側に知らせる
                Trace.WriteLine($"[FolderTree] {node.Item.FullPath} の子を読めない: {ex}");
                LoadFailed?.Invoke(this, new FolderLoadFailedEventArgs(node.Item, ex));
            }
            finally
            {
                if (waiting)
                {
                    EndWait();
                }
            }
        }

        /// <summary>
        /// ディスクから消えたフォルダ・書庫ファイルか（B62）。ネットワークは確かめで止まることがあるので調べない（false）。
        /// 書庫の中の項目（書庫の中の書庫も）は false（外の書庫ファイルが有れば、読めないのは失敗）。
        /// </summary>
        private static bool IsGoneFromDisk(ViewItem item)
        {
            if (item.IsRemote || item.IsInArchive || (item.Kind != ViewItemKind.Folder && item.Kind != ViewItemKind.Archive))
            {
                return false;
            }
            string path = item.FullPath;
            if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("::", StringComparison.Ordinal))
            {
                return false;
            }
            return !Directory.Exists(path) && !File.Exists(path);
        }

        /// <summary>利用者が待つ読み込みを 1 つ始める。続いたら、ツリーの上を「バックグラウンドで作業中」にする（F54。ほかのノードは操作できる）。</summary>
        private async void BeginWait()
        {
            if (++_waitingLoads > 1)
            {
                return;
            }
            await Task.Delay(WaitCursorDelayMs);
            if (_waitingLoads > 0 && !IsDisposed)
            {
                Cursor = Cursors.AppStarting;   // 中の一覧が受け継ぐ。マウスが上にあれば、その場で替わる
            }
        }

        /// <summary>利用者が待つ読み込みを 1 つ終える。全部終わったら、すぐカーソルを戻す。</summary>
        private void EndWait()
        {
            if (--_waitingLoads <= 0)
            {
                _waitingLoads = 0;
                if (Cursor == Cursors.AppStarting)
                {
                    ResetCursor();   // 使う側のカーソル（フォーム）を受け継ぐ
                }
            }
        }

        /// <summary>フォルダを先に、書庫を後に、それぞれ自然順で並べる（今の ExpTree と同じ）。</summary>
        private static List<ViewItem> SortContainers(IReadOnlyList<ViewItem> items)
        {
            return items
                .OrderBy(i => i.Kind == ViewItemKind.Archive ? 1 : 0)
                .ThenBy(i => i.DisplayName, NaturalStringComparer.Instance)
                .ToList();
        }

        /// <summary>選んでいるノードが消えたら、親（読み直したノード）を選ぶ。使う側が移動を引き受けたら（口）、選択なしにする。</summary>
        private void MoveSelectionOutOf(List<FolderNode> removed, FolderNode parent)
        {
            if (_selected == null || removed.Count == 0)
            {
                return;
            }
            var gone = new HashSet<FolderNode>(removed);
            for (FolderNode n = _selected; n != null; n = n.Parent)
            {
                if (gone.Contains(n))
                {
                    if (_hooks.SelectionRemoved(n, parent))
                    {
                        Select(null, raise: false);
                        return;
                    }
                    Select(parent, raise: true);
                    return;
                }
            }
        }

        /// <summary>
        /// パスの場所へ移動する（起動の復元・アドレスバー・上へ）。経路のノードだけを先に作って選び、
        /// 各階層の兄弟は背景で読んで合わせ込む。ネットワーク（「ネットワーク」・サーバー）の兄弟は、利用者が開くまで読まない（T14）。
        /// 目的まで見つかれば true。見つからなければ、見つかったところまでを選んで false。
        /// </summary>
        public async Task<bool> NavigateToAsync(string path, CancellationToken token = default)
        {
            _navigateCts?.Cancel();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            _navigateCts = cts;
            var sw = Stopwatch.StartNew();
            ResolveResult result = await _resolver.ResolveAsync(path, cts.Token);
            if (cts.IsCancellationRequested || result.Chain.Count == 0)
            {
                return false;
            }
            long resolved = sw.ElapsedMilliseconds;

            FolderNode node = _model.Roots.FirstOrDefault(r => string.Equals(r.Item.FullPath, result.Chain[0].FullPath, StringComparison.OrdinalIgnoreCase));
            if (node == null)
            {
                OnDiagnostic($"移動 {path}: 最上位に {result.Chain[0].DisplayName} が無い");
                return false;
            }
            // 経路をたどる。知らない子は先に足し、兄弟を読む階層を覚えておく。
            // 行の数の設定は 1 回ごとに重いことがある（行が多いと 20 ms 余り）ので、行の変更は最後に 1 回だけ知らせる
            var siblings = new List<FolderNode>();
            _model.BeginUpdate();
            for (int i = 1; i < result.Chain.Count; i++)
            {
                ViewItem step = result.Chain[i];
                FolderNode child = node.FindChild(step.FullPath) ?? _model.AddPathChild(node, step);
                if (node.LoadState == NodeLoadState.NotLoaded)
                {
                    node.LoadState = NodeLoadState.Partial;
                }
                _model.Expand(node);
                if (node.LoadState == NodeLoadState.Partial && LoadsSiblingsOnNavigate(node))
                {
                    siblings.Add(node);
                }
                node = child;
            }
            _model.EndUpdate();
            long built = sw.ElapsedMilliseconds;
            Select(node, raise: true);
            OnDiagnostic($"移動 {path}: 経路 {result.Chain.Count} 階層・解決 {resolved} ms・経路を作る {built - resolved} ms・選ぶまで {sw.ElapsedMilliseconds} ms{(result.Complete ? "" : "（途中まで）")}");
            _ = LoadSiblingsAsync(siblings, cts.Token);   // 待たない（目的はもう選んである。例外は LoadAsync の中で知らせる）
            return result.Complete;
        }

        /// <summary>
        /// 経路の各階層の兄弟を、深い階層（目的の近く）から 1 つずつ順に読む。HDD を同時に何か所も読ませない。
        /// 次の移動が始まったら（取り消されたら）やめる。
        /// </summary>
        private async Task LoadSiblingsAsync(List<FolderNode> nodes, CancellationToken token)
        {
            for (int i = nodes.Count - 1; i >= 0 && !token.IsCancellationRequested; i--)
            {
                if (nodes[i].LoadState == NodeLoadState.Partial)
                {
                    await LoadAsync(nodes[i]);
                }
            }
        }

        /// <summary>移動のときに兄弟を読むか。ネットワークの最上位とサーバーは、コンピュータの探索が重いので読まない。</summary>
        private static bool LoadsSiblingsOnNavigate(FolderNode node)
        {
            return !(node.Item is ShellRootItem && node.Item.IsRemote);
        }

        /// <summary>見えている行の後埋め（アイコン・展開の印）を、描画のあとにまとめて始める。</summary>
        private void QueueVisibleWork()
        {
            if (_visibleWorkQueued || !IsHandleCreated)
            {
                return;
            }
            _visibleWorkQueued = true;
            BeginInvoke(new Action(() =>
            {
                _visibleWorkQueued = false;
                StartVisibleWork();
            }));
        }

        /// <summary>見えている行のうち、項目ごとのアイコン・展開の印が要るものを背景で調べる。</summary>
        private void StartVisibleWork()
        {
            if (_list.SystemImageList == IntPtr.Zero)
            {
                _list.SystemImageList = Icons.SmallImageList;   // 作ったときに得られなかったイメージリストを付け直す
            }
            var icons = new List<FolderNode>();
            var glyphs = new List<FolderNode>();
            foreach (FolderNode node in VisibleNodes())
            {
                if (!node.IconRequested && Icons.NeedsItemQuery(node.Item) && _hooks.GetLook(node)?.ImageIndex == null)
                {
                    node.IconRequested = true;
                    icons.Add(node);
                }
                if (!node.GlyphRequested && node.Glyph == GlyphState.Unknown && node.LoadState == NodeLoadState.NotLoaded
                    && node.Item.Kind == ViewItemKind.Folder && !node.Item.IsRemote)
                {
                    node.GlyphRequested = true;
                    glyphs.Add(node);
                }
            }
            foreach (FolderNode node in icons)
            {
                QueryIcon(node);
            }
            if (glyphs.Count > 0)
            {
                ProbeGlyphs(glyphs);
            }
        }

        /// <summary>今見えている行のノード。</summary>
        private IEnumerable<FolderNode> VisibleNodes()
        {
            if (_model.RowCount == 0)
            {
                yield break;
            }
            int top = _list.TopItem?.Index ?? 0;
            int rowHeight = Math.Max(1, _list.GetItemRect(top).Height);
            int count = _list.ClientSize.Height / rowHeight + 2;
            for (int i = top; i < Math.Min(_model.RowCount, top + count); i++)
            {
                yield return _model.RowAt(i);
            }
        }

        private async void QueryIcon(FolderNode node)
        {
            try
            {
                ItemIconResult result = await Icons.QueryItemAsync(node.Item, false, CancellationToken.None);
                if (result.Icon.Index >= 0)
                {
                    node.Icon = result.Icon;
                }
                if (!string.IsNullOrEmpty(result.DisplayName) && node.Item.IsContainer)
                {
                    node.Item.DisplayName = result.DisplayName;   // ドライブ名・desktop.ini のローカライズ名
                }
                _model.NotifyChanged(node);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[FolderTree] {node.Item.FullPath} のアイコンを得られない: {ex.Message}");   // 拡張子ごとのアイコンのまま
            }
        }

        /// <summary>
        /// 見えているフォルダに、子のフォルダか書庫があるかを背景で確かめる（最初の 1 件で止める）。
        /// 1 つずつ順に確かめ、HDD を同時に何か所も読ませない。
        /// </summary>
        private async void ProbeGlyphs(List<FolderNode> nodes)
        {
            bool hidden = ShowHiddenFolders;
            ItemContext context = _context;
            var paths = nodes.Select(n => n.Item.FullPath).ToList();
            bool[] has = await Task.Run(() => paths.Select(p => HasContainerChild(context, p, hidden)).ToArray());
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].LoadState == NodeLoadState.NotLoaded && nodes[i].Glyph == GlyphState.Unknown)
                {
                    nodes[i].Glyph = has[i] ? GlyphState.Has : GlyphState.None;
                    _model.NotifyChanged(nodes[i]);
                }
            }
        }

        private static bool HasContainerChild(ItemContext context, string path, bool hidden)
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = hidden ? 0 : FileAttributes.Hidden,
            };
            try
            {
                foreach (FileSystemInfo fsi in new DirectoryInfo(path).EnumerateFileSystemInfos("*", options))
                {
                    if ((fsi.Attributes & FileAttributes.Directory) != 0 || context.IsArchiveName(fsi.Name))
                    {
                        return true;
                    }
                }
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return true;   // 確かめられなければ印を出しておく（開いたときに理由が分かる）
            }
        }
    }
}
