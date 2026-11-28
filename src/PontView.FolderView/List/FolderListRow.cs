using System;
using System.Collections.Generic;
using PontView.Items;

namespace PontView.FolderView
{
    /// <summary>一覧の 1 行。項目と、あとから分かるアイコンを持つ。UI スレッドだけで書き換える。</summary>
    public sealed class FolderListRow
    {
        public FolderListRow(ViewItem item)
        {
            Item = item;
        }

        public ViewItem Item { get; set; }

        /// <summary>項目ごとに問い合わせたアイコン（無ければ拡張子ごと）。</summary>
        public IconInfo? Icon { get; set; }

        public bool IconRequested { get; set; }

        /// <summary>先頭にまとめる（フォルダ・書庫など、入れ物）か。</summary>
        public bool IsContainer => Item.IsContainer;
    }

    /// <summary>一覧の列。</summary>
    public enum FolderListColumn
    {
        Name = 0,
        Size = 1,
        Type = 2,
        Modified = 3,
        Created = 4,
    }

    /// <summary>
    /// 一覧の並べ替えの比較（入れ物を先に。そのあと列の値、同じなら名前の自然順）。
    /// 種類の名前は、拡張子ごとに覚えた値を使う（並べ替えのたびにシェルに聞かない）。
    /// </summary>
    internal sealed class FolderListComparer : IComparer<FolderListRow>
    {
        private readonly FolderListColumn _column;
        private readonly bool _descending;
        private readonly Func<ViewItem, string> _typeName;

        public FolderListComparer(FolderListColumn column, bool descending, Func<ViewItem, string> typeName)
        {
            _column = column;
            _descending = descending;
            _typeName = typeName;
        }

        public int Compare(FolderListRow a, FolderListRow b)
        {
            if (a.IsContainer != b.IsContainer)
            {
                return a.IsContainer ? -1 : 1;   // 入れ物は、昇順・降順にかかわらず先頭
            }
            int c = _column switch
            {
                FolderListColumn.Size => a.Item.Info.Size.CompareTo(b.Item.Info.Size),
                FolderListColumn.Type => string.Compare(_typeName(a.Item), _typeName(b.Item), StringComparison.CurrentCultureIgnoreCase),
                FolderListColumn.Modified => Nullable.Compare(a.Item.Info.Modified, b.Item.Info.Modified),
                FolderListColumn.Created => Nullable.Compare(a.Item.Info.Created, b.Item.Info.Created),
                _ => 0,
            };
            if (c == 0)
            {
                c = NaturalStringComparer.Instance.Compare(a.Item.DisplayName, b.Item.DisplayName);
            }
            return _descending ? -c : c;
        }
    }
}
