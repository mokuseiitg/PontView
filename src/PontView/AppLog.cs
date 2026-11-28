using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace PontView
{
    /// <summary>ログの重さ（F52）。</summary>
    public enum LogLevel
    {
        Error,
        Warn,
        Info
    }

    /// <summary>
    /// 異常の記録（F52）。exe の隣の log\ に、異常と環境の情報を書く。操作の記録は書かない（F9）。
    /// 書く側は待たない（キューに積み、背景のスレッドがまとめて書く）。書けなくなったらログを止めて動き続ける。
    /// </summary>
    public static class AppLog
    {
        private static readonly TimeSpan RepeatWindow = TimeSpan.FromMinutes(1);   // 同じ記録をまとめる間隔
        private const int RepeatKeyLimit = 2000;                                     // まとめるための覚えの上限
        private const int BatchDelayMs = 2000;                                       // 情報・警告をまとめて書くまでの待ち

        private static readonly ConcurrentQueue<string> _queue = new ConcurrentQueue<string>();
        private static readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private static readonly object _writeLock = new object();      // ファイルへの書き出し（背景のスレッドと Flush）
        private static readonly object _repeatLock = new object();
        private static readonly Dictionary<string, RepeatState> _repeats = new Dictionary<string, RepeatState>();
        private static readonly AppLogFiles _files = new AppLogFiles();

        private static volatile bool _enabled = true;    // 始める前の記録はキューに貯め、Start で書くか捨てるかを決める
        private static volatile bool _started;
        private static volatile bool _failed;
        private static List<string> _startLines;          // 次の書き出しで、キューより先に書く行（起動の情報）
        private static bool _checkPrevious;               // 次の書き出しで、前回が正しく終わったかを確かめるか（起動のときだけ）
        private static Thread _writer;

        /// <summary>ログを書けなくなったときに 1 回だけ起きる（背景のスレッドから）。引数は理由。</summary>
        public static event Action<string> Failed;

        /// <summary>ログを書けなくなった理由。書けているあいだは null。</summary>
        public static string FailureMessage { get; private set; }

        /// <summary>ログのフォルダ（exe の隣の log）。</summary>
        public static string Directory => _files.Directory;

        /// <summary>ログを書いているか（設定で ON、かつ書けなくなっていない）。</summary>
        public static bool IsWriting => _enabled && _started && !_failed;

        private sealed class RepeatState
        {
            public DateTime LastWritten;
            public int Skipped;
        }

        /// <summary>
        /// ログを始める（設定を読んだあと、画面を作る前に 1 回呼ぶ）。OFF なら、それまでに貯めた記録を捨てる。
        /// ON なら、古いログを消し、前回が正しく終わったかを確かめ、環境の情報を書く（ここから背景で）。
        /// </summary>
        public static void Start(bool enabled)
        {
            _enabled = enabled;
            if (!enabled)
            {
                ClearQueue();
                return;
            }
            BeginWriting(AppLogEnvironment.Describe("起動"), checkPrevious: true);
        }

        /// <summary>設定画面から ON/OFF を変える。OFF にするときは、止めたことを書いてから止める。</summary>
        public static void SetEnabled(bool enabled)
        {
            if (enabled == _enabled)
            {
                return;
            }
            if (enabled)
            {
                _enabled = true;
                BeginWriting(AppLogEnvironment.Describe("ログを始めた（設定）"), checkPrevious: false);
                return;
            }
            Write(LogLevel.Info, "アプリ", AppLogFiles.StoppedMark);
            Flush();
            _enabled = false;
            ClearQueue();
        }

        /// <summary>ログに書くパスの扱い（T23。設定の LogPathMode）。変えたあとに書く行から効く。</summary>
        internal static LogPathStyle PathStyle { get; set; }

        public static void Error(string where, string message, Exception ex = null) => Write(LogLevel.Error, where, message, ex);

        public static void Warn(string where, string message, Exception ex = null) => Write(LogLevel.Warn, where, message, ex);

        public static void Info(string where, string message) => Write(LogLevel.Info, where, message);

        /// <summary>
        /// 1 件の記録を積む。where は場所（クラス名など。null なら書かない）。同じ場所・同じ文は 1 分に 1 回までにまとめる。
        /// デバッガの出力にも同じ文を出す（今までの Debug.WriteLine の代わり）。
        /// </summary>
        public static void Write(LogLevel level, string where, string message, Exception ex = null)
        {
            string body = string.IsNullOrEmpty(where) ? message : $"{where}: {message}";
            Debug.WriteLine(ex == null ? body : $"{body} / {ex}");
            if (!_enabled || _failed)
            {
                return;
            }
            int skipped;
            if (!PassRepeat(body, out skipped))
            {
                return;
            }
            var line = new StringBuilder();
            line.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(" [").Append(LevelName(level)).Append("] [スレッド ").Append(Environment.CurrentManagedThreadId).Append("] ")
                .Append(body);
            if (skipped > 0)
            {
                line.Append($"（この 1 分に同じ記録を {skipped} 回省いた）");
            }
            if (ex != null)
            {
                AppendException(line, ex);
            }
            _queue.Enqueue(LogPathMask.Apply(line.ToString(), PathStyle));   // パスは設定に従って置き換える（T23）
            if (level == LogLevel.Error)
            {
                _signal.Set();   // エラーはすぐ書き出す（待たずに背景へ頼む）
            }
        }

        /// <summary>
        /// 積んだ記録を、呼んだスレッドで今すぐ書き出す。終了と、捕まえていない例外のときに使う（落ちる前に残す）。
        /// </summary>
        public static void Flush()
        {
            if (!_enabled)
            {
                return;
            }
            WriteOut();
        }

        /// <summary>終了を書いて書き出す（Application.Run から戻ったあとに呼ぶ）。次の起動で、正しく終わったと分かる。</summary>
        public static void Shutdown()
        {
            if (!_enabled)
            {
                return;
            }
            Write(LogLevel.Info, "アプリ", AppLogFiles.ExitMark);
            Flush();
        }

        /// <summary>ログのファイルをすべて消す（設定の「ログを削除」）。消せなかったときは理由を返す（消せたら null）。</summary>
        public static string DeleteAll()
        {
            lock (_writeLock)
            {
                return _files.DeleteAll();
            }
        }

        /// <summary>ログのファイルの数と合計の大きさ（設定画面の表示用）。</summary>
        public static string DescribeFiles()
        {
            return _files.Describe();
        }

        private static void BeginWriting(List<string> startLines, bool checkPrevious)
        {
            lock (_writeLock)
            {
                _startLines = startLines;
                _checkPrevious = checkPrevious;
                _failed = false;   // 設定で入れ直したときは、もう一度書いてみる
                FailureMessage = null;
            }
            _started = true;
            if (_writer == null)
            {
                _writer = new Thread(WriterLoop) { IsBackground = true, Name = "AppLog", Priority = ThreadPriority.BelowNormal };
                _writer.Start();
            }
            _signal.Set();
        }

        /// <summary>背景のスレッド。合図（エラー・始め）か、少し待つごとに、貯まった記録を書き出す。</summary>
        private static void WriterLoop()
        {
            while (true)
            {
                _signal.WaitOne(BatchDelayMs);
                if (_enabled && _started && !_failed)
                {
                    WriteOut();
                }
            }
        }

        /// <summary>起動の情報とキューの中身を、まとめて 1 回で書き出す。書けなければログを止める。</summary>
        private static void WriteOut()
        {
            lock (_writeLock)
            {
                if (_failed)
                {
                    return;
                }
                var lines = new List<string>();
                if (_startLines != null)
                {
                    // 起動の情報のすぐあとに、前回の終わり方を書く（古いログの片づけもここで）
                    lines.AddRange(_startLines);
                    _startLines = null;
                    string previous = _files.Prepare(_checkPrevious);
                    _checkPrevious = false;
                    if (previous != null)
                    {
                        lines.Add(previous);
                    }
                }
                while (_queue.TryDequeue(out string line))
                {
                    lines.Add(line);
                }
                if (lines.Count == 0)
                {
                    return;
                }
                string reason = _files.Append(lines);
                if (reason != null)
                {
                    Fail(reason);
                }
            }
        }

        /// <summary>書けなくなった。以後は書かずに動き続け、1 回だけ知らせる。</summary>
        private static void Fail(string reason)
        {
            _failed = true;
            FailureMessage = $"ログを書けないため、ログを止めました: {reason}";
            Debug.WriteLine(FailureMessage);
            ClearQueue();
            try
            {
                Failed?.Invoke(FailureMessage);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ログを止めたことを知らせられません: {ex}");   // 知らせる先が無くなっていても、ログのせいで落とさない
            }
        }

        private static void ClearQueue()
        {
            while (_queue.TryDequeue(out _))
            {
            }
        }

        /// <summary>同じ記録が 1 分以内に書かれていたら false（省いた数を数える）。書くなら、省いた数を返して数え直す。</summary>
        private static bool PassRepeat(string key, out int skipped)
        {
            skipped = 0;
            DateTime now = DateTime.UtcNow;
            lock (_repeatLock)
            {
                if (_repeats.TryGetValue(key, out RepeatState state))
                {
                    if (now - state.LastWritten < RepeatWindow)
                    {
                        state.Skipped++;
                        return false;
                    }
                    skipped = state.Skipped;
                    state.Skipped = 0;
                    state.LastWritten = now;
                    return true;
                }
                if (_repeats.Count >= RepeatKeyLimit)
                {
                    _repeats.Clear();   // 覚えが増えすぎたら忘れる（まとめが効かないだけで、記録は残る）
                }
                _repeats[key] = new RepeatState { LastWritten = now };
                return true;
            }
        }

        /// <summary>例外の種類・文・呼び出しの経路を、内側の例外もたどって続く行に書く。</summary>
        private static void AppendException(StringBuilder line, Exception ex)
        {
            var pending = new List<KeyValuePair<Exception, int>> { new KeyValuePair<Exception, int>(ex, 0) };
            for (int i = 0; i < pending.Count && i < 20; i++)   // 20 個まで（輪になった内側の例外でも止まる）
            {
                Exception current = pending[i].Key;
                string indent = new string(' ', 2 + pending[i].Value * 2);
                line.Append("\r\n").Append(indent).Append(i == 0 ? "例外: " : "内側の例外: ")
                    .Append(current.GetType().FullName).Append(": ").Append(current.Message);
                if (current.StackTrace != null)
                {
                    foreach (string frame in current.StackTrace.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        line.Append("\r\n").Append(indent).Append("  ").Append(frame.Trim());
                    }
                }
                IEnumerable<Exception> inners = current is AggregateException aggregate
                    ? aggregate.InnerExceptions
                    : (current.InnerException != null ? new[] { current.InnerException } : Array.Empty<Exception>());
                foreach (Exception inner in inners)
                {
                    pending.Add(new KeyValuePair<Exception, int>(inner, pending[i].Value + 1));
                }
            }
        }

        private static string LevelName(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Error: return "エラー";
                case LogLevel.Warn: return "警告";
                default: return "情報";
            }
        }
    }
}
