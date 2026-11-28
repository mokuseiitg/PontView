using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>
    /// 使う側がツリーの中身を決めるときの操作（T16 段階 4 の残り。本棚のツリーのため）。
    /// 最上位・子を使う側の並びに差し替える・見た目の描き直し・開き終わりを待つ。振る舞いの差し替えは <see cref="FolderTreeHooks"/>。
    /// </summary>
    public sealed partial class FolderTree
    {
        /// <summary>振る舞いの一部を使う側に任せる口（本棚のツリーなど）。既定はフォルダ表示の動き。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public FolderTreeHooks Hooks
        {
            get => _hooks;
            set => _hooks = value ?? new FolderTreeHooks();
        }
        private FolderTreeHooks _hooks = new FolderTreeHooks();

        /// <summary>
        /// 最上位を、新しい並びに差し替える（本棚の追加・並べ替え・削除）。同じ場所（FullPath）のノードは作り直さずに使い、
        /// 開閉・子・選択を保つ。選んでいたノードが消えたら、選択なしにする（通知はしない）。
        /// </summary>
        public void ReplaceRoots(IEnumerable<ViewItem> roots)
        {
            List<FolderNode> removed = _model.ReplaceRoots(roots);
            foreach (FolderNode gone in removed)
            {
                if (ReferenceEquals(_selected, gone) || (_selected != null && IsUnder(_selected, gone)))
                {
                    _selected = null;
                }
            }
        }

        /// <summary>
        /// 子を、使う側の並びにすぐ差し替える（本棚の登録項目。読み込みはしない）。同じ場所のノードは保ち（開閉・子・選択）、
        /// 読み込み済みにする。選んでいたノードが消えたら、このノードを選ぶ（通知する）。並べ替えはしない。
        /// </summary>
        public void SetChildren(FolderNode node, IReadOnlyList<ViewItem> items)
        {
            node.LoadCts?.Cancel();   // 読み込みの途中なら、古い結果で上書きさせない
            node.LoadCts = null;
            List<FolderNode> removed = _model.ReplaceChildren(node, items);
            node.LoadState = NodeLoadState.Loaded;
            node.Glyph = items.Count > 0 ? GlyphState.Has : GlyphState.None;
            _model.NotifyChanged(node);
            QueueWatcherSync();
            MoveSelectionOutOf(removed, node);
        }

        /// <summary>
        /// 展開し、子を読み終えるまで待つ（使う側がパスで下へたどるとき）。読み込み中なら読み直す。
        /// 開けた（読み終えた）なら true。口が開かせない・読めない・取り消されたら false。
        /// </summary>
        public async Task<bool> ExpandAsync(FolderNode node)
        {
            if (node == null || !_hooks.CanExpand(node))
            {
                return false;
            }
            if (node.LoadState != NodeLoadState.Loaded)
            {
                await LoadAsync(node);
            }
            Expand(node);   // 子が無ければ開かない（印も無い）
            return node.LoadState == NodeLoadState.Loaded;
        }

        /// <summary>使う側の見た目（<see cref="FolderTreeHooks.GetLook"/>）や表示名が変わったノードを描き直す。</summary>
        public void UpdateLook(FolderNode node)
        {
            if (node != null)
            {
                _model.NotifyChanged(node);
            }
        }

        private static bool IsUnder(FolderNode node, FolderNode ancestor)
        {
            for (FolderNode p = node.Parent; p != null; p = p.Parent)
            {
                if (ReferenceEquals(p, ancestor))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
