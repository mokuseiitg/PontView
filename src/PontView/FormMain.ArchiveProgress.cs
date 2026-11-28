using System;
using System.Diagnostics;
using System.Windows.Forms;
using PontView.Archive;

namespace PontView
{
    /// <summary>
    /// 書庫からの取り出し（展開）の進捗バー（F65）。取り出しが 0.5 秒を超えたら、ステータスバーの知らせの右にバーを出し、
    /// 知らせの欄に「展開中 n%: 名前」を出す。割合が分からない間（ソリッドの前の分の展開）は、割合の分からないバーにする。
    /// 同時に 2 つ以上あるときは、新しい方だけを出す。
    /// </summary>
    public partial class FormMain
    {
        private const int ArchiveProgressDelayMs = 500;      // 出すまでの遅れ（速い取り出しでちらつかないように。D1）
        private const int ArchiveProgressIntervalMs = 200;   // バーと文字を替える間隔（1 秒に 5 回まで。D6）

        private ToolStripProgressBar _archiveProgressBar;
        private ArchiveProgressScope _archiveProgressCurrent;   // 出している（これから出す）取り出し。新しい方だけ

        /// <summary>進捗バーを作り、知らせの右・情報の欄の左に置く（隠しておく）。InitStatusInfo の後に呼ぶ。</summary>
        private void InitArchiveProgress()
        {
            _archiveProgressBar = new ToolStripProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                AutoSize = false,
                Width = 120 * statusStrip1.DeviceDpi / 96,   // 96 dpi で 120 px
                Visible = false,
                ToolTipText = "書庫からの展開の進み具合",
            };
            statusStrip1.Items.Insert(statusStrip1.Items.IndexOf(_statusLabel) + 1, _archiveProgressBar);
        }

        /// <summary>
        /// 取り出しの進捗の表示を始める。UI スレッドで呼び、必ず using で囲む。返す値を取り出しの進み具合の受け手に渡す。
        /// 前の取り出しの表示は消す（新しい方だけを出す）。
        /// </summary>
        private ArchiveProgressScope BeginArchiveProgress(string name)
        {
            _archiveProgressCurrent?.HideFromStatusBar();
            var scope = new ArchiveProgressScope(this, name);
            _archiveProgressCurrent = scope;
            return scope;
        }

        /// <summary>
        /// 1 つの取り出しの進捗の表示。Report は 7z.dll のスレッドから呼ばれ、値を覚えるだけにする。
        /// 表示は UI スレッドのタイマーで、間引いて替える。Dispose はどのスレッドからでもよく、2 回目以降は何もしない。
        /// </summary>
        private sealed class ArchiveProgressScope : IProgress<ReadProgress>, IDisposable
        {
            private readonly FormMain _owner;
            private readonly string _name;
            private readonly Timer _timer;
            private volatile int _percent = -1;   // 7z.dll のスレッドが書き、タイマーが読む。-1 は割合が分からない
            private string _shownText;            // 自分が知らせの欄に出した文字
            private int _shownPercent = -2;       // 最後に出した割合（計測の出力を、変わったときだけにする）
            private bool _ended;

            public ArchiveProgressScope(FormMain owner, string name)
            {
                _owner = owner;
                _name = name;
                _timer = new Timer { Interval = ArchiveProgressDelayMs };   // 最初の 1 回は遅れのあと。以後は間隔ごと
                _timer.Tick += (s, e) => UpdateStatusBar();
                _timer.Start();
                Debug.WriteLine($"[F65] 始め {name}");
            }

            public void Report(ReadProgress value)
            {
                _percent = value.Percent;
            }

            /// <summary>バーと知らせの文字を、今の割合に替える。</summary>
            private void UpdateStatusBar()
            {
                if (_ended || _owner.IsDisposed || !ReferenceEquals(_owner._archiveProgressCurrent, this))
                {
                    return;
                }
                _timer.Interval = ArchiveProgressIntervalMs;
                ToolStripProgressBar bar = _owner._archiveProgressBar;
                int percent = _percent;
                string text;
                if (percent < 0)
                {
                    bar.Style = ProgressBarStyle.Marquee;   // ソリッドの前の分の展開など、割合が届かない間
                    text = $"展開中: {_name}";
                }
                else
                {
                    bar.Style = ProgressBarStyle.Blocks;
                    bar.Maximum = 100;   // 破損のチェック（F8）が枚数に替えた範囲を戻す（そのままだと Value が範囲外の例外。B57）
                    bar.Value = Math.Clamp(percent, 0, 100);
                    text = $"展開中 {percent}%: {_name}";
                }
                bar.Visible = true;
                if (percent != _shownPercent)
                {
                    Debug.WriteLine($"[F65] 出す {(percent < 0 ? "割合なし" : percent + "%")} {_name}");
                    _shownPercent = percent;
                }

                // 知らせの欄は、最初の 1 回と、自分の文字が残っている間だけ替える（途中で出たほかの知らせを消さない）
                ToolStripStatusLabel label = _owner._statusLabel;
                if (_shownText == null || label.Text == _shownText)
                {
                    label.Text = text;
                    _shownText = text;
                }
            }

            /// <summary>バーを隠し、自分が出した知らせの文字だけを消す（ほかの知らせは残す）。UI スレッドで呼ぶ。</summary>
            public void HideFromStatusBar()
            {
                if (_owner.IsDisposed)
                {
                    return;
                }
                ToolStripProgressBar bar = _owner._archiveProgressBar;
                if (bar.Visible)
                {
                    Debug.WriteLine($"[F65] 消す {_name}");
                }
                bar.Visible = false;
                bar.Style = ProgressBarStyle.Blocks;
                bar.Value = 0;
                if (_shownText != null && _owner._statusLabel.Text == _shownText)
                {
                    _owner._statusLabel.Text = "";
                }
                _shownText = null;
            }

            public void Dispose()
            {
                if (_owner.IsDisposed)
                {
                    return;
                }
                if (_owner.InvokeRequired)
                {
                    _owner.BeginInvoke(new Action(Dispose));
                    return;
                }
                if (_ended)
                {
                    return;
                }
                _ended = true;
                _timer.Dispose();
                Debug.WriteLine($"[F65] 終わり {_name}");
                if (ReferenceEquals(_owner._archiveProgressCurrent, this))
                {
                    _owner._archiveProgressCurrent = null;
                    HideFromStatusBar();
                }
            }
        }
    }
}
