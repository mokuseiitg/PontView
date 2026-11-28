using System;
using System.IO;

namespace PontView.Items
{
    /// <summary>閲覧項目の種類。</summary>
    public enum ViewItemKind
    {
        /// <summary>シェルの最上位・仮想フォルダ（PC・ネットワーク・クイック アクセス・サーバーなど）。</summary>
        ShellRoot,
        /// <summary>ファイルシステムのフォルダ（ドライブ・共有の根を含む）。</summary>
        Folder,
        /// <summary>書庫ファイル（ディスク上、または書庫の中の書庫）。</summary>
        Archive,
        /// <summary>書庫の中のフォルダ。</summary>
        ArchiveFolder,
        /// <summary>ファイルシステムのファイル（書庫でないもの）。</summary>
        File,
        /// <summary>書庫の中のファイル（書庫でないもの）。</summary>
        ArchiveFile,
    }

    /// <summary>子の取り方。</summary>
    [Flags]
    public enum ChildFilter
    {
        /// <summary>入れ物（フォルダ・書庫・シェルの仮想フォルダ）。ツリーはこれだけを使う。</summary>
        Containers = 1,
        /// <summary>入れ物でないファイル。一覧で使う。</summary>
        Files = 2,
        /// <summary>隠し属性の項目も含める。</summary>
        Hidden = 4,
        /// <summary>入れ物とファイル。</summary>
        All = Containers | Files,
    }

    /// <summary>
    /// 項目のサイズ・日時・属性。列挙のときにいっしょに取れる値（.NET の列挙・書庫の目録）を入れる。
    /// </summary>
    /// <param name="Size">バイト数。フォルダは -1</param>
    /// <param name="Modified">更新日時（ローカル時刻）。分からなければ null</param>
    /// <param name="Created">作成日時（ローカル時刻）。分からなければ null</param>
    /// <param name="Attributes">ファイルの属性。シェルの仮想フォルダは 0</param>
    public readonly record struct ItemInfo(long Size, DateTime? Modified, DateTime? Created, FileAttributes Attributes)
    {
        /// <summary>値の無い項目（シェルの仮想フォルダなど）。</summary>
        public static readonly ItemInfo None = new ItemInfo(-1, null, null, 0);
    }
}
