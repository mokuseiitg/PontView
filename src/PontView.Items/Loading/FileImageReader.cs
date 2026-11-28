using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PontView.Archive;

namespace PontView.Items
{
    /// <summary>
    /// ふつうのファイルの出どころ（T21）。File.ReadAllBytes で読み切って閉じる（B15。今までの PictureLoader と同じ）。
    /// 読めないとき（無い・権限）は、その例外をそのまま返す。
    /// </summary>
    public sealed class FileImageReader : IImageReader
    {
        public bool CanRead(ImageSource source) => source.Entry == null;

        public ImageKey KeyOf(ImageSource source) => ImageKey.ForFile(source.Path);

        public Task<byte[]> ReadAsync(ImageSource source, IProgress<ReadProgress> progress, CancellationToken token)
        {
            return Task.Run(() => token.IsCancellationRequested ? null : File.ReadAllBytes(source.Path));
        }
    }
}
