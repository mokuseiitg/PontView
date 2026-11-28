using System;
using System.IO;

namespace PontView.Items
{
    /// <summary>
    /// 画像のバイト列のキャッシュのキー（T21 の D2）。場所と、元のファイル（書庫の中なら一番外側の書庫ファイル）の
    /// サイズ・更新日時を含む。元のファイルが変われば別のキーになり、古いものは使われずに上限で消える。
    /// パスは大文字小文字を区別せずに比べる。
    /// </summary>
    public readonly struct ImageKey : IEquatable<ImageKey>
    {
        public ImageKey(string container, string innerPath, int entryIndex, long length, DateTime lastWriteUtc)
        {
            Container = container ?? "";
            InnerPath = innerPath ?? "";
            EntryIndex = entryIndex;
            Length = length;
            LastWriteUtc = lastWriteUtc;
        }

        /// <summary>ファイルなら FullPath。書庫の中なら一番外側の書庫ファイルの FullPath。</summary>
        public string Container { get; }

        /// <summary>書庫の中のパス（書庫の中の書庫は「中の書庫\中のパス」）。ファイルなら ""。</summary>
        public string InnerPath { get; }

        /// <summary>書庫の中の番号（入れ子なら一番内側）。ファイルなら -1。</summary>
        public int EntryIndex { get; }

        /// <summary>Container のサイズ（無ければ -1）。</summary>
        public long Length { get; }

        /// <summary>Container の更新日時（UTC。無ければ DateTime.MinValue）。</summary>
        public DateTime LastWriteUtc { get; }

        /// <summary>ふつうのファイルのキー。ファイルの情報を読むので、背景のスレッドで呼ぶ（ネットワークの場所で待たないように）。</summary>
        public static ImageKey ForFile(string path)
        {
            (long length, DateTime stamp) = Stamp(path);
            return new ImageKey(path, "", -1, length, stamp);
        }

        /// <summary>書庫の中の項目のキー。外側の書庫ファイルの情報を読むので、背景のスレッドで呼ぶ。</summary>
        public static ImageKey ForEntry(ArchiveEntryItem entry)
        {
            string disk = entry.Archive.DiskPath;
            // FullPath は「書庫の FullPath\内部パス」。入れ子でも一番外側の書庫ファイルからの道のりになる
            string inner = entry.FullPath.Length > disk.Length ? entry.FullPath.Substring(disk.Length).TrimStart('\\') : entry.InnerPath;
            (long length, DateTime stamp) = Stamp(disk);
            return new ImageKey(disk, inner, entry.EntryIndex, length, stamp);
        }

        private static (long, DateTime) Stamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc) : (-1L, DateTime.MinValue);
        }

        /// <summary>このキーが、場所 location（フォルダか書庫ファイルのパス）の中のものか。</summary>
        public bool IsUnder(string location)
        {
            if (string.IsNullOrEmpty(location))
            {
                return false;
            }
            string folder = location.TrimEnd('\\');
            return Container.Equals(folder, StringComparison.OrdinalIgnoreCase)
                || (Container.Length > folder.Length && Container[folder.Length] == '\\'
                    && Container.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
        }

        public bool Equals(ImageKey other)
        {
            return EntryIndex == other.EntryIndex && Length == other.Length && LastWriteUtc == other.LastWriteUtc
                && string.Equals(Container, other.Container, StringComparison.OrdinalIgnoreCase)
                && string.Equals(InnerPath, other.InnerPath, StringComparison.OrdinalIgnoreCase);
        }

        public override bool Equals(object obj) => obj is ImageKey other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Container ?? ""),
                StringComparer.OrdinalIgnoreCase.GetHashCode(InnerPath ?? ""), EntryIndex, Length, LastWriteUtc);
        }

        /// <summary>記録用の短い名前（ファイル名か、書庫の中のパス）。</summary>
        public override string ToString()
        {
            return InnerPath.Length > 0 ? $"{Path.GetFileName(Container)}\\{InnerPath}" : Path.GetFileName(Container);
        }
    }
}
