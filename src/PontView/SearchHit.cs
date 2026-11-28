using System;
using System.IO;

namespace PontView
{
    /// <summary>
    /// 検索の結果の 1 件（F38）。値はすべて Everything から受け取り、ディスクは読まない。
    /// 一覧の行（ListRow）の Tag に入れる（フォルダ表示の行は ViewItem、検索表示の行はこれ）。
    /// </summary>
    public sealed class SearchHit
    {
        public SearchHit(string directory, string name, bool isFolder, long size, DateTime modified, bool isArchive)
        {
            Directory = directory;
            Name = name;
            FullPath = Path.Combine(directory, name);
            IsFolder = isFolder;
            Size = size;
            Modified = modified;
            IsArchive = isArchive;
        }

        /// <summary>フルパス。</summary>
        public string FullPath { get; }

        /// <summary>名前（拡張子つき）。</summary>
        public string Name { get; }

        /// <summary>親フォルダのフルパス（一覧の「場所」の列）。</summary>
        public string Directory { get; }

        public bool IsFolder { get; }

        /// <summary>書庫ファイル（設定の書庫の拡張子）か。</summary>
        public bool IsArchive { get; }

        /// <summary>サイズ（バイト）。フォルダ・不明は -1。</summary>
        public long Size { get; }

        /// <summary>更新日時（ローカル時刻）。不明は DateTime.MinValue。</summary>
        public DateTime Modified { get; }

        /// <summary>作成日時（ローカル時刻）。Everything に問い合わせ直して、あとから埋める（不明は null）。</summary>
        public DateTime? Created { get; set; }

        /// <summary>画像・動画として表示する項目（フォルダ・書庫でない）か。</summary>
        public bool IsPicture => !IsFolder && !IsArchive;
    }
}
