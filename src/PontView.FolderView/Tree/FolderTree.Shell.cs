using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using PontView.Items;
using DragEventArgs = System.Windows.Forms.DragEventArgs;

namespace PontView.FolderView
{
    /// <summary>右クリックメニューを出す前の情報。Handled を true にすると、シェルのメニューを出さない（使う側の自前のメニュー）。</summary>
    public sealed class FolderContextMenuEventArgs : EventArgs
    {
        public FolderContextMenuEventArgs(ViewItem item, Point screenLocation)
        {
            Item = item;
            ScreenLocation = screenLocation;
        }

        public ViewItem Item { get; }

        public Point ScreenLocation { get; }

        public bool Handled { get; set; }

        /// <summary>シェルのメニューに足す、アプリ固有の項目（使う側が足す）。</summary>
        public List<ShellMenuExtraItem> ExtraItems { get; } = new List<ShellMenuExtraItem>();
    }

    /// <summary>
    /// ツリーの右クリックメニューとドラッグ＆ドロップ（T16 の要件 4.8）。メニューは既定でシェルのもの（使う側が差し替えられる）。
    /// 行へのドロップは、そのフォルダのシェルのドロップ先へ中継する（エクスプローラと同じコピー・移動）。
    /// </summary>
    public sealed partial class FolderTree
    {
        private const int HoverExpandMs = 800;   // ドラッグ中に、閉じたフォルダの上でこの時間止まったら開く

        private readonly ShellDropHelper _drop = new ShellDropHelper();
        private FolderNode _hoverNode;
        private DateTime _hoverSince;

        /// <summary>右クリック（Shift+F10・アプリケーション キーも）。Handled にしなければ、シェルのメニューを出す。</summary>
        public event EventHandler<FolderContextMenuEventArgs> ContextMenuRequested;

        private void InitShell()
        {
            _list.AllowDrop = true;
            _list.MouseUp += OnListMouseUp;
            _list.ItemDrag += OnItemDrag;
            _list.DragEnter += OnDragOver;
            _list.DragOver += OnDragOver;
            _list.DragLeave += (s, e) => _drop.Leave();
            _list.DragDrop += OnDragDrop;
        }

        private void OnListMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }
            ListViewHitTestInfo hit = _list.HitTest(e.Location);
            FolderNode node = hit.Item != null ? _model.RowAt(hit.Item.Index) : null;
            if (node != null)
            {
                if (!ReferenceEquals(node, _selected))
                {
                    Select(node, raise: true);
                }
                RequestContextMenu(node, _list.PointToScreen(e.Location));
            }
            else
            {
                _hooks.TryShowBlankMenu(_list.PointToScreen(e.Location));   // 空白部（使う側のメニュー。既定は何もしない）
            }
        }

        /// <summary>キーでの右クリック（Shift+F10・アプリケーション キー）。選んでいる行の位置に出す。</summary>
        private void RequestContextMenuByKey()
        {
            int index = _model.IndexOf(_selected);
            if (index >= 0)
            {
                Rectangle r = _list.GetItemRect(index, ItemBoundsPortion.Label);
                RequestContextMenu(_selected, _list.PointToScreen(new Point(r.Left, r.Bottom)));
            }
        }

        private void RequestContextMenu(FolderNode node, Point screen)
        {
            var args = new FolderContextMenuEventArgs(node.Item, screen);
            ContextMenuRequested?.Invoke(this, args);
            if (args.Handled)
            {
                return;
            }
            try
            {
                ShellMenuHost.Show(this, new[] { node.Item }, screen, () => BeginRename(node), args.ExtraItems);
            }
            catch (InvalidOperationException ex)
            {
                OperationFailed?.Invoke(this, new OperationFailedEventArgs(node.Item, "右クリックメニュー", ex));
            }
        }

        /// <summary>行のドラッグを始める（ディスク上の項目とシェルの仮想フォルダ。書庫の中は不可）。</summary>
        private void OnItemDrag(object sender, ItemDragEventArgs e)
        {
            FolderNode node = e.Item is ListViewItem lvi ? _model.RowAt(lvi.Index) : null;
            DragDropEffects allowed = DragDropEffects.None;
            DataObject custom = node != null ? _hooks.GetDragData(node, out allowed) : null;
            if (custom != null)
            {
                _list.DoDragDrop(custom, allowed);   // 使う側のドラッグ（本棚の並べ替えなど）
                return;
            }
            if (node == null || !ShellBridge.IsShellItem(node.Item) || node.Item.Kind == ViewItemKind.ShellRoot)
            {
                return;
            }
            // エクスプローラが受け取れるファイルの一覧（CF_HDROP）で渡す（Vanara の ShellDataObject は使わない）
            var data = new DataObject(DataFormats.FileDrop, new[] { node.Item.FullPath });
            _list.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            Point client = _list.PointToClient(new Point(e.X, e.Y));
            FolderNode node = NodeAtClient(client);
            e.Effect = _hooks.DragOver(node, e) ?? _drop.Over(node?.Item, e);   // 使う側が扱わなければ、シェルのドロップ
            HoverExpand(node);
            ScrollWhileDragging(client);
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            _hoverNode = null;
            if (_hooks.Drop(NodeAtClient(_list.PointToClient(new Point(e.X, e.Y))), e))
            {
                return;   // 使う側が扱った
            }
            try
            {
                e.Effect = _drop.Drop(e);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is InvalidOperationException)
            {
                OperationFailed?.Invoke(this, new OperationFailedEventArgs(null, "ドロップ", ex));
            }
        }

        /// <summary>クライアントの座標の行のノード。行の外なら null。</summary>
        private FolderNode NodeAtClient(Point client)
        {
            ListViewHitTestInfo hit = _list.HitTest(client);
            return hit.Item != null ? _model.RowAt(hit.Item.Index) : null;
        }

        /// <summary>ドラッグ中に、閉じたフォルダの上で止まったら開く（エクスプローラと同じ）。</summary>
        private void HoverExpand(FolderNode node)
        {
            if (!ReferenceEquals(node, _hoverNode))
            {
                _hoverNode = node;
                _hoverSince = DateTime.UtcNow;
                return;
            }
            if (node != null && !node.IsExpanded && node.ShowsGlyph && (DateTime.UtcNow - _hoverSince).TotalMilliseconds >= HoverExpandMs)
            {
                Expand(node);
            }
        }

        /// <summary>ドラッグ中に、上端・下端の近くでは 1 行ずつ送る。</summary>
        private void ScrollWhileDragging(Point client)
        {
            (int top, int count) = _list.VisibleRange();
            int rowHeight = _list.VirtualListSize > 0 ? Math.Max(1, _list.GetItemRect(top).Height) : 16;
            if (client.Y < rowHeight && top > 0)
            {
                _list.EnsureVisible(top - 1);
            }
            else if (client.Y > _list.ClientSize.Height - rowHeight && top + count < _list.VirtualListSize)
            {
                _list.EnsureVisible(Math.Min(_list.VirtualListSize - 1, top + count));
            }
        }
    }
}
