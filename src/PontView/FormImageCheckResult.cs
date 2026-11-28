using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// まとめてのチェック（F8）の結果のダイアログ（D12）。破損があれば、件数と、名前と理由の一覧を出す。
    /// 一覧は選んでコピーでき（Ctrl+C・「すべてコピー」）、ダブルクリックでその画像を表示する（つなぎ役が決める）。
    /// 主窓の操作を妨げないよう、モードレスで出す。
    /// </summary>
    public sealed class FormImageCheckResult : Form
    {
        private readonly ListView _list;

        /// <summary>一覧の行をダブルクリック（Enter）したとき。</summary>
        public event Action<ImageCheckFinding> FindingActivated;

        /// <summary>まとめてのチェック（F8）の結果として出す。</summary>
        public FormImageCheckResult(ImageCheckSummary summary, string placeName)
            : this(SummaryText(summary, placeName), summary.Findings)
        {
        }

        /// <summary>上の文を外から渡して出す（ステータスバーの破損の枚数のダブルクリック。F69）。</summary>
        public FormImageCheckResult(string headerText, IReadOnlyList<ImageCheckFinding> findings)
        {
            Text = "画像の破損のチェック";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            KeyPreview = true;
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(640, findings.Count > 0 ? 400 : 140);
            MinimumSize = new Size(360, 160);

            var label = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 52, Padding = new Padding(8), Text = headerText };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(4) };
            var close = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, AutoSize = true };
            close.Click += (s, e) => Close();
            CancelButton = close;
            buttons.Controls.Add(close);

            _list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, Visible = findings.Count > 0 };
            if (findings.Count > 0)
            {
                var copyAll = new Button { Text = "すべてコピー", AutoSize = true };
                copyAll.Click += (s, e) => CopyRows(_list.Items.Cast<ListViewItem>());
                buttons.Controls.Add(copyAll);
                _list.Columns.Add("名前", 440);
                _list.Columns.Add("理由", 160);
                foreach (ImageCheckFinding finding in findings)
                {
                    _list.Items.Add(new ListViewItem(new[] { finding.Target.Name, ReasonText(finding.Problem) }) { Tag = finding });
                }
                _list.ItemActivate += (s, e) =>
                {
                    // 選んだ行を開く（フォーカスのある行は、キーで選んだときに選んだ行とずれることがある）
                    ListViewItem item = _list.SelectedItems.Count > 0 ? _list.SelectedItems[0] : _list.FocusedItem;
                    if (item?.Tag is ImageCheckFinding finding)
                    {
                        FindingActivated?.Invoke(finding);
                    }
                };
            }
            Controls.Add(_list);
            Controls.Add(buttons);
            Controls.Add(label);
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.C && _list.SelectedItems.Count > 0)
                {
                    e.Handled = true;
                    CopyRows(_list.SelectedItems.Cast<ListViewItem>());
                }
            };
        }

        /// <summary>上に出す文。調べた枚数・破損の件数・調べられなかった枚数・中止・かかった時間。</summary>
        private static string SummaryText(ImageCheckSummary s, string placeName)
        {
            var text = new StringBuilder();
            text.Append(s.Cancelled ? $"中止しました。{s.Total:N0} 枚のうち {s.Checked:N0} 枚を調べました。" : $"{s.Checked:N0} 枚を調べました。");
            text.Append(s.Findings.Count > 0 ? $"破損が {s.Findings.Count:N0} 件見つかりました。" : "破損は見つかりませんでした。");
            if (s.Unchecked > 0)
            {
                text.Append($"（{s.Unchecked:N0} 枚は、読めない・OS のコーデックが無いため調べられませんでした）");
            }
            text.Append($"\n場所: {placeName}　かかった時間: {s.Elapsed.TotalSeconds:F1} 秒");
            return text.ToString();
        }

        /// <summary>理由の短い文（一覧の列とコピー用）。</summary>
        public static string ReasonText(ImageProblem problem)
        {
            return problem == ImageProblem.Truncated ? "途中で切れている" : "デコードできない";
        }

        /// <summary>名前と理由をタブ区切りでクリップボードへ。</summary>
        private static void CopyRows(System.Collections.Generic.IEnumerable<ListViewItem> rows)
        {
            var text = new StringBuilder();
            foreach (ListViewItem row in rows)
            {
                text.Append(row.SubItems[0].Text).Append('\t').Append(row.SubItems[1].Text).Append("\r\n");
            }
            if (text.Length > 0)
            {
                Clipboard.SetText(text.ToString());
            }
        }
    }
}
