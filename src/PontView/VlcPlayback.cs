using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using LibVLCSharp.Shared;

namespace PontView
{
    /// <summary>
    /// 動画のプレーヤー（VLC、F18 段階 2）。利用者の PC の VLC を LibVLCSharp で読み込み、View（Panel）の窓に描かせる。
    /// LibVLCSharp.WinForms の VideoView は、破棄しても窓が残る（F18 の検証 V10）ので使わない。
    /// 動画はストリームで渡す（ファイルは削除を許す共有モードで開くので、再生中も外部から削除できる。書庫の中の動画はメモリ）。
    /// VLC のイベントは VLC のスレッドで来るので、UI スレッドへ移してから扱う。
    /// </summary>
    public sealed class VlcPlayback : IPlayback, IVideoInfo
    {
        private static LibVLC _libVlc;            // アプリで 1 つだけ作って使い回す（作るのに約 0.1 秒）
        private static string _libVlcDirectory;

        private readonly MediaPlayer _player;
        private readonly Panel _view;
        private readonly Stream _stream;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 200 };   // 再生中の位置の知らせ
        private bool _playing;        // 利用者から見た状態（VLC の状態は少し遅れて変わるため、自分で持つ）
        private bool _ended;          // 終わりまで再生して止まっている
        private bool _hasAudio;
        private TimeSpan? _pendingSeek;   // 終わったあとに移動したとき、開き直してから移る位置
        private volatile bool _pauseOnFirstFrame;   // 止めたまま開く: 音を消して再生し、最初のフレームが出たら止める
        private bool _disposed;

        public event EventHandler StateChanged;
        public event EventHandler PositionChanged;
        public event EventHandler<string> Failed;   // 壊れた動画・未対応の形式など
        public event EventHandler Ended;

        /// <summary>映像を描く部品。画像表示部に重ねて置く。</summary>
        public Control View => _view;

        public Size VideoSize { get; private set; } = Size.Empty;   // F47
        public double? FrameRate { get; private set; }
        public event EventHandler InfoChanged;

        public bool IsPlaying => _playing;
        public bool SeekWhileDragging => false;   // シークが重い形式があるので、ドラッグを離したときに移る
        public bool HasAudio => _hasAudio;
        public bool Repeat { get; set; }          // 終わったら先頭から（F20）
        public double Rate { get; private set; } = 1.0;

