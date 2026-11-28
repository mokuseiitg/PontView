using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PontView.Items
{
    /// <summary>
    /// エクスプローラと同じ自然順（1, 2, 9, 10, 100）で文字列を比較する。シェルの StrCmpLogicalW を使う。
    /// ツリーと一覧で同じ並びにするため、閲覧項目の層に置く（T16。本体の同名のクラスは段階 3 でこちらに寄せる）。
    /// </summary>
    public sealed class NaturalStringComparer : IComparer<string>
    {
        /// <summary>共有インスタンス（状態を持たない）。</summary>
        public static readonly NaturalStringComparer Instance = new NaturalStringComparer();

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int StrCmpLogicalW(string x, string y);

        /// <summary>2 つの文字列を自然順で比較する。null は空文字として扱う。</summary>
        public int Compare(string x, string y)
        {
            return StrCmpLogicalW(x ?? "", y ?? "");
        }
    }
}
