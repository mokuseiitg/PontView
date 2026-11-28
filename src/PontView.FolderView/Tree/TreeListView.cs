using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace PontView.FolderView
{
    /// <summary>
    /// ツリーを描く仮想モードの ListView（T16）。列 1 つ・見出しなし。字下げは IndentCount、展開の印は状態のイメージ、
    /// アイコンはシステムのイメージリスト。描画は ListView に任せる（エクスプローラのテーマ・フォントの代替もそのまま）。
    /// </summary>
    internal sealed class TreeListView : ShellListView
    {
        public const int GlyphCollapsed = 0;
        public const int GlyphExpanded = 1;

        public TreeListView()
        {
            Name = "folderTreeList";   // UI Automation の AutomationId（確かめのスクリプトが一覧と見分ける）
            AccessibleName = "フォルダ ツリー";
            HeaderStyle = ColumnHeaderStyle.None;
            MultiSelect = false;
            ShowItemToolTips = true;
            LabelEdit = true;   // 編集は F2・メニュー・選んでいるノードのクリック（F46）で始める（ほかは BeforeLabelEdit で取りやめる）
            Columns.Add("", 100);
            StateImageList = CreateGlyphImages(16);
        }

        /// <summary>展開の印が押された（行は選ばない。エクスプローラのツリーと同じ）。引数は行の位置。</summary>
        public event Action<int> GlyphMouseDown;

        protected override void WndProc(ref Message m)
        {
            const int WmLButtonDown = 0x0201;
            const int WmLButtonDblClk = 0x0203;
            if ((m.Msg == WmLButtonDown || m.Msg == WmLButtonDblClk) && VirtualListSize > 0)
            {
                // lParam の下位・上位 16 ビットがクライアント座標（符号つき）
                var point = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                ListViewHitTestInfo hit = HitTest(point);
                if (hit.Item != null && hit.Location == ListViewHitTestLocations.StateImage)
                {
                    Focus();
                    GlyphMouseDown?.Invoke(hit.Item.Index);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FitColumn();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            FitColumn();
        }

        /// <summary>列の幅を、窓の幅に合わせる（長い名前は省略し、ツールチップで全部を見せる）。</summary>
        private void FitColumn()
        {
            if (Columns.Count > 0 && ClientSize.Width > 0)
            {
                Columns[0].Width = ClientSize.Width;
            }
        }

        /// <summary>
        /// 展開の印の画像（たたんでいる・開いている）。エクスプローラのツリーの印（テーマ）で描き、使えなければ三角を描く。
        /// </summary>
        private static ImageList CreateGlyphImages(int size)
        {
            var list = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
            list.Images.Add(DrawGlyph(size, expanded: false));
            list.Images.Add(DrawGlyph(size, expanded: true));
            return list;
        }

        private static Bitmap DrawGlyph(int size, bool expanded)
        {
            var bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                var element = VisualStyleElement.CreateElement("Explorer::TreeView", 2, expanded ? 2 : 1);   // TVP_GLYPH・GLPS_CLOSED/OPENED
                if (Application.RenderWithVisualStyles && VisualStyleRenderer.IsElementDefined(element))
                {
                    new VisualStyleRenderer(element).DrawBackground(g, new Rectangle(0, 0, size, size));
                }
                else
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    int c = size / 2;
                    Point[] points = expanded
                        ? new[] { new Point(c - 4, c - 2), new Point(c + 4, c - 2), new Point(c, c + 3) }
                        : new[] { new Point(c - 2, c - 4), new Point(c - 2, c + 4), new Point(c + 3, c) };
                    using (var brush = new SolidBrush(SystemColors.GrayText))
                    {
                        g.FillPolygon(brush, points);
                    }
                }
            }
            return bmp;
        }
    }
}
