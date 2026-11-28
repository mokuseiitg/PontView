using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Threading;
using PontView.Archive;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 外部アプリで開く（F31）。メニュー「アプリケーションから開く ▸」の組み立て、選んだ項目の取り出しと起動、登録画面の表示。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>6 件以上を 1 件ずつ起動するときに、確認を出す件数。</summary>
        private const int ConfirmLaunchCount = 6;

        private List<ExternalApp> _externalApps = new List<ExternalApp>();

        /// <summary>登録内容を読み込み、書庫から取り出した一時ファイルを、起動時と終了時に片づける。</summary>
        private void InitExternalApps()
        {
            _externalApps = ExternalAppStore.Load();
            ArchiveTemp.Cleanup();   // 前回の起動で消せなかった分
            FormClosed += (s, e) => ArchiveTemp.Cleanup();
        }

        /// <summary>一覧で選択中の項目。</summary>
        private List<ViewItem> SelectedListItems()
        {
            return SelectedRows().Select(r => r.Tag).OfType<ViewItem>().ToList();   // 検索の結果（SearchHit。F38）は含めない
        }

        /// <summary>
        /// 「アプリケーションから開く ▸」のサブメニューを、開くたびに、今の登録内容で作る。
        /// 開くまでは、矢印を出すために、仮の項目を 1 つ入れておく。
        /// </summary>
        /// <param name="getTargets">開く対象（メニューを開いたときの選択）</param>
        private void SetupOpenWithMenu(ToolStripMenuItem parent, Func<List<ViewItem>> getTargets)
        {
            parent.DropDownItems.Add(new ToolStripMenuItem("..."));
            parent.DropDownOpening += (s, e) =>
            {
                parent.DropDownItems.Clear();
                foreach (ExternalApp app in _externalApps)
                {
                    ExternalApp captured = app;
                    var item = new ToolStripMenuItem(app.Name.Replace("&", "&&"));
                    item.Click += async (cs, ce) => await LaunchExternalAsync(captured, getTargets());
                    parent.DropDownItems.Add(item);
                }
                if (_externalApps.Count > 0)
                {
                    parent.DropDownItems.Add(new ToolStripSeparator());
                }
                var choose = new ToolStripMenuItem("アプリケーションの選択(&S)...");
                choose.Click += async (cs, ce) => await ChooseAndLaunchAsync(getTargets());
                var register = new ToolStripMenuItem("アプリケーションの登録(&R)...");
                register.Click += (cs, ce) => ShowAppRegistration(getTargets());
                parent.DropDownItems.Add(choose);
                parent.DropDownItems.Add(register);
            };
        }

        /// <summary>
        /// 登録せずに、アプリを 1 つ選んで、選択中の項目を渡して起動する。
        /// </summary>
        private async Task ChooseAndLaunchAsync(List<ViewItem> targets)
        {
            using (var dialog = new OpenFileDialog { Title = "アプリケーションを選択", Filter = "実行ファイル (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|すべてのファイル (*.*)|*.*" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                var app = new ExternalApp
                {
                    Name = Path.GetFileNameWithoutExtension(dialog.FileName),
                    Executable = dialog.FileName
                };
                await LaunchExternalAsync(app, targets);
            }
        }

        /// <summary>登録画面を開く。OK なら、登録内容を保存する（保存に失敗したら、利用者に知らせる）。</summary>
        private void ShowAppRegistration(List<ViewItem> targets)
        {
            // サンプルのパスは、選択中の実ファイルがあればそれ
            string sample = targets.Where(t => !t.IsInArchive && File.Exists(t.FullPath)).Select(t => t.FullPath).FirstOrDefault();
            using (var dialog = new FormExternalApps(_externalApps, sample))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                _externalApps = dialog.Apps;
                try
                {
                    ExternalAppStore.Save(_externalApps);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"登録内容を保存できませんでした。\n{ex.Message}", "アプリケーションの登録", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        /// <summary>
        /// 選んだ項目を、外部アプリへ渡して起動する。書庫内のファイルは、一時フォルダへ取り出してから渡す
        /// （大きいときは、取り出す前に確認する）。失敗は、ステータスバーに理由を出す。
        /// </summary>
        private async Task LaunchExternalAsync(ExternalApp app, List<ViewItem> targets)
        {
            if (targets.Count == 0)
            {
                return;
            }
            string error = ExternalAppLauncher.Validate(app);
            if (error != null)
            {
                _statusLabel.Text = $"起動できません: {error}";
                return;
            }

            try
            {
                var paths = new List<string>();
                foreach (ViewItem item in targets)
                {
                    string path = await ResolveLaunchPathAsync(item);
                    if (path == null)
                    {
                        return;   // 理由は表示済み、または利用者が取りやめた
                    }
                    paths.Add(path);
                }
                if (app.MultiMode == MultiSelectMode.OneByOne && paths.Count >= ConfirmLaunchCount)
                {
                    DialogResult answer = MessageBox.Show(this, $"{app.Name} を {paths.Count} 回、起動します。続けますか。", "アプリケーションから開く",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    if (answer != DialogResult.Yes)
                    {
                        return;
                    }
                }
                ExternalAppLauncher.Launch(app, paths);
                _statusLabel.Text = "";
            }
            catch (Exception ex)
            {
                _statusLabel.Text = $"起動できません: {ex.Message}";
            }
        }

        /// <summary>
        /// 外部アプリへ渡すパスを返す。実ファイルはそのパス。書庫内のファイルは、一時フォルダへ取り出したパス。
        /// 渡せないとき・取りやめたときは null（渡せない理由は、ステータスバーに出す）。
        /// </summary>
        private async Task<string> ResolveLaunchPathAsync(ViewItem item)
        {
            if (!item.IsInArchive)
            {
                string path = item.FullPath;
                if (File.Exists(path) || Directory.Exists(path))
                {
                    return path;
                }
                _statusLabel.Text = $"ファイルとして渡せない項目です: {item.DisplayName}";
                return null;
            }

            if (item.IsContainer && item.Kind != ViewItemKind.Archive)
            {
                _statusLabel.Text = $"書庫内のフォルダは渡せません: {item.DisplayName}";
                return null;
            }
            long limit = AppSettings.Instance.ArchiveExtractWarnMB * 1024L * 1024L;
            if (limit > 0 && item.Info.Size > limit)
            {
                DialogResult answer = MessageBox.Show(this,
                    $"{item.DisplayName}（{ByteData.GetFormatSizeString(item.Info.Size)}）を、一時フォルダへ取り出します。\n時間がかかり、ディスクの空きを使います。続けますか。",
                    "書庫内のファイルの取り出し", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    return null;
                }
            }
            _statusLabel.Text = $"書庫から取り出しています: {item.DisplayName}";

            // 書庫の中のファイルは、それを含む書庫の目録の番号で。書庫の中の書庫は、外側の書庫の目録の番号で
            (ArchiveItem container, int index) = item switch
            {
                ArchiveEntryItem entry => (entry.Archive, entry.EntryIndex),
                ArchiveItem inner => (inner.Outer, inner.OuterIndex),
                _ => (null, -1),
            };
            if (container == null)
            {
                _statusLabel.Text = $"ファイルとして渡せない項目です: {item.DisplayName}";
                return null;
            }
            ArchiveHelper catalog = await container.GetCatalogAsync(CancellationToken.None);
            using ArchiveProgressScope extracting = BeginArchiveProgress(item.Name);   // 展開の進捗バー（F65）
            return await Task.Run(() => ArchiveTemp.Extract(catalog, index, item.Name, CancellationToken.None, extracting));
        }
    }
}
