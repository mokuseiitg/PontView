using System;
using System.Windows.Forms;

namespace PontView.FolderView
{
    /// <summary>
    /// ツリーのキーとマウスの操作（エクスプローラのツリーに合わせる）。上下・PageUp/PageDown・Home/End は ListView のまま。
    /// </summary>
    public sealed partial class FolderTree
    {
        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            _lastInputWasKey = true;
            FolderNode node = _selected;
            if (node == null)
            {
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Right:
                    // 開く。開いていれば最初の子へ
                    if (!node.IsExpanded)
                    {
                        Expand(node);
                    }
                    else if (node.Children.Count > 0)
                    {
                        SelectByKey(node.Children[0]);
                    }
                    e.Handled = true;
                    break;
                case Keys.Left:
                    // たたむ。たたんでいれば親へ
                    if (node.IsExpanded)
                    {
                        Collapse(node);
                    }
                    else if (node.Parent != null)
                    {
                        SelectByKey(node.Parent);
                    }
                    e.Handled = true;
                    break;
                case Keys.Add:
                case Keys.Multiply:
                    Expand(node);
                    e.Handled = true;
                    break;
                case Keys.Subtract:
                    Collapse(node);
                    e.Handled = true;
                    break;
                case Keys.Apps:
                    RequestContextMenuByKey();
                    e.Handled = true;
                    break;
                case Keys.F10 when e.Shift:
                    RequestContextMenuByKey();
                    e.Handled = true;
                    break;
                case Keys.F2:
                    BeginRename(node);
                    e.Handled = true;
                    break;
                case Keys.F5:
                    if (!_hooks.TryRefresh(node))
                    {
                        RefreshNode(node);
                    }
                    e.Handled = true;
                    break;
                case Keys.Enter when !e.Control && !e.Alt:
                    Toggle(node);   // 開閉（今の本体の B28 と同じ。警告音を鳴らさない）
                    NodeActivated?.Invoke(this, new FolderSelectedEventArgs(node, byUser: true));
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    break;
            }
            if (!e.Handled)
            {
                OnKeyDown(e);   // 部品で使わないキー（Delete・Ctrl+C など）は、使う側の KeyDown へ渡す
            }
        }

        /// <summary>キーで別のノードへ移る（止まってから選択を知らせる）。</summary>
        private void SelectByKey(FolderNode node)
        {
            _selected = node;
            _suppressSelection = true;
            try
            {
                SyncSelectionToList(ensureVisible: true);
            }
            finally
            {
                _suppressSelection = false;
            }
            _keySelectTimer.Stop();
            _keySelectTimer.Start();
        }

        private void OnListMouseDown(object sender, MouseEventArgs e)
        {
            _lastInputWasKey = false;
        }

        private void OnListDoubleClick(object sender, EventArgs e)
        {
            Toggle(_selected);
            if (_selected != null)
            {
                NodeActivated?.Invoke(this, new FolderSelectedEventArgs(_selected, byUser: true));
            }
        }
    }
}
