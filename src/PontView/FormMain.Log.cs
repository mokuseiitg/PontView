using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 異常の記録（F52）の画面側。ログを書けなくなったことのステータスバーへの知らせ、
    /// メニュー「ヘルプ → ログのフォルダを開く」、設定画面の分類「全般」（ログを残すか・削除）。
    /// </summary>
    public partial class FormMain
    {
        private bool _logFailureShown;   // 書けなくなったことは 1 回だけ知らせる

        /// <summary>ログの知らせとメニューをつなぐ。InitStartup の後に呼ぶ（起動の復元の知らせより後に出す）。</summary>
        private void InitLog()
        {
            AppLog.Failed += OnLogFailed;
            FormClosed += (s, e) => AppLog.Failed -= OnLogFailed;
            Shown += (s, e) =>
            {
                if (AppLog.FailureMessage != null)
                {
                    ShowLogFailure(AppLog.FailureMessage);   // 画面を作る前に書けなくなっていた
                }
            };

            // メニュー「ヘルプ」の、バージョン情報の前の区切りの前に置く
            var openLog = new ToolStripMenuItem("ログのフォルダを開く(&L)");
            openLog.Click += (s, e) => OpenLogFolder(this);
            int at = ヘルプHToolStripMenuItem.DropDownItems.IndexOf(バージョン情報AToolStripMenuItem);
            ヘルプHToolStripMenuItem.DropDownItems.Insert(Math.Max(0, at - 1), openLog);
        }

        /// <summary>背景のスレッドから呼ばれる。画面のスレッドで知らせる。</summary>
        private void OnLogFailed(string message)
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke((Action)(() => ShowLogFailure(message)));
            }
        }

        private void ShowLogFailure(string message)
        {
            if (_logFailureShown || IsDisposed)
            {
                return;
            }
            _logFailureShown = true;
            _statusLabel.Text = message;
        }

        /// <summary>ログのフォルダをエクスプローラで開く。無ければ作らずに知らせる。</summary>
        private static void OpenLogFolder(IWin32Window owner)
        {
            if (!UnhandledErrors.OpenLogFolder())
            {
                MessageBox.Show(owner, $"ログのフォルダがありません（ログを残していないか、消したあとです）。\n{AppLog.Directory}",
                    "ログのフォルダ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        /// <summary>設定画面の分類「全般」（F52）。</summary>
        private SettingsPage BuildGeneralPage()
        {
            var st = AppSettings.Instance;
            var page = new SettingsPage { Name = "全般" };
            AddDeleteKeySettings(page);   // Delete キーでファイルを削除する（F51、FormMain.DeleteKey.cs）
            page.Items.Add(new CheckSetting
            {
                Title = "異常をログに残す",
                Description = "思わぬエラーや、動きの変わる失敗（アイコンを得られないなど）と、起動したときの環境（版・OS など）を、PontView の隣の log フォルダに残します。"
                    + "ファイルやフォルダの場所も書かれます（下の「ログに書くパス」で変えられます）。開いた場所などの操作の記録は残しません。3 日より古いものは消します。",
                Get = () => st.LogEnabled,
                Set = SetLogEnabled
            });
            page.Items.Add(new ChoiceSetting
            {
                Title = "ログに書くパス",
                Choices = new[] { "そのまま", "名前だけ（フォルダの部分を伏せる）", "伏せる" },
                Description = "ログに書くファイル・フォルダの場所の扱い。「名前だけ」は D:\\Photos\\a.jpg を …\\a.jpg に、「伏せる」は <パス> にします。"
                    + "不具合を調べるときは「そのまま」が役に立ちます。変えたあとに書く分から効きます（今までのログは「ログを削除」で消せます）。",
                Get = () => (int)LogPathMask.FromSetting(st.LogPathMode),
                Set = v =>
                {
                    st.LogPathMode = v;
                    AppLog.PathStyle = LogPathMask.FromSetting(v);   // T23
                }
            });
            var files = new ActionSetting
            {
                Title = "ログのファイル",
                Description = "ログはテキストなので、メモ帳などで中身を確かめられます。人に見せるかどうかは、中身を確かめてから決めてください。",
                Status = AppLog.DescribeFiles
            };
            files.Buttons.Add(new KeyValuePair<string, Action>("ログを削除...", () => DeleteLogs(true)));
            files.Buttons.Add(new KeyValuePair<string, Action>("フォルダを開く", () => OpenLogFolder(Form.ActiveForm)));
            page.Items.Add(files);
            AddPerfSettings(page);   // 処理時間の記録（T7。FormMain.Perf.cs）
            AddWicSettings(page);   // OS のコーデック（WIC）で読む形式（FormMain.Settings.cs。B25）
            return page;
        }

        /// <summary>ログを残すかを変える。切るときは、今あるログを消すかを確かめる（F9 の履歴を切るときと同じ考え方）。</summary>
        private void SetLogEnabled(bool enabled)
        {
            AppSettings.Instance.LogEnabled = enabled;
            AppLog.SetEnabled(enabled);
            if (!enabled)
            {
                DeleteLogs(false);
            }
        }

        /// <summary>確かめてからログのファイルを消す。消せなかったときは理由を出す。</summary>
        private static void DeleteLogs(bool fromButton)
        {
            string question = fromButton
                ? "ログのファイルをすべて削除しますか。"
                : "ログを残すのをやめました。今あるログのファイルも削除しますか。";
            if (MessageBox.Show(Form.ActiveForm, question, "ログを削除", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            string reason = AppLog.DeleteAll();
            if (reason != null)
            {
                MessageBox.Show(Form.ActiveForm, reason, "ログを削除", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
