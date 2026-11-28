using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// 「ネットワーク」の列挙（コンピュータの探索）を受け持つ（T20）。探索はプロセスごとの 1 回目に約 30 秒かかり、
    /// 途中で止められないので、その都度作る専用の STA スレッドで行い、ネットワーク用の作業スレッドをふさがない。
    /// 途中で来た頼みは同じ列挙に相乗りさせ（同時に 2 回列挙すると、それぞれ 30 秒かかるため）、届いた項目を順に知らせる。
    /// </summary>
    internal sealed class NetworkDiscovery
    {
        private readonly object _lock = new object();
        private Run _current;   // 走っている列挙。終わったら null
        private bool _closed;

        /// <summary>
        /// 「ネットワーク」の子を読む。走っている列挙があれば相乗りし、それまでに届いた分をすぐ partial に知らせる。
        /// 取り消したら、この頼みだけを抜ける（列挙は最後まで走り、結果はシェルの覚えに残る）。
        /// </summary>
        public Task<IReadOnlyList<ViewItem>> EnumerateAsync(ShellRootItem root, ChildFilter filter,
            IProgress<IReadOnlyList<ViewItem>> partial, CancellationToken token)
        {
            if (token.IsCancellationRequested)
            {
                return Task.FromCanceled<IReadOnlyList<ViewItem>>(token);
            }
            var request = new Request(filter, partial, token);
            Run start = null;
            lock (_lock)
            {
                if (_closed)
                {
                    return Task.FromException<IReadOnlyList<ViewItem>>(new ObjectDisposedException(nameof(NetworkDiscovery)));
                }
                if (_current == null)
                {
                    _current = new Run(root);
                    start = _current;
                }
                _current.Requests.Add(request);
                // 届いた分を知らせる。ロックの中で行い、列挙のスレッドが知らせる新しい分より前に届くようにする（Report は投げるだけで待たない）
                if (_current.Found.Count > 0)
                {
                    request.Report(_current.Found.ToArray());
                }
            }
            request.Attach(this);
            if (start != null)
            {
                StartThread(start);
            }
            return request.Task;
        }

        /// <summary>新しい頼みを受け付けないようにする（アプリの終わり）。走っているスレッドは背景のスレッドなので待たない。</summary>
        public void Close()
        {
            lock (_lock)
            {
                _closed = true;
            }
        }

        /// <summary>取り消された頼みを外す。</summary>
        private void Remove(Request request)
        {
            lock (_lock)
            {
                _current?.Requests.Remove(request);
            }
        }

        private void StartThread(Run run)
        {
            var thread = new Thread(() => Execute(run)) { IsBackground = true, Name = "NetworkDiscovery" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        /// <summary>専用のスレッドで列挙し、届くたびに頼んだ全員へ知らせる。条件はフォルダだけ（一覧とツリーで 1 回を共有するため）。</summary>
        private void Execute(Run run)
        {
            var sw = Stopwatch.StartNew();
            long first = -1;
            try
            {
                IReadOnlyList<ViewItem> all = ShellChildren.Enumerate(run.Root, ChildFilter.Containers, true, CancellationToken.None, item =>
                {
                    if (first < 0)
                    {
                        first = sw.ElapsedMilliseconds;
                    }
                    Request[] requests;
                    ViewItem[] snapshot;
                    lock (_lock)
                    {
                        run.Found.Add(item);
                        snapshot = run.Found.ToArray();
                        requests = run.Requests.ToArray();
                    }
                    foreach (Request r in requests)
                    {
                        r.Report(snapshot);
                    }
                });
                // 計測の記録（ログに入れないよう、頭はイシューの ID にする。F52）
                Debug.WriteLine($"[T20] 「ネットワーク」の列挙 {all.Count} 件・最初の子 {first} ms・終わり {sw.ElapsedMilliseconds} ms");
                foreach (Request r in Finish(run))
                {
                    r.Complete(all);
                }
            }
            catch (Exception ex)
            {
                Request[] requests = Finish(run);
                if (requests.Length == 0)
                {
                    Trace.WriteLine($"[NetworkDiscovery] 「ネットワーク」を列挙できない（頼んだ側はもう居ない）: {ex}");
                }
                foreach (Request r in requests)
                {
                    r.Fail(ex);   // 受け取った側（ツリー・一覧）が記録し、利用者に知らせる
                }
            }
        }

        /// <summary>列挙を終えたことにし（次の頼みは新しく列挙する）、残っている頼みを返す。</summary>
        private Request[] Finish(Run run)
        {
            lock (_lock)
            {
                if (ReferenceEquals(_current, run))
                {
                    _current = null;
                }
                Request[] requests = run.Requests.ToArray();
                run.Requests.Clear();
                return requests;
            }
        }

        /// <summary>1 回の列挙。届いた項目と、相乗りしている頼み（_lock で守る）。</summary>
        private sealed class Run
        {
            public Run(ShellRootItem root)
            {
                Root = root;
            }

            public ShellRootItem Root { get; }
            public List<ViewItem> Found { get; } = new List<ViewItem>();
            public List<Request> Requests { get; } = new List<Request>();
        }

        /// <summary>1 つの頼み。頼んだ側の条件で絞って知らせ、結果を Task で返す。</summary>
        private sealed class Request
        {
            private readonly ChildFilter _filter;
            private readonly IProgress<IReadOnlyList<ViewItem>> _partial;
            private readonly CancellationToken _token;
            private readonly TaskCompletionSource<IReadOnlyList<ViewItem>> _tcs =
                new TaskCompletionSource<IReadOnlyList<ViewItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
            private CancellationTokenRegistration _registration;

            public Request(ChildFilter filter, IProgress<IReadOnlyList<ViewItem>> partial, CancellationToken token)
            {
                _filter = filter;
                _partial = partial;
                _token = token;
            }

            public Task<IReadOnlyList<ViewItem>> Task => _tcs.Task;

            /// <summary>取り消しを結ぶ（取り消されたら、列挙の頼みから外して Task を取り消す）。</summary>
            public void Attach(NetworkDiscovery owner)
            {
                _registration = _token.Register(() =>
                {
                    owner.Remove(this);
                    _tcs.TrySetCanceled(_token);
                });
            }

            public void Report(IReadOnlyList<ViewItem> items)
            {
                if (_partial != null && !_token.IsCancellationRequested)
                {
                    _partial.Report(Filter(items));
                }
            }

            public void Complete(IReadOnlyList<ViewItem> items)
            {
                _registration.Dispose();
                _tcs.TrySetResult(Filter(items));
            }

            public void Fail(Exception ex)
            {
                _registration.Dispose();
                _tcs.TrySetException(ex);
            }

            /// <summary>頼んだ側の条件（入れ物・ファイル）で絞る。「ネットワーク」の子はふつう全部が入れ物。</summary>
            private IReadOnlyList<ViewItem> Filter(IReadOnlyList<ViewItem> items)
            {
                bool wantContainers = (_filter & ChildFilter.Containers) != 0;
                bool wantFiles = (_filter & ChildFilter.Files) != 0;
                return items.Where(i => i.IsContainer ? wantContainers : wantFiles).ToList();
            }
        }
    }
}
