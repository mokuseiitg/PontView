using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>プレースホルダ 1 種の説明（登録画面の凡例）。</summary>
    public class PlaceholderInfo
    {
        public string Name;
        public string Meaning;
        public PlaceholderInfo(string name, string meaning) { Name = name; Meaning = meaning; }
    }

    /// <summary>
    /// 外部アプリの起動（F31）。パラメータの文字列を、空白（二重引用符の外）で引数に分け、各引数の中のプレースホルダを
    /// 置き換えて、引数の配列（ProcessStartInfo.ArgumentList）で渡す。値の中の空白・引用符は、そのまま 1 つの引数になる。
    /// </summary>
    public static class ExternalAppLauncher
    {
        /// <summary>使えるプレースホルダ（凡例の順）。</summary>
        public static readonly PlaceholderInfo[] Placeholders =
        {
            new PlaceholderInfo("path", "フルパス"),
            new PlaceholderInfo("dir", "親フォルダのパス"),
            new PlaceholderInfo("name", "ファイル名（拡張子つき）"),
            new PlaceholderInfo("base", "ファイル名（拡張子なし）"),
            new PlaceholderInfo("ext", "拡張子（. なし）"),
            new PlaceholderInfo("dirname", "親フォルダの名前だけ"),
            new PlaceholderInfo("drive", "ドライブ（C: など）"),
            new PlaceholderInfo("paths", "複数選択のとき、すべてのフルパス（引数が複数になる）"),
            new PlaceholderInfo("app", "PontView 自身の実行ファイルのパス"),
        };

        // {{ と }} は波かっこそのもの。{名前} がプレースホルダ
        private static readonly Regex TokenPattern = new Regex(@"\{\{|\}\}|\{([A-Za-z]+)\}", RegexOptions.Compiled);

        /// <summary>
        /// パラメータの文字列を、二重引用符の外の空白で引数に分ける（引用符は取り除く）。
        /// 空の引用符（""）は、空の引数になる。
        /// </summary>
        public static List<string> SplitArguments(string text)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            bool inQuote = false;
            bool hasToken = false;   // 空の引用符だけの引数も、引数として数える
            foreach (char c in text ?? "")
            {
                if (c == '"')
                {
                    inQuote = !inQuote;
                    hasToken = true;
                }
                else if (!inQuote && char.IsWhiteSpace(c))
                {
                    if (hasToken)
                    {
                        result.Add(current.ToString());
                        current.Clear();
                        hasToken = false;
                    }
                }
                else
                {
                    current.Append(c);
                    hasToken = true;
                }
            }
            if (hasToken)
            {
                result.Add(current.ToString());
            }
            return result;
        }

        /// <summary>不明なプレースホルダの名前を返す。無ければ null。</summary>
        public static string FindUnknownPlaceholder(string text)
        {
            foreach (Match m in TokenPattern.Matches(text ?? ""))
            {
                if (m.Groups[1].Success && !IsKnown(m.Groups[1].Value))
                {
                    return m.Groups[1].Value;
                }
            }
            return null;
        }

        private static bool IsKnown(string name)
        {
            foreach (PlaceholderInfo p in Placeholders)
            {
                if (p.Name == name) return true;
            }
            return false;
        }

        /// <summary>
        /// 起動するときの引数の配列を作る。paths の最初のファイルが、{path} などの対象。
        /// </summary>
        /// <exception cref="FormatException">不明なプレースホルダがあるとき</exception>
        public static List<string> BuildArguments(string template, bool autoAppendPath, IReadOnlyList<string> paths)
        {
            template = template ?? "";
            string unknown = FindUnknownPlaceholder(template);
            if (unknown != null)
            {
                throw new FormatException($"不明なプレースホルダです: {{{unknown}}}");
            }

            List<string> tokens = SplitArguments(template);
            if (!HasPlaceholder(template) && autoAppendPath)
            {
                tokens.Add(paths.Count > 1 ? "{paths}" : "{path}");   // 渡すファイルを、末尾に足す
            }

            var args = new List<string>();
            foreach (string token in tokens)
            {
                if (token == "{paths}")
                {
                    args.AddRange(paths);   // 引数が複数になる
                    continue;
                }
                args.Add(Expand(token, paths));
            }
            return args;
        }

        private static bool HasPlaceholder(string text)
        {
            foreach (Match m in TokenPattern.Matches(text))
            {
                if (m.Groups[1].Success) return true;
            }
            return false;
        }

        /// <summary>1 つの引数の中のプレースホルダを置き換える。{paths} が他の文字と一緒のときは、空白で連結する。</summary>
        private static string Expand(string token, IReadOnlyList<string> paths)
        {
            string first = paths.Count > 0 ? paths[0] : "";
            return TokenPattern.Replace(token, m =>
            {
                if (!m.Groups[1].Success)
                {
                    return m.Value == "{{" ? "{" : "}";
                }
                switch (m.Groups[1].Value)
                {
                    case "path": return first;
                    case "dir": return Path.GetDirectoryName(first) ?? "";
                    case "name": return Path.GetFileName(first);
                    case "base": return Path.GetFileNameWithoutExtension(first);
                    case "ext": return Path.GetExtension(first).TrimStart('.');
                    case "dirname": return DirName(first);
                    case "drive": return (Path.GetPathRoot(first) ?? "").TrimEnd('\\');
                    case "paths": return string.Join(" ", paths);
                    case "app": return Application.ExecutablePath;
                    default: return m.Value;
                }
            });
        }

        private static string DirName(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) return "";
            string name = Path.GetFileName(dir);
            return name.Length > 0 ? name : dir.TrimEnd('\\');   // ルート直下は、ドライブ
        }

        /// <summary>
        /// 登録内容の誤りを調べる。誤りがあればその説明、無ければ null。
        /// </summary>
        public static string Validate(ExternalApp app)
        {
            if (string.IsNullOrWhiteSpace(app.Name))
            {
                return "名前を入力してください。";
            }
            if (string.IsNullOrWhiteSpace(app.Executable))
            {
                return "実行ファイルを入力してください。";
            }
            string unknown = FindUnknownPlaceholder(app.Arguments);
            if (unknown != null)
            {
                return $"パラメータに、不明なプレースホルダがあります: {{{unknown}}}";
            }
            string exe = Environment.ExpandEnvironmentVariables(app.Executable.Trim().Trim('"'));
            bool hasDir = exe.IndexOf('\\') >= 0 || exe.IndexOf('/') >= 0;
            if (hasDir && !File.Exists(exe))
            {
                return $"実行ファイルが見つかりません: {exe}";
            }
            return null;
        }

        /// <summary>
        /// アプリを起動する。複数のファイルは、登録の設定に従って、1 件ずつ、またはまとめて起動する。
        /// </summary>
        /// <exception cref="Exception">起動できなかったとき（呼び出し側が、ステータスバーなどで利用者に知らせる）</exception>
        public static void Launch(ExternalApp app, IReadOnlyList<string> paths)
        {
            if (paths.Count == 0)
            {
                return;
            }
            if (app.MultiMode == MultiSelectMode.Batch || paths.Count == 1)
            {
                Start(app, paths);
                return;
            }
            foreach (string path in paths)
            {
                Start(app, new[] { path });
            }
        }

        private static void Start(ExternalApp app, IReadOnlyList<string> paths)
        {
            var info = new ProcessStartInfo
            {
                FileName = Environment.ExpandEnvironmentVariables(app.Executable.Trim().Trim('"')),
                UseShellExecute = false
            };
            foreach (string arg in BuildArguments(app.Arguments, app.AutoAppendPath, paths))
            {
                info.ArgumentList.Add(arg);
            }
            string work = Environment.ExpandEnvironmentVariables(app.WorkingDirectory ?? "").Trim();
            if (work.Length == 0)
            {
                work = Path.GetDirectoryName(paths[0]) ?? "";
            }
            if (Directory.Exists(work))
            {
                info.WorkingDirectory = work;
            }
            Process.Start(info)?.Dispose();
        }
    }
}
