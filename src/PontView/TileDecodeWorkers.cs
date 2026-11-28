using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace PontView
{
    /// <summary>
    /// タイル表示のマスを作る仕事（デコードと縮小）を、優先度を下げた専用のスレッドで並べて動かす（T30）。
    /// 本数は「論理プロセッサ数 − 1」（1〜8）。最初に使うときに作り、アプリが終わるまで使い回す。仕事は入れた順に取り出す。
    /// UI・ほかのアプリ・リモートデスクトップの応答を先にするため、.NET のスレッドプールではなく専用のスレッドにする。
    /// </summary>
    internal static class TileDecodeWorkers
    {
        private static readonly BlockingCollection<Action> s_queue = new BlockingCollection<Action>(new ConcurrentQueue<Action>());
        private static int s_started;   // 1 ならスレッドを作り済み

        /// <summary>同時に動かす本数。</summary>
        public static int Count { get; } = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);

        /// <summary>
        /// 仕事を入れ、その結果の Task を返す。始める前に取り消されていれば、動かさずに「取り消し」で終わる。
        /// 仕事の例外は Task に入れて返す（スレッドは止めない）。
        /// </summary>
        public static Task<T> Run<T>(Func<T> work, CancellationToken token)
        {
            EnsureStarted();
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            s_queue.Add(() =>
            {
                if (token.IsCancellationRequested)
                {
                    result.TrySetCanceled(token);
                    return;
                }
                try
                {
                    result.TrySetResult(work());
                }
                catch (Exception ex)
                {
                    result.TrySetException(ex);
                }
            });
            return result.Task;
        }

        /// <summary>スレッドを 1 回だけ作る（背景・BelowNormal・MTA。WIC の工場は MTA で使う）。</summary>
        private static void EnsureStarted()
        {
            if (Interlocked.Exchange(ref s_started, 1) == 1)
            {
                return;
            }
            for (int i = 0; i < Count; i++)
            {
                var thread = new Thread(Loop)
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = $"PontView タイル {i + 1}",
                };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
            }
        }

        private static void Loop()
        {
            foreach (Action action in s_queue.GetConsumingEnumerable())
            {
                action();   // 例外は Run の中で Task に入れるので、ここへは来ない
            }
        }
    }
}
