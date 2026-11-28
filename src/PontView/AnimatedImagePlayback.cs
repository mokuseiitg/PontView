using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using SkiaSharp;

namespace PontView
{
    /// <summary>
    /// アニメ画像（GIF・アニメ WebP）のプレーヤー（F18 段階 1）。SkiaSharp でフレームをデコードし、表示用の Bitmap を FrameChanged で知らせる。
    /// 時計は内部の Stopwatch。フレームの切り替えは UI スレッドのタイマーで、デコードは背景で 1 つずつ行う。
    /// 間に合わないフレームは飛ばし、時刻はずらさない。
    /// </summary>
    public sealed class AnimatedImagePlayback : IPlayback
    {
        /// <summary>デコード済みのフレームを持っておく上限（合計のバイト数）。</summary>
        private const long CacheLimitBytes = 64L * 1024 * 1024;

        private readonly SKData _data;
        private readonly SKCodec _codec;
        private readonly SKImageInfo _info;
        private readonly TimeSpan[] _starts;     // 各フレームの開始時刻（1 周の中）
        private readonly int[] _required;        // 各フレームを重ねる元のフレーム（-1 は無し）
        private readonly int _repetitionCount;   // ファイルのくり返しの指定（-1 は無限、0 は指定なし、n は n 回くり返す）
        private readonly RotateFlipType _rotation;
        private readonly FrameCache _cache = new FrameCache(CacheLimitBytes);

        private readonly Stopwatch _clock = new Stopwatch();
        private TimeSpan _clockBase;             // 時計を止めていた間に進んだ分（周回を含む経過）
        private System.Windows.Forms.Timer _timer;   // UI スレッドで最初に使うときに作る
        private int _shownIndex;
        private bool _ended;                     // 指定の回数を再生し終えて、最後のフレームで止まっている
        private bool _decoding;
        private bool _disposed;

        /// <summary>表示中のフレーム。このプレーヤーが持ち、次のフレームに替えたあとで破棄する。</summary>
        public Bitmap CurrentFrame { get; private set; }

        /// <summary>CurrentFrame が替わったとき。受け手は表示を差し替える（前のフレームは、この知らせのあとで破棄する）。</summary>
        public event EventHandler FrameChanged;

        public event EventHandler StateChanged;
        public event EventHandler PositionChanged;
        public event EventHandler<string> Failed;   // フレームをデコードできなかった
        public event EventHandler Ended;

        public bool IsPlaying => _clock.IsRunning;
        public TimeSpan Duration { get; }

        /// <summary>表示の向き（EXIF の向きを直したあと）の幅と高さ（F47）。</summary>
        public System.Drawing.Size FrameSize
        {
            get
            {
                bool swap = _rotation == RotateFlipType.Rotate90FlipNone || _rotation == RotateFlipType.Rotate270FlipNone
                    || _rotation == RotateFlipType.Rotate90FlipX || _rotation == RotateFlipType.Rotate270FlipX;
                return swap ? new System.Drawing.Size(_info.Height, _info.Width) : new System.Drawing.Size(_info.Width, _info.Height);
            }
        }

        /// <summary>フレームの数（F47）。</summary>
        public int FrameCount => _starts.Length;

        /// <summary>全部のフレームの表示時間がそろっているか（F47。そろっていなければ fps は平均）。</summary>
        public bool UniformTiming { get; }
        public TimeSpan Position => _ended ? Duration : TimeSpan.FromTicks(Elapsed.Ticks % Duration.Ticks);
        public bool SeekWhileDragging => true;   // 途中のフレームへ直接デコードできるので、ドラッグ中も追う
        public bool HasAudio => false;
        /// <summary>くり返す（周回の数の指定より優先。F20）。切ったときは、その時点の位置から周回を数え直す（すぐ終わりへ飛ばない）。</summary>
        public bool Repeat
        {
            get => _repeat;
            set
            {
                if (_repeat != value)
                {
                    RecountPlays();
                    _repeat = value;
                }
            }
        }
        private bool _repeat;

        /// <summary>
        /// 自動ループ（F37）。true なら、ファイルのくり返しの指定に従う（無限・指定なしは無限、n 回の指定は n + 1 周）。
        /// false なら 1 周で終わる。Repeat が true のときは、どちらでも無限。
        /// </summary>
        public bool AutoLoop
        {
            get => _autoLoop;
            set
            {
                if (_autoLoop != value)
                {
                    RecountPlays();
                    _autoLoop = value;
                }
            }
        }
        private bool _autoLoop = true;

