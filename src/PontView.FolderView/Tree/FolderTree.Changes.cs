using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// 外での変更をツリーに当てる（T16・B42 の要件の 8 章）。
    /// ファイルシステムは、開いていて読み込み済みのフォルダごとに FileSystemWatcher（直下だけ）で見張る。シェルの変更通知は、
    /// ほかのプログラムによるファイルの変更を取りこぼすため（B24・T16 の段階 2 の NG）。シェルの通知は、ドライブ・メディアの出し入れにだけ使う
    /// （DriveChangeMonitor。Vanara の ShellItemChangeWatcher は使わない）。
    /// 同じフォルダへの変化は 300 ms まとめ、そのフォルダの直下だけを背景で読み直す（再帰しない）。並びが変わらなければ描き直しだけ。
    /// </summary>
    public sealed partial class FolderTree
    {
        private const int RefreshDelayMs = 300;

        private readonly HashSet<FolderNode> _pendingRefresh = new HashSet<FolderNode>();
        private readonly System.Windows.Forms.Timer _refreshTimer = new System.Windows.Forms.Timer { Interval = RefreshDelayMs };
        private readonly Dictionary<FolderNode, FileSystemWatcher> _watchers = new Dictionary<FolderNode, FileSystemWatcher>();
        private DriveChangeMonitor _monitor;
        private bool _watchersSyncQueued;

        /// <summary>外での変更（フォルダの作成・削除・名前の変更、ドライブの出し入れ）をツリーに反映する（既定 OFF）。</summary>
        [DefaultValue(false)]
        public bool WatchChanges
        {
            get => _monitor != null;
            set
            {
                if (value == (_monitor != null))
                {
                    return;
                }
                if (value)
                {
                    _refreshTimer.Tick -= OnRefreshTimer;
                    _refreshTimer.Tick += OnRefreshTimer;
                    _monitor = new DriveChangeMonitor();
                    _monitor.DriveChanged += OnDriveChanged;
                    QueueWatcherSync();
                }
                else
                {
                    _monitor.Dispose();
                    _monitor = null;
                    _refreshTimer.Stop();
                    _pendingRefresh.Clear();
                    foreach (FileSystemWatcher w in _watchers.Values)
                    {
                        w.Dispose();
                    }
                    _watchers.Clear();
                }
            }
        }

        /// <summary>見張るフォルダを、今開いていて読み込み済みのフォルダに合わせる（行の並びが変わったあとにまとめて）。</summary>
        private void QueueWatcherSync()
        {
            if (_monitor == null || _watchersSyncQueued || !IsHandleCreated)
            {
                return;
            }
            _watchersSyncQueued = true;
            BeginInvoke(new Action(() =>
            {
                _watchersSyncQueued = false;
                SyncWatchers();
            }));
        }

        private void SyncWatchers()
        {
            if (_monitor == null)
            {
                return;
            }
            // 見張るべきフォルダ: 見えていて、開いていて、読み込み済みのファイルシステムのフォルダ
            var wanted = new HashSet<FolderNode>();
            for (int i = 0; i < _model.RowCount; i++)
            {
                FolderNode node = _model.RowAt(i);
                if (node.IsExpanded && node.LoadState == NodeLoadState.Loaded && node.Item.Kind == ViewItemKind.Folder)
                {
                    wanted.Add(node);
                }
            }
            foreach (FolderNode node in new List<FolderNode>(_watchers.Keys))
            {
                if (!wanted.Contains(node))
                {
                    _watchers[node].Dispose();
                    _watchers.Remove(node);
                }
            }
            foreach (FolderNode node in wanted)
            {
                if (!_watchers.ContainsKey(node))
                {
                    StartWatcher(node);
                }
            }
        }

        /// <summary>
        /// path の下を見張っている見張りを止める（B49）。中のフォルダが開かれていると、Windows は path の名前を変えさせない
        /// （path そのものの見張りは残してよい）。名前を変えたあと（失敗しても）<see cref="ResyncWatchers"/> で始め直す。
        /// </summary>
        public void ReleaseWatchersUnder(string path)
        {
            string prefix = path.TrimEnd('\\') + "\\";
            foreach (FolderNode node in new List<FolderNode>(_watchers.Keys))
            {
                if (node.Item.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    _watchers[node].Dispose();
                    _watchers.Remove(node);
                }
            }
        }

        /// <summary>見張りを、今開いていて読み込み済みのフォルダに合わせ直す（名前の変更のあとなど）。</summary>
        public void ResyncWatchers()
        {
            QueueWatcherSync();
        }

        private void StartWatcher(FolderNode node)
        {
            try
            {
                var watcher = new FileSystemWatcher(node.Item.FullPath)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,   // フォルダと書庫ファイルの出入り
                };
                FileSystemEventHandler changed = (s, e) => OnWatcherEvent(node);
                watcher.Created += changed;
                watcher.Deleted += changed;
                watcher.Renamed += (s, e) => OnWatcherEvent(node);
                watcher.Error += (s, e) => OnWatcherEvent(node);   // 取りこぼし（バッファのあふれ）は読み直しで補う
                watcher.EnableRaisingEvents = true;
                _watchers[node] = watcher;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is PlatformNotSupportedException)
            {
                Trace.WriteLine($"[FolderTree] {node.Item.FullPath} を見張れない: {ex.Message}");   // F5 で読み直せる
            }
        }

        /// <summary>FileSystemWatcher の知らせ（背景のスレッドで来る）。UI スレッドで読み直しを予約する。</summary>
        private void OnWatcherEvent(FolderNode node)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }
            BeginInvoke(new Action(() => QueueRefresh(node)));
        }

        /// <summary>ドライブ・メディアの出し入れ。PC の子を読み直す。</summary>
        private void OnDriveChanged()
        {
            if (IsDisposed)
            {
                return;
            }
            OnDiagnostic("ドライブ・メディアの出し入れ");
            foreach (FolderNode root in _model.Roots)
            {
                if (string.Equals(root.Item.FullPath, ShellRoots.ThisPC, StringComparison.OrdinalIgnoreCase))
                {
                    QueueRefresh(root);
                }
            }
        }

        /// <summary>ノードの読み直しを予約する（まとめて 300 ms 後）。</summary>
        private void QueueRefresh(FolderNode node)
        {
            if (node == null || !CanRefresh(node))
            {
                return;   // 読んでいない書庫などは、開いたときに読む
            }
            _pendingRefresh.Add(node);
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }

        private void OnRefreshTimer(object sender, EventArgs e)
        {
            _refreshTimer.Stop();
            var nodes = new List<FolderNode>(_pendingRefresh);
            _pendingRefresh.Clear();
            foreach (FolderNode node in nodes)
            {
                if (CanRefresh(node) && IsInTree(node))
                {
                    OnDiagnostic($"変化で読み直す {node.Item.DisplayName}");
                    StartLoad(node);
                }
            }
        }

        /// <summary>
        /// 変化のあとに子を読み直してよいノードか（B46）。読み込み済み・読み込み中（作る前の古い結果かもしれない）・子を読んでいないフォルダ。
        /// 子を読んでいない書庫などは、大きな目録を読まないよう読み直さない。
        /// </summary>
        private static bool CanRefresh(FolderNode node)
        {
            return node.LoadState == NodeLoadState.Loaded
                || node.LoadState == NodeLoadState.Loading
                || (node.LoadState == NodeLoadState.NotLoaded && node.Item.Kind == ViewItemKind.Folder);
        }

        /// <summary>ノードがまだツリーにあるか（親の子として残っているか）。</summary>
        private static bool IsInTree(FolderNode node)
        {
            for (FolderNode n = node; n.Parent != null; n = n.Parent)
            {
                if (!ReferenceEquals(n.Parent.FindChild(n.Item.FullPath), n))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
