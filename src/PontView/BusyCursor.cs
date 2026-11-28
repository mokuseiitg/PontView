using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 時間のかかる処理の間、フォームのカーソルを「バックグラウンドで作業中」にする（F54）。待ちを数え、
    /// 待ちが続いたら出し、全部終わったらすぐ戻す。操作できないコントロールは、その上だけ「待ち状態」にできる。UI スレッドだけで使う。
    /// </summary>
    internal sealed class BusyCursor
    {
        /// <summary>出すまでの遅れ。ステータスバーの「読み込み中…」と同じ。速い処理でちらつかないように。</summary>
        public const int DelayMs = 200;

        private readonly Control _owner;
        private readonly Dictionary<Control, int> _waitControls = new Dictionary<Control, int>();   // 操作できないコントロールごとの待ちの数
        private int _count;        // 続いている待ちの数（コントロールの待ちも含む）
        private int _generation;   // 待ちが 0 に戻るたびに増やす。前の遅れの続きで出さないため
        private bool _shown;       // フォームのカーソルを出している

        /// <summary>カーソルを変えるフォーム（子のコントロールは、自分のカーソルを持たなければ受け継ぐ）。</summary>
        public BusyCursor(Control owner)
        {
            _owner = owner;
        }

        /// <summary>
        /// 待ちを 1 つ始める。必ず using で囲み、Dispose で終える（2 回目以降の Dispose は何もしない）。
        /// waitControl を渡すと、その待ちの間、そのコントロールの上だけ「待ち状態」にする（操作できないコントロール）。
        /// </summary>
        public IDisposable Begin(string reason, Control waitControl = null)
        {
            _count++;
            if (_count == 1)
            {
                ShowLater(_generation);
            }
            if (waitControl != null)
            {
                _waitControls.TryGetValue(waitControl, out int n);
                _waitControls[waitControl] = n + 1;
                if (n == 0 && _shown)
                {
                    ShowWaitLater(waitControl, _generation);   // フォームはもう出している。このコントロールだけ遅れてから
                }
            }
            Debug.WriteLine($"[F54] 始め {reason}（{_count}）");
            return new Scope(this, reason, waitControl);
        }

        /// <summary>
        /// 遅れのあと、まだ待っていれば、フォームを「バックグラウンドで作業中」に、待っているコントロールを「待ち状態」にする。
        /// フォームを先に入れる（フォームの Cursor の設定は、マウスの下のカーソルをフォームのものに当て直すため）。
        /// </summary>
        private async void ShowLater(int generation)
        {
            await Task.Delay(DelayMs);
            if (generation != _generation || _count == 0 || _owner.IsDisposed)
            {
                return;
            }
            _shown = true;
            _owner.Cursor = Cursors.AppStarting;
            Debug.WriteLine("[F54] 出す AppStarting");
            foreach (Control control in _waitControls.Keys)
            {
                SetWait(control);
            }
        }

        /// <summary>遅れのあと、そのコントロールの待ちが続いていれば、その上を「待ち状態」にする。</summary>
        private async void ShowWaitLater(Control control, int generation)
        {
            await Task.Delay(DelayMs);
            if (generation == _generation && _waitControls.ContainsKey(control))
            {
                SetWait(control);
            }
        }

        /// <summary>コントロールの上を「待ち状態」にする。Cursor の設定は、マウスが上にあればその場で見た目も替える。</summary>
        private static void SetWait(Control control)
        {
            if (!control.IsDisposed && control.Cursor != Cursors.WaitCursor)
            {
                control.Cursor = Cursors.WaitCursor;
                Debug.WriteLine($"[F54] 出す WaitCursor {control.Name}");
            }
        }

        /// <summary>待ちを 1 つ終える。コントロールの待ちが無くなればそのコントロールを、全部終われば、すぐフォームを戻す。</summary>
        private void End(string reason, Control waitControl)
        {
            if (waitControl != null && _waitControls.TryGetValue(waitControl, out int n))
            {
                if (n > 1)
                {
                    _waitControls[waitControl] = n - 1;
                }
                else
                {
                    _waitControls.Remove(waitControl);
                    if (!waitControl.IsDisposed && waitControl.Cursor == Cursors.WaitCursor)
                    {
                        waitControl.ResetCursor();   // フォームのカーソルを受け継ぐ
                        Debug.WriteLine($"[F54] 戻す WaitCursor {waitControl.Name}");
                    }
                }
            }
            _count--;
            Debug.WriteLine($"[F54] 終わり {reason}（{_count}）");
            if (_count > 0)
            {
                return;
            }
            if (_count < 0)
            {
                AppLog.Warn("BusyCursor", $"[F54] 数え間違い（{_count}）: {reason}");   // 始めより終わりが多い。0 に戻して続ける
                _count = 0;
            }
            _generation++;
            if (_shown && !_owner.IsDisposed)
            {
                _owner.ResetCursor();
                Debug.WriteLine("[F54] 戻す AppStarting");
            }
            _shown = false;
        }

        /// <summary>1 つの待ち。Dispose は 1 回だけ数える。</summary>
        private sealed class Scope : IDisposable
        {
            private BusyCursor _owner;
            private readonly string _reason;
            private readonly Control _waitControl;

            public Scope(BusyCursor owner, string reason, Control waitControl)
            {
                _owner = owner;
                _reason = reason;
                _waitControl = waitControl;
            }

            public void Dispose()
            {
                _owner?.End(_reason, _waitControl);
                _owner = null;
            }
        }
    }
}
