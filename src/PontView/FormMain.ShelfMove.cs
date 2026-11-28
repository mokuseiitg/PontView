using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 本棚の登録項目を別の本棚へ移す（F82）。本棚のツリーの登録項目と本棚の一覧の右クリック「本棚へ移動 ▸」。
    /// 考え方はツリーのドラッグ（DropShelfNode）と同じで、移動先に同じパスがあるものは移さない。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>「本棚へ移動(&amp;V) ▸」を作る。中身は本棚の一覧（いま項目がある本棚は灰色）と「新しい本棚...」。</summary>
        private ToolStripMenuItem MakeMoveToShelfMenu(Shelf from, List<ShelfEntry> entries)
        {
            var menu = new ToolStripMenuItem("本棚へ移動(&V)") { Enabled = from != null && entries.Count > 0 };
            foreach (Shelf shelf in _shelfDoc.Shelves)
            {
                Shelf target = shelf;
                var item = new ToolStripMenuItem(shelf.Name.Replace("&", "&&")) { Enabled = !ReferenceEquals(shelf, from) };
                item.Click += (s, e) => MoveEntriesToShelf(from, target, entries);
                menu.DropDownItems.Add(item);
            }
            menu.DropDownItems.Add(new ToolStripSeparator());
            var create = new ToolStripMenuItem("新しい本棚(&N)...");
            create.Click += (s, e) =>
            {
                Shelf created = CmdNewShelf(new List<string>());   // 空の一覧を渡す（作った本棚へ選択を移さない）
                if (created != null)
                {
                    MoveEntriesToShelf(from, created, entries);
                }
            };
            menu.DropDownItems.Add(create);
            return menu;
        }

        /// <summary>
        /// 登録項目を、移動先の本棚の末尾へ移す（登録日時・表示名はそのまま）。移動先に同じパスがあるものは元の本棚に残し、件数を知らせる。
        /// </summary>
        private void MoveEntriesToShelf(Shelf from, Shelf to, List<ShelfEntry> entries)
        {
            if (from == null || to == null || ReferenceEquals(from, to))
            {
                return;
            }
            // 移すものを決める（数千件でも線形探索をくり返さないよう、パスと項目は集合で引く）
            var targetPaths = new HashSet<string>(to.Entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            var inSource = new HashSet<ShelfEntry>(from.Entries);
            var moving = new List<ShelfEntry>();
            int duplicated = 0;
            foreach (ShelfEntry entry in entries)
            {
                if (!inSource.Contains(entry))
                {
                    continue;   // メニューを開いている間に外された
                }
                if (!targetPaths.Add(entry.Path))
                {
                    duplicated++;
                    continue;
                }
                moving.Add(entry);
            }
            if (moving.Count > 0)
            {
                var set = new HashSet<ShelfEntry>(moving);
                from.Entries.RemoveAll(set.Contains);
                to.Entries.AddRange(moving);
                _shelfTree.Sync();   // 選んでいた登録項目は、動かした先でも選んだまま（ドラッグと同じ）
                SaveShelf();         // 本棚の一覧も作り直す（移した行が消える）
            }
            string skipped = duplicated > 0 ? $"（移動先に同じものがある {duplicated} 件は移しませんでした）" : "";
            _statusLabel.Text = moving.Count == 0 ? $"本棚「{to.Name}」には、同じものが登録されています"
                : moving.Count == 1 ? $"本棚「{to.Name}」へ移動しました: {moving[0].DisplayName}{skipped}"
                : $"本棚「{to.Name}」へ {moving.Count} 件を移動しました{skipped}";
        }
    }
}
