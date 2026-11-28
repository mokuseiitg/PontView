using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PontView.Items
{
    /// <summary>
    /// 先読み（F59）。範囲（SetWindow。近い順）の画像のバイト列を、背景で 1 つずつキャッシュへ入れる。
    /// 表示の要求が来たら、今読んでいる 1 つ（書庫ならまとめての 1 回）が終わったところで譲る（D5）。範囲が変わったら、
    /// 範囲の外の仕事はしない（読み終えた分は捨てない。D6）。範囲と表示中の画像は、キャッシュから捨てない印を付ける。
    /// </summary>
    public sealed partial class ImageLoadService
    {
        private readonly object _windowLock = new object();
        private readonly SemaphoreSlim _wake = new SemaphoreSlim(0, int.MaxValue);
        private IReadOnlyList<ImageSource> _window = Array.Empty<ImageSource>();
        private int _windowVersion;
        private long _windowSetAt;
        private TimeSpan _settle;
        private HashSet<ImageKey> _windowKeys = new HashSet<ImageKey>();
        private ImageKey? _shownKey;
        private Task _worker;

        /// <summary>
        /// 先読みの範囲を決め直す（ページ送りのたび。D6）。window は近い順。settle の間、次の SetWindow が来なければ始める
        /// （送りを速く続けている間は始めない。D8）。空なら先読みをやめる。
        /// </summary>
        public void SetWindow(IReadOnlyList<ImageSource> window, TimeSpan settle)
        {
            lock (_windowLock)
            {
                _window = window ?? Array.Empty<ImageSource>();
                _windowVersion++;
                _windowSetAt = Stopwatch.GetTimestamp();
                _settle = settle;
                _windowKeys = new HashSet<ImageKey>();
                _worker ??= Task.Run(PrefetchLoopAsync);
            }
            ApplyProtect();
            if (window != null && window.Count > 0)
            {
                Debug.WriteLine($"[F59] 範囲: {string.Join("・", window.Select(s => System.IO.Path.GetFileName(s.Path)))}（{settle.TotalMilliseconds:0} ms 待つ）");
            }
            _wake.Release();
        }

        /// <summary>
        /// 先読みとして 1 枚のバイト列を得る（デコード済みの持ち物を作るため。表示の要求が先）。取り消されたら null。
        /// ソリッドの書庫の中は先読みしないので、キャッシュに無ければ null（D3）。
        /// </summary>
        public Task<ImageBytes> GetAheadAsync(ImageSource source, CancellationToken token)
        {
            return Task.Run(async () =>
            {
                if (source.Entry != null && await _readers.OfType<ArchiveEntryReader>().First().IsSolidAsync(source.Entry, token).ConfigureAwait(false))
                {
                    ImageKey key = ReaderOf(source).KeyOf(source);
                    ImageBytes cached = await _cache.TryGetAsync(key, token).ConfigureAwait(false);
                    if (cached == null)
                    {
                        Debug.WriteLine($"[F59] ソリッドの書庫なのでデコードの先読みもしない: {key}");
                    }
                    return cached;
                }
                return await GetCoreAsync(source, null, token, true).ConfigureAwait(false);
            });
        }

        /// <summary>今のキー（元のファイルの情報を読む。背景で）。デコード済みの持ち物が古くないかを確かめるのに使う。</summary>
        public Task<ImageKey> KeyOfAsync(ImageSource source)
        {
            return Task.Run(() => ReaderOf(source).KeyOf(source));
        }

        /// <summary>空き実メモリから、デコードまでしてよい枚数（1 GB を切ったら 0。D7）。</summary>
        public int AllowedDecodeAhead(int setting) => _budget.DecodedAhead(setting);

        /// <summary>表示している画像を、捨てない印にする（T21 の D5）。null なら外す。先読みの範囲の印はそのまま。</summary>
        public void Protect(ImageBytes shown)
        {
            lock (_windowLock)
            {
                _shownKey = shown?.Key;
            }
            ApplyProtect();
        }

        /// <summary>表示中と、先読みの範囲（キーが分かった分）を、捨てない印にする。</summary>
        private void ApplyProtect()
        {
            List<ImageKey> keys;
            lock (_windowLock)
            {
                keys = new List<ImageKey>(_windowKeys);
                if (_shownKey.HasValue)
                {
                    keys.Add(_shownKey.Value);
                }
            }
            _cache.Protect(keys);
        }

        /// <summary>背景の仕事。SetWindow の知らせを待って、範囲を近い順に読む。</summary>
        private async Task PrefetchLoopAsync()
        {
            while (true)
            {
                await _wake.WaitAsync().ConfigureAwait(false);
                while (_wake.Wait(0))
                {
                    // 溜まった知らせはまとめて 1 回にする
                }
                try
                {
                    await RunWindowAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[ImageLoadService] 先読みに失敗した（表示は続けられる）: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        private async Task RunWindowAsync()
        {
            IReadOnlyList<ImageSource> window;
            int version;
            TimeSpan wait;
            lock (_windowLock)
            {
                window = _window;
                version = _windowVersion;
                wait = _settle - Stopwatch.GetElapsedTime(_windowSetAt);
            }
            if (window.Count == 0)
            {
                return;
            }
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait).ConfigureAwait(false);   // 送りが続いている間は始めない（D8）
            }
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < window.Count; i++)
            {
                if (Volatile.Read(ref _windowVersion) != version)
                {
                    Debug.WriteLine($"[F59] 取り消し（範囲が変わった）: 残り {window.Count - i} 件");
                    return;
                }
                _budget.Refresh(false);
                if (!_budget.AllowPrefetch)
                {
                    Debug.WriteLine($"[F59] 空き実メモリが少ないので先読みをやめる（{MemoryByteCache.Mb(_budget.AvailablePhysical)}）");
                    return;
                }
                await PrefetchOneAsync(window[i], window, version).ConfigureAwait(false);
            }
            Debug.WriteLine($"[F59] 範囲を読み終えた: {window.Count} 件・{watch.ElapsedMilliseconds} ms（使用 {MemoryByteCache.Mb(_cache.Used)}・{_cache.Count} 件）");
        }

        /// <summary>1 つを先読みする。書庫の中なら、同じ書庫の範囲の分をまとめて取り出す（ソリッドは先読みしない。D3）。</summary>
        private async Task PrefetchOneAsync(ImageSource source, IReadOnlyList<ImageSource> window, int version)
        {
            ImageKey key = ReaderOf(source).KeyOf(source);
            AddWindowKey(key, version);
            if (await _cache.TryGetAsync(key, CancellationToken.None).ConfigureAwait(false) != null)
            {
                return;   // もうある
            }
            if (source.Entry == null)
            {
                await GetCoreAsync(source, null, CancellationToken.None, true).ConfigureAwait(false);
                return;
            }
            ArchiveEntryReader archiveReader = _readers.OfType<ArchiveEntryReader>().First();
            if (await archiveReader.IsSolidAsync(source.Entry, CancellationToken.None).ConfigureAwait(false))
            {
                Debug.WriteLine($"[F59] ソリッドの書庫なので先読みしない: {key}");
                return;
            }
            await PrefetchArchiveAsync(archiveReader, source, window, version).ConfigureAwait(false);
        }

        /// <summary>同じ書庫の中で、範囲にあってまだ無いものを、書庫を 1 回開いてまとめて取り出し、キャッシュへ入れる。</summary>
        private async Task PrefetchArchiveAsync(ArchiveEntryReader reader, ImageSource first, IReadOnlyList<ImageSource> window, int version)
        {
            var group = new List<(ImageSource Source, ImageKey Key)>();
            foreach (ImageSource other in window.Where(s => s.Entry != null && ReferenceEquals(s.Entry.Archive, first.Entry.Archive)))
            {
                ImageKey key = reader.KeyOf(other);
                AddWindowKey(key, version);
                if (await _cache.TryGetAsync(key, CancellationToken.None).ConfigureAwait(false) == null)
                {
                    group.Add((other, key));
                }
            }
            if (group.Count == 0 || !await EnterIoAsync(true, CancellationToken.None).ConfigureAwait(false))
            {
                return;
            }
            var watch = Stopwatch.StartNew();
            Dictionary<ArchiveEntryItem, byte[]> read;
            Dictionary<int, double> timings = PerfProbe.On ? new Dictionary<int, double>() : null;   // 項目ごとの時間（T7）
            try
            {
                read = await reader.ReadManyAsync(group.Select(g => g.Source.Entry).ToList(), CancellationToken.None, timings).ConfigureAwait(false);
            }
            finally
            {
                _io.Release();
            }
            foreach ((ImageSource source, ImageKey key) in group)
            {
                if (read.TryGetValue(source.Entry, out byte[] data))
                {
                    await _cache.PutAsync(new ImageBytes(key, data), CancellationToken.None).ConfigureAwait(false);
                    if (timings != null && timings.TryGetValue(source.Entry.EntryIndex, out double ms))
                    {
                        await RecordReadAsync(source, "ahead", ms, 0, data.Length, group.Count).ConfigureAwait(false);
                    }
                }
            }
            Debug.WriteLine($"[F59] 書庫をまとめて取り出した: {read.Count} / {group.Count} 件・{watch.ElapsedMilliseconds} ms（{first.Entry.Archive.Name}。使用 {MemoryByteCache.Mb(_cache.Used)}・{_cache.Count} 件）");
        }

        /// <summary>範囲のキーを覚えて、捨てない印に足す（範囲が変わっていたら足さない）。</summary>
        private void AddWindowKey(ImageKey key, int version)
        {
            lock (_windowLock)
            {
                if (version != _windowVersion || !_windowKeys.Add(key))
                {
                    return;
                }
            }
            ApplyProtect();
        }
    }
}