        /// <summary>再生する周回の数。0 は無限（F37 の自動ループの表）。</summary>
        private int Plays => Repeat || (AutoLoop && _repetitionCount <= 0) ? 0 : (AutoLoop ? _repetitionCount + 1 : 1);

        /// <summary>
        /// 周回の数え方を変える前に呼ぶ。今の位置から周回を数え直す（無限から有限に変えたとき、すぐ終わりへ飛ばないように）。
        /// </summary>
        private void RecountPlays()
        {
            if (_ended)
            {
                return;
            }
            _clockBase = TimeSpan.FromTicks(Elapsed.Ticks % Duration.Ticks);
            if (IsPlaying)
            {
                _clock.Restart();
            }
        }
        public double Rate { get; private set; } = 1.0;
        public int Volume { get => 0; set { } }       // 音声は無い
        public bool Muted { get => false; set { } }

        /// <summary>周回を含む経過時間。</summary>
        private TimeSpan Elapsed => _clockBase + TimeSpan.FromTicks((long)(_clock.Elapsed.Ticks * Rate));   // 速さの倍率をかける（F19）

        /// <summary>速さを変える。変えた時点の位置から、新しい倍率で進める。</summary>
        public bool TrySetRate(double rate)
        {
            if (rate <= 0)
            {
                return false;
            }
            _clockBase = Elapsed;
            Rate = rate;
            if (IsPlaying)
            {
                _clock.Restart();
                UpdateFrame();   // 次のフレームの時刻を、新しい速さで計り直す
            }
            return true;
        }

        private AnimatedImagePlayback(SKData data, SKCodec codec)
        {
            _data = data;
            _codec = codec;
            SKImageInfo info = codec.Info;
            _info = new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            _rotation = PictureLoader.RotationForOrientation((int)codec.EncodedOrigin);
            _repetitionCount = codec.RepetitionCount;

            // 各フレームの開始時刻を積み上げる。0〜10 ms の表示時間は 100 ms として扱う（ブラウザと同じ）
            SKCodecFrameInfo[] frames = codec.FrameInfo;
            _starts = new TimeSpan[frames.Length];
            _required = new int[frames.Length];
            TimeSpan total = TimeSpan.Zero;
            UniformTiming = true;
            for (int i = 0; i < frames.Length; i++)
            {
                _starts[i] = total;
                _required[i] = frames[i].RequiredFrame;
                TimeSpan length = TimeSpan.FromMilliseconds(frames[i].Duration <= 10 ? 100 : frames[i].Duration);
                if (i > 0 && length != total - _starts[i - 1])
                {
                    UniformTiming = false;   // 前のフレームと表示時間が違う
                }
                total += length;
            }
            Duration = total;
        }

        /// <summary>
        /// 2 フレーム以上のアニメ画像なら、最初のフレームをデコードしたプレーヤーを返す。静止画・読めない形式は null。
        /// 背景スレッドで呼ぶ（デコードが重い）。バイト列はコピーして持つので、呼び出し側は捨ててよい。
        /// </summary>
        public static AnimatedImagePlayback TryCreate(byte[] bytes)
        {
            SKData data = SKData.CreateCopy(bytes);
            SKCodec codec = SKCodec.Create(data);
            if (codec == null || codec.FrameCount < 2)
            {
                codec?.Dispose();
                data.Dispose();
                return null;
            }
            var playback = new AnimatedImagePlayback(data, codec);
            try
            {
                playback.CurrentFrame = playback.DecodeForDisplay(0);
            }
            catch
            {
                playback.Dispose();
                throw;   // 最初のフレームも読めない画像は、読み込みの失敗として表示する
            }
            return playback;
        }

        public void Play()
        {
            if (_disposed || IsPlaying)
            {
                return;
            }
            if (_ended)
            {
                _ended = false;           // 終わりで止まっていたら、先頭から
                _clockBase = TimeSpan.Zero;
            }
            _clock.Restart();
            StateChanged?.Invoke(this, EventArgs.Empty);
            UpdateFrame();
        }

        public void Pause()
        {
            if (_disposed || !IsPlaying)
            {
                return;
            }
            _clockBase = Elapsed;
            _clock.Reset();
            _timer?.Stop();
            StateChanged?.Invoke(this, EventArgs.Empty);
            UpdateFrame();
        }

