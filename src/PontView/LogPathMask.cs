using System.Text.RegularExpressions;

namespace PontView
{
    /// <summary>ログに書くパスの扱い（T23）。設定 LogPathMode の値と同じ並び。</summary>
    internal enum LogPathStyle
    {
        AsIs = 0,       // そのまま（既定）
        NameOnly = 1,   // 名前だけ（フォルダの部分を「…\」に）
        Hidden = 2      // 伏せる（パスを「<パス>」に）
    }

    /// <summary>
    /// ログの文の中のパスを、設定に従って置き換える（T23）。ドライブ（C:\）か UNC（\\server\）で始まり、
    /// パスに使えない文字・改行・次のパスの頭の手前までをパスとみなす。名前の後ろに続く文も同じ並びに入るが、
    /// 置き換えるのは最後の「\」までなので、文は残る。
    /// </summary>
    internal static class LogPathMask
    {
        // 頭: 長いパスの「\\?\X:\」「\\?\UNC\」、英数字の直後でない「X:\」、「\\」。中身: 改行・パスに使えない文字を除き、次の「X:\」の手前まで
        private static readonly Regex PathPattern = new Regex(
            @"(?:\\\\\?\\(?:UNC\\|[A-Za-z]:\\)|(?<![A-Za-z0-9])[A-Za-z]:\\|\\\\)(?:(?![A-Za-z]:\\)[^\r\n:*?""<>|])*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private const string HiddenMark = "<パス>";
        private const string NameEnds = "（）「」『』、。，";   // 伏せるとき、名前の終わりとみなす文字（ほかに空白）

        /// <summary>text の中のパスを style に従って置き換える。そのまま・パスの無い文は、同じ文字列を返す。</summary>
        public static string Apply(string text, LogPathStyle style)
        {
            if (style == LogPathStyle.AsIs || string.IsNullOrEmpty(text) || text.IndexOf('\\') < 0)
            {
                return text;
            }
            return PathPattern.Replace(text, m => Mask(m.Value, style));
        }

        /// <summary>1 つのパス（と、続く文）を置き換える。名前だけ: 最後の「\」までを「…\」に。伏せる: 名前まで「<パス>」に。</summary>
        private static string Mask(string path, LogPathStyle style)
        {
            string rest = path.Substring(path.LastIndexOf('\\') + 1);   // 最後の名前と、その後ろの文
            if (style == LogPathStyle.NameOnly)
            {
                return "…\\" + rest;
            }
            return HiddenMark + rest.Substring(NameEnd(rest));
        }

        // 拡張子で終わる名前（空白を含んでもよい）。拡張子の後ろが、文の終わり・空白・かっこ・引用符・句読点
        private static readonly Regex NameWithExtension = new Regex(
            @"^[^（）「」『』、。，\r\n]*?\.[A-Za-z0-9]{1,8}(?=$|[\s'""’”（）「」『』、。，,;)\]])",   // 全角のかっこ・句読点はまたがない（続く文まで伏せすぎない）
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// 名前の終わり。拡張子のある名前ならその後ろ（空白を含む名前も伏せる）。無ければ、空白か全角のかっこ・句読点の位置
        /// （拡張子の無いフォルダ名に空白があると、その後ろは残る）。
        /// </summary>
        private static int NameEnd(string rest)
        {
            Match m = NameWithExtension.Match(rest);
            if (m.Success)
            {
                return m.Length;
            }
            for (int i = 0; i < rest.Length; i++)
            {
                if (char.IsWhiteSpace(rest[i]) || NameEnds.IndexOf(rest[i]) >= 0)
                {
                    return i;
                }
            }
            return rest.Length;
        }

        /// <summary>設定の値（0〜2）を扱いに直す。範囲の外は「そのまま」。</summary>
        public static LogPathStyle FromSetting(int value)
        {
            return value == 1 ? LogPathStyle.NameOnly : value == 2 ? LogPathStyle.Hidden : LogPathStyle.AsIs;
        }
    }
}
