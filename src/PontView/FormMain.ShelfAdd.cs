using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚（F32）への登録。「本棚に追加 ▸」（フォルダ表示のツリー・一覧・メニュー「ファイル」・本棚ツリーで共通）、
    /// ダイアログでの追加、本棚ツリーへのドラッグ＆ドロップ（ファイルの登録・本棚と登録項目の並べ替え）。
    /// </summary>
    public partial class FormMain
    {
        // ---- 登録（本棚に追加） ----

        /// <summary>
        /// 「本棚に追加(&amp;H) ▸」を作る。paths が null・空なら使えない（灰色）。中身は本棚の一覧と「新しい本棚...」。
        /// </summary>
        private ToolStripMenuItem MakeAddToShelfMenu(List<string> paths)
        {
            var menu = new ToolStripMenuItem("本棚に追加(&H)") { Enabled = paths != null && paths.Count > 0 };
            FillAddToShelfMenu(menu, paths ?? new List<string>());
            return menu;
        }

        private void FillAddToShelfMenu(ToolStripMenuItem menu, List<string> paths)
        {
            menu.DropDownItems.Clear();
            foreach (Shelf shelf in _shelfDoc.Shelves)
            {
                Shelf target = shelf;
                var item = new ToolStripMenuItem(shelf.Name.Replace("&", "&&"));
                item.Click += (s, e) => AddToShelf(target, paths);
                menu.DropDownItems.Add(item);
            }
            if (_shelfDoc.Shelves.Count > 0)
            {
                menu.DropDownItems.Add(new ToolStripSeparator());
            }
            var create = new ToolStripMenuItem("新しい本棚(&N)...");
            create.Click += (s, e) => CmdNewShelf(paths);
            menu.DropDownItems.Add(create);
        }

        /// <summary>
        /// 本棚に登録できる項目か（実在するフォルダ・書庫ファイル）。ドライブ・デスクトップ・仮想フォルダ・書庫内の項目・通常のファイルは不可。
        /// </summary>
        private static bool IsShelfCandidate(ViewItem item)
        {
            return item != null && item.Parent != null && !item.IsInArchive && item.IsContainer && IsShelfCandidatePath(item.FullPath);
        }

        private static bool IsShelfCandidatePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.StartsWith(":"))
            {
                return false;
            }
            try
            {
                string root = Path.GetPathRoot(path) ?? "";
                if (string.Equals(path.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    return false;   // ドライブ・共有そのもの
                }
                if (Directory.Exists(path))
                {
                    return true;
                }
                return File.Exists(path) && AppSettings.Instance.ArchveExtentions.Contains(Path.GetExtension(path).ToLowerInvariant());
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException)
            {
                return false;
            }
        }

        /// <summary>項目のパスの一覧。1 つでも登録できない項目があれば null（メニューを灰色にする）。</summary>
        private static List<string> ShelfCandidates(IEnumerable<ViewItem> items)
        {
            var paths = new List<string>();
            foreach (ViewItem item in items)
            {
                if (!IsShelfCandidate(item))
                {
                    return null;
                }
                paths.Add(item.FullPath);
            }
            return paths.Count > 0 ? paths : null;
        }

        /// <summary>
        /// メニュー「ファイル → 本棚に追加」の対象。一覧で選んだ項目がすべてフォルダ・書庫ならそれ、そうでなければ今の場所。
        /// 開いたとき最初の画像が自動で選ばれる（F16）ので、画像を選んでいるときも今の場所を登録できるようにする。
        /// </summary>
        private List<string> FileMenuShelfTargets()
        {
            List<string> selected = listView1.SelectedIndices.Count > 0 ? ShelfCandidates(SelectedListItems()) : null;
            if (selected != null)
            {
                return selected;
            }
            return IsShelfCandidate(_location) ? new List<string> { _location.FullPath } : null;
        }

        /// <summary>本棚へ登録する。同じ本棚に同じパスは 2 回登録しない。登録したものは「有る」と分かっているので、確かめ直さない。</summary>
        private void AddToShelf(Shelf shelf, List<string> paths)
        {
            var existing = new HashSet<string>(shelf.Entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            var addedEntries = new List<ShelfEntry>();
            int added = 0, duplicated = 0;
            ShelfEntry last = null;
            DateTimeOffset now = ShelfEntry.Now();   // 登録日時（F41）
            foreach (string raw in paths)
            {
                string path = raw.TrimEnd('\\');
                if (!existing.Add(path))
                {
                    duplicated++;
                    continue;
                }
                var entry = new ShelfEntry { Path = path, Added = now };
                shelf.Entries.Add(entry);
                addedEntries.Add(entry);
                added++;
                last = entry;
            }
            if (added > 0)
            {
                _shelfTree.Sync();
                foreach (ShelfEntry entry in addedEntries)
                {
                    _shelfTree.SetState(entry, ShelfEntryState.Exists);
                }
                SaveShelf();
            }
            string skipped = duplicated > 0 ? $"（登録済みの {duplicated} 件は除きました）" : "";
            _statusLabel.Text = added == 0 ? $"本棚「{shelf.Name}」に登録済みです"
                : added == 1 ? $"本棚「{shelf.Name}」に登録しました: {last.DisplayName}{skipped}"
                : $"本棚「{shelf.Name}」に {added} 件を登録しました{skipped}";
        }

        private void CmdAddFolderByDialog(Shelf shelf = null)
        {
            shelf ??= _shelfTree.SelectedShelf;
            if (shelf == null)
            {
                return;
            }
            using (var dialog = new FolderBrowserDialog { Description = $"本棚「{shelf.Name}」に追加するフォルダを選択してください", UseDescriptionForTitle = true, Multiselect = true })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    AddEligible(shelf, dialog.SelectedPaths);
                }
            }
        }

        private void CmdAddArchiveByDialog(Shelf shelf = null)
        {
            shelf ??= _shelfTree.SelectedShelf;
            if (shelf == null)
            {
                return;
            }
            string archives = string.Join(";", AppSettings.Instance.ArchveExtentions.Select(e => "*" + e));
            using (var dialog = new OpenFileDialog { Title = $"本棚「{shelf.Name}」に追加する書庫", Filter = $"書庫|{archives}", Multiselect = true })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    AddEligible(shelf, dialog.FileNames);
                }
            }
        }

        /// <summary>登録できるもの（フォルダ・書庫）だけを登録し、除いたものの件数を知らせる。</summary>
        private void AddEligible(Shelf shelf, IEnumerable<string> paths)
        {
            List<string> all = paths.ToList();
            List<string> eligible = all.Where(IsShelfCandidatePath).ToList();
            if (eligible.Count > 0)
            {
                AddToShelf(shelf, eligible);
            }
            if (eligible.Count < all.Count)
            {
                _statusLabel.Text += $"（フォルダ・書庫ではない {all.Count - eligible.Count} 件は登録しませんでした）";
            }
        }

        // ---- ドラッグ＆ドロップ ----

        /// <summary>ドラッグが本棚ツリーのノード（target。行の外は null）の上に来た。並べ替え・登録できるときだけ受ける。</summary>
        private void OnShelfDragOver(FolderNode target, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(ShelfTree.DragFormat))
            {
                var dragged = (FolderNode)e.Data.GetData(ShelfTree.DragFormat);
                e.Effect = CanDropShelfNode(dragged, target) ? DragDropEffects.Move : DragDropEffects.None;
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = ShelfTree.ShelfOf(target) != null ? DragDropEffects.Copy : DragDropEffects.None;
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }

        private bool CanDropShelfNode(FolderNode dragged, FolderNode target)
        {
            if (dragged == null || target == null || ShelfTree.ShelfOf(dragged) == null || IsSameOrUnderNode(target, dragged))
            {
                return false;
            }
            return dragged.Item is ShelfItem || (dragged.Item is ShelfEntryItem && ShelfTree.ShelfOf(target) != null);
        }

        private void OnShelfDragDrop(FolderNode target, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(ShelfTree.DragFormat))
            {
                var dragged = (FolderNode)e.Data.GetData(ShelfTree.DragFormat);
                if (CanDropShelfNode(dragged, target))
                {
                    DropShelfNode(dragged, target);
                }
                return;
            }
            Shelf shelf = ShelfTree.ShelfOf(target);
            if (shelf != null && e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
            {
                // ドラッグ元（エクスプローラ）を待たせないよう、登録はドロップの処理が戻ってから行う
                BeginInvoke(new Action(() => AddEligible(shelf, paths)));
            }
        }

        /// <summary>
        /// 本棚・登録項目のノードを、ドロップ先へ動かす。同じ並びの中では、ドロップ先の位置へ（下へ動かすときは後ろ、上へは前）。
        /// 登録項目を別の本棚へ動かすときは、ドロップ先の登録項目の前（本棚にドロップしたら末尾）へ。
        /// </summary>
        private void DropShelfNode(FolderNode dragged, FolderNode target)
        {
            if (dragged.Item is ShelfItem shelfItem)
            {
                int to = _shelfDoc.Shelves.IndexOf(ShelfTree.ShelfOf(target));
                MoveInList(_shelfDoc.Shelves, shelfItem.Shelf, to);
            }
            else if (ShelfTree.EntryOf(dragged) is ShelfEntry entry)
            {
                Shelf from = ShelfTree.ShelfOf(dragged);
                Shelf to = ShelfTree.ShelfOf(target);
                ShelfEntry targetEntry = ShelfTree.EntryOf(ShelfTree.EntryNodeOf(target));
                if (!ReferenceEquals(from, to) && to.FindEntry(entry.Path) != null)
                {
                    _statusLabel.Text = $"本棚「{to.Name}」には、同じものが登録されています: {entry.DisplayName}";
                    return;
                }
                int index = targetEntry != null ? to.Entries.IndexOf(targetEntry) : to.Entries.Count;
                from.Entries.Remove(entry);
                to.Entries.Insert(Math.Max(0, Math.Min(index, to.Entries.Count)), entry);
            }
            _shelfTree.Sync();   // 選んでいた登録項目は、動かした先でも選んだまま
            SaveShelf();
        }
    }
}