        public void Seek(TimeSpan position)
        {
            if (_disposed)
            {
                return;
            }
            // 1 周の中に収める（末尾は最後のフレームの中）。周回の数え直しは、ここから
            long ticks = Math.Clamp(position.Ticks, 0, Duration.Ticks - 1);
            _ended = false;
            _clockBase = TimeSpan.FromTicks(ticks);
            if (IsPlaying)
            {
                _clock.Restart();
            }
            UpdateFrame();
        }

        /// <summary>
        /// 今の時刻のフレームを表示し、次のフレームの時刻にタイマーをかける。
        /// 表示中と違うフレームなら背景でデコードし、終わったらここへ戻る（デコードは同時に 1 つだけ）。
        /// </summary>
        private void UpdateFrame()
        {
            if (_disposed)
            {
                return;
            }

            // 決まった回数を再生し終えたら、最後のフレームで止める（受け手は、Ended を後で処理する。ここで破棄されないように）
            int plays = Plays;
            if (IsPlaying && plays > 0 && Elapsed.Ticks >= Duration.Ticks * plays)
            {
                _clock.Reset();
                _clockBase = TimeSpan.FromTicks(Duration.Ticks * plays);
                _ended = true;
                StateChanged?.Invoke(this, EventArgs.Empty);
                Ended?.Invoke(this, EventArgs.Empty);
            }

            TimeSpan position = Position;
            int index = FrameAt(position);
            PositionChanged?.Invoke(this, EventArgs.Empty);
            if (index != _shownIndex)
            {
                _ = ShowFrameAsync(index);
                return;
            }
            ScheduleNext(position, index);
        }

        /// <summary>再生中なら、次のフレームの開始時刻にタイマーをかける。</summary>
        private void ScheduleNext(TimeSpan position, int index)
        {
            if (!IsPlaying)
            {
                _timer?.Stop();
                return;
            }
            TimeSpan next = index + 1 < _starts.Length ? _starts[index + 1] : Duration;
            StartTimer((int)Math.Ceiling((next - position).TotalMilliseconds / Rate));
        }

        /// <summary>指定のミリ秒の後に UpdateFrame を呼ぶ（UI スレッドのタイマー。かけ直すと前の分は取り消す）。</summary>
        private void StartTimer(int milliseconds)
        {
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer();
                _timer.Tick += (s, e) =>
                {
                    _timer.Stop();
                    UpdateFrame();
                };
            }
            _timer.Stop();
            _timer.Interval = Math.Max(1, milliseconds);
            _timer.Start();
        }

        /// <summary>フレームを背景でデコードして表示に替え、時刻を見直す。デコード中なら何もしない（終わったときに見直す）。</summary>
        private async Task ShowFrameAsync(int index)
        {
            if (_decoding)
            {
                return;
            }
            _decoding = true;
            Bitmap frame = null;
            string error = null;
            try
            {
                frame = await Task.Run(() => DecodeForDisplay(index));
            }
            catch (Exception ex)
            {
                AppLog.Warn("AnimatedImagePlayback", $"アニメ画像のフレーム {index} をデコードできません", ex);
                error = ex.Message;
            }
            finally
            {
                _decoding = false;
            }

            if (_disposed)
            {
                frame?.Dispose();
                ReleaseDecoder();   // デコード中に破棄されたので、ここで後始末する
                return;
            }
            _shownIndex = index;   // 失敗したフレームも「表示した」として、同じフレームをくり返しデコードしない
            if (frame != null)
            {
                // 差し替えてから前のフレームを破棄する（表示中のフレームを破棄しない）
                Bitmap old = CurrentFrame;
                CurrentFrame = frame;
                FrameChanged?.Invoke(this, EventArgs.Empty);
                old?.Dispose();
            }
            if (error != null)
            {
                Pause();
                Failed?.Invoke(this, $"アニメ画像の再生を止めました: {error}");
                return;
            }
            // 次のフレームへは、タイマーを通して進む（B38）。Windows はタイマーを描き直しより後に処理するので、
            // 描画が間に合わず追いかけている最中も、差し替えた画像と再生バーの描き直しが先に済む
            // （すぐ呼ぶと、デコードの続きが休みなく届き、再生バーの描き直しの番が来なかった）
            StartTimer(1);
        }

