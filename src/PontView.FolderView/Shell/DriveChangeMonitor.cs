using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PontView.FolderView
{
    /// <summary>
    /// ドライブ・メディアの出し入れを、シェルの変更通知（SHChangeNotifyRegister）で受ける（T16）。
    /// 項目の PIDL は使わず（知らせを受けたら PC の子を読み直すだけ）、通知のメモリは SHChangeNotification_Lock／Unlock で正しく扱う。
    /// Vanara の ShellItemChangeWatcher は、通知の項目の PIDL を包んで後片付けに任せるので使わない（2026-10-31 の 0xC0000374 の調査）。
    /// UI スレッドで作る（受けるための見えない窓を作る）。
    /// </summary>
    internal sealed class DriveChangeMonitor : NativeWindow, IDisposable
    {
        private const int WmNotify = 0x0400 + 0x1601;   // WM_USER より上の、この窓だけで使う番号
        private const int ShcneDriveRemoved = 0x80;
        private const int ShcneDriveAdd = 0x100;
        private const int ShcneMediaInserted = 0x20;
        private const int ShcneMediaRemoved = 0x40;
        private const int ShcnrfInterruptLevel = 0x1;
        private const int ShcnrfShellLevel = 0x2;
        private const int ShcnrfNewDelivery = 0x8000;

        [StructLayout(LayoutKind.Sequential)]
        private struct SHChangeNotifyEntry
        {
            public IntPtr pidl;
            [MarshalAs(UnmanagedType.Bool)] public bool fRecursive;
        }

        [DllImport("shell32.dll")]
        private static extern uint SHChangeNotifyRegister(IntPtr hwnd, int sources, int events, int msg, int count, ref SHChangeNotifyEntry entry);

        [DllImport("shell32.dll")]
        private static extern bool SHChangeNotifyDeregister(uint id);

        [DllImport("shell32.dll")]
        private static extern IntPtr SHChangeNotification_Lock(IntPtr change, int processId, out IntPtr pidls, out int eventId);

        [DllImport("shell32.dll")]
        private static extern bool SHChangeNotification_Unlock(IntPtr lockHandle);

        private uint _registration;

        /// <summary>ドライブ・メディアの出し入れがあった（UI スレッドで呼ばれる）。</summary>
        public event Action DriveChanged;

        public DriveChangeMonitor()
        {
            CreateHandle(new CreateParams());
            var entry = new SHChangeNotifyEntry { pidl = IntPtr.Zero, fRecursive = true };   // pidl 無し = デスクトップから下の全部
            _registration = SHChangeNotifyRegister(Handle, ShcnrfInterruptLevel | ShcnrfShellLevel | ShcnrfNewDelivery,
                ShcneDriveAdd | ShcneDriveRemoved | ShcneMediaInserted | ShcneMediaRemoved, WmNotify, 1, ref entry);
            if (_registration == 0)
            {
                Trace.WriteLine("[DriveChangeMonitor] シェルの変更通知に登録できない（ドライブの出し入れは F5 で反映）");
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmNotify)
            {
                // 通知のメモリを開いて閉じる（中の PIDL は使わない）
                IntPtr lockHandle = SHChangeNotification_Lock(m.WParam, (int)(long)m.LParam, out _, out int eventId);
                if (lockHandle != IntPtr.Zero)
                {
                    SHChangeNotification_Unlock(lockHandle);
                }
                DriveChanged?.Invoke();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_registration != 0)
            {
                SHChangeNotifyDeregister(_registration);
                _registration = 0;
            }
            DestroyHandle();
        }
    }
}
