using System;
using System.Collections.Generic;
using System.Threading;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>ノードの子の読み込みの状態。</summary>
    public enum NodeLoadState
    {
        /// <summary>まだ読んでいない。</summary>
        NotLoaded,
        /// <summary>パスでの移動で、経路の子だけを先に足した（兄弟はまだ）。</summary>
        Partial,
        /// <summary>背景で読み込み中。</summary>
        Loading,
        /// <summary>読み終えた。</summary>
        Loaded,
        /// <summary>読めなかった（権限・存在しない・壊れた書庫など）。</summary>
        Failed,
    }

    /// <summary>展開の印の状態。</summary>
    public enum GlyphState
    {
        /// <summary>まだ分からない（印を出しておく）。</summary>
        Unknown,
        /// <summary>子がある。</summary>
        Has,
        /// <summary>子が無い。</summary>
        None,
    }

    /// <summary>
    /// ツリーの 1 つのノード（T16）。閲覧項目と、親・子・展開の状態を持つ。UI スレッドだけで書き換える。
    /// 子は配列と、FullPath（大文字・小文字を区別しない）の辞書で持ち、照合を件数に比例させる。
    /// </summary>
    public sealed class FolderNode
    {
        private List<FolderNode> _children = new List<FolderNode>();
        private Dictionary<string, FolderNode> _byPath;

        internal FolderNode(ViewItem item, FolderNode parent)
        {
            Item = item;
            Parent = parent;
            Depth = parent == null ? 0 : parent.Depth + 1;
        }

        /// <summary>ノードの項目。子を読み直すと、同じ場所の新しい項目に差し替わる。</summary>
        public ViewItem Item { get; internal set; }

        public FolderNode Parent { get; }

        /// <summary>深さ（最上位が 0）。</summary>
        public int Depth { get; }

        public IReadOnlyList<FolderNode> Children => _children;

        public bool IsExpanded { get; internal set; }

        public NodeLoadState LoadState { get; internal set; }

        public GlyphState Glyph { get; internal set; }

        /// <summary>展開の印を出すか。読み終えていれば子の有無、でなければ「無い」と分かっていない限り出す。</summary>
        public bool ShowsGlyph => LoadState == NodeLoadState.Loaded ? _children.Count > 0 : Glyph != GlyphState.None;

        /// <summary>項目ごとに問い合わせたアイコン（無ければ拡張子ごとのアイコンを使う）。</summary>
        internal IconInfo? Icon { get; set; }

        /// <summary>項目ごとのアイコンを問い合わせ済み（または問い合わせ中）か。</summary>
        internal bool IconRequested { get; set; }

        /// <summary>展開の印を確かめ済み（または確かめ中）か。</summary>
        internal bool GlyphRequested { get; set; }

        /// <summary>子の読み込みの取り消し。</summary>
        internal CancellationTokenSource LoadCts { get; set; }

        /// <summary>見えている行の中の位置の手がかり（確かめてから使う）。</summary>
        internal int RowHint { get; set; } = -1;

        /// <summary>FullPath の一致する子。</summary>
        public FolderNode FindChild(string fullPath)
        {
            if (_byPath == null)
            {
                _byPath = new Dictionary<string, FolderNode>(_children.Count, StringComparer.OrdinalIgnoreCase);
                foreach (FolderNode c in _children)
                {
                    _byPath[c.Item.FullPath] = c;
                }
            }
            return _byPath.TryGetValue(fullPath, out FolderNode node) ? node : null;
        }

        /// <summary>子を差し替える（辞書は次に引くときに作り直す）。</summary>
        internal void SetChildren(List<FolderNode> children)
        {
            _children = children;
            _byPath = null;
        }

        /// <summary>子のパスが変わった（名前の変更。B49）。辞書は次に引くときに作り直す。</summary>
        internal void ForgetChildIndex()
        {
            _byPath = null;
        }

        /// <summary>子を 1 つ足す（パスでの移動で、経路の子を先に足すとき）。</summary>
        internal void AddChild(FolderNode child)
        {
            _children.Add(child);
            _byPath?.Add(child.Item.FullPath, child);
        }

        /// <summary>このノードが見えているか（祖先がすべて展開している）。</summary>
        public bool IsVisible
        {
            get
            {
                for (FolderNode p = Parent; p != null; p = p.Parent)
                {
                    if (!p.IsExpanded)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        public override string ToString()
        {
            return Item?.FullPath ?? "";
        }
    }
}
