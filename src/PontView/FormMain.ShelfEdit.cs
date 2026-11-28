using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 本棚（F32）の、本棚・登録項目の操作（作成・削除・外す・並べ替え・下の階層の削除・更新）と、整理（存在しない項目の削除）。
    /// 変更のたびに shelf.json へ保存する（SaveShelf、FormMain.ShelfMenu.cs）。
    /// </summary>
    public partial class FormMain
    {
        // ---- 本棚・登録項目の操作 ----

        /// <summary>名前を入れて本棚を作る。paths があれば、作った本棚へ登録する。作った本棚を返す（取りやめたら null）。</summary>
        private Shelf CmdNewShelf(List<string> paths)
        {
            using (var dialog = new FormShelfName("新しい本棚", UniqueShelfName(), name => ValidateShelfName(name, null)))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return null;
                }
                var shelf = new Shelf { Name = dialog.ShelfName };
                _shelfDoc.Shelves.Add(shelf);
                _shelfTree.Sync();
                SaveShelf();
                if (paths != null)
                {
                    AddToShelf(shelf, paths);
                }
                else
                {
                    _statusLabel.Text = $"本棚「{shelf.Name}」を作りました";
                    if (_shelfView)
                    {
                        _shelfTree.Select(_shelfTree.FindShelfNode(shelf));
                    }
                }
                return shelf;
            }
        }

        private string UniqueShelfName()
        {
            const string baseName = "新しい本棚";
            string name = baseName;
            for (int i = 2; _shelfDoc.FindShelf(name) != null; i++)
            {
                name = $"{baseName} ({i})";
            }
            return name;
        }

        private void CmdDeleteShelf(FolderNode node, Shelf shelf)
        {
            string message = $"本棚「{shelf.Name}」を削除しますか。\n登録 {shelf.Entries.Count} 件も消えます（フォルダ・書庫そのものは消えません）。\nこの操作は元に戻せません。";
            if (MessageBox.Show(this, message, "本棚の削除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            _shelfDoc.Shelves.Remove(shelf);
            _shelfTree.Sync();   // 選択が中にあれば、近くの本棚を選び、一覧もそこへ移る
            SaveShelf();
            _statusLabel.Text = $"本棚「{shelf.Name}」を削除しました";
        }

        private void CmdRemoveEntry(FolderNode node, ShelfEntry entry)
        {
            Shelf shelf = ShelfTree.ShelfOf(node);
            string message = $"「{entry.DisplayName}」を本棚「{shelf.Name}」から外しますか。\nフォルダ・書庫そのものは消えません。";
            if (MessageBox.Show(this, message, "本棚から外す", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            RemoveEntries(shelf, new[] { entry });
            SaveShelf();
            _statusLabel.Text = $"本棚「{shelf.Name}」から外しました: {entry.DisplayName}";
        }

        /// <summary>登録項目を外す。選択がその中にあれば、本棚を選ぶ（一覧は本棚の一覧になる）。</summary>
        private void RemoveEntries(Shelf shelf, IEnumerable<ShelfEntry> entries)
        {
            var removing = new HashSet<ShelfEntry>(entries);
            shelf.Entries.RemoveAll(removing.Contains);
            _shelfTree.Sync();
        }

        /// <summary>本棚・登録項目を、上（-1）・下（+1）へ 1 つ動かす。</summary>
        private void CmdMoveShelfNode(FolderNode node, int delta)
        {
            if (node.Item is ShelfItem item && _shelfDoc.Shelves.IndexOf(item.Shelf) + delta is int to && to >= 0 && to < _shelfDoc.Shelves.Count)
            {
                MoveInList(_shelfDoc.Shelves, item.Shelf, to);
            }
            else if (ShelfTree.EntryOf(node) is ShelfEntry entry && ShelfTree.ShelfOf(node) is Shelf owner
                && owner.Entries.IndexOf(entry) + delta is int at && at >= 0 && at < owner.Entries.Count)
            {
                MoveInList(owner.Entries, entry, at);
            }
            else
            {
                return;
            }
            _shelfTree.Sync();   // 選択はそのまま
            SaveShelf();
        }

        private static void MoveInList<T>(List<T> list, T item, int to)
        {
            list.Remove(item);
            list.Insert(Math.Max(0, Math.Min(to, list.Count)), item);
        }

        /// <summary>下の階層のフォルダ・書庫を、ごみ箱へ移す（フォルダ表示のツリーと同じ）。</summary>
        private void CmdDeleteItemNode(FolderNode node, ViewItem item)
        {
            if (MessageBox.Show(this, $"「{item.Name}」をごみ箱へ移しますか。", "削除の確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            FolderNode parentNode = node.Parent;
            try
            {
                if (IsSameOrUnderNode(_shelfTree.SelectedNode, node))
                {
                    _shelfTree.Select(parentNode);   // 消える場所を表示し続けない
                }
                FileOperations.Delete(new[] { item.FullPath });
                RefreshTreeChildren(Path.GetDirectoryName(item.FullPath.TrimEnd('\\')));   // フォルダ表示のツリーも最新にする
                _shelfTree.Reload(parentNode);
                _statusLabel.Text = "";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"削除できません: {ex.Message}";
            }
        }

        private static bool IsSameOrUnderNode(FolderNode node, FolderNode root)
        {
            for (; node != null; node = node.Parent)
            {
                if (ReferenceEquals(node, root))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>F5・更新: 登録項目・下の階層は子を読み直し、属する本棚の存在を確かめ直す。</summary>
        private void CmdRefreshShelfNode(FolderNode node)
        {
            if (node == null)
            {
                return;
            }
            if (!(node.Item is ShelfItem shelfItem))
            {
                _shelfTree.Reload(node);
            }
            else if (ReferenceEquals(shelfItem.Shelf, _shelfListShelf))
            {
                RefreshShelfList(true);   // 一覧のサイズ・日時も調べ直す（F40）
            }
            _ = CheckShelfAsync(ShelfTree.ShelfOf(node));
        }

        private void ShelfShowInExplorer(string path)
        {
            try
            {
                FileOperations.ShowInExplorer(path);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"エクスプローラを開けません: {ex.Message}";
            }
        }

        private void TreePropertiesOf(string path)
        {
            try
            {
                FileOperations.ShowProperties(path);
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"プロパティを開けません: {ex.Message}";
            }
        }

        private void ShelfCopy(string path, bool cut)
        {
            try
            {
                FileOperations.SetClipboard(new[] { path }, cut);
                _statusLabel.Text = cut ? "切り取りました" : "コピーしました";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"クリップボードを使えません: {ex.Message}";
            }
        }

        // ---- 整理（存在しない項目の削除） ----

        /// <summary>
        /// 本棚の登録を確かめ直し、「無い」項目の一覧を出して、確認のあとで外す。
        /// ドライブが無い・ネットワークが応答しない項目（確かめられない）は外さない。
        /// </summary>
        private async Task CmdCleanShelfAsync(Shelf shelf)
        {
            if (shelf == null || _cleaning)
            {
                return;
            }
            _cleaning = true;
            UpdateShelfBar();
            try
            {
                _statusLabel.Text = $"本棚「{shelf.Name}」の項目を確かめています...";
                List<ShelfEntry> entries = shelf.Entries.ToList();
                List<string> paths = entries.Select(e => e.Path).ToList();
                ShelfEntryState[] states = await Task.Run(() => ShelfEntryChecker.CheckAll(paths, CancellationToken.None));
                if (IsDisposed)
                {
                    return;
                }
                ApplyStates(shelf, entries, states);
                var current = new HashSet<ShelfEntry>(shelf.Entries);
                List<ShelfEntry> missing = entries.Where((e, i) => states[i] == ShelfEntryState.Missing && current.Contains(e)).ToList();
                int unavailable = states.Count(s => s == ShelfEntryState.Unavailable);
                string kept = unavailable > 0 ? $"（確かめられない {unavailable} 件は残します）" : "";
                if (missing.Count == 0)
                {
                    _statusLabel.Text = $"本棚「{shelf.Name}」に、存在しない項目はありません{kept}";
                    return;
                }
                if (ConfirmClean(shelf, missing, unavailable))
                {
                    RemoveEntries(shelf, missing);
                    SaveShelf();
                    _statusLabel.Text = $"本棚「{shelf.Name}」から、存在しない {missing.Count} 件を外しました{kept}";
                }
                else
                {
                    _statusLabel.Text = "";
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.ShelfEdit", "本棚の整理に失敗", ex);
                _statusLabel.Text = $"本棚を整理できません: {ex.Message}";
            }
            finally
            {
                _cleaning = false;
                UpdateShelfBar();
            }
        }

        private bool ConfirmClean(Shelf shelf, List<ShelfEntry> missing, int unavailable)
        {
            const int maxLines = 15;
            var lines = missing.Take(maxLines).Select(e => "・" + e.Path).ToList();
            if (missing.Count > maxLines)
            {
                lines.Add($"ほか {missing.Count - maxLines} 件");
            }
            string note = unavailable > 0 ? $"\n\nドライブが無い・ネットワークが応答しないため確かめられない {unavailable} 件は、外しません。" : "";
            string message = $"本棚「{shelf.Name}」に、存在しない項目が {missing.Count} 件あります。\n\n{string.Join("\n", lines)}\n\nこれらを本棚から外しますか。この操作は元に戻せません。{note}";
            return MessageBox.Show(this, message, "存在しない項目の削除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }
    }
}
