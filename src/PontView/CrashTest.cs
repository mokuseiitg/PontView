#if DEBUG
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 捕まえていない例外の確かめ（F52 の検証。Debug のビルドだけで、配る版には無い）。
    /// 起動の引数 --f52-crash ui|async|thread|task|trace で、画面を出したあとに例外を起こす。
    /// </summary>
    internal static class CrashTest
    {
        public static void Attach(string[] args, Form form)
        {
            int at = Array.IndexOf(args, "--f52-crash");
            if (at < 0 || at + 1 >= args.Length)
            {
                return;
            }
            string kind = args[at + 1];
            form.Shown += (s, e) => form.BeginInvoke((Action)(() => Raise(kind)));
        }

        private static void Raise(string kind)
        {
            switch (kind)
            {
                case "ui":   // UI のスレッド → Application.ThreadException
                    throw new InvalidOperationException("F52 の確かめ: UI のスレッドの例外");
                case "async":   // async void の中（UI のスレッドに戻ってから投げる） → Application.ThreadException
                    ThrowInAsyncVoid();
                    break;
                case "thread":   // ほかのスレッド → AppDomain.UnhandledException（プロセスは終わる）
                    new Thread(() => throw new InvalidOperationException("F52 の確かめ: ほかのスレッドの例外")) { IsBackground = true }.Start();
                    break;
                case "trace":   // 部品と同じ形の Trace.WriteLine は入り、計測の記録・頭の無い出力は入らない
                    Trace.WriteLine("[CrashTest] F52 の確かめ: 部品の記録の形");
                    Trace.WriteLine("[T13] F52 の確かめ: 計測の記録（入らない）");
                    Trace.WriteLine("F52 の確かめ: 頭の無い記録（入らない）");
                    Debug.WriteLine("[F54] F52 の確かめ: Debug の計測の記録（入らない）");
                    break;
                case "task":   // 待たれなかったタスク → TaskScheduler.UnobservedTaskException（GC のときに起きる）
                    _ = Task.Run(new Action(() => throw new InvalidOperationException("F52 の確かめ: 待たれなかったタスクの例外")));
                    Task.Delay(1000).ContinueWith(_ =>
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                    });
                    break;
            }
        }

        private static async void ThrowInAsyncVoid()
        {
            await Task.Delay(100);
            throw new InvalidOperationException("F52 の確かめ: async void の中の例外");
        }
    }
}
#endif
