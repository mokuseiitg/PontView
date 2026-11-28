using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 本棚のツリーの、ノードの探し方と、部品に任せる振る舞い（見た目・展開・名前の編集・ドラッグ＆ドロップ・F5・右クリック）。
    /// </summary>
    public sealed partial class ShelfTree
    {
        // ---- ノードと本棚・登録項目 ----

        public FolderNode FindShelfNode(Shelf shelf)
        {
            return Tree.RootNodes.FirstOrDefault(n => ReferenceEquals(((ShelfItem)n.Item).Shelf, shelf));
        }

        public FolderNode FindEntryNode(ShelfEntry entry)
        {
            return entry != null && _entryNodes.TryGetValue(entry, out FolderNode node) ? node : null;
        }

        /// <summary>ノードの属する本棚（本棚のノードなら、その本棚）。</summary>
        public static Shelf ShelfOf(FolderNode node)
        {
            return (RootOf(node)?.Item as ShelfItem)?.Shelf;
        }

        /// <summary>ノードの属する登録項目のノード（本棚のノードなら null）。</summary>
        public static FolderNode EntryNodeOf(FolderNode node)
        {
            while (node != null && !(node.Item is ShelfEntryItem))
            {
                node = node.Parent;
            }
            return node;
        }

        /// <summary>登録項目のノードの登録項目（ほかのノードは null）。</summary>
        public static ShelfEntry EntryOf(FolderNode node)
        {
            return (node?.Item as ShelfEntryItem)?.Entry;
        }

        /// <summary>ノードの場所のパス（本棚のノードは null）。</summary>
        public static string PathOf(FolderNode node)
        {
            if (node == null || node.Item is ShelfItem)
            {
                return null;
            }
            return node.Item is ShelfEntryItem entry ? entry.Entry.Path : node.Item.FullPath;
        }

        private static FolderNode RootOf(FolderNode node)
        {
            while (node?.Parent != null)
            {
                node = node.Parent;
            }
            return node;
        }

        private int IndexOfRoot(FolderNode root)
        {
            for (int i = 0; i < Tree.RootNodes.Count; i++)
            {
                if (ReferenceEquals(Tree.RootNodes[i], root))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>消えた本棚の位置の近くの本棚（同じ位置、無ければ最後）。本棚が無ければ null。</summary>
        private FolderNode NearRoot(int index)
        {
            if (index < 0 || Tree.RootNodes.Count == 0)
            {
                return null;
            }
            return Tree.RootNodes[Math.Min(index, Tree.RootNodes.Count - 1)];
        }

        // ---- パスで探す ----

        /// <summary>
        /// パスを含む登録項目のノードを、探す順に返す: いま選んでいる登録項目 → 同じ本棚の登録項目 → ほかの本棚の登録項目。
        /// ディスクは読まない（パスの前方一致だけ）。
        /// </summary>
        public List<FolderNode> EntryNodesFor(string path)
        {
            var result = new List<FolderNode>();
            if (string.IsNullOrEmpty(path) || path.StartsWith(":", StringComparison.Ordinal))
            {
                return result;
            }
            var candidates = new List<FolderNode>();
            FolderNode currentEntry = EntryNodeOf(Tree.SelectedNode);
            if (currentEntry != null)
            {
                candidates.Add(currentEntry);
            }
            FolderNode currentShelf = RootOf(Tree.SelectedNode);
            if (currentShelf != null)
            {
                candidates.AddRange(currentShelf.Children);
            }
            foreach (FolderNode shelfNode in Tree.RootNodes)
            {
                candidates.AddRange(shelfNode.Children);
            }
            var seen = new HashSet<FolderNode>();
            foreach (FolderNode node in candidates)
            {
                if (seen.Add(node) && IsSameOrUnder(path, EntryOf(node).Path.TrimEnd('\\')))
                {
                    result.Add(node);
                }
            }
            return result;
        }

        /// <summary>
        /// 場所（path）を、本棚のツリーの中で探す（子を読みながら下へたどる）。見つからなければ null。探す順は <see cref="EntryNodesFor"/>。
        /// </summary>
        public async Task<FolderNode> FindNodeAsync(string path)
        {
            foreach (FolderNode entryNode in EntryNodesFor(path))
            {
                FolderNode found = await WalkDownAsync(entryNode, path);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        private async Task<FolderNode> WalkDownAsync(FolderNode node, string path)
        {
            string target = path.TrimEnd('\\');
            while (true)
            {
                string nodePath = PathOf(node)?.TrimEnd('\\');
                if (nodePath == null)
                {
                    return null;
                }
                if (string.Equals(nodePath, target, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }
                if (!await Tree.ExpandAsync(node))   // 子を読む（無い・届かない登録項目は、口が開かせない）
                {
                    return null;
                }
                FolderNode next = node.Children.FirstOrDefault(c => IsSameOrUnder(target, c.Item.FullPath.TrimEnd('\\')));
                if (next == null)
                {
                    return null;
                }
                node = next;
            }
        }

        private static bool IsSameOrUnder(string path, string root)
        {
            return string.Equals(path.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // ---- 部品に任せる振る舞い ----

        /// <summary>登録項目の見た目: 拡張子で決めたアイコン・無い・確かめられない項目の灰色・フルパスと登録日時のツールチップ（F41）。</summary>
        private NodeLook EntryLook(FolderNode node, ShelfEntryItem item)
        {
            ShelfEntry entry = item.Entry;
            ShelfEntryState state = GetState(entry);
            string note = state == ShelfEntryState.Missing ? "\n見つかりません"
                : state == ShelfEntryState.Unavailable ? "\n確かめられません（ドライブが無い、またはネットワークが応答しない）"
                : "";
            string added = entry.Added.HasValue ? $"\n登録: {entry.Added.Value.LocalDateTime:yyyy-MM-dd HH:mm}" : "";
            return new NodeLook
            {
                ImageIndex = Tree.Icons.GetQuick(item, node.IsExpanded).Index,
                Dimmed = state == ShelfEntryState.Missing || state == ShelfEntryState.Unavailable,
                ToolTip = entry.Path + added + note,
            };
        }

        /// <summary>登録項目を開いてよいか。無い・確かめられない項目は知らせ、応答を確かめていないネットワークは確かめてから開き直す。</summary>
        private bool CanExpandEntry(FolderNode node, ShelfEntry entry)
        {
            ShelfEntryState state = GetState(entry);
            if (state == ShelfEntryState.Missing || state == ShelfEntryState.Unavailable)
            {
                Message?.Invoke((state == ShelfEntryState.Missing ? "見つかりません: " : "確かめられません: ") + entry.DisplayName);
                return false;
            }
            if (ShelfEntryChecker.IsNetwork(entry.Path) && state != ShelfEntryState.Exists)
            {
                EntryNeedsProbe?.Invoke(node);   // 応答を確かめてから、展開し直す
                return false;
            }
            return true;
        }

        /// <summary>
        /// 本棚のツリーの口。本棚・登録項目は本棚の決まりで、下の階層はフォルダ表示と同じ（名前の編集だけは使う側が変える。
        /// 見張りを止めてから変え、本棚の登録のパスも直すため。F49・B49）。
        /// </summary>
        private sealed class Hooks : FolderTreeHooks
        {
            private readonly ShelfTree _owner;

            public Hooks(ShelfTree owner)
            {
                _owner = owner;
            }

            public override NodeLook GetLook(FolderNode node)
            {
                switch (node.Item)
                {
                    case ShelfItem shelf:
                        return new NodeLook { ImageIndex = _owner.ShelfIcon(shelf), ToolTip = "" };   // 本棚にツリーのツールチップは出さない（今と同じ）
                    case ShelfEntryItem entry:
                        return _owner.EntryLook(node, entry);
                    default:
                        return null;
                }
            }

            public override bool CanExpand(FolderNode node)
            {
                switch (node.Item)
                {
                    case ShelfItem shelf:
                        if (!node.IsExpanded)
                        {
                            _owner.ShelfExpanded?.Invoke(shelf.Shelf);
                        }
                        return true;
                    case ShelfEntryItem entry:
                        return _owner.CanExpandEntry(node, entry.Entry);
                    default:
                        return true;
                }
            }

            public override bool CanRename(FolderNode node)
            {
                // 本棚の名前と、下の階層（ディスク上の名前）だけ。登録項目は、表示名だけが変わって紛らわしいので変えない（B56）
                if (node.Item is ShelfEntryItem)
                {
                    return false;
                }
                return node.Item is ShelfItem || base.CanRename(node);
            }

            public override string GetRenameText(FolderNode node)
            {
                switch (node.Item)
                {
                    case ShelfItem shelf:
                        return shelf.Shelf.Name;
                    default:
                        return base.GetRenameText(node);
                }
            }

            public override bool TryRename(FolderNode node, string newName)
            {
                _owner.RenameRequested?.Invoke(node, newName);
                return true;
            }

            public override DataObject GetDragData(FolderNode node, out DragDropEffects allowed)
            {
                if (node.Item is ShelfItem || node.Item is ShelfEntryItem)
                {
                    allowed = DragDropEffects.Move;
                    return new DataObject(DragFormat, node);
                }
                return base.GetDragData(node, out allowed);   // 下の階層は、フォルダ表示と同じくファイルとして渡す
            }

            public override DragDropEffects? DragOver(FolderNode target, DragEventArgs e)
            {
                e.Effect = DragDropEffects.None;
                _owner.NodeDragOver?.Invoke(target, e);
                return e.Effect;   // シェルのドロップ（コピー・移動）はしない。本棚への登録・並べ替えだけ（今と同じ）
            }

            public override bool Drop(FolderNode target, DragEventArgs e)
            {
                _owner.NodeDragDrop?.Invoke(target, e);
                return true;
            }

            public override bool TryRefresh(FolderNode node)
            {
                _owner.RefreshRequested?.Invoke(node);
                return true;
            }

            public override bool TryShowBlankMenu(Point screen)
            {
                _owner.MenuRequested?.Invoke(null, screen);
                return true;
            }
        }
    }
}
