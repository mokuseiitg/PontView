using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 自動的に隠したペインの、ウィンドウの端に残す細いタブ（F57）。見出しを縦書きで並べる（右ペインは本棚・検索の 2 つまで）。
    /// マウスを乗せて少し待つか、クリックすると <see cref="Reveal"/> を知らせる（どの見出しかは Tag）。描画は CPU だけ（GDI）。
    /// </summary>
    internal sealed class PaneEdgeTab : Control
    {
        private const int HoverDelayMs = 400;   // 乗せてから出すまでの待ち（D3）
        private readonly List<(string Text, object Tag)> _items = new List<(string, object)>();
        private readonly Timer _hoverTimer = new Timer { Interval = HoverDelayMs };
        private int _hoverIndex = -1;

        public PaneEdgeTab()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);   // フォーカスは取らない
            _hoverTimer.Tick += (s, e) =>
            {
                _hoverTimer.Stop();
                if (_hoverIndex >= 0 && _hoverIndex < _items.Count)
                {
                    Reveal?.Invoke(this, _items[_hoverIndex].Tag);
                }
            };
        }

        /// <summary>見出しの上でマウスを待った・クリックした（引数は見出しの Tag）。</summary>
        public event EventHandler<object> Reveal;

        /// <summary>見出しを置き換える。</summary>
        public void SetItems(IEnumerable<(string Text, object Tag)> items)
        {
            _items.Clear();
            _items.AddRange(items);
            Invalidate();
        }

        /// <summary>見出しの数。</summary>
        public int Count => _items.Count;

        /// <summary>見出し 1 つの高さ（文字の幅に余白を足す）。</summary>
        private int ItemHeight(int index)
        {
            return TextRenderer.MeasureText(_items[index].Text, Font).Width + Font.Height * 2;
        }

        private int HitIndex(Point point)
        {
            int y = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                int h = ItemHeight(i);
                if (point.Y >= y && point.Y < y + h)
                {
                    return i;
                }
                y += h;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = HitIndex(e.Location);
            if (index != _hoverIndex)
            {
                _hoverIndex = index;
                _hoverTimer.Stop();
                if (index >= 0)
                {
                    _hoverTimer.Start();
                }
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverTimer.Stop();
            _hoverIndex = -1;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int index = HitIndex(e.Location);
            if (index >= 0)
            {
                _hoverTimer.Stop();
                Reveal?.Invoke(this, _items[index].Tag);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(SystemColors.Control);
            int y = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                int h = ItemHeight(i);
                var rect = new Rectangle(1, y + 2, Width - 3, h - 4);
                using (var back = new SolidBrush(i == _hoverIndex ? SystemColors.ControlLight : SystemColors.ControlLightLight))
                {
                    g.FillRectangle(back, rect);
                }
                g.DrawRectangle(SystemPens.ControlDark, rect);
                // 縦書き（日本語の文字は立てたまま上から下へ）。TextRenderer は縦書きにできないので Graphics で描く
                using (var format = new StringFormat(StringFormatFlags.DirectionVertical) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(_items[i].Text, Font, SystemBrushes.ControlText, rect, format);
                }
                y += h;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hoverTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
