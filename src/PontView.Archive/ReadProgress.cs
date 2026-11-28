namespace PontView.Archive
{
    /// <summary>
    /// 取り出し（展開）の進み具合（F65）。Total が 0 なら割合が分からない。
    /// 書庫の取り出しでは、7z.dll の知らせる割合（Done: 0〜100、Total: 100）を入れる。
    /// </summary>
    public readonly record struct ReadProgress(long Done, long Total)
    {
        /// <summary>割合（0〜100）。分からないときは -1。</summary>
        public int Percent
        {
            get { return Total > 0 ? (int)(Done * 100 / Total) : -1; }
        }
    }
}
