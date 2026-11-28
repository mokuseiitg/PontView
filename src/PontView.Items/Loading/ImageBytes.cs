namespace PontView.Items
{
    /// <summary>
    /// 読み込んだ画像のバイト列（圧縮されたままのファイルの中身。T21）。キャッシュと表示で同じ配列を共有するので、
    /// 受け取った側は中身を書き換えない。
    /// </summary>
    public sealed class ImageBytes
    {
        public ImageBytes(ImageKey key, byte[] data)
        {
            Key = key;
            Data = data;
        }

        public ImageKey Key { get; }

        /// <summary>ファイルの中身（読むだけ）。</summary>
        public byte[] Data { get; }

        public long Length => Data.LongLength;
    }
}
