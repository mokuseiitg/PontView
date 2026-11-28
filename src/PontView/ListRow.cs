using System;

namespace PontView
{
    /// <summary>
    /// 一覧の 1 行（T13）。フォルダ表示の閲覧項目（ViewItem。T16 段階 3）か、検索表示の SearchHit を包み、並べ替えと表示に使う値を持つ。
    /// 値は行を作るとき（背景）に入れ、一覧に出したあとは UI スレッドだけで書き換える。並べ替えは行の値だけで行う。
    /// 表示の文字列は、行の項目を作るときに値から作る。
    /// </summary>
    internal sealed class ListRow
    {
        public ListRow(object tag, int seq)
        {
            Tag = tag;
            Seq = seq;
        }

        /// <summary>包んでいる項目（ViewItem・SearchHit か、本棚の一覧の ShelfEntry〔F40〕）。</summary>
        public object Tag { get; }

        /// <summary>作った順の番号。並べ替えで、名前まで同じ行の順を決める。</summary>
        public int Seq { get; }

        public string Name = "";
        public string TypeName = "";
        public long Size = -1;          // -1 は空欄（フォルダ・未取得）。並べ替えでは 0 として比べる
        public DateTime? Modified;      // null は空欄（未取得）
        public DateTime? Created;
        public string Location = "";    // 検索表示・本棚の一覧の「場所」の列（F38・F40）
        public DateTime? Added;         // 本棚の一覧の「登録日時」の列（F40・F41）。null は空欄
        public bool Dimmed;             // 灰色で出す（本棚の、無い・確かめられない登録項目。F40）
        public int Order;               // 本棚の中の位置（登録順の並べ替え。F40）
        public int ImageIndex = -1;     // システムのイメージリストの番号。-1 はアイコンなし
        public bool IsFolder;           // 項目（ViewItem・SearchHit）の値を、行を作るときに写す
        public bool IsArchive;
        public bool IconRequested;      // 項目ごとのアイコンを聞いた（見えている行だけ聞く。T16 段階 3）

        /// <summary>ページ送りの対象（画像・動画。フォルダ・書庫ファイルでない）の行か。</summary>
        public bool IsPage => !IsFolder && !IsArchive;

        /// <summary>
        /// 先頭にまとめるグループ（フォルダ。archivesWithFolders なら書庫ファイルも）か。
        /// シェルが zip をフォルダとして扱うことがあるので、書庫は IsFolder ではなく IsArchive で見分ける（F11）。
        /// </summary>
        public bool IsFolderLike(bool archivesWithFolders)
        {
            return IsArchive ? archivesWithFolders : IsFolder;
        }
    }
}
