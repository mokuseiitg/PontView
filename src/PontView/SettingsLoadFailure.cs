using System;
using System.IO;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 設定ファイル（settings.xml）を読めなかったときの始末と知らせ（B63）。
    /// 読み込みの中で作って読めなかったファイルを写して残し、画面の設定（DPI）とログの開始のあとで知らせる。
    /// </summary>
    internal sealed class SettingsLoadFailure
    {
        /// <summary>読み込みの例外。</summary>
        public Exception Error { get; }

        /// <summary>写して残したファイルの名前（フォルダは含まない）。写せなかったときは null。</summary>
        public string BackupName { get; }

        /// <summary>写せなかったときの例外。</summary>
        public Exception BackupError { get; }

        /// <summary>この起動の間は設定を保存しないか（写せなかったので、読めなかったファイルを上書きしない）。</summary>
        public bool SaveBlocked => BackupName == null;

        private SettingsLoadFailure(Exception error, string backupName, Exception backupError)
        {
            Error = error;
            BackupName = backupName;
            BackupError = backupError;
        }

        /// <summary>
        /// 読めなかったファイルを、同じフォルダへ「settings_読めなかった_日時.xml」として写す。写せなくても例外は出さない。
        /// </summary>
        public static SettingsLoadFailure Create(string filePath, Exception error)
        {
            try
            {
                string name = $"{Path.GetFileNameWithoutExtension(filePath)}_読めなかった_{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(filePath)}";
                File.Copy(filePath, Path.Combine(Path.GetDirectoryName(filePath), name), false);
                return new SettingsLoadFailure(error, name, null);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new SettingsLoadFailure(error, null, ex);   // ログの開始の前なので、記録は Report で行う
            }
        }

        /// <summary>
        /// ログに残し、警告のダイアログで知らせる。ApplicationConfiguration.Initialize と AppLog.Start のあと、画面を作る前に呼ぶ。
        /// </summary>
        public void Report()
        {
            AppLog.Error("AppSettings", "設定ファイルを読めないので、既定の設定で起動する", Error);
            if (SaveBlocked)
            {
                AppLog.Error("AppSettings", "読めなかった設定ファイルを写せないので、この起動の間は設定を保存しない", BackupError);
            }
            AppLog.Flush();
            var page = new TaskDialogPage
            {
                Caption = Application.ProductName,
                Heading = "設定ファイルを読めなかったので、既定の設定で起動します",
                Text = BuildText(),
                Icon = TaskDialogIcon.Warning,
                Buttons = { TaskDialogButton.OK },
                Expander = new TaskDialogExpander(Error.ToString()) { CollapsedButtonText = "詳細", ExpandedButtonText = "詳細を閉じる" }
            };
            TaskDialog.ShowDialog(page);
        }

        /// <summary>ダイアログの本文。残したファイルの名前と原因。パスのフォルダの部分は書かない（T23）。</summary>
        private string BuildText()
        {
            string kept = SaveBlocked
                ? "読めなかったファイルを写せないので、この起動の間は設定を保存しません（写せない理由はログにあります）。"
                : $"読めなかったファイルは「{BackupName}」として残しました。";
            string cause = Error.InnerException != null ? $"{Error.Message}（{Error.InnerException.Message}）" : Error.Message;
            return $"{kept}\n\n原因: {cause}";
        }
    }
}
