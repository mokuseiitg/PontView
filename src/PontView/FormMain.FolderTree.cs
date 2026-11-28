using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// フォルダ表示のツリー（T16 の段階 4。ExpTreeLib の ExpTree を、仮想化したツリー FolderTree に差し替えた）。
    /// ツリーで選んだ場所（ViewItem）を、そのまま一覧に渡す（段階 3）。
    /// </summary>
    public partial class FormMain
    {
        private FolderTree _folderTree;
        private ItemContext _items;
        private Task _treeRootsTask = Task.CompletedTask;
        private CancellationTokenSource _navigateCts;   // パスでの移動。次の移動で取り消す（F54 の待ちカーソルを終えるため）

        /// <summary>フォルダ表示のツリーを作り、ツリーの場所（ExpTree があった所）に置く。最上位は背景で作る。</summary>
        private void InitFolderTree()
        {
            _items = new ItemContext(AppSettings.Instance.ArchveExtentions);
            _folderTree = new FolderTree
            {
                Context = _items,
                Dock = DockStyle.Fill,
                Font = Font,
                WatchChanges = true,   // 外での作成・削除・名前の変更を、開いているフォルダに反映する
            };
            _folderFiler.TopHost.Controls.Add(_folderTree);
            _folderTree.Hooks = new FolderTreeLocationHooks(this, _folderTree);   // 今の場所が消えたら、1 つ前の場所へ（F89、FormMain.HistorySkip.cs）
            _folderTree.NodeSelected += OnFolderTreeSelected;
            _folderTree.LoadFailed += (s, e) => _statusLabel.Text = $"開けません: {e.Item.DisplayName}（{e.Error.Message}）";
            _folderTree.OperationFailed += (s, e) => _statusLabel.Text = $"{e.Operation}ができません: {e.Error.Message}";
            _folderTree.ItemRenamed += (s, e) => _statusLabel.Text = $"名前を変えました: {e.NewItem.Name}";
            _folderTree.Diagnostic += message => Debug.WriteLine($"[T16] {message}");
            InitTreeMenu();   // ツリーの右クリックメニュー・キー（FormMain.TreeMenu.cs）
            _treeRootsTask = LoadTreeRootsAsync();
        }

        /// <summary>ツリーの最上位（エクスプローラと同じ並び。T16 の要件 4.11）を作る。</summary>
        private async Task LoadTreeRootsAsync()
        {
            try
            {
                var roots = await ShellRoots.GetRootsAsync(_items, new ShellRootsOptions(), CancellationToken.None);
                _folderTree.SetRoots(roots);
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.FolderTree", "ツリーの最上位を作れない", ex);
                _statusLabel.Text = $"ツリーを作れません: {ex.Message}";
            }
        }

        /// <summary>ツリーで場所が選ばれた。</summary>
        private void OnFolderTreeSelected(object sender, FolderSelectedEventArgs e)
        {
            OnTreeLocationSelected(e.Item);   // FormMain.Location.cs
        }

        /// <summary>
        /// パスへ移動する（ツリーで、その場所まで開いて選ぶ）。ツリーの選択の通知で一覧が変わる。
        /// フォルダ・書庫・書庫の中・共有・シェルの解析名（::{GUID}）。目的まで見つからなければ false（見つかったところまでは選ぶ）。
        /// </summary>
        private async Task<bool> NavigateToPathAsync(string path)
        {
            if (string.IsNullOrEmpty(path) || _folderTree == null)
            {
                return false;
            }
            // パスの解決（書庫の目録・ネットワークの確かめ）の間は待ちカーソル（F54）。前の移動を取り消す前に始め、途切れさせない
            using IDisposable busy = _busy.Begin("移動 " + path);
            _navigateCts?.Cancel();
            var cts = new CancellationTokenSource();
            _navigateCts = cts;
            using CancellationTokenRegistration endOnCancel = cts.Token.Register(busy.Dispose);   // 解決は途中で止まらないことがあるので、取り消したらすぐ終える
            await _treeRootsTask;
            return await _folderTree.NavigateToAsync(path, cts.Token);
        }

        /// <summary>
        /// パスへ移動を始める（終わりを待たない呼び出し元のため）。移動できそうなら true。
        /// 移動の結果（見つからない）はステータスバーに出す。
        /// </summary>
        private bool NavigateToPath(string path)
        {
            if (!LooksNavigable(path))
            {
                return false;
            }
            _ = NavigateAndReportAsync(path);
            return true;
        }

        private async Task NavigateAndReportAsync(string path)
        {
            if (!await NavigateToPathAsync(path))
            {
                _statusLabel.Text = $"移動できません（見つかったところまで開きました）: {path}";
            }
        }

        /// <summary>移動できそうなパスか（存在する・書庫の中・シェルの解析名）。ネットワークは確かめに時間がかかるので、形だけで判断する。</summary>
        private bool LooksNavigable(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            if (path.StartsWith("::", StringComparison.Ordinal) || path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return true;
            }
            if (Directory.Exists(path) || File.Exists(path))
            {
                return true;
            }
            return IsInsideArchivePath(path);   // 書庫の中のパス（中に有るかは、移動のときに目録で調べる）
        }

        /// <summary>
        /// 書庫の中のパス（途中に、実在する書庫ファイルがある）か。「ネットワーク」の下は対象にしない（コンピュータの探索で固まる）。
        /// 共有（UNC）は、T14 で「ネットワーク」を列挙せずに開けるので対象にする。
        /// </summary>
        private bool IsInsideArchivePath(string path)
        {
            if (string.IsNullOrEmpty(path) || (SlowLocation.IsNetworkNamespace(path) && !SlowLocation.IsUncPath(path)))
            {
                return false;
            }
            // 先頭から区切りごとにたどり、書庫ファイルを探す（最後の区切りより後ろは、書庫の中の名前）
            for (int i = path.IndexOf('\\'); i >= 0; i = path.IndexOf('\\', i + 1))
            {
                string prefix = path.Substring(0, i);
                if (_items.IsArchiveName(prefix) && File.Exists(prefix))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>フォルダ表示のツリーで選んでいる場所のパス（終了時に前回の場所として残す）。</summary>
        private string FolderTreeSelectedPath()
        {
            ViewItem item = _folderTree?.SelectedItem;
            if (item == null)
            {
                return null;
            }
            return item.Kind == ViewItemKind.Folder && item.FullPath.Length > 3 ? item.FullPath.TrimEnd('\\') : item.FullPath;
        }
    }
}
