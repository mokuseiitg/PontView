using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// ログのファイルの置き場所・名前・上限（F52）。<exe>\log\pontview_yyyyMMdd.log（1 MB を超えたら _2、_3 …）に足していく。
    /// 保つのは 3 日分かつ合計 10 MB まで。ファイルは書くたびに開いて閉じる（開きっぱなしにしない）。AppLog の書き出しの鍵の中で使う。
    /// </summary>
    internal sealed class AppLogFiles
    {
        public const string ExitMark = "終了";
        public const string StoppedMark = "ログを止めた（設定）";

        private const long FileLimit = 1024 * 1024;         // 1 ファイル 1 MB
        private const long TotalLimit = 10 * 1024 * 1024;   // 合計 10 MB
        private const int KeepDays = 3;                     // 今日を含めて 3 日分
        private static readonly Regex NamePattern = new Regex(@"^pontview_(\d{8})(?:_(\d+))?\.log$", RegexOptions.IgnoreCase);
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        private string _currentPath;   // 今書いているファイル（日が変わる・1 MB を超えると替わる）
        private string _currentDate;

        public AppLogFiles()
        {
            Directory = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "log");
        }

        /// <summary>ログのフォルダ（exe の隣の log）。</summary>
        public string Directory { get; }

        /// <summary>
        /// 書き始める前の準備。古いログを片づけ、checkPrevious なら前回が正しく終わったかを確かめて、
        /// 正しく終わっていなければそのことを書く 1 行を返す（ほかは null）。読めなくても書くのは止めない。
        /// </summary>
        public string Prepare(bool checkPrevious)
        {
            try
            {
                string previous = checkPrevious ? FindAbnormalEnd() : null;
                Cleanup();
                return previous;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                System.Diagnostics.Debug.WriteLine($"ログの準備ができません: {ex.Message}");   // 書けないなら、続く Append で分かる
                return null;
            }
        }

        /// <summary>行をまとめて足す。書けなかったら理由を返す（書けたら null）。</summary>
        public string Append(List<string> lines)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                byte[] bytes = Utf8.GetBytes(string.Join("\r\n", lines) + "\r\n");
                string path = ChoosePath(bytes.Length);
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                return ex.Message;   // 文にフォルダのパスが入っている
            }
        }

        /// <summary>ログのファイル（pontview_*.log）をすべて消す。消せなかったときは理由を返す。</summary>
        public string DeleteAll()
        {
            _currentPath = null;
            var failed = new List<string>();
            foreach (LogFileInfo file in ListFiles())
            {
                try
                {
                    file.Info.Delete();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    failed.Add($"{file.Info.Name}（{ex.Message}）");
                }
            }
            return failed.Count == 0 ? null : "消せないファイルがあります: " + string.Join("、", failed);
        }

        /// <summary>ファイルの数と合計の大きさの短い説明。</summary>
        public string Describe()
        {
            List<LogFileInfo> files = ListFiles();
            if (files.Count == 0)
            {
                return $"ログはありません（{Directory}）";
            }
            long total = files.Sum(f => f.Info.Length);
            return $"{files.Count} ファイル・{Math.Max(1, (total + 1023) / 1024):N0} KB（{Directory}）";
        }

        /// <summary>書く先を決める。日が変わったら新しい名前、1 MB を超えるなら次の番号へ。新しいファイルを始めるときに古いものを片づける。</summary>
        private string ChoosePath(int adding)
        {
            string today = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            if (_currentPath == null || _currentDate != today)
            {
                _currentDate = today;
                _currentPath = LastPathOf(today) ?? NameOf(today, 1);
            }
            var info = new FileInfo(_currentPath);
            if (info.Exists && info.Length > 0 && info.Length + adding > FileLimit)
            {
                Match m = NamePattern.Match(info.Name);
                int next = (m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 1) + 1;
                _currentPath = NameOf(today, next);
                Cleanup();
            }
            return _currentPath;
        }

        /// <summary>その日のファイルのうち、番号の最も大きいもの（無ければ null）。</summary>
        private string LastPathOf(string date)
        {
            return ListFiles().Where(f => f.Date == date).OrderBy(f => f.Index).Select(f => f.Info.FullName).LastOrDefault();
        }

        private string NameOf(string date, int index)
        {
            return Path.Combine(Directory, index <= 1 ? $"pontview_{date}.log" : $"pontview_{date}_{index}.log");
        }

        /// <summary>3 日より古いものを消し、合計が 10 MB を超えるなら古いものから消す。今書いているファイルは残す。</summary>
        private void Cleanup()
        {
            string oldest = DateTime.Now.AddDays(-(KeepDays - 1)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            List<LogFileInfo> files = ListFiles().OrderBy(f => f.Date, StringComparer.Ordinal).ThenBy(f => f.Index).ToList();
            long total = files.Sum(f => f.Info.Length);
            foreach (LogFileInfo file in files)
            {
                bool tooOld = string.CompareOrdinal(file.Date, oldest) < 0;
                bool current = string.Equals(file.Info.FullName, _currentPath, StringComparison.OrdinalIgnoreCase);
                if (current || (!tooOld && total <= TotalLimit))
                {
                    continue;
                }
                try
                {
                    long length = file.Info.Length;
                    file.Info.Delete();
                    total -= length;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    System.Diagnostics.Debug.WriteLine($"古いログを消せません: {file.Info.Name} / {ex.Message}");   // 次の機会に消す
                }
            }
        }

        /// <summary>
        /// いちばん新しいログの最後の記録が「終了」（か、設定でログを止めた）でなければ、そのことを書く 1 行を返す。
        /// ログが無い（初めて・消した）ときは null。
        /// </summary>
        private string FindAbnormalEnd()
        {
            LogFileInfo latest = ListFiles().OrderBy(f => f.Date, StringComparer.Ordinal).ThenBy(f => f.Index).LastOrDefault();
            if (latest == null || latest.Info.Length == 0)
            {
                return null;
            }
            string last = ReadLastRecord(latest.Info.FullName);
            if (last == null || last.EndsWith(": " + ExitMark, StringComparison.Ordinal) || last.EndsWith(": " + StoppedMark, StringComparison.Ordinal))
            {
                return null;
            }
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            return $"{stamp} [警告] [スレッド {Environment.CurrentManagedThreadId}] アプリ: 前回は正しく終わらなかった（落ちた・強制終了）。"
                + $"前回のログの最後の記録: {latest.Info.Name} / {last}";
        }

        /// <summary>ファイルの終わりの 8 KB から、最後の記録の先頭の行（字下げしていない行）を読む。</summary>
        private static string ReadLastRecord(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, stream.Length - 8192);
                stream.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[stream.Length - start];
                int read = stream.Read(buffer, 0, buffer.Length);
                string[] lines = Utf8.GetString(buffer, 0, read).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                return lines.LastOrDefault(l => !l.StartsWith(" ", StringComparison.Ordinal));
            }
        }

        private List<LogFileInfo> ListFiles()
        {
            var result = new List<LogFileInfo>();
            var dir = new DirectoryInfo(Directory);
            if (!dir.Exists)
            {
                return result;
            }
            foreach (FileInfo info in dir.EnumerateFiles("pontview_*.log"))
            {
                Match m = NamePattern.Match(info.Name);
                if (m.Success)
                {
                    int index = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
                    result.Add(new LogFileInfo { Info = info, Date = m.Groups[1].Value, Index = index });
                }
            }
            return result;
        }

        private sealed class LogFileInfo
        {
            public FileInfo Info;
            public string Date;    // yyyyMMdd
            public int Index;      // 1, 2, 3 …
        }
    }
}
