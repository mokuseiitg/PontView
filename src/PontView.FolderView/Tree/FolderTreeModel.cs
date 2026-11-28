using System;
using System.Collections.Generic;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// ツリーの中身（T16）: ノードの木と、見えている行の並び（展開しているノードの子を深さ優先で並べた配列）。
    /// 展開・たたむ・子の差し替えは、並びのその範囲だけを入れ替える（件数に比例）。表示の部品には行数と i 行目だけを渡す。
    /// UI スレッドだけで使う。
    /// </summary>
    internal sealed class FolderTreeModel
    {
        private readonly List<FolderNode> _roots = new List<FolderNode>();
        private readonly List<FolderNode> _rows = new List<FolderNode>();

        /// <summary>行の並びが変わる直前（表示の部品が、画面の位置の目印を覚える）。</summary>
        public event Action RowsChanging;

        /// <summary>行の並びが変わった（行の数・位置が変わる）。</summary>
        public event Action RowsChanged;

        /// <summary>1 つのノードの見た目（印・アイコン・名前）が変わった。</summary>
        public event Action<FolderNode> NodeChanged;

        private int _updateDepth;
        private bool _rowsDirty;

        public IReadOnlyList<FolderNode> Roots => _roots;

        /// <summary>行の変更の知らせを止める（EndUpdate でまとめて 1 回知らせる）。</summary>
        public void BeginUpdate()
        {
            if (_updateDepth++ == 0)
            {
                RowsChanging?.Invoke();
            }
        }

        /// <summary>行の並びを変える直前に呼ぶ（まとめている間は、BeginUpdate で 1 回知らせてある）。</summary>
        private void OnRowsChanging()
        {
            if (_updateDepth == 0)
            {
                RowsChanging?.Invoke();
            }
        }

        public void EndUpdate()
        {
            if (_updateDepth > 0 && --_updateDepth == 0 && _rowsDirty)
            {
                _rowsDirty = false;
                RowsChanged?.Invoke();
            }
        }

        /// <summary>行の並びが変わったことを知らせる（まとめている間は、最後にまとめて）。</summary>
        private void OnRowsChanged()
        {
            if (_updateDepth > 0)
            {
                _rowsDirty = true;
                return;
            }
            RowsChanged?.Invoke();
        }

        public int RowCount => _rows.Count;

        public FolderNode RowAt(int index)
        {
            return index >= 0 && index < _rows.Count ? _rows[index] : null;
        }

        /// <summary>最上位を差し替える（全部たたんだ状態から始める）。</summary>
        public void SetRoots(IEnumerable<ViewItem> roots)
        {
            _roots.Clear();
            _rows.Clear();
            foreach (ViewItem item in roots)
            {
                var node = new FolderNode(item, null);
                _roots.Add(node);
                _rows.Add(node);
            }
            OnRowsChanged();
        }

        /// <summary>
        /// 最上位を新しい並びに差し替える。同じ場所（FullPath）のノードは作り直さずに使い（開閉・子を保つ）、項目だけ新しくする。
        /// 戻り値は、消えたノード。
        /// </summary>
        public List<FolderNode> ReplaceRoots(IEnumerable<ViewItem> roots)
        {
            var byPath = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
            foreach (FolderNode old in _roots)
            {
                byPath[old.Item.FullPath] = old;
            }
            var next = new List<FolderNode>();
            foreach (ViewItem item in roots)
            {
                if (byPath.Remove(item.FullPath, out FolderNode node))
                {
                    node.Item = item;
                }
                else
                {
                    node = new FolderNode(item, null);
                }
                next.Add(node);
            }
            OnRowsChanging();
            _roots.Clear();
            _roots.AddRange(next);
            _rows.Clear();
            _rows.AddRange(Flatten(_roots));
            OnRowsChanged();
            return new List<FolderNode>(byPath.Values);
        }

        /// <summary>見えている行の中の位置。見えていなければ -1。</summary>
        public int IndexOf(FolderNode node)
        {
            if (node == null)
            {
                return -1;
            }
            int hint = node.RowHint;
            if (hint >= 0 && hint < _rows.Count && ReferenceEquals(_rows[hint], node))
            {
                return hint;
            }
            int index = node.IsVisible ? _rows.IndexOf(node) : -1;
            node.RowHint = index;
            return index;
        }

        /// <summary>展開する（子の行を、読んである分だけ入れる。読み込みは呼ぶ側が始める）。</summary>
        public void Expand(FolderNode node)
        {
            if (node.IsExpanded)
            {
                return;
            }
            node.IsExpanded = true;
            int index = IndexOf(node);
            if (index >= 0)
            {
                OnRowsChanging();
                _rows.InsertRange(index + 1, Flatten(node.Children));
                OnRowsChanged();
            }
        }

        /// <summary>たたむ（子孫の行を外す）。</summary>
        public void Collapse(FolderNode node)
        {
            if (!node.IsExpanded)
            {
                return;
            }
            int index = IndexOf(node);
            node.IsExpanded = false;
            if (index >= 0)
            {
                OnRowsChanging();
                _rows.RemoveRange(index + 1, CountDescendantRows(index));
                OnRowsChanged();
            }
        }

        /// <summary>
        /// 子を、読んだ項目の並びに差し替える。同じ場所（FullPath）のノードは作り直さずに使い（展開・選択を保つ）、項目だけ新しくする。
        /// 戻り値は、消えたノード（選択の付け替えに使う）。
        /// </summary>
        public List<FolderNode> ReplaceChildren(FolderNode node, IReadOnlyList<ViewItem> items)
        {
            var next = new List<FolderNode>(items.Count);
            var kept = new HashSet<FolderNode>();
            foreach (ViewItem item in items)
            {
                FolderNode child = node.FindChild(item.FullPath);
                if (child == null || kept.Contains(child))
                {
                    child = new FolderNode(item, node);
                }
                else
                {
                    KeepDisplayName(child.Item, item);
                    child.Item = item;
                }
                kept.Add(child);
                next.Add(child);
            }
            var removed = new List<FolderNode>();
            foreach (FolderNode old in node.Children)
            {
                if (!kept.Contains(old))
                {
                    removed.Add(old);
                }
            }

            // 並びが変わらなければ、行は入れ替えずに描き直しだけにする（変更通知の読み直しで、ほとんどはこれ。B42）
            if (removed.Count == 0 && next.Count == node.Children.Count && SameOrder(next, node.Children))
            {
                node.SetChildren(next);
                NodeChanged?.Invoke(node);
                return removed;
            }

            // 見えていれば、子孫の行を入れ替える
            int index = node.IsExpanded ? IndexOf(node) : -1;
            if (index >= 0)
            {
                OnRowsChanging();
                _rows.RemoveRange(index + 1, CountDescendantRows(index));
                node.SetChildren(next);
                _rows.InsertRange(index + 1, Flatten(next));
                OnRowsChanged();
            }
            else
            {
                node.SetChildren(next);
                NodeChanged?.Invoke(node);
            }
            return removed;
        }

        /// <summary>子を捨てて、まだ読んでいない状態に戻す（名前を変えたノード。子のパスが変わるため）。</summary>
        public void ResetChildren(FolderNode node)
        {
            int index = node.IsExpanded ? IndexOf(node) : -1;
            if (index >= 0)
            {
                OnRowsChanging();
                _rows.RemoveRange(index + 1, CountDescendantRows(index));
            }
            node.SetChildren(new List<FolderNode>());
            node.LoadState = NodeLoadState.NotLoaded;
            node.Glyph = GlyphState.Unknown;
            node.GlyphRequested = false;
            node.Icon = null;
            node.IconRequested = false;
            if (index >= 0)
            {
                OnRowsChanged();
            }
            else
            {
                NodeChanged?.Invoke(node);
            }
        }

        private static bool SameOrder(List<FolderNode> a, IReadOnlyList<FolderNode> b)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (!ReferenceEquals(a[i], b[i]))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>パスでの移動で、経路の子を 1 つ先に足す（兄弟は後で読む）。</summary>
        public FolderNode AddPathChild(FolderNode node, ViewItem item)
        {
            var child = new FolderNode(item, node);
            int index = node.IsExpanded ? IndexOf(node) : -1;
            if (index >= 0)
            {
                int insertAt = index + 1 + CountDescendantRows(index);
                OnRowsChanging();
                node.AddChild(child);
                _rows.Insert(insertAt, child);
                OnRowsChanged();
            }
            else
            {
                node.AddChild(child);
            }
            return child;
        }

        /// <summary>ノードの見た目が変わったことを知らせる。</summary>
        public void NotifyChanged(FolderNode node)
        {
            NodeChanged?.Invoke(node);
        }

        /// <summary>index の行の、見えている子孫の行の数。</summary>
        private int CountDescendantRows(int index)
        {
            int depth = _rows[index].Depth;
            int j = index + 1;
            while (j < _rows.Count && _rows[j].Depth > depth)
            {
                j++;
            }
            return j - index - 1;
        }

        /// <summary>子と、展開している子孫を、行の順に並べる。</summary>
        private static List<FolderNode> Flatten(IReadOnlyList<FolderNode> children)
        {
            var list = new List<FolderNode>(children.Count);
            var stack = new Stack<(IReadOnlyList<FolderNode> Nodes, int Next)>();
            stack.Push((children, 0));
            while (stack.Count > 0)
            {
                var (nodes, next) = stack.Pop();
                if (next >= nodes.Count)
                {
                    continue;
                }
                FolderNode n = nodes[next];
                list.Add(n);
                stack.Push((nodes, next + 1));
                if (n.IsExpanded && n.Children.Count > 0)
                {
                    stack.Push((n.Children, 0));
                }
            }
            return list;
        }

        /// <summary>前の項目がシェルの表示名を持っていて、新しい項目が持っていなければ引き継ぐ（ドライブ名・ローカライズ名）。</summary>
        private static void KeepDisplayName(ViewItem old, ViewItem now)
        {
            if (old.DisplayName != old.Name && now.DisplayName == now.Name)
            {
                now.DisplayName = old.DisplayName;
            }
        }
    }
}
