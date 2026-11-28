using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚のツリーでの、ディスク上の名前の変更（F49）。下の階層はその場の編集で、登録項目はダイアログで変える。
    /// 名前の編集の始まり（ファイル名を出し、書庫は拡張子の前までを選ぶ）は、フォルダ表示と同じくツリーの部品が行う。
    /// 変更そのものはフォルダ表示と同じ ItemOperations.Rename（.NET の API なので長いパスでも動く）。
    /// 変えたら、すべての本棚の登録のパス・本棚のツリー・一覧の場所を新しいパスに合わせる。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>下の階層の名前を、その場の編集の結果で変える。失敗はステータスバーに出す。</summary>
        private async void RenameShelfItemNode(FolderNode node, ViewItem item, string newName)
        {
            string oldPath = item.FullPath.TrimEnd('\\');
            if (newName == item.Name)
            {
                return;   // 変えていない
            }
            bool paused = PauseWatchingUnder(oldPath);
            try
            {
                ViewItem renamed = await Task.Run(() => ItemOperations.Rename(item, newName));
                AfterShelfDiskRename(oldPath, renamed.FullPath.TrimEnd('\\'), renamed.Name, node, renamed);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                AppLog.Error("FormMain.ShelfRename", $"本棚のツリーで名前の変更ができない {oldPath}", ex);
                _statusLabel.Text = $"名前の変更ができません: {ex.Message}";
                ResumeWatching(paused);
            }
        }

        /// <summary>登録項目のディスク上の名前を、ダイアログで変える（右クリック「フォルダ・書庫の名前の変更」）。</summary>
        private void CmdRenameShelfEntryOnDisk(ShelfEntry entry)
        {
            string oldPath = entry.Path.TrimEnd('\\');
            ViewItem target = FileSystemItem.FromPath(_items, null, oldPath);
            if (!ItemOperations.CanRename(target))
            {
                _statusLabel.Text = target == null ? $"見つかりません: {entry.DisplayName}" : $"名前の変更ができません: {entry.DisplayName}";
                return;
            }
            // OK のときに変え、失敗したらダイアログを閉じずに理由を出す
            ViewItem renamed = null;
            Func<string, string> rename = name =>
            {
                try
                {
                    renamed = ItemOperations.Rename(target, name);
                    return null;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
                {
                    AppLog.Error("FormMain.ShelfRename", $"登録項目の名前の変更ができない {oldPath}", ex);
                    return ex.Message;
                }
            };
            bool paused = PauseWatchingUnder(oldPath);
            using (var dialog = new FormShelfName("フォルダ・書庫の名前の変更", target.Name, rename, "新しい名前(&N):", target.Kind == ViewItemKind.Archive))
            {
                dialog.ShowDialog(this);
            }
            string newPath = renamed?.FullPath.TrimEnd('\\');
            if (newPath == null || newPath == oldPath)
            {
                ResumeWatching(paused);   // 取りやめ・同じ名前
                return;
            }
            AfterShelfDiskRename(oldPath, newPath, renamed.Name, null, null);
        }

        /// <summary>
        /// path の下を見張っているツリー（フォルダ表示・本棚）の見張りを止め（B49）、一覧の場所が path の下なら、外での変更の見張り（B24）も止める。見張りが中のフォルダを開いたままだと、
        /// path の名前を変えられない（場所そのものは変えられる）。止めたら true。新しい場所を出すと、見張りは始まり直す。
        /// </summary>
        private bool PauseWatchingUnder(string path)
        {
            _folderTree.ReleaseWatchersUnder(path);   // 隠れているフォルダ表示のツリーの見張りも（B49）
            _shelfTree.Tree.ReleaseWatchersUnder(path);
            PauseParentWatchUnder(path);   // 親フォルダの一覧の見張り（F83）
            string shown = _location?.FullPath?.TrimEnd('\\');
            if (shown == null || !shown.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            StopWatching();
            return true;
        }

        /// <summary>名前を変えなかったとき、止めた見張りを元の場所で始め直す。</summary>
        private void ResumeWatching(bool paused)
        {
            _folderTree.ResyncWatchers();
            _shelfTree.Tree.ResyncWatchers();
            ResumeParentWatch();   // 親フォルダの一覧の見張り（F83）
            if (paused && _location != null)
            {
                StartWatching(_location);
            }
        }

        /// <summary>
        /// ディスク上の名前を変えたあとに、登録のパス（すべての本棚）・ツリー・一覧の場所を合わせる。
        /// renamedNode は、その場で名前を変えた下の階層のノード（登録項目をダイアログで変えたときは null）。
        /// </summary>
        private void AfterShelfDiskRename(string oldPath, string newPath, string newName, FolderNode renamedNode, ViewItem renamed)
        {
            // 選んでいた場所が、名前を変えた所かその下なら、あとで新しいパスで選び直す
            string selectedPath = ShelfTree.PathOf(_shelfTree.SelectedNode);
            string reselect = selectedPath != null ? MapRenamedPath(selectedPath, oldPath, newPath) : null;

            List<ShelfEntry> changed = RetargetShelfEntries(oldPath, newPath);
            _folderTree.ResyncWatchers();   // 止めたツリーの見張りを、新しいパスで始め直す（B49）
            _shelfTree.Tree.ResyncWatchers();
            _shelfTree.WithoutSelectEvents(() =>
            {
                // パスの変わった登録項目は、ノードが作り直されて選択が本棚へ移るが、一覧は選び直すときに一度だけ作る
                if (changed.Count > 0)
                {
                    _shelfTree.Sync();
                }
                if (renamedNode != null)
                {
                    _shelfTree.Tree.ApplyRename(renamedNode, renamed);   // 開いていた子孫は開いたまま（フォルダ表示と同じ。B49）
                }
            });
            if (changed.Count > 0)
            {
                SaveShelf();   // 保存は 1 回。本棚の一覧（F40）もここで作り直す
            }
            if (reselect != null)
            {
                _ = ReselectShelfNodeAsync(reselect);
            }
            _statusLabel.Text = changed.Count > 0
                ? $"名前を変えました: {newName}（本棚の登録 {changed.Count} 件のパスも直しました）"
                : $"名前を変えました: {newName}";
        }

        /// <summary>すべての本棚の、古いパスと同じ・その下を指す登録のパスを付け替える。登録日時・表示名は保つ。</summary>
        private List<ShelfEntry> RetargetShelfEntries(string oldPath, string newPath)
        {
            var changed = new List<ShelfEntry>();
            foreach (Shelf shelf in _shelfDoc.Shelves)
            {
                foreach (ShelfEntry entry in shelf.Entries)
                {
                    string mapped = MapRenamedPath(entry.Path, oldPath, newPath);
                    if (mapped != null)
                    {
                        entry.Path = mapped;
                        changed.Add(entry);
                    }
                }
            }
            return changed;
        }

        /// <summary>path が oldPath と同じかその下なら、newPath に付け替えたパスを返す。違えば null。</summary>
        private static string MapRenamedPath(string path, string oldPath, string newPath)
        {
            string trimmed = path.TrimEnd('\\');
            if (string.Equals(trimmed, oldPath, StringComparison.OrdinalIgnoreCase))
            {
                return newPath;
            }
            return trimmed.StartsWith(oldPath + "\\", StringComparison.OrdinalIgnoreCase)
                ? newPath + trimmed.Substring(oldPath.Length)
                : null;
        }

        /// <summary>新しいパスのノードを選び直し、一覧をその場所にする。見つからなければ、今選んでいるノードを出し直す。</summary>
        private async Task ReselectShelfNodeAsync(string path)
        {
            FolderNode found = await _shelfTree.FindNodeAsync(path) ?? _shelfTree.SelectedNode;
            if (found == null || IsDisposed)
            {
                return;
            }
            if (ReferenceEquals(found, _shelfTree.SelectedNode))
            {
                OnShelfNodeSelected(found);   // 選択は動かないので、通知の代わりに出し直す（場所のパスが変わった）
            }
            else
            {
                _shelfTree.Select(found);
            }
        }
    }
}
