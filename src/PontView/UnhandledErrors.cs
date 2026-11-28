using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 捕まえていない例外の扱い（F52）。どれもログに書いてすぐ書き出す。
    /// UI のスレッドの例外は、ログの場所を添えて知らせ、続けるか終了するかを選んでもらう（WinForms の既定の画面の代わり）。
    /// </summary>
    internal static class UnhandledErrors
    {
        private static bool _dialogOpen;   // 知らせの画面を出している間の次の例外は、ログに書くだけ

        /// <summary>扱いをつなぐ。画面（コントロール）を作る前に呼ぶ。</summary>
        public static void Install()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }

        /// <summary>UI のスレッドの例外。ログに書き、続けるか終了するかを選んでもらう。</summary>
        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            AppLog.Error("捕まえていない例外（UI のスレッド）", e.Exception.Message, e.Exception);
            AppLog.Flush();
            if (_dialogOpen)
            {
                return;
            }
            _dialogOpen = true;
            try
            {
                if (!AskContinue(e.Exception))
                {
                    AppLog.Info("アプリ", "捕まえていない例外のあと、利用者が「終了」を選んだ");
                    Application.Exit();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("捕まえていない例外（UI のスレッド）", "知らせの画面を出せない", ex);   // 出せなければ続ける（既定の画面と違い、黙って終えない）
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        /// <summary>ほかのスレッド・async void の中の例外。プロセスは .NET の決まりで終わるので、書き出しだけはする。</summary>
        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var ex = e.ExceptionObject as Exception;
            string where = e.IsTerminating ? "捕まえていない例外（ほかのスレッド。終わる）" : "捕まえていない例外（ほかのスレッド）";
            AppLog.Error(where, ex?.Message ?? Convert.ToString(e.ExceptionObject), ex);
            AppLog.Flush();
        }

        /// <summary>待たれなかったタスクの例外。落とさずに警告として残す。</summary>
        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            AppLog.Warn("待たれなかったタスクの例外", e.Exception.InnerException?.Message ?? e.Exception.Message, e.Exception);
            e.SetObserved();
        }

        /// <summary>知らせの画面。「続ける」なら true。ログの場所と、例外の文（詳細を開くと呼び出しの経路）を添える。</summary>
        private static bool AskContinue(Exception ex)
        {
            string where = AppLog.IsWriting
                ? $"詳しくはログにあります:\n{AppLog.Directory}"
                : "ログは残していません（設定で OFF か、書けない場所です）。";
            var continueButton = new TaskDialogButton("続ける");
            var exitButton = new TaskDialogButton("終了");
            var openButton = new TaskDialogButton("ログのフォルダを開く") { AllowCloseDialog = false, Enabled = Directory.Exists(AppLog.Directory) };
            openButton.Click += (s, e) => OpenLogFolder();
            var page = new TaskDialogPage
            {
                Caption = Application.ProductName,
                Heading = "予期しない問題が起きました",
                Text = $"{ex.GetType().Name}: {ex.Message}\n\n{where}\n\n続けますか。終了すると、設定を保存して PontView を閉じます。続けると、動きがおかしくなることがあります。",
                Icon = TaskDialogIcon.Error,
                Buttons = { continueButton, exitButton, openButton },
                DefaultButton = continueButton,
                Expander = new TaskDialogExpander(ex.ToString()) { CollapsedButtonText = "詳細", ExpandedButtonText = "詳細を閉じる" }
            };
            Form owner = Form.ActiveForm;
            TaskDialogButton result = owner != null ? TaskDialog.ShowDialog(owner, page) : TaskDialog.ShowDialog(page);
            return result != exitButton;
        }

        /// <summary>ログのフォルダをエクスプローラで開く。無ければ作らずに false。</summary>
        public static bool OpenLogFolder()
        {
            if (!Directory.Exists(AppLog.Directory))
            {
                return false;
            }
            try
            {
                Process.Start(new ProcessStartInfo(AppLog.Directory) { UseShellExecute = true })?.Dispose();
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                AppLog.Error("ログのフォルダ", "エクスプローラで開けない", ex);
                return false;
            }
        }
    }
}
