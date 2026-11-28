using System;
using System.IO;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 親フォルダの一覧（F83）の見張りと自動の読み直し（4.10。D24）。親を FileSystemWatcher（直下だけ）で見張り、
    /// 下の一覧の自動更新（B24）と同じく少し待ってまとめてから、選択・スクロール・並びを保って読み直す。
    /// 書庫の中にいるときも、親は書庫が置いてあるフォルダなので、書庫ファイルの更新（更新日時・サイズ）で行が直る。
    /// 見張るのはローカルの実フォルダだけで、親の一覧が働いている間だけ。
    /// </summary>
    public partial class FormMain
    {
        private FileSystemWatcher _parentWatcher;
        private string _parentWatchPath;
        private Timer _parentRefreshTimer;
        private DateTime _parentFirstChange = DateTime.MinValue;
        private bool _parentRefreshAfterEdit;   // 名前の編集中に読み直しが来た。編集が終わったら読み直す
        private bool _parentWatchPaused;        // 名前の変更のため止めた（変えなかったら始め直す）

        /// <summary>読み直しのタイマーを用意する（CreateParentList から呼ぶ）。閉じるときに見張りとタイマーを解放する。</summary>
        private void InitParentListWatch()
        {
            _parentRefreshTimer = new Timer { Interval = RefreshDelayMs };
            _parentRefreshTimer.Tick += (s, e) =>
            {
                CancelParentRefresh();
                if (_parentLabelEditing)
                {
                    _parentRefreshAfterEdit = true;   // 読み直すと編集が取りやめになる
                    return;
                }
                if (ParentListActive && _parentKey != null)
                {
                    LoadParentList();
                }
            };
            FormClosed += (s, e) =>
            {
                StopParentWatch();
                _parentRefreshTimer.Dispose();
            };
        }

        /// <summary>親の見張りを始める（同じ親を見張っていれば、そのまま）。働いていない・ローカルの実フォルダでなければ見張らない。</summary>
        private void StartParentWatch(ViewItem parent)
        {
            if (!ParentListActive || !IsLocalFolder(parent))
            {
                StopParentWatch();
                return;
            }
            string path = parent.FullPath;
            if (_parentWatcher != null && SameItemPath(path, _parentWatchPath))
            {
                return;
            }
            StopParentWatch();
            try
            {
                if (!Directory.Exists(path))
                {
                    return;
                }
                _parentWatcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                // 通知は別のスレッドで届く。画面の操作は UI スレッドで行う
                FileSystemEventHandler onChanged = (s, e) => PostParentRefresh();
                _parentWatcher.Created += onChanged;
                _parentWatcher.Deleted += onChanged;
                _parentWatcher.Changed += onChanged;
                _parentWatcher.Renamed += (s, e) => PostParentRefresh();
                _parentWatcher.Error += (s, e) => PostParentRefresh();   // バッファのあふれなど。読み直しで取り戻す
                _parentWatcher.EnableRaisingEvents = true;
                _parentWatchPath = path;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.ParentListWatch", $"親フォルダの見張りを始められません: {path}", ex);
                StopParentWatch();
            }
        }

        private void StopParentWatch()
        {
            CancelParentRefresh();
            _parentWatchPaused = false;
            if (_parentWatcher != null)
            {
                _parentWatcher.EnableRaisingEvents = false;
                _parentWatcher.Dispose();
                _parentWatcher = null;
            }
            _parentWatchPath = null;
        }

        private void PostParentRefresh()
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed && _parentWatcher != null)
                    {
                        ScheduleParentRefresh();
                    }
                }));
            }
            catch (InvalidOperationException)
            {
                // ウィンドウが閉じられる最中
            }
        }

        /// <summary>読み直しを予約する。変化が続く間は延ばし、最初の変化から一定時間を超えたら待たせない（B24 と同じ）。</summary>
        private void ScheduleParentRefresh()
        {
            if (_parentFirstChange == DateTime.MinValue)
            {
                _parentFirstChange = DateTime.UtcNow;
            }
            double waited = (DateTime.UtcNow - _parentFirstChange).TotalMilliseconds;
            _parentRefreshTimer.Stop();
            _parentRefreshTimer.Interval = (int)Math.Max(1, Math.Min(RefreshDelayMs, RefreshMaxWaitMs - waited));
            _parentRefreshTimer.Start();
        }

        private void CancelParentRefresh()
        {
            _parentRefreshTimer?.Stop();
            _parentFirstChange = DateTime.MinValue;
        }

        /// <summary>名前の編集が終わった。編集中に来た読み直しを行う。</summary>
        private void ResumeParentRefreshAfterEdit()
        {
            if (_parentRefreshAfterEdit)
            {
                _parentRefreshAfterEdit = false;
                ScheduleParentRefresh();
            }
        }

        /// <summary>
        /// path（とその下）の名前を変える前に、親の見張りが path かその下を開いていれば止める（PauseWatchingUnder から呼ぶ）。
        /// 止めないと、親やその上のフォルダの名前を変えられない。
        /// </summary>
        private void PauseParentWatchUnder(string path)
        {
            if (_parentWatchPath == null || MapRenamedPath(_parentWatchPath, path, path) == null)
            {
                return;
            }
            StopParentWatch();
            _parentWatchPaused = true;
            _parentLoaded = false;   // 名前が変わったら、次に場所が替わったとき読み直す
        }

        /// <summary>名前を変えなかったとき、止めた親の見張りを始め直す（ResumeWatching から呼ぶ）。</summary>
        private void ResumeParentWatch()
        {
            if (!_parentWatchPaused)
            {
                return;
            }
            _parentWatchPaused = false;
            _parentLoaded = true;
            StartParentWatch(_parentOf);
        }
    }
}
