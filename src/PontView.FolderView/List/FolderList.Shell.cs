using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using PontView.Items;
using DragEventArgs = System.Windows.Forms.DragEventArgs;

namespace PontView.FolderView
{
    /// <summary>
    /// 一覧の右クリックメニューとドラッグ＆ドロップ（T16 の要件 4.8）。メニューは既定でシェルのもの（使う側が差し替えられる）。
    /// フォルダの行へのドロップはそのフォルダへ、ほかの所へのドロップは出している場所へ、シェルのドロップ先を通して行う。
    /// </summary>
    public sealed partial class FolderList
    {
        private readonly ShellDropHelper _drop = new ShellDropHelper();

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
            if (e.Button == MouseButtons.Right && _list.HitTest(e.Location).Item != null)
            {
                RequestContextMenu(_list.PointToScreen(e.Location));
            }
        }

        /// <summary>キーでの右クリック。フォーカスのある行の位置に出す。</summary>
        private void RequestContextMenuByKey()
        {
            int index = _list.FocusedItem?.Index ?? -1;
            if (index >= 0)
            {
                Rectangle r = _list.GetItemRect(index, ItemBoundsPortion.Label);
                RequestContextMenu(_list.PointToScreen(new Point(r.Left, r.Bottom)));
            }
        }

        private void RequestContextMenu(Point screen)
        {
            IReadOnlyList<ViewItem> items = SelectedItems;
            if (items.Count == 0)
            {
                return;
            }
            var args = new FolderContextMenuEventArgs(items[0], screen);
            ContextMenuRequested?.Invoke(this, args);
            if (args.Handled)
            {
                return;
            }
            try
            {
                ShellMenuHost.Show(this, items, screen, () => BeginRename(), args.ExtraItems);
            }
            catch (InvalidOperationException ex)
            {
                OperationFailed?.Invoke(this, new OperationFailedEventArgs(items[0], "右クリックメニュー", ex));
            }
        }

        /// <summary>選んでいる行のドラッグを始める（ディスク上の項目だけ。書庫の中は不可）。</summary>
        private void OnItemDrag(object sender, ItemDragEventArgs e)
        {
            List<ViewItem> items = SelectedItems.Where(i => ShellBridge.IsShellItem(i) && i.Kind != ViewItemKind.ShellRoot).ToList();
            if (items.Count == 0)
            {
                return;
            }
            // エクスプローラが受け取れるファイルの一覧（CF_HDROP）で渡す（Vanara の ShellDataObject は使わない）
            var data = new DataObject(DataFormats.FileDrop, items.Select(i => i.FullPath).ToArray());
            _list.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            ListViewHitTestInfo hit = _list.HitTest(_list.PointToClient(new Point(e.X, e.Y)));
            ViewItem target = CurrentLocation;
            if (hit.Item != null && hit.Item.Index < _rows.Count && _rows[hit.Item.Index].Item.IsContainer)
            {
                target = _rows[hit.Item.Index].Item;   // フォルダ・書庫の行の上なら、その中へ
            }
            e.Effect = _drop.Over(target, e);
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            try
            {
                e.Effect = _drop.Drop(e);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is InvalidOperationException)
            {
                OperationFailed?.Invoke(this, new OperationFailedEventArgs(CurrentLocation, "ドロップ", ex));
            }
        }
    }
}
