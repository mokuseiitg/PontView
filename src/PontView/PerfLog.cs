using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 処理時間の記録（T7）。設定で ON のときだけ、出来事を 1 行ずつ &lt;exe&gt;\log\perf_yyyyMMdd.tsv（タブ区切り）へ書く。
    /// ファイル・フォルダの名前は書かず、HMAC-SHA256（鍵はインストールごとの乱数。config\perf.key）の先頭 10 文字の ID にする。
    /// 書き出しは背景のスレッドで 1 秒ごとにまとめて行う（UI のスレッドでファイルを書かない）。7 日分・合計 20 MB まで残す。
    /// </summary>
    internal static class PerfLog
    {
        private const int KeepDays = 7;
        private const long TotalLimit = 20L * 1024 * 1024;
        private const int BatchDelayMs = 1000;
        private const string Header = "時刻\t出来事\tID\t時間ms\t詳細";

        private static readonly ConcurrentQueue<string> _queue = new ConcurrentQueue<string>();
        private static readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private static readonly object _fileLock = new object();
        private static Thread _writer;
        private static volatile bool _enabled;
        private static byte[] _key;
        private static volatile bool _failed;   // 書けなくなった（背景のスレッドが立てて、記録する側が見る）
        private static string _preparedDay;   // 片づけを済ませた日（日が変わったらもう一度）

        /// <summary>記録しているか。測るところは、これが false なら何もしない。</summary>
        public static bool Enabled => _enabled;

        /// <summary>記録のファイルのフォルダ（異常のログと同じ log）。</summary>
        public static string Directory => AppLog.Directory;

        private static string KeyPath => Path.Combine(AppSettings.Instance.SettingFileDirectory, "perf.key");

        /// <summary>起動のときに呼ぶ（設定が ON なら記録を始める）。</summary>
        public static void Start(bool enabled)
        {
            SetEnabled(enabled);
        }

        /// <summary>記録を始める・やめる（設定画面から。すぐ効く）。始めたときは環境の情報を 1 行書く。</summary>
        public static void SetEnabled(bool enabled)
        {
            if (enabled == _enabled)
            {
                return;
            }
            if (!enabled)
            {
                PerfProbe.Sink = null;
                _enabled = false;
                Flush();
                return;
            }
            try
            {
                _key = LoadOrCreateKey();
            }
            catch (Exception ex)
            {
                AppLog.Warn("PerfLog", "処理時間の記録の鍵を作れないので、記録しません", ex);
                return;
            }
            _failed = false;
            _enabled = true;
            PerfProbe.Sink = Record;   // 部品の中の計測（読み込み・目録）もつなぐ
            if (_writer == null)
            {
                _writer = new Thread(WriterLoop) { IsBackground = true, Name = "PerfLog", Priority = ThreadPriority.BelowNormal };
                _writer.Start();
            }
            Record("env", null, 0, PerfEnvironment.Describe());
            _envSettings = PerfEnvironment.Settings();
        }

        private static string _envSettings;   // 前に env の行に書いた設定の部分（T31 の D4）

        /// <summary>
        /// env の行の設定の部分が、前に書いたものと変わっていれば、env の行を reason=changed を付けて書き直す（T31 の D4）。
        /// show・tile の行を書く前に呼ぶ（UI のスレッドから）。記録が OFF なら何もしない。
        /// </summary>
        public static void RecordEnvIfChanged()
        {
            if (!_enabled || _failed)
            {
                return;
            }
            string now = PerfEnvironment.Settings();
            if (now == _envSettings)
            {
                return;
            }
            _envSettings = now;
            Record("env", null, 0, PerfEnvironment.Describe() + ";reason=changed");
        }

        /// <summary>1 行を記録する。path は ID にする（null なら空）。details は「名前=値」を「;」でつないだもの。</summary>
        public static void Record(string eventName, string path, double ms, string details)
        {
            Record(eventName, path, ms, details, DateTime.Now);
        }

        /// <summary>1 行を記録する（時刻を指定する。行を書くのを待った出来事で、終わった時刻を残すため。T31）。</summary>
        public static void Record(string eventName, string path, double ms, string details, DateTime at)
        {
            if (!_enabled || _failed)
            {
                return;   // 書けなくなったあとは貯めない（メモリが増え続けないように）
            }
            string id = string.IsNullOrEmpty(path) ? "" : IdOf(path);
            string time = at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            _queue.Enqueue($"{time}\t{eventName}\t{id}\t{ms.ToString("0.0", CultureInfo.InvariantCulture)}\t{details}");
        }

        /// <summary>パスの ID（HMAC-SHA256 の先頭 10 文字）。大文字・小文字の違いは同じにする（Windows のパス）。</summary>
        public static string IdOf(string path)
        {
            byte[] key = _key;
            if (key == null)
            {
                return "";
            }
            byte[] hash = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
            return Convert.ToHexString(hash, 0, 5).ToLowerInvariant();
        }

        /// <summary>待っている行を書き出す（設定を切るとき・終わるとき）。</summary>
        public static void Flush()
        {
            WriteOut();
        }

        /// <summary>アプリの終わりに呼ぶ。</summary>
        public static void Shutdown()
        {
            Flush();
        }

        /// <summary>記録のファイルと鍵を消す（設定の「記録を削除」）。記録中なら鍵を作り直す（前の記録と ID が結び付かなくなる）。消せなかったら理由。</summary>
        public static string DeleteAll()
        {
            lock (_fileLock)
            {
                var errors = new List<string>();
                foreach (FileInfo file in Files())
                {
                    try
                    {
                        file.Delete();
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        errors.Add($"{file.Name}: {ex.Message}");
                    }
                }
                try
                {
                    File.Delete(KeyPath);
                    _key = _enabled ? LoadOrCreateKey() : null;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException)
                {
                    errors.Add($"perf.key: {ex.Message}");
                }
                _preparedDay = null;
                return errors.Count == 0 ? null : string.Join("\n", errors);
            }
        }

        /// <summary>記録のファイルの数と合計の大きさ（設定画面の表示用）。</summary>
        public static string DescribeFiles()
        {
            List<FileInfo> files = Files();
            return files.Count == 0 ? "記録はありません" : $"{files.Count} 個・{files.Sum(f => f.Length) / 1024.0:#,0} KB";
        }

        private static List<FileInfo> Files()
        {
            try
            {
                var dir = new DirectoryInfo(Directory);
                return dir.Exists ? dir.GetFiles("perf_*.tsv").OrderBy(f => f.Name, StringComparer.Ordinal).ToList() : new List<FileInfo>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new List<FileInfo>();
            }
        }

        /// <summary>鍵（32 バイトの乱数）を読む。無ければ作って保存する。</summary>
        private static byte[] LoadOrCreateKey()
        {
            string path = KeyPath;
            if (File.Exists(path))
            {
                byte[] existing = File.ReadAllBytes(path);
                if (existing.Length == 32)
                {
                    return existing;
                }
            }
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] key = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(path, key);
            return key;
        }

        /// <summary>背景のスレッド。少し待つごとに、貯まった行を書き出す。</summary>
        private static void WriterLoop()
        {
            while (true)
            {
                _signal.WaitOne(BatchDelayMs);
                WriteOut();
            }
        }

        /// <summary>貯まった行を今日のファイルへ足す。日が変わったら古いものを片づける。書けなければ記録を止め、1 度だけ警告する。</summary>
        private static void WriteOut()
        {
            lock (_fileLock)
            {
                if (_failed || _queue.IsEmpty)
                {
                    return;
                }
                var lines = new List<string>();
                while (_queue.TryDequeue(out string line))
                {
                    lines.Add(line);
                }
                try
                {
                    string day = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    System.IO.Directory.CreateDirectory(Directory);
                    if (_preparedDay != day)
                    {
                        CleanUp(day);
                        _preparedDay = day;
                    }
                    string path = Path.Combine(Directory, $"perf_{day}.tsv");
                    bool isNew = !File.Exists(path);
                    using var writer = new StreamWriter(path, true, new UTF8Encoding(isNew));   // 新しいファイルは BOM 付き（表計算ソフトで化けない）
                    if (isNew)
                    {
                        writer.WriteLine(Header);
                    }
                    foreach (string line in lines)
                    {
                        writer.WriteLine(line);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _failed = true;   // 以後は書かない（表示は止めない）
                    AppLog.Warn("PerfLog", "処理時間の記録を書けないので、記録を止めました", ex);
                }
            }
        }

        /// <summary>7 日より古いものを消し、合計が 20 MB を超えるなら古いものから消す（今日のものは残す）。</summary>
        private static void CleanUp(string today)
        {
            string oldest = DateTime.Now.AddDays(-(KeepDays - 1)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            List<FileInfo> files = Files();
            long total = files.Sum(f => f.Length);
            foreach (FileInfo file in files)
            {
                string day = file.Name.Length >= 13 ? file.Name.Substring(5, 8) : "";
                bool old = string.CompareOrdinal(day, oldest) < 0;
                if ((old || total > TotalLimit) && day != today)
                {
                    try
                    {
                        long length = file.Length;
                        file.Delete();
                        total -= length;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        AppLog.Warn("PerfLog", $"古い処理時間の記録を消せません: {file.Name}", ex);
                    }
                }
            }
        }
    }
}
