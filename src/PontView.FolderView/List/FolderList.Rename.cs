using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>一覧の名前の変更（F2・メニューからだけ始める）。変更そのものは .NET の API で行う（長いパスでも動く）。</summary>
    public sealed partial class FolderList
    {
        private FolderListRow _renaming;

        /// <summary>名前を変えた。</summary>
        public event EventHandler<ItemRenamedEventArgs> ItemRenamed;

        /// <summary>操作（名前の変更）ができなかった。理由を利用者に知らせるのは使う側。</summary>
        public event EventHandler<OperationFailedEventArgs> OperationFailed;

        /// <summary>フォーカスのある行の名前の編集を始める。変えられない項目なら false。</summary>
        public bool BeginRename()
        {
            int index = _list.FocusedItem?.Index ?? -1;
            if (index < 0 || index >= _rows.Count || !ItemOperations.CanRename(_rows[index].Item))
            {
                return false;
            }
            _renaming = _rows[index];
            _list.EnsureVisible(index);
            LabelEditNative.BeginEdit(_list, index);
            return true;
        }

        private void OnBeforeLabelEdit(object sender, LabelEditEventArgs e)
        {
            if (_renaming == null)
            {
                e.CancelEdit = true;   // F2・メニュー以外（クリックなど）では始めない
                return;
            }
            ViewItem item = _renaming.Item;
            LabelEditNative.SetEditText(_list, item.Name, selectWithoutExtension: !item.IsContainer || item.Kind == ViewItemKind.Archive);
        }

        private async void OnAfterLabelEdit(object sender, LabelEditEventArgs e)
        {
            FolderListRow row = _renaming;
            _renaming = null;
            e.CancelEdit = true;   // 行の文字は行のモデルから作り直す
            if (row == null || e.Label == null || e.Label == row.Item.Name)
            {
                return;
            }
            ViewItem old = row.Item;
            try
            {
                ViewItem renamed = await Task.Run(() => ItemOperations.Rename(old, e.Label));
                row.Item = renamed;
                row.Icon = null;
                row.IconRequested = false;
                int index = IndexOf(row);
                if (index >= 0)
                {
                    _list.RedrawItems(index, index, true);
                }
                ItemRenamed?.Invoke(this, new ItemRenamedEventArgs(old, renamed));
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                System.Diagnostics.Trace.WriteLine($"[FolderList] 名前の変更ができない {old.FullPath}: {ex}");
                OperationFailed?.Invoke(this, new OperationFailedEventArgs(old, "名前の変更", ex));
            }
        }
    }
}
