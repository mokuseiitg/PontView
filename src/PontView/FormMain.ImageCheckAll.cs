using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Archive;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// まとめての破損のチェック（F8）のつなぎ。メニュー「ツール」とメインバーのボタンで始め、もう一度押すか Esc で中止する。
    /// 範囲は、フォルダ・検索の結果なら一覧の画像、書庫の中なら書庫の中のすべての画像（D9）。本棚の一覧では使えない。
    /// 進捗は F65 の進捗バーに出し、終わったら（中止しても）結果のダイアログを出す。場所を移ったら、ダイアログを出さずにやめる。
    /// </summary>
    public partial class FormMain
    {
        private const string CheckGlyph = "";    // Segoe MDL2 Assets の CheckList
        private const string CancelGlyph = "";   // Cancel
        private const string CheckTip = "画像の破損を調べる";
        private const string CancelTip = "画像の破損のチェックを中止 (Esc)";

        private ToolStripMenuItem _imageCheckItem;
        private ToolStripButton _imageCheckButton;
        private CancellationTokenSource _imageCheckCts;   // 実行中だけ。中止に使う
        private bool _imageCheckMoved;                    // 場所を移ったので中止した（ダイアログを出さない）
        private bool _imageCheckStartedInSearch;
        private int _imageCheckTotal;                     // 対象の枚数（進捗の分母）
        private FormImageCheckResult _imageCheckDialog;   // 出している結果のダイアログ（次のチェックで閉じる）

        /// <summary>メニュー「ツール」の項目と、メインバーのボタン（設定の左）と、Esc の中止を用意する。InitToolbars の後に呼ぶ。</summary>
        private void InitImageCheck()
        {
            _imageCheckItem = new ToolStripMenuItem("画像の破損を調べる(&B)");
            _imageCheckItem.Click += (s, e) => StartOrStopImageCheck();
            ツールTToolStripMenuItem.DropDownItems.Insert(0, _imageCheckItem);
            ツールTToolStripMenuItem.DropDownItems.Insert(1, new ToolStripSeparator());
            ツールTToolStripMenuItem.DropDownOpening += (s, e) => UpdateImageCheckCommands();

            _imageCheckButton = ToolGlyphs.Button(CheckGlyph, CheckTip);
            _imageCheckButton.Click += (s, e) => StartOrStopImageCheck();
            ToolStripItem settings = _mainBar.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Text == ToolGlyphs.Settings);
            _mainBar.Items.Insert(settings != null ? _mainBar.Items.IndexOf(settings) : _mainBar.Items.Count, _imageCheckButton);

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && _imageCheckCts != null)
                {
                    e.Handled = true;
                    _imageCheckCts.Cancel();
                }
            };
        }

        /// <summary>今の一覧で使えるか（本棚の一覧・場所の無いときは使えない。D9）。</summary>
        private bool CanCheckImages => !ShelfTreeActive && (_searchView || _location != null);

        /// <summary>メニューとボタンの、使える・使えないと、「中止」への切り替えを合わせる。</summary>
        private void UpdateImageCheckCommands()
        {
            if (_imageCheckButton == null)
            {
                return;
            }
            bool running = _imageCheckCts != null;
            _imageCheckItem.Enabled = _imageCheckButton.Enabled = running || CanCheckImages;
            _imageCheckItem.Text = running ? "画像の破損のチェックを中止(&B)" : "画像の破損を調べる(&B)";
            _imageCheckItem.ShortcutKeyDisplayString = running ? "Esc" : null;
            _imageCheckButton.Text = running ? CancelGlyph : CheckGlyph;
            _imageCheckButton.ToolTipText = _imageCheckButton.AccessibleName = running ? CancelTip : CheckTip;
        }

        /// <summary>場所を移ったとき（ShowLocation）。実行中なら、ダイアログを出さずにやめる（D11）。</summary>
        private void StopImageCheckForMove()
        {
            if (_imageCheckCts != null)
            {
                _imageCheckMoved = true;
                _imageCheckCts.Cancel();
            }
            UpdateImageCheckCommands();
        }

        private void StartOrStopImageCheck()
        {
            if (_imageCheckCts != null)
            {
                _imageCheckCts.Cancel();   // 中止。そこまでの結果のダイアログを出す
                return;
            }
            if (CanCheckImages)
            {
                _ = RunImageCheckAsync();
            }
        }

        private async Task RunImageCheckAsync()
        {
            var cts = new CancellationTokenSource();
            _imageCheckCts = cts;
            _imageCheckMoved = false;
            _imageCheckStartedInSearch = _searchView;
            _imageCheckDialog?.Close();
            UpdateImageCheckCommands();
            string place = _searchView ? "検索の結果" : LocationName(_location);
            ImageCheckSummary summary;
            try
            {
                List<ImageCheckTarget> targets = await CollectImageCheckTargetsAsync(cts.Token);
                _imageCheckTotal = targets.Count;
                Debug.WriteLine($"[F8] 開始 {targets.Count} 枚: {place}");
                summary = await ImageCheckRunner.RunAsync(targets, () => _loadingPicture, ReportImageCheckProgress, OnImageCheckFound, cts.Token);
            }
            catch (OperationCanceledException)
            {
                summary = new ImageCheckSummary { Cancelled = true };   // 対象を集める間に取り消された
            }
            catch (Exception ex)
            {
                AppLog.Error("FormMain.ImageCheckAll", $"画像の破損のチェックを始められません: {place}", ex);
                _statusLabel.Text = $"画像の破損のチェックを始められません: {ex.Message}";
                return;
            }
            finally
            {
                _imageCheckCts = null;
                cts.Dispose();
                HideImageCheckProgress();
                UpdateImageCheckCommands();
            }
            Debug.WriteLine($"[F8] 終了 {summary.Checked}/{summary.Total} 枚・破損 {summary.Findings.Count}・調べられない {summary.Unchecked}・中止 {summary.Cancelled}・移動 {_imageCheckMoved}・{summary.Elapsed.TotalMilliseconds:F0} ms");
            if (_imageCheckMoved || IsDisposed)
            {
                return;
            }
            _statusLabel.Text = $"破損のチェック: {summary.Checked:N0} 枚を調べ、破損 {summary.Findings.Count:N0} 件" + (summary.Cancelled ? "（中止）" : "");
            ShowImageCheckDialog(new FormImageCheckResult(summary, place));
        }

        /// <summary>
        /// 調べる画像を集める（D9）。書庫の中なら、目録から書庫の中のすべての画像（書庫の中の書庫は除く）。
        /// そうでなければ、一覧に出ている画像（表示の順）。動画は除く。
        /// </summary>
        private async Task<List<ImageCheckTarget>> CollectImageCheckTargetsAsync(CancellationToken token)
        {
            var targets = new List<ImageCheckTarget>();
            var rowsByPath = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);   // 一覧にある画像（ダブルクリックで選ぶため）
            ArchiveItem archive = _searchView ? null : ArchiveOfLocation();
            for (int i = 0; i < listView1.VirtualListSize; i++)
            {
                ListRow row = RowAt(i);
                if (row != null && row.IsPage && PathOfTag(row.Tag) is string path)
                {
                    rowsByPath[path] = row.Tag;
                    if (archive == null && IsCheckableImage(path))
                    {
                        targets.Add(TargetOfRow(row, path));   // フォルダ・検索の結果は、一覧の画像を表示の順に
                    }
                }
            }
            if (archive == null)
            {
                return targets;
            }
            ArchiveHelper catalog = await archive.GetCatalogAsync(token);
            foreach (ArchiveInfo entry in catalog.GetNonfolders(null))
            {
                string path = Path.Join(archive.FullPath, entry.Path);   // 閲覧項目の FullPath と同じ形（ArchiveItem.Combine）
                if (!IsCheckableImage(entry.Name) || archive.Context.IsArchiveName(entry.Name))
                {
                    continue;
                }
                int index = entry.Index;
                rowsByPath.TryGetValue(path, out object item);
                targets.Add(new ImageCheckTarget
                {
                    Path = path,
                    Name = entry.Path,
                    Item = item,
                    Size = (long)entry.Size,
                    Modified = entry.LastWriteTime > DateTime.MinValue ? entry.LastWriteTime : null,   // 一覧の行と同じ（ArchiveEntryItem.ToInfo）
                    Read = t => catalog.ReadAllBytes(index, t)
                });
            }
            return targets;
        }

        /// <summary>今の場所が書庫か書庫の中なら、その書庫（書庫の中の書庫なら内側）。そうでなければ null。</summary>
        private ArchiveItem ArchiveOfLocation()
        {
            return _location as ArchiveItem ?? (_location as ArchiveEntryItem)?.Archive;
        }

        /// <summary>まとめてのチェックの対象（画像。動画は除く）か。</summary>
        private static bool IsCheckableImage(string name)
        {
            string ext = Path.GetExtension(name).ToLowerInvariant();
            return AppSettings.Instance.IsShowable(ext) && !AppSettings.Instance.IsVideo(name);
        }

        /// <summary>一覧の行から、対象を作る。書庫の中の画像は目録の番号で、そうでなければファイルから読む。</summary>
        private static ImageCheckTarget TargetOfRow(ListRow row, string path)
        {
            var target = new ImageCheckTarget { Path = path, Name = row.Name, Item = row.Tag, Size = row.Size, Modified = row.Modified };
            if (row.Tag is ArchiveEntryItem entry)
            {
                target.Read = t =>
                {
                    ArchiveHelper catalog = entry.Archive.GetCatalogAsync(t).GetAwaiter().GetResult();   // 背景のスレッドで呼ぶ
                    return catalog.ReadAllBytes(entry.EntryIndex, t);
                };
            }
            else
            {
                target.Name = row.Tag is SearchHit ? path : row.Name;
                target.Read = t => File.ReadAllBytes(path);   // 読み切って閉じる
            }
            return target;
        }

        /// <summary>進捗を F65 の進捗バーとステータスバーに出す。検索・本棚の一覧へ切り替えたら、移動とみなしてやめる。</summary>
        private void ReportImageCheckProgress(int done, ImageCheckTarget target)
        {
            if (_searchView != _imageCheckStartedInSearch || ShelfTreeActive)
            {
                StopImageCheckForMove();
                return;
            }
            int total = Math.Max(1, _imageCheckTotal);
            _archiveProgressBar.Style = ProgressBarStyle.Blocks;
            _archiveProgressBar.Maximum = total;
            _archiveProgressBar.Value = Math.Min(done, total);
            _archiveProgressBar.Visible = true;   // 表示の取り出し（F65）が隠したら、ここで出し直す
            _statusLabel.Text = $"破損のチェック {done + 1:N0} / {total:N0}: {target.Name}";
        }

        private void HideImageCheckProgress()
        {
            _archiveProgressBar.Visible = false;
            _archiveProgressBar.Value = 0;
        }

        /// <summary>見つけた破損を覚え（新しく覚えたときだけログに警告）、一覧の行を描き直す（D13）。</summary>
        private void OnImageCheckFound(ImageCheckFinding finding)
        {
            ImageCheckTarget t = finding.Target;
            if (_imageCheckResults.Set(t.Path, t.Size, t.Modified, finding.Problem))
            {
                AppLog.Warn("FormMain.ImageCheckAll", $"画像が壊れています（{ImageIntegrity.Describe(finding.Problem)}）: {t.Path}");
            }
            Debug.WriteLine($"[F8] 破損: {finding.Problem} {t.Name}");
            RefreshRowItems();
            UpdateDamageCount();   // ステータスバーの破損の枚数（F69）
        }

        /// <summary>結果のダイアログを出す（モードレス）。ダブルクリックで、その画像を一覧で選んで表示する。</summary>
        private void ShowImageCheckDialog(FormImageCheckResult dialog)
        {
            dialog.FindingActivated += ShowImageCheckFinding;
            dialog.FormClosed += (s, e) =>
            {
                if (ReferenceEquals(_imageCheckDialog, dialog))
                {
                    _imageCheckDialog = null;
                }
            };
            _imageCheckDialog = dialog;
            dialog.Show(this);
        }

        /// <summary>
        /// ダイアログで選んだ破損の画像を表示する。今の一覧にあれば選び、無ければ（書庫の中の別のフォルダ）その場所へ移って選ぶ。
        /// </summary>
        private void ShowImageCheckFinding(ImageCheckFinding finding)
        {
            ListRow row = PageList.RowOfTag(finding.Target.Item);
            if (row != null)
            {
                PageList.SelectRow(row, true, false, true);
                ShowPicture(row.Tag);
                return;
            }
            OpenLocation(Path.GetDirectoryName(finding.Target.Path), finding.Target.Path);
        }
    }
}
