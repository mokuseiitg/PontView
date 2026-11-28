using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// VLC が無いときの動画のプレーヤー（F18 段階 2）。Windows に入っている Media Foundation の MFPlay（IMFPMediaPlayer）で、
    /// パネルに描かせる。再生できる形式は OS 次第（H.264・WMV は標準。WebM・HEVC・AV1 は拡張機能が要る）。
    /// MFPlay は Microsoft が非推奨としているが、Windows 10・11 にあり、いちばん簡単に使える（試作で比べた。要件 5.5.1）。
    /// 状態は 200 ms ごとに問い合わせる（MFPlay の知らせの口は使わない）。
    /// </summary>
    public sealed partial class OsVideoPlayback : IPlayback, IVideoInfo
    {
        private const int StateStopped = 1;
        private const int StatePlaying = 2;
        private const ushort VT_I8 = 20;

        private readonly Panel _view = new Panel { BackColor = Color.Black, Dock = DockStyle.Fill, Visible = false };
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 200 };
        private IMFPMediaPlayer _player;
        private bool _playing;        // 利用者から見た状態
        private bool _ended;
        private bool _startedOnce;    // 一度でも再生中になった（終わりの判定に使う）
        private int _checks;          // 映像の有無を確かめた回数
        private bool _disposed;

        public event EventHandler StateChanged;
        public event EventHandler PositionChanged;
        public event EventHandler<string> Failed;
        public event EventHandler Ended;

        /// <summary>映像を描くパネル。画像表示部に重ねて置く。</summary>
        public Control View => _view;

        public bool IsPlaying => _playing;
        public bool SeekWhileDragging => false;
        public bool HasAudio => true;   // MFPlay では簡単に分からないので、音量の部品は常に出す
        public bool Repeat { get; set; }          // 終わったら先頭から（F20）
        public double Rate { get; private set; } = 1.0;

        /// <summary>速さを変える（F19）。MFPlay が対応していない速さなら false。</summary>
        public bool TrySetRate(double rate)
        {
            if (_player == null || _player.SetRate((float)rate) < 0)
            {
                return false;
            }
            Rate = rate;
            return true;
        }
        public TimeSpan Duration => GetTime(true);
        public TimeSpan Position => _ended ? Duration : GetTime(false);

        public int Volume
        {
            get => AppSettings.Instance.Volume;
            set
            {
                AppSettings.Instance.Volume = Math.Clamp(value, 0, 100);
                _player?.SetVolume(AppSettings.Instance.Volume / 100f);
            }
        }

        public bool Muted
        {
            get => AppSettings.Instance.Muted;
            set
            {
                AppSettings.Instance.Muted = value;
                _player?.SetMute(value);
            }
        }

        /// <summary>
        /// パネルを host（画像表示部の入れ物）へ隠して置き、動画を開く。startPaused なら止めたまま開く（映像は再生するまで出ない）。
        /// 開けないときは例外を投げる。UI スレッドで呼ぶ。
        /// </summary>
        public OsVideoPlayback(Control host, string path, bool startPaused)
        {
            host.Controls.Add(_view);
            int hr = MFPCreateMediaPlayer(path, !startPaused, 0, IntPtr.Zero, _view.Handle, out _player);
            if (hr < 0)
            {
                _view.Dispose();
                Marshal.ThrowExceptionForHR(hr);
            }
            _player.SetVolume(AppSettings.Instance.Volume / 100f);
            _player.SetMute(AppSettings.Instance.Muted);
            _playing = !startPaused;
            _view.Resize += OnViewChanged;   // パネルの大きさに映像を合わせる
            _view.Paint += OnViewChanged;
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }

        /// <summary>パネルの大きさが変わった・描き直すとき、映像を合わせて描き直させる。</summary>
        private void OnViewChanged(object sender, EventArgs e)
        {
            if (!_disposed)
            {
                _player?.UpdateVideo();
            }
        }

        private void OnTimerTick(object sender, EventArgs e) => Poll();

        /// <summary>状態を問い合わせ、終わり・映像を出せないことを知らせる。</summary>
        private void Poll()
        {
            if (_disposed || _player == null)
            {
                return;
            }
            _player.GetState(out int state);
            _startedOnce |= state == StatePlaying;
            ReadVideoInfo();   // 大きさとフレームレート（F47。分かるまで毎回試す。OsVideoPlayback.Info.cs）
            if (_playing && _startedOnce && state == StateStopped && Repeat)
            {
                SetPosition(TimeSpan.Zero);   // くり返す: 先頭から再生し直す（F20）
                _player.Play();
            }
            else if (_playing && _startedOnce && state == StateStopped)
            {
                _ended = true;   // 終わりまで再生すると、止まった状態になる
                _playing = false;
                StateChanged?.Invoke(this, EventArgs.Empty);
                Ended?.Invoke(this, EventArgs.Empty);
            }

            // 再生が始まって 1 秒たっても映像の大きさが 0 なら、映像を出せない（AV1 などの拡張機能が無い）と知らせる
            if (_startedOnce && _checks < 5 && ++_checks == 5)
            {
                _player.GetNativeVideoSize(out Size video, out Size _);
                if (video.Width == 0)
                {
                    Failed?.Invoke(this, "この動画の映像を Windows の標準の方法では再生できません（VLC（64 ビット版）を入れると再生できる場合があります）");
                }
            }
            if (_playing)
            {
                PositionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Play()
        {
            if (_disposed || _playing)
            {
                return;
            }
            if (_ended)
            {
                _ended = false;
                SetPosition(TimeSpan.Zero);   // 終わりで止まっていたら、先頭から
            }
            _playing = true;
            _player.Play();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Pause()
        {
            if (_disposed || !_playing)
            {
                return;
            }
            _playing = false;
            _player.Pause();
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Seek(TimeSpan position)
        {
            if (_disposed)
            {
                return;
            }
            _ended = false;
            SetPosition(position);
            PositionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void SetPosition(TimeSpan position)
        {
            Guid type = Guid.Empty;   // MFP_POSITIONTYPE_100NS
            var value = new PROPVARIANT { vt = VT_I8, value = position.Ticks };
            _player.SetPosition(ref type, ref value);
        }

        private TimeSpan GetTime(bool duration)
        {
            if (_player == null)
            {
                return TimeSpan.Zero;
            }
            Guid type = Guid.Empty;
            int hr = duration ? _player.GetDuration(ref type, out PROPVARIANT value) : _player.GetPosition(ref type, out value);
            return hr < 0 ? TimeSpan.Zero : TimeSpan.FromTicks(Math.Max(0, value.value));   // 単位は 100 ns（TimeSpan と同じ）
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            // 描画・問い合わせの処理を先に外す。COM の後始末の途中で STA のメッセージが回り、
            // パネルの描画が割り込むことがある（B59。切り離した RCW を使って例外になった）
            _view.Resize -= OnViewChanged;
            _view.Paint -= OnViewChanged;
            _timer.Tick -= OnTimerTick;
            _timer.Dispose();

            // 割り込んだ処理からは null に見えるよう、フィールドを空にしてから解放する
            IMFPMediaPlayer player = _player;
            _player = null;
            if (player != null)
            {
                player.Shutdown();
                Marshal.ReleaseComObject(player);
            }
            _view.Dispose();   // 画像表示部の入れ物からも外れる
        }

        // ---- MFPlay の相互運用（mfplay.h） ----

        [DllImport("mfplay.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int MFPCreateMediaPlayer(string url, [MarshalAs(UnmanagedType.Bool)] bool startPlayback, int options,
            IntPtr callback, IntPtr hwnd, out IMFPMediaPlayer player);

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            private ushort _reserved1, _reserved2, _reserved3;
            public long value;
            private long _padding;
        }

        /// <summary>IMFPMediaPlayer。メソッドの並びは mfplay.h のとおり（使わないものも、並びを保つために書く）。</summary>
        [ComImport, Guid("A714590A-58AF-430a-85BF-44F5EC838D85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFPMediaPlayer
        {
            [PreserveSig] int Play();
            [PreserveSig] int Pause();
            [PreserveSig] int Stop();
            [PreserveSig] int FrameStep();
            [PreserveSig] int SetPosition(ref Guid positionType, ref PROPVARIANT value);
            [PreserveSig] int GetPosition(ref Guid positionType, out PROPVARIANT value);
            [PreserveSig] int GetDuration(ref Guid positionType, out PROPVARIANT value);
            [PreserveSig] int SetRate(float rate);
            [PreserveSig] int GetRate(out float rate);
            [PreserveSig] int GetSupportedRates([MarshalAs(UnmanagedType.Bool)] bool forward, out float slowest, out float fastest);
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int CreateMediaItemFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, [MarshalAs(UnmanagedType.Bool)] bool sync, IntPtr userData, out IntPtr item);
            [PreserveSig] int CreateMediaItemFromObject(IntPtr obj, [MarshalAs(UnmanagedType.Bool)] bool sync, IntPtr userData, out IntPtr item);
            [PreserveSig] int SetMediaItem(IntPtr item);
            [PreserveSig] int ClearMediaItem();
            [PreserveSig] int GetMediaItem(out IMFPMediaItem item);
            [PreserveSig] int GetVolume(out float volume);
            [PreserveSig] int SetVolume(float volume);
            [PreserveSig] int GetBalance(out float balance);
            [PreserveSig] int SetBalance(float balance);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute);
            [PreserveSig] int GetNativeVideoSize(out Size video, out Size aspectRatio);
            [PreserveSig] int GetIdealVideoSize(out Size min, out Size max);
            [PreserveSig] int SetVideoSourceRect(IntPtr rect);
            [PreserveSig] int GetVideoSourceRect(IntPtr rect);
            [PreserveSig] int SetAspectRatioMode(int mode);
            [PreserveSig] int GetAspectRatioMode(out int mode);
            [PreserveSig] int GetVideoWindow(out IntPtr hwnd);
            [PreserveSig] int UpdateVideo();
            [PreserveSig] int SetBorderColor(int color);
            [PreserveSig] int GetBorderColor(out int color);
            [PreserveSig] int InsertEffect(IntPtr effect, [MarshalAs(UnmanagedType.Bool)] bool optional);
            [PreserveSig] int RemoveEffect(IntPtr effect);
            [PreserveSig] int RemoveAllEffects();
            [PreserveSig] int Shutdown();
        }
    }
}
