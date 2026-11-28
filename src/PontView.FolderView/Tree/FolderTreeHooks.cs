using System.Drawing;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>ノードの見た目の差し替え（null の値は既定のまま）。</summary>
    public sealed class NodeLook
    {
        /// <summary>システムのイメージリストのアイコンの番号。null なら項目から決める。</summary>
        public int? ImageIndex { get; set; }

        /// <summary>灰色で出す（無い・確かめられない項目など）。</summary>
        public bool Dimmed { get; set; }

        /// <summary>ツールチップ。null なら既定（フルパス、シェルの項目は表示名）。</summary>
        public string ToolTip { get; set; }
    }

    /// <summary>
    /// ツリーの振る舞いの一部を、使う側に任せる口（T16 段階 4 の残り。本棚のツリーのため）。既定の実装は、フォルダ表示のツリーの今の動き。
    /// 使う側は、このクラスを継承して要るものだけを上書きし、<see cref="FolderTree.Hooks"/> に渡す。部品は使う側の型（本棚など）を知らない。
    /// </summary>
    public class FolderTreeHooks
    {
        /// <summary>ノードの見た目。描くたびに呼ばれるので、軽く返す。既定は null（差し替えない）。</summary>
        public virtual NodeLook GetLook(FolderNode node)
        {
            return null;
        }

        /// <summary>開いてよいか。false なら開かない（使う側が確かめてから開き直す）。既定は true。</summary>
        public virtual bool CanExpand(FolderNode node)
        {
            return true;
        }

        /// <summary>名前の編集を始めてよいか。既定は、ディスク上の名前を変えられる項目（<see cref="ItemOperations.CanRename"/>）。</summary>
        public virtual bool CanRename(FolderNode node)
        {
            return ItemOperations.CanRename(node.Item);
        }

        /// <summary>名前の編集の初めの文字。既定はファイル名（表示名でなく）。</summary>
        public virtual string GetRenameText(FolderNode node)
        {
            return node.Item.Name;
        }

        /// <summary>
        /// 名前の編集を使う側で確定する。true を返したら、部品はディスク上の名前を変えず、ノードを描き直すだけにする
        /// （使う側が項目の表示名などを変える）。既定は false（ディスク上の名前を変える）。
        /// </summary>
        public virtual bool TryRename(FolderNode node, string newName)
        {
            return false;
        }

        /// <summary>
        /// ノードのドラッグを始めるときのデータと、許す効果。null を返したら既定（ディスク上の項目をファイルの一覧で渡す）。
        /// </summary>
        public virtual DataObject GetDragData(FolderNode node, out DragDropEffects allowed)
        {
            allowed = DragDropEffects.None;
            return null;
        }

        /// <summary>ドラッグがノードの上に来た。null を返したら既定（シェルのドロップ。コピー・移動）。target は行の外なら null。</summary>
        public virtual DragDropEffects? DragOver(FolderNode target, DragEventArgs e)
        {
            return null;
        }

        /// <summary>ドロップされた。true を返したら使う側が扱った（既定のシェルのドロップはしない）。</summary>
        public virtual bool Drop(FolderNode target, DragEventArgs e)
        {
            return false;
        }

        /// <summary>F5 を使う側で扱う。true を返したら、部品は子を読み直さない。既定は false（読み直す）。</summary>
        public virtual bool TryRefresh(FolderNode node)
        {
            return false;
        }

        /// <summary>行の無い所（空白部）が右クリックされた。メニューを出したら true。既定は何もしない。</summary>
        public virtual bool TryShowBlankMenu(Point screen)
        {
            return false;
        }

        /// <summary>
        /// 選んでいたノード（removed はそれ自身か、消えた上の階層）が、削除・外での変更で消えた。parent は読み直したノード。
        /// true を返したら、部品は親を選ばずに選択なしにする（使う側が移動する）。既定は false（親を選んで通知する）。
        /// </summary>
        public virtual bool SelectionRemoved(FolderNode removed, FolderNode parent)
        {
            return false;
        }
    }
}
