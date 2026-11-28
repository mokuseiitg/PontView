using System;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// 読み込む画像の場所（T21）。ふつうのファイル（パス。検索の結果も。D7）か、書庫の中の項目。
    /// </summary>
    public sealed class ImageSource
    {
        private ImageSource(string path, ArchiveEntryItem entry)
        {
            Path = path;
            Entry = entry;
        }

        /// <summary>ファイルのパス。書庫の中なら項目の FullPath（記録用）。</summary>
        public string Path { get; }

        /// <summary>書庫の中の項目。ファイルなら null。</summary>
        public ArchiveEntryItem Entry { get; }

        public static ImageSource FromFile(string path) => new ImageSource(path, null);

        public static ImageSource FromEntry(ArchiveEntryItem entry) => new ImageSource(entry.FullPath, entry);
    }

    /// <summary>
    /// 画像のバイト列の出どころ（T21。ファイル・書庫の中）。キーを作り、読み切って返す（ファイルを開きっぱなしにしない。B15）。
    /// 取り消されたら null を返す（例外にしない。高速なページ送りで毎回例外が出ないように）。
    /// </summary>
    public interface IImageReader
    {
        bool CanRead(ImageSource source);

        /// <summary>キー。元のファイルの情報を読むので、背景のスレッドで呼ぶ。</summary>
        ImageKey KeyOf(ImageSource source);

        /// <summary>バイト列を読む。progress には展開の割合が届く（書庫。F65）。</summary>
        Task<byte[]> ReadAsync(ImageSource source, IProgress<ReadProgress> progress, CancellationToken token);
    }
}
