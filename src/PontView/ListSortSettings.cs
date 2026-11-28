using System;
using System.Collections.Generic;
using System.Text;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 一覧の並べ替えの対象列。
    /// </summary>
    public enum SortColumn
    {
        Name,
        Size,
        Updated,
        Created,
        Type,

        /// <summary>場所（親フォルダ）。検索表示と本棚の一覧の列（F38・F40）。</summary>
        Location,

        /// <summary>登録順（本棚の並び）。本棚の一覧だけ（F40）。</summary>
        Order,

        /// <summary>登録日時。本棚の一覧だけの列（F40・F41）。</summary>
        Added
    }

    /// <summary>
    /// 並び設定の種類。フォルダ用・書庫内用（F4）と検索用（F38）・本棚の一覧用（F40）を別々に記憶する。
    /// </summary>
    public enum SortContext
    {
        Folder,
        Archive,
        Search,
        Shelf
    }

    /// <summary>
    /// 一覧の並び設定（列・降順か・フォルダを先頭にまとめるか）。XML で保存する。
    /// </summary>
    public class ListSortSettings
    {
        /// <summary>並べ替える列。</summary>
        public SortColumn Column = SortColumn.Name;

        /// <summary>降順なら true。</summary>
        public bool Descending = false;

        /// <summary>フォルダ（と書庫ファイル）を先頭のグループにまとめるか。エクスプローラの既定に合わせて true。</summary>
        public bool FoldersFirst = true;

        /// <summary>フォルダを先頭にまとめるとき、書庫ファイルもフォルダと一緒にまとめるか（false ならファイルの並びに混ぜる。F11）。</summary>
        public bool ArchivesWithFolders = true;

        /// <summary>
        /// 表示中の場所から、使う並び設定の種類を決める。
        /// 書庫項目そのもの、またはその配下なら書庫内用。F3 で書庫内の一覧を作るときに判定を確定させる。
        /// </summary>
        public static SortContext GetContext(ViewItem location)
        {
            for (ViewItem item = location; item != null; item = item.Parent)
            {
                if (item.Kind == ViewItemKind.Archive)
                {
                    return SortContext.Archive;
                }
            }
            return SortContext.Folder;
        }
    }
}
