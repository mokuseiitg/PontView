using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PontView
{
    /// <summary>
    /// 本棚のテキストの書き出し・読み込み（F39）。形式は 1 行に 1 つのフルパスだけ。文字コードは UTF-8 と Shift_JIS（CP932）。
    /// UI には触らない。取り込みでは存在を確かめず（ネットワークを待たない）、文字の上で登録できない行だけを除く。
    /// </summary>
    public static class ShelfText
    {
        /// <summary>取り込めた行（行番号は 1 から）。</summary>
        public readonly record struct Line(int Number, string Path);

        /// <summary>取り込めなかった行と、その理由。</summary>
        public readonly record struct Rejected(int Number, string Text, string Reason);

        /// <summary>読み込みの結果。</summary>
        public sealed class ReadResult
        {
            public List<Line> Paths { get; } = new List<Line>();
            public List<Rejected> Rejected { get; } = new List<Rejected>();
            public string EncodingName { get; set; } = "";
        }

        // 書けない文字を「?」に変えずに、例外で知らせる Shift_JIS
        private static Encoding StrictShiftJis()
        {
            return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }

        /// <summary>
        /// パスを 1 行ずつ書き出す（改行は CRLF）。UTF-8 は BOM 付き。Shift_JIS で書けない文字を含むパスは書かず、unwritable に入れる。
        /// 書けなければ例外（呼び出し側が知らせる）。書いた件数を返す。
        /// </summary>
        public static int Write(string file, IEnumerable<string> paths, bool shiftJis, out List<string> unwritable)
        {
            unwritable = new List<string>();
            Encoding encoding = shiftJis ? StrictShiftJis() : new UTF8Encoding(true);
            var text = new StringBuilder();
            int count = 0;
            foreach (string path in paths)
            {
                if (shiftJis && !CanEncode(encoding, path))
                {
                    unwritable.Add(path);
                    continue;
                }
                text.Append(path).Append("\r\n");
                count++;
            }
            File.WriteAllText(file, text.ToString(), encoding);
            return count;
        }

        private static bool CanEncode(Encoding encoding, string text)
        {
            try
            {
                encoding.GetByteCount(text);
                return true;
            }
            catch (EncoderFallbackException)
            {
                return false;
            }
        }

        /// <summary>
        /// テキストを読み、登録できる行と、できない行（理由つき）に分ける。同じパスは最初の 1 つだけ。
        /// 読めなければ例外（呼び出し側が知らせる）。
        /// </summary>
        public static ReadResult Read(string file)
        {
            var result = new ReadResult();
            string text = Decode(File.ReadAllBytes(file), out string encodingName);
            result.EncodingName = encodingName;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }
                string path = CleanPath(raw);
                string reason = CheckPath(path);
                if (reason != null)
                {
                    result.Rejected.Add(new Rejected(i + 1, raw.Trim(), reason));
                }
                else if (seen.Add(path))
                {
                    result.Paths.Add(new Line(i + 1, path));
                }
            }
            return result;
        }

        /// <summary>
        /// バイト列を文字列にする。UTF-8 の BOM があれば UTF-8。無ければ UTF-8 として妥当か確かめ、駄目なら Shift_JIS。
        /// </summary>
        public static string Decode(byte[] bytes, out string encodingName)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                encodingName = "UTF-8";
                return new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
            }
            try
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);   // 不正なバイト列なら例外
                encodingName = "UTF-8";
                return text;
            }
            catch (DecoderFallbackException)
            {
                encodingName = "Shift_JIS";
                return Encoding.GetEncoding(932).GetString(bytes);
            }
        }

        /// <summary>前後の空白・全体を囲む引用符（エクスプローラの「パスのコピー」）・末尾の \ を除く。</summary>
        private static string CleanPath(string raw)
        {
            string path = raw.Trim();
            if (path.Length >= 2 && path[0] == '"' && path[path.Length - 1] == '"')
            {
                path = path.Substring(1, path.Length - 2).Trim();
            }
            path = path.TrimEnd('\\');
            return path.Length == 2 && path[1] == ':' ? path + "\\" : path;   // ドライブの直下（D:\）は残す
        }

        /// <summary>
        /// 本棚に登録できないパスなら理由を返す（できるなら null）。ディスクは、ローカルで「有ると分かる通常のファイル」を除くためだけに見る。
        /// 存在しないパスは登録できる（灰色。F32 の #6）。
        /// </summary>
        public static string CheckPath(string path)
        {
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return "パスに使えない文字があります";
            }
            if (!Path.IsPathFullyQualified(path) || (path.StartsWith(@"\\") && path.TrimStart('\\').IndexOf('\\') < 0))
            {
                return "フルパスではありません";
            }
            string root = Path.GetPathRoot(path) ?? "";
            if (string.Equals(path.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return "ドライブ・共有そのものは登録できません";
            }

            // 名前ごとに、使えない文字（< > : " | ? * など。GetInvalidPathChars には含まれない）を確かめる
            string[] parts = path.Substring(root.Length).Split('\\', '/');
            char[] invalidName = Path.GetInvalidFileNameChars();
            if (parts.Any(p => p.IndexOfAny(invalidName) >= 0))
            {
                return "パスに使えない文字があります";
            }

            // 途中に書庫の拡張子の名前があれば、書庫の中のパス（ディスクを読まずに判定する）
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (IsArchiveName(parts[i]))
                {
                    return "書庫の中の項目は登録できません";
                }
            }

            // ローカルで有ると分かる、書庫でないファイル（ネットワークは待たないので確かめない）
            if (!ShelfEntryChecker.IsNetwork(path) && !IsArchiveName(path) && SafeFileExists(path))
            {
                return "フォルダ・書庫ではありません";
            }
            return null;
        }

        private static bool IsArchiveName(string name)
        {
            return AppSettings.Instance.ArchveExtentions.Contains(Path.GetExtension(name).ToLowerInvariant());
        }

        private static bool SafeFileExists(string path)
        {
            try
            {
                return File.Exists(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return false;
            }
        }

        /// <summary>ファイル名に使えない文字を「_」にする（本棚名.txt の既定の名前）。</summary>
        public static string SafeFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
            return safe.Length == 0 ? "本棚" : safe;
        }
    }
}
