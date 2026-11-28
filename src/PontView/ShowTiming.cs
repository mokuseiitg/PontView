using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using PontView.Items;
using PontView.Archive;

namespace PontView
{
    /// <summary>
    /// 1 枚表示の 1 回の内訳（処理時間の記録。T7 の show・video）と、タイル表示の 1 マスの内訳（tile-cell）。要求から画面に出す
    /// （取りやめる・失敗する）までの各段階の時間を集め、終わったときに 1 行にする。記録が OFF のときは作らない（呼ぶ側は null のまま、?. で呼ぶ）。
    /// 1 枚表示では、要求からの区切りの時刻と、差し替えたあとの最初の描画も書く（T31）。
    /// </summary>
    internal sealed class ShowTiming
    {
        private readonly string _path;
        private readonly object _item;
        private readonly long _requested;
        private long _mark;
        private readonly List<(string, object)> _details = new List<(string, object)>();
        private const int FirstPaintTimeoutMs = 2000;   // 差し替えたあとの最初の描画を待つ上限（T31 の D2）
        private long _decodeStartedAt;   // 背景のスレッドでデコードを始めた時刻（T31 の tDec0）
        private long _decodeEndedAt;     // 背景のスレッドでデコードが終わった時刻（T31 の tDec1）
        private bool _swapped;           // 差し替えた（最初の描画を待つ）
        private readonly TaskCompletionSource<(double At, double Ms)?> _firstPaint =
            new TaskCompletionSource<(double At, double Ms)?>(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>1 枚表示の区切りの時刻（tLoad〜tUi1）と最初の描画を書くか（T31）。タイルの 1 マスでは書かない。</summary>
        public bool Stages { get; set; }

        /// <summary>バイト列の読み込みの内訳（ImageLoadService が入れる）。</summary>
        public LoadStats Bytes { get; } = new LoadStats();

        private ShowTiming(string path, object item, long requested)
        {
            _path = path;
            _item = item;
            _requested = requested;
        }

        /// <summary>記録が ON なら作る（OFF なら null）。requested は利用者が求めた時刻（Stopwatch の値）。</summary>
        public static ShowTiming Begin(string path, object item, long requested)
        {
            return PerfLog.Enabled ? new ShowTiming(path, item, requested) : null;
        }

        /// <summary>区切りの時刻（要求からの経過 ms）を書く（Stages のときだけ。T31 の D1）。</summary>
        public void Mark(string name)
        {
            MarkAt(name, Stopwatch.GetTimestamp());
        }

        private void MarkAt(string name, long timestamp)
        {
            if (Stages && timestamp != 0)
            {
                _details.Add((name, Stopwatch.GetElapsedTime(_requested, timestamp).TotalMilliseconds));
            }
        }

        /// <summary>
        /// 先読みの絵を使った。decoded は、済んでいた ahead・デコード中のものを待った wait（aheadWait＝待った ms）・
        /// 直前に表示していた画像 behind（T29）。
        /// </summary>
        public void FromDecoded(double aheadDecodeMs, string decoder, byte[] data, double waitMs, bool behind)
        {
            Mark("tBytes");   // 先読みの絵を受け取った（T31）
            _details.Add(("decoded", behind ? "behind" : waitMs > 0 ? "wait" : "ahead"));
            if (!behind)
            {
                _details.Add(("aheadDecode", aheadDecodeMs));
            }
            if (waitMs > 0)
            {
                _details.Add(("aheadWait", waitMs));
            }
            _details.Add(("decoder", decoder));
            _details.AddRange(ImageFormatProbe.Describe(data));
        }

        /// <summary>表示の側でデコードを始める。先読みが同じ画像をデコード中だったか（二重のデコード）も書く。</summary>
        public void BeginDecode(byte[] data, bool aheadDecodingSame)
        {
            _details.Add(("decoded", "now"));
            _details.Add(("aheadBusySame", aheadDecodingSame));
            _details.AddRange(ImageFormatProbe.Describe(data));
            MarkAt("tBytes", Bytes.ReadyAt != 0 ? Bytes.ReadyAt : Stopwatch.GetTimestamp());   // 背景でバイト列が手に入った時刻（T31）
            _mark = Stopwatch.GetTimestamp();
        }

        /// <summary>デコードに渡すバイト列（背景のスレッドで、デコードを始めるときに呼ばれる。始めた時刻を残す。T31 の tDec0）。</summary>
        public byte[] DecodeInput(byte[] data)
        {
            _decodeStartedAt = Stopwatch.GetTimestamp();
            return data;
        }

        /// <summary>デコードの仕事が背景で終わった時刻を残す（T31 の tDec1）。結果・例外・取り消しはそのまま返す。</summary>
        public Task<LoadedPicture> TrackDecode(Task<LoadedPicture> decoding)
        {
            return decoding.ContinueWith(t =>
            {
                _decodeEndedAt = Stopwatch.GetTimestamp();
                return t;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).Unwrap();
        }

        /// <summary>デコードが済んだ。</summary>
        public void EndDecode(LoadedPicture picture)
        {
            _details.Add(("decode", Stopwatch.GetElapsedTime(_mark).TotalMilliseconds));
            _details.Add(("decoder", picture?.Decoder));
            MarkAt("tDec0", _decodeStartedAt);
            MarkAt("tDec1", _decodeEndedAt);
        }

        /// <summary>動画だった（方法は VLC か OS）。</summary>
        public void Video(LoadedPicture picture)
        {
            _details.Add(("video", picture?.Video is VlcPlayback ? "vlc" : picture?.Video != null ? "os" : "message"));
        }

        /// <summary>詳細に 1 つ足す（タイルの 1 マスの、キャッシュの当たり・マスの大きさなど）。</summary>
        public void Note(string name, object value)
        {
            _details.Add((name, value));
        }

        /// <summary>縮小を始める（タイルの 1 マス）。</summary>
        public void BeginShrink()
        {
            _mark = Stopwatch.GetTimestamp();
        }

        /// <summary>縮小が済んだ。元の画素数も書く。</summary>
        public void EndShrink(System.Drawing.Size original)
        {
            _details.Add(("shrink", Stopwatch.GetElapsedTime(_mark).TotalMilliseconds));
            _details.Add(("px", $"{original.Width}x{original.Height}"));
        }

        /// <summary>画面の差し替え（UI のスレッド）を始める。</summary>
        public void BeginUi()
        {
            _mark = Stopwatch.GetTimestamp();
            Mark("tUi0");
        }

        /// <summary>画面の差し替えが済んだ。画素数も書く。</summary>
        public void EndUi(LoadedPicture picture)
        {
            _details.Add(("ui", Stopwatch.GetElapsedTime(_mark).TotalMilliseconds));
            Mark("tUi1");
            _swapped = Stages;
            System.Drawing.Image image = picture?.Animation?.CurrentFrame ?? picture?.Image;
            if (image != null)
            {
                _details.Add(("px", $"{image.Width}x{image.Height}"));
            }
        }

        /// <summary>差し替えたあとの最初の描画が終わった（UI のスレッドから。T31 の D2）。ms はその描画の時間。</summary>
        public void Painted(double ms)
        {
            _firstPaint.TrySetResult((Stopwatch.GetElapsedTime(_requested).TotalMilliseconds, ms));
        }

        /// <summary>最初の描画の前に、別のものに差し替えた（この画像は描かれなかった）。</summary>
        public void PaintMissed()
        {
            _firstPaint.TrySetResult(null);
        }

        /// <summary>
        /// 終わった（result: shown・cancel・failed・cached）。読み込みの内訳と、書庫なら書庫の形式・圧縮の方式、ドライブの種類を足して、
        /// eventName（show・video・tile-cell）の 1 行にする。目録は覚えてあるものを使う（背景で）。
        /// 1 枚表示（show）で差し替えたなら、最初の描画を待ってから書く（最大 2 秒。行の時刻は終わったときのまま。T31）。
        /// </summary>
        public async Task FinishAsync(string result, string eventName)
        {
            double total = Stopwatch.GetElapsedTime(_requested).TotalMilliseconds;
            DateTime finishedAt = DateTime.Now;
            var details = new List<(string, object)>
            {
                ("result", result), ("cache", Bytes.CacheHit), ("wait", Bytes.WaitMs), ("read", Bytes.ReadMs), ("bytes", Bytes.Bytes)
            };
            try
            {
                if (_item is ArchiveEntryItem entry)
                {
                    ArchiveHelper catalog = await entry.Archive.GetCatalogAsync(System.Threading.CancellationToken.None).ConfigureAwait(false);
                    details.AddRange(PerfProbe.EntryDetails(catalog, entry.EntryIndex));
                    details.Add(("nested", entry.Archive.Outer != null));
                    details.Add(("drive", PerfEnvironment.DriveOf(entry.Archive.DiskPath)));
                }
                else
                {
                    details.Add(("arc", "file"));
                    details.Add(("drive", PerfEnvironment.DriveOf(_path)));
                }
            }
            catch (Exception ex)
            {
                details.Add(("note", ex.GetType().Name));
            }
            details.AddRange(_details);
            if (_swapped && eventName == "show")
            {
                Task done = await Task.WhenAny(_firstPaint.Task, Task.Delay(FirstPaintTimeoutMs)).ConfigureAwait(false);
                (double At, double Ms)? paint = done == _firstPaint.Task ? _firstPaint.Task.Result : null;
                if (paint.HasValue)
                {
                    details.Add(("tPaint", paint.Value.At));
                    details.Add(("paint1", paint.Value.Ms));
                }
                else
                {
                    details.Add(("paint1", "none"));
                }
            }
            PerfLog.Record(eventName, _path, total, PerfProbe.Details(details.ToArray()), finishedAt);
        }
    }
}
