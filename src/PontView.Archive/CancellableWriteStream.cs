using System;
using System.IO;
using System.Threading;

namespace PontView.Archive
{
    /// <summary>
    /// 書き込みのたびに取り消しを見るメモリのストリーム（F65）。取り消されたら書き込みで例外を投げ、7z.dll に展開を止めさせる。
    /// 7z.dll は例外を SevenZipException に包んで返すので、呼ぶ側は token を見て取り消しかどうかを決める。
    /// ソリッドの書庫では、目的のファイルより前の分を展開する間は書き込みが来ないので、その間は止まらない（0 段目の確かめ）。
    /// </summary>
    internal sealed class CancellableWriteStream : MemoryStream
    {
        private readonly CancellationToken _token;

        public CancellableWriteStream(int capacity, CancellationToken token)
            : base(capacity)
        {
            _token = token;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _token.ThrowIfCancellationRequested();
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _token.ThrowIfCancellationRequested();
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            _token.ThrowIfCancellationRequested();
            base.WriteByte(value);
        }
    }
}
