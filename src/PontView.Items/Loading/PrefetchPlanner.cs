using System.Collections.Generic;

namespace PontView.Items
{
    /// <summary>
    /// 先読みの範囲を決める（F59 の D2・D4・D5）。並び（一覧の表示順）の今の位置から、進む向きに ahead 枚・戻る向きに behind 枚を、
    /// 近い順（次 → 前 → 2 枚先 → 2 枚前 …）に並べる。端では止める（ループの先は見ない）。
    /// </summary>
    public static class PrefetchPlanner
    {
        /// <param name="count">並びの数</param>
        /// <param name="current">今の位置（0 から）</param>
        /// <param name="direction">進む向き（+1 は次、-1 は前）</param>
        /// <returns>先読みする位置。近い順</returns>
        public static List<int> Plan(int count, int current, int direction, int ahead, int behind)
        {
            var result = new List<int>();
            if (current < 0 || current >= count)
            {
                return result;
            }
            int step = direction < 0 ? -1 : 1;
            for (int distance = 1; distance <= ahead || distance <= behind; distance++)
            {
                AddIfInside(result, count, current + step * distance, distance <= ahead);
                AddIfInside(result, count, current - step * distance, distance <= behind);
            }
            return result;
        }

        private static void AddIfInside(List<int> result, int count, int index, bool wanted)
        {
            if (wanted && index >= 0 && index < count)
            {
                result.Add(index);
            }
        }
    }
}
