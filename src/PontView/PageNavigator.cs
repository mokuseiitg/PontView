using System;

namespace PontView
{
    /// <summary>
    /// ページ送りの計算だけを行う。表示対象の件数と今の位置から、移動先の位置を返す。
    /// 画面や一覧には依存しない。ループが OFF のとき、端では移動しない（-1 を返す）。
    /// </summary>
    public sealed class PageNavigator
    {
        /// <summary>端まで来たとき、反対の端へ戻るか。</summary>
        public bool Loop { get; set; }

        /// <summary>
        /// 次の画像の位置を返す。移動しないときは -1。
        /// 今の位置が一覧に無い（-1）ときは先頭から始める。
        /// </summary>
        public int Next(int count, int current)
        {
            if (count <= 0)
            {
                return -1;
            }
            if (current < 0)
            {
                return 0;
            }
            if (count == 1)
            {
                return -1;
            }
            if (current + 1 < count)
            {
                return current + 1;
            }
            return Loop ? 0 : -1;
        }

        /// <summary>
        /// 前の画像の位置を返す。移動しないときは -1。
        /// 今の位置が一覧に無い（-1）ときは最後から始める。
        /// </summary>
        public int Prev(int count, int current)
        {
            if (count <= 0)
            {
                return -1;
            }
            if (current < 0)
            {
                return count - 1;
            }
            if (count == 1)
            {
                return -1;
            }
            if (current > 0)
            {
                return current - 1;
            }
            return Loop ? count - 1 : -1;
        }

        /// <summary>先頭の位置を返す。今がすでに先頭なら -1。</summary>
        public int First(int count, int current)
        {
            return (count <= 0 || current == 0) ? -1 : 0;
        }

        /// <summary>最後の位置を返す。今がすでに最後なら -1。</summary>
        public int Last(int count, int current)
        {
            return (count <= 0 || current == count - 1) ? -1 : count - 1;
        }
    }
}
