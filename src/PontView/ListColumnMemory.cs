using System.Collections.Generic;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ListView の列の幅と並び（左からの順）を、設定の数の並びと行き来させる（F87）。
    /// 幅は列の番号の順、並びは列の番号ごとの DisplayIndex。数が合わない・値が壊れているものは使わない。
    /// </summary>
    internal static class ListColumnMemory
    {
        /// <summary>記憶した幅の下限・上限（これを外れる値は壊れた設定とみなす）。</summary>
        public const int WidthMin = 20;
        public const int WidthMax = 3000;

        /// <summary>今の列の幅（列の番号の順）。</summary>
        public static List<int> Widths(ListView view)
        {
            var widths = new List<int>(view.Columns.Count);
            foreach (ColumnHeader column in view.Columns)
            {
                widths.Add(column.Width);
            }
            return widths;
        }

        /// <summary>今の列の並び（列の番号ごとの DisplayIndex）。</summary>
        public static List<int> Order(ListView view)
        {
            var order = new List<int>(view.Columns.Count);
            foreach (ColumnHeader column in view.Columns)
            {
                order.Add(column.DisplayIndex);
            }
            return order;
        }

        /// <summary>幅の並びが列の数と合い、どの値も範囲の中か。</summary>
        public static bool IsValidWidths(IList<int> widths, int count)
        {
            if (widths == null || widths.Count != count)
            {
                return false;
            }
            foreach (int width in widths)
            {
                if (width < WidthMin || width > WidthMax)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>並びが列の数と合い、0〜count-1 を 1 回ずつ含むか。</summary>
        public static bool IsValidOrder(IList<int> order, int count)
        {
            if (order == null || order.Count != count)
            {
                return false;
            }
            var seen = new bool[count];
            foreach (int index in order)
            {
                if (index < 0 || index >= count || seen[index])
                {
                    return false;
                }
                seen[index] = true;
            }
            return true;
        }

        /// <summary>幅を当てる（呼ぶ側で IsValidWidths を確かめておく）。</summary>
        public static void ApplyWidths(ListView view, IList<int> widths)
        {
            for (int i = 0; i < widths.Count; i++)
            {
                view.Columns[i].Width = widths[i];
            }
        }

        /// <summary>
        /// 並びを当てる（呼ぶ側で IsValidOrder を確かめておく）。左の位置から順に置くと、ほかの列のずれが後で直り、そのとおりに並ぶ。
        /// </summary>
        public static void ApplyOrder(ListView view, IList<int> order)
        {
            for (int position = 0; position < order.Count; position++)
            {
                int column = order.IndexOf(position);
                view.Columns[column].DisplayIndex = position;
            }
        }
    }
}
