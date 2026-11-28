using System;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>名前を変えたときの情報。</summary>
    public sealed class ItemRenamedEventArgs : EventArgs
    {
        public ItemRenamedEventArgs(ViewItem oldItem, ViewItem newItem)
        {
            OldItem = oldItem;
            NewItem = newItem;
        }

        public ViewItem OldItem { get; }

        public ViewItem NewItem { get; }
    }

    /// <summary>操作（名前の変更など）ができなかったときの情報。利用者に知らせるのは使う側。</summary>
    public sealed class OperationFailedEventArgs : EventArgs
    {
        public OperationFailedEventArgs(ViewItem item, string operation, Exception error)
        {
            Item = item;
            Operation = operation;
            Error = error;
        }

        public ViewItem Item { get; }

        /// <summary>操作の名前（「名前の変更」など）。</summary>
        public string Operation { get; }

        public Exception Error { get; }
    }
}