        /// <summary>速さを変える（F19）。開き直したときにも、Playing の知らせで合わせ直す。</summary>
        public bool TrySetRate(double rate)
        {
            Rate = rate;
            _player.SetRate((float)rate);   // 開いている途中は失敗することがあるので、結果は見ない（Playing で合わせ直す）
            return true;
        }
        public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, _player.Length));
        public TimeSpan Position => _ended ? Duration : TimeSpan.FromMilliseconds(Math.Clamp(_player.Time, 0, Math.Max(0, _player.Length)));

        public int Volume
        {
            get => AppSettings.Instance.Volume;
            set
            {
                AppSettings.Instance.Volume = Math.Clamp(value, 0, 100);
                _player.Volume = AppSettings.Instance.Volume;
            }
        }

        public bool Muted
        {
            get => AppSettings.Instance.Muted;
            set
            {
                AppSettings.Instance.Muted = value;
                _player.Mute = value || _pauseOnFirstFrame;
            }
        }

        /// <summary>
        /// プレーヤーを作り、映像の部品を host（画像表示部の入れ物）へ隠して置いてから、動画を開く。
        /// 部品を置く前に開くと、VLC が別の窓を開くため。startPaused なら最初のフレームで止めて開く（止めた状態の引き継ぎ）。
        /// stream はこのプレーヤーが持ち、破棄するときに閉じる。UI スレッドで呼ぶ。
        /// </summary>
        public VlcPlayback(Control host, string vlcDirectory, Stream stream, bool startPaused)
        {
            EnsureLibVlc(vlcDirectory);
            _stream = stream;
            _player = new MediaPlayer(_libVlc) { EnableMouseInput = false, EnableKeyInput = false };   // マウス・キーは PontView が受ける
            _view = new Panel { BackColor = Color.Black, Dock = DockStyle.Fill, Visible = false };
            host.Controls.Add(_view);
            _player.Hwnd = _view.Handle;   // 窓を作り、VLC の描き先にする
            _player.Playing += (s, e) => OnUiThread(OnVlcPlaying);
            _player.Vout += (s, e) => OnUiThread(() =>   // 映像の出力ができた = 最初のフレームが出る
            {
                ReadVideoInfo();
                PauseOnFirstFrame();
            });
            _player.TimeChanged += (s, e) =>
            {
                if (_pauseOnFirstFrame && e.Time > 300)
                {
                    OnUiThread(PauseOnFirstFrame);   // 映像の無いファイルなど、Vout が来ないとき
                }
            };
            _player.EndReached += (s, e) => OnUiThread(OnVlcEnded);
            _player.EncounteredError += (s, e) => OnUiThread(ReportFailure);
            _timer.Tick += (s, e) => PositionChanged?.Invoke(this, EventArgs.Empty);

            // 止めたまま開くときも、最初のフレームを出すために、音を消して再生を始める（:start-paused は映像を出す前に止まる。F18 の検証 V6）
            _pauseOnFirstFrame = startPaused;
            _player.Mute = startPaused || AppSettings.Instance.Muted;
            using (var media = new Media(_libVlc, new StreamMediaInput(_stream)))
            {
                _player.Play(media);
            }
            _playing = !startPaused;
            _timer.Enabled = _playing;
        }

        /// <summary>
        /// LibVLC を作る（初回だけ）。別のフォルダの VLC へは、起動し直すまで切り替えられない。
        /// タイル表示の 1 コマの取り出し（F90）が背景のスレッドから呼ぶので、作るところは鍵で守る。
        /// </summary>
        private static void EnsureLibVlc(string vlcDirectory)
        {
            lock (LibVlcLock)
            {
                if (_libVlc != null)
                {
                    return;
                }
                Core.Initialize(vlcDirectory);
                _libVlc = new LibVLC("--no-video-title-show");   // 映像の上にファイル名を出さない
                _libVlcDirectory = vlcDirectory;
            }
        }

        private static readonly object LibVlcLock = new object();

        /// <summary>アプリで 1 つの LibVLC を返す（無ければ作る。F90 の 1 コマの取り出し用）。どのスレッドから呼んでもよい。</summary>
        internal static LibVLC SharedLibVlc(string vlcDirectory)
        {
            EnsureLibVlc(vlcDirectory);
            return _libVlc;
        }

        /// <summary>今使っている VLC のフォルダ（まだ読み込んでいなければ null）。</summary>
        public static string LoadedDirectory => _libVlcDirectory;

        private void OnUiThread(Action action)
        {
            if (_disposed || !_view.IsHandleCreated)
            {
                return;
            }
            _view.BeginInvoke(new Action(() =>
            {
                if (!_disposed)
                {
                    action();
                }
            }));
        }

        /// <summary>止めたまま開くとき、最初のフレームが出たので止め、音を利用者の設定に戻す。</summary>
        /// <summary>
        /// 映像のトラックから、大きさとフレームレートを読む（F47）。最初のフレームが出たとき（トラックの情報がそろったあと）に呼ぶ。
        /// 大きさがトラックに無ければ、出力の大きさを使う。フレームレートが 0（可変・不明）なら null。
        /// </summary>
        private void ReadVideoInfo()
        {
            try
            {
                Size size = Size.Empty;
                double? rate = null;
                using (Media media = _player.Media)
                {
                    MediaTrack? video = media?.Tracks.Where(t => t.TrackType == TrackType.Video).Cast<MediaTrack?>().FirstOrDefault();
                    if (video.HasValue)
                    {
                        VideoTrack v = video.Value.Data.Video;
                        size = new Size((int)v.Width, (int)v.Height);
                        rate = v.FrameRateNum > 0 && v.FrameRateDen > 0 ? (double)v.FrameRateNum / v.FrameRateDen : (double?)null;
                    }
                }
                if (size.Width <= 0 || size.Height <= 0)
                {
                    uint width = 0, height = 0;
                    size = _player.Size(0, ref width, ref height) ? new Size((int)width, (int)height) : Size.Empty;
                }
                VideoSize = size;
                FrameRate = rate;
            }
            catch (Exception ex)
            {
                AppLog.Warn("VlcPlayback", "動画の情報を読めません", ex);   // 情報は出さないだけで、再生は続ける
            }
            InfoChanged?.Invoke(this, EventArgs.Empty);
        }

        private void PauseOnFirstFrame()
        {
            if (!_pauseOnFirstFrame)
            {
                return;
            }
            _pauseOnFirstFrame = false;
            _player.SetPause(true);
            _player.Mute = AppSettings.Instance.Muted;
            PositionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>再生が始まった（開き終えた）。音声の有無・音量を合わせ、保留の移動を行う。</summary>
        private void OnVlcPlaying()
        {
            _hasAudio = _player.AudioTrackDescription.Any(t => t.Id >= 0);   // Id が -1 のものは「無効」の項目
            _player.Volume = AppSettings.Instance.Volume;
            _player.Mute = _pauseOnFirstFrame || AppSettings.Instance.Muted;
            if (Rate != 1.0)
            {
                _player.SetRate((float)Rate);
            }
            if (_pendingSeek.HasValue)
            {
                _player.Time = (long)_pendingSeek.Value.TotalMilliseconds;
                _pendingSeek = null;
                if (!_playing)
                {
                    _player.SetPause(true);
                }
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnVlcEnded()
        {
            if (Repeat && _player.Length > 0)
            {
                Restart(null);   // くり返す: 先頭から開き直す（UI スレッドに移してあるので、ここで止めてよい）
                return;
            }
            _ended = true;
            _playing = false;
            _timer.Stop();
            StateChanged?.Invoke(this, EventArgs.Empty);
            if (_player.Length <= 0)
            {
                ReportFailure();   // 長さ 0 のまま終わった: VLC はエラーを出さないが、再生できていない（F18 の検証 V16）
            }
            else
            {
                Ended?.Invoke(this, EventArgs.Empty);   // 再生できたものだけ（再生できないファイルで、フォルダ全体のループが回り続けないように）
            }
        }

        private void ReportFailure()
        {
            Failed?.Invoke(this, "動画を再生できません（壊れているか、VLC が対応していない形式です）");
        }

        public void Play()
        {
            if (_disposed || _playing)
            {
                return;
            }
            _playing = true;
            if (_pauseOnFirstFrame)
            {
                _pauseOnFirstFrame = false;   // 最初のフレームの前に再生された: 止めずに、そのまま続ける
                _player.Mute = AppSettings.Instance.Muted;
            }
            if (_ended)
            {
                Restart(null);   // 終わりで止まっていたら、先頭から
            }
            else
            {
                _player.SetPause(false);
            }
            _timer.Start();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Pause()
        {
            if (_disposed || !_playing)
            {
                return;
            }
            _playing = false;
            _player.SetPause(true);
            _timer.Stop();
            StateChanged?.Invoke(this, EventArgs.Empty);
            PositionChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Seek(TimeSpan position)
        {
            if (_disposed)
            {
                return;
            }
            if (_ended)
            {
                Restart(position);   // 終わったあとは開き直してから移る
            }
            else
            {
                _player.Time = (long)position.TotalMilliseconds;
            }
            PositionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>終わりまで再生して止まったあと、もう一度開く（ストリームは VLC が先頭から読み直す）。</summary>
        private void Restart(TimeSpan? position)
        {
            _ended = false;
            _pendingSeek = position;
            _player.Stop();
            _player.Play();
        }

        /// <summary>表示中のフレームを画像にする（画像のコピー用）。撮れなかったときは null。</summary>
        public Image TakeSnapshot()
        {
            string path = Path.Combine(Path.GetTempPath(), $"PontView_snapshot_{Environment.ProcessId}.png");
            try
            {
                if (!_player.TakeSnapshot(0, path, 0, 0) || !File.Exists(path))
                {
                    return null;
                }
                using (var source = Image.FromFile(path))
                {
                    return new Bitmap(source);   // ファイルとの結び付きを切ってから、一時ファイルを消す
                }
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _timer.Dispose();
            _player.Stop();            // UI スレッドで止める（VLC のイベントの中からは呼ばない）
            _player.Hwnd = IntPtr.Zero;
            _player.Dispose();
            _view.Dispose();           // 窓を消し、画像表示部の入れ物からも外れる
            _stream.Dispose();
        }
    }
}
