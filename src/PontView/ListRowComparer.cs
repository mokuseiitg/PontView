using System;
using System.Collections.Generic;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 一覧の行（ListRow）の並べ替え（F4・T13）。名前・種類・場所はエクスプローラと同じ自然順、サイズ・日時は値で比べる。
    /// フォルダ（設定によって書庫も）は、昇順・降順に関わらず先頭にまとめる。同じ値は名前の自然順（昇順）、それも同じなら作った順。
    /// </summary>
    internal sealed class ListRowComparer : IComparer<ListRow>
    {
        public SortColumn Column { get; private set; } = SortColumn.Name;
        public bool Descending { get; private set; }
        public bool FoldersFirst { get; private set; }
        public bool ArchivesWithFolders { get; private set; } = true;

        /// <summary>並べ替えの設定を移す。</summary>
        public void Apply(ListSortSettings settings)
        {
            Column = settings.Column;
            Descending = settings.Descending;
            FoldersFirst = settings.FoldersFirst;
            ArchivesWithFolders = settings.ArchivesWithFolders;
        }

        public int Compare(ListRow x, ListRow y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            // フォルダを先頭にまとめる（昇順・降順に関わらずグループの位置は変えない）
            if (FoldersFirst)
            {
                bool xFolder = x.IsFolderLike(ArchivesWithFolders);
                bool yFolder = y.IsFolderLike(ArchivesWithFolders);
                if (xFolder != yFolder)
                {
                    return xFolder ? -1 : 1;
                }
            }

            int result = CompareColumn(x, y);
            if (Descending)
            {
                result = -result;
            }
            if (result == 0)
            {
                result = NaturalStringComparer.Instance.Compare(x.Name, y.Name);
            }
            if (result == 0)
            {
                result = x.Seq.CompareTo(y.Seq);   // List.Sort は安定でないので、毎回同じ並びになるように
            }
            return result;
        }

        /// <summary>並べ替えの列の値を比べる。空欄は、サイズは 0、日時は最小の日時として比べる（以前の一覧と同じ）。</summary>
        private int CompareColumn(ListRow x, ListRow y)
        {
            switch (Column)
            {
                case SortColumn.Size:
                    return Math.Max(x.Size, 0).CompareTo(Math.Max(y.Size, 0));
                case SortColumn.Updated:
                    return (x.Modified ?? DateTime.MinValue).CompareTo(y.Modified ?? DateTime.MinValue);
                case SortColumn.Created:
                    return (x.Created ?? DateTime.MinValue).CompareTo(y.Created ?? DateTime.MinValue);
                case SortColumn.Type:
                    return NaturalStringComparer.Instance.Compare(x.TypeName, y.TypeName);
                case SortColumn.Location:
                    return NaturalStringComparer.Instance.Compare(x.Location, y.Location);
                case SortColumn.Order:
                    return x.Order.CompareTo(y.Order);   // 本棚の中の位置（F40）
                case SortColumn.Added:
                    return (x.Added ?? DateTime.MinValue).CompareTo(y.Added ?? DateTime.MinValue);
                default:
                    return NaturalStringComparer.Instance.Compare(x.Name, y.Name);
            }
        }
    }
}
