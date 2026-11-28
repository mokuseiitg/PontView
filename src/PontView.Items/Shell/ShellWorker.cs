using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// シェル（COM）の呼び出しを行う背景の STA スレッド 1 本と、仕事の待ち行列（T16）。
    /// 仕事は順に 1 つずつ行い、結果を Task で返す。UI スレッドでシェルを待たないために使う。
    /// 取り消された仕事は、始まる前なら行わない。始まった仕事の取り消しは、仕事の中で token を見る。
    /// </summary>
    public sealed class ShellWorker : IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        private readonly Thread _thread;

        public ShellWorker(string name)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = name };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        /// <summary>仕事を待ち行列に入れ、結果を待つ Task を返す。</summary>
        public Task<T> RunAsync<T>(Func<CancellationToken, T> work, CancellationToken token)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (token.IsCancellationRequested)
            {
                tcs.SetCanceled(token);
                return tcs.Task;
            }
            _queue.Add(() =>
            {
                if (token.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(token);
                    return;
                }
                try
                {
                    tcs.TrySetResult(work(token));
                }
                catch (OperationCanceledException)
                {
                    tcs.TrySetCanceled(token);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);   // 受け取った側がログに残し、利用者に知らせる
                }
            });
            return tcs.Task;
        }

        /// <summary>待ち行列の仕事を順に行う。</summary>
        private void Run()
        {
            foreach (Action work in _queue.GetConsumingEnumerable())
            {
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    // RunAsync の中で捕まえているので、ここに来るのは想定外。スレッドを止めないよう記録だけする
                    Debug.WriteLine($"[ShellWorker] 想定外の例外: {ex}");
                }
            }
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
        }
    }
}
