using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// 画像のバイト列のキャッシュ（T21）。メモリ（MemoryByteCache）と、将来のディスク（一時ファイル。案 B）で同じ形にする。
    /// 上限を超えたら、守っている印（Protect）の無いものを、使われていない順に捨てる。スレッドセーフ。
    /// </summary>
    public interface IByteCache
    {
        /// <summary>キーのバイト列。無ければ null（メモリはすぐ返る）。</summary>
        ValueTask<ImageBytes> TryGetAsync(ImageKey key, CancellationToken token);

        /// <summary>入れる。1 つで上限の 1/4 を超えるものは入れない（D4）。入れたら true。</summary>
        ValueTask<bool> PutAsync(ImageBytes bytes, CancellationToken token);

        /// <summary>捨てない印を付け直す（今表示している画像。D5）。前の印は外す。</summary>
        void Protect(IReadOnlyCollection<ImageKey> keys);

        /// <summary>場所（フォルダか書庫ファイル）の中のものを捨てる（外での変更。D6）。</summary>
        void RemoveUnder(string location);

        /// <summary>すべて捨てる。</summary>
        void Clear();

        /// <summary>上限（バイト）。下げたら、すぐ古い順に捨てる（D3）。</summary>
        long Budget { get; set; }

        /// <summary>今使っている量（バイト）。</summary>
        long Used { get; }

        /// <summary>入っている数。</summary>
        int Count { get; }
    }
}