        /// <summary>位置にあたるフレームの番号（開始時刻が位置以下の最後のフレーム）。</summary>
        private int FrameAt(TimeSpan position)
        {
            int found = Array.BinarySearch(_starts, position);
            int index = found >= 0 ? found : ~found - 1;
            return Math.Clamp(index, 0, _starts.Length - 1);
        }

        /// <summary>フレームをデコードし、表示用の Bitmap にする（背景スレッド）。</summary>
        private Bitmap DecodeForDisplay(int index)
        {
            SKBitmap frame = DecodeFrame(index, out bool cached);
            try
            {
                Bitmap bitmap = SkiaImageDecoder.CopyToBitmap(frame);
                if (_rotation != RotateFlipType.RotateNoneFlipNone)
                {
                    bitmap.RotateFlip(_rotation);
                }
                return bitmap;
            }
            finally
            {
                if (!cached)
                {
                    frame.Dispose();
                }
            }
        }

        /// <summary>
        /// フレームを合成済みの画素にする。重ねる元のフレームがキャッシュにあればそれに重ね、無ければ Skia がさかのぼってデコードする。
        /// </summary>
        private SKBitmap DecodeFrame(int index, out bool cached)
        {
            if (_cache.TryGet(index, out SKBitmap hit))
            {
                cached = true;
                return hit;
            }
            int required = _required[index];
            int prior = -1;
            SKBitmap bitmap;
            bitmap = new SKBitmap(_info);
            if (required >= 0 && _cache.TryGet(required, out SKBitmap baseFrame))
            {
                // 重ねる元のフレームの画素を写す。SKBitmap.Copy()・CopyTo() は、呼ぶたびに 1 枚分のメモリが戻らないので使わない（F18 の検証 10）
                using (SKPixmap source = baseFrame.PeekPixels())
                {
                    source.ReadPixels(_info, bitmap.GetPixels(), bitmap.RowBytes);
                }
                prior = required;   // 元のフレームの後始末（背景で消すなど）は Skia が行う
            }
            else
            {
                bitmap.Erase(SKColors.Transparent);
            }
            SKCodecResult result = _codec.GetPixels(_info, bitmap.GetPixels(), new SKCodecOptions(index, prior));
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
            {
                bitmap.Dispose();
                throw new InvalidOperationException($"フレーム {index + 1} をデコードできません（{result}）。");
            }
            cached = _cache.Add(index, bitmap);   // 途中で切れたフレーム（IncompleteInput）は、読めた分を表示する
            return bitmap;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            _clock.Reset();
            CurrentFrame?.Dispose();   // 呼び出し側は、表示から外してから破棄する
            CurrentFrame = null;
            if (!_decoding)
            {
                ReleaseDecoder();   // デコード中なら、終わったときに後始末する
            }
        }

        private void ReleaseDecoder()
        {
            _cache.Clear();
            _codec.Dispose();
            _data.Dispose();
        }

        /// <summary>
        /// デコード済みのフレームのキャッシュ。合計のバイト数が上限を超えたら、古く入れたものから捨てる。
        /// 背景のデコード（同時に 1 つ）からだけ使う。
        /// </summary>
        private sealed class FrameCache
        {
            private readonly long _limit;
            private readonly Dictionary<int, SKBitmap> _frames = new Dictionary<int, SKBitmap>();
            private readonly Queue<int> _order = new Queue<int>();
            private long _bytes;

            public FrameCache(long limit)
            {
                _limit = limit;
            }

            public bool TryGet(int index, out SKBitmap frame) => _frames.TryGetValue(index, out frame);

            /// <summary>フレームを入れる。1 枚で上限を超えるときは入れずに false を返す（呼び出し側が破棄する）。</summary>
            public bool Add(int index, SKBitmap frame)
            {
                long size = frame.ByteCount;
                if (size > _limit)
                {
                    return false;
                }
                while (_bytes + size > _limit && _order.Count > 0)
                {
                    int oldest = _order.Dequeue();
                    SKBitmap old = _frames[oldest];
                    _frames.Remove(oldest);
                    _bytes -= old.ByteCount;
                    old.Dispose();
                }
                _frames.Add(index, frame);
                _order.Enqueue(index);
                _bytes += size;
                return true;
            }

            public void Clear()
            {
                foreach (SKBitmap frame in _frames.Values)
                {
                    frame.Dispose();
                }
                _frames.Clear();
                _order.Clear();
                _bytes = 0;
            }
        }
    }
}
