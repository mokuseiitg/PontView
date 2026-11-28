using System;
using System.Drawing;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 画像表示部の下端に重ねる、時間で消える知らせの帯（B16。画像の破損）。半透明の黒に白の文字で、
    /// 決まった時間のあとに薄くして消す。リモートデスクトップ接続中は、薄くせずにその場で消す（演出を切る約束）。
    /// </summary>
    public partial class PictureViewBox
    {
        private const int NoticeShowMs = 5000;   // 帯を出しておく時間（D6）
        private const int NoticeFadeMs = 500;    // 薄くして消すまでの時間
        private const int NoticeTickMs = 33;     // 薄くする間の描き直しの間隔
        private const int NoticeMargin = 16;     // 下端からの間（ページ送りのボタンは上下の真ん中なので重ならない）
        private const int NoticePadding = 10;

        private string _noticeText;
        private float _noticeOpacity;            // 1 = そのまま、0 = 消えた
        private long _noticeFadeStart;           // 薄くし始めた時刻（Environment.TickCount64）
        private Timer _noticeTimer;
        private static Font _noticeFont;

        /// <summary>帯を出す（出ていれば文を替えて出し直す）。決まった時間のあとに消える。</summary>
        public void ShowNotice(string text)
        {
            Invalidate(NoticeBounds);
            _noticeText = text;
            _noticeOpacity = 1f;
            _noticeTimer ??= new Timer();
            _noticeTimer.Stop();
            _noticeTimer.Tick -= OnNoticeTick;
            _noticeTimer.Tick += OnNoticeTick;
            _noticeTimer.Interval = NoticeShowMs;
            _noticeTimer.Start();
            Invalidate(NoticeBounds);
        }

        /// <summary>帯をすぐ消す（画像が替わったとき）。</summary>
        public void HideNotice()
        {
            _noticeTimer?.Stop();
            if (_noticeText != null)
            {
                Invalidate(NoticeBounds);
                _noticeText = null;
            }
        }

        /// <summary>今出ている帯の文（確かめ用）。出ていなければ null。</summary>
        public string NoticeText => _noticeText;

        private void OnNoticeTick(object sender, EventArgs e)
        {
            // 出しておく時間が過ぎた: リモートデスクトップ接続中はその場で消し、そうでなければ薄くし始める
            if (_noticeOpacity >= 1f && _noticeTimer.Interval == NoticeShowMs)
            {
                if (SystemInformation.TerminalServerSession)
                {
                    HideNotice();
                    return;
                }
                _noticeFadeStart = Environment.TickCount64;
                _noticeTimer.Interval = NoticeTickMs;
            }
            _noticeOpacity = 1f - (float)(Environment.TickCount64 - _noticeFadeStart) / NoticeFadeMs;
            if (_noticeOpacity <= 0f)
            {
                HideNotice();
                return;
            }
            Invalidate(NoticeBounds);
        }

        /// <summary>帯の四角（下端の真ん中。文の幅に合わせ、画像表示部の幅を超えない）。帯が無ければ空。</summary>
        private Rectangle NoticeBounds
        {
            get
            {
                if (_noticeText == null)
                {
                    return Rectangle.Empty;
                }
                Size text = TextRenderer.MeasureText(_noticeText, NoticeFont);
                int width = Math.Min(text.Width + NoticePadding * 2, Math.Max(0, ClientSize.Width - NoticeMargin * 2));
                int height = text.Height + NoticePadding;
                return new Rectangle((ClientSize.Width - width) / 2, ClientSize.Height - NoticeMargin - height, width, height);
            }
        }

        private Font NoticeFont => _noticeFont ??= new Font(Font.FontFamily, 11f);

        /// <summary>帯を描く（OnPaint から。ルーペより下に描く）。</summary>
        private void DrawNotice(Graphics g)
        {
            if (_noticeText == null)
            {
                return;
            }
            Rectangle rect = NoticeBounds;
            int alpha = (int)(255 * Math.Clamp(_noticeOpacity, 0f, 1f));
            using (var back = new SolidBrush(Color.FromArgb(alpha * 170 / 255, Color.Black)))
            using (var fore = new SolidBrush(Color.FromArgb(alpha, Color.White)))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.FillRectangle(back, rect);
                g.DrawString(_noticeText, NoticeFont, fore, rect, format);   // 薄くするので、透明度を持てる DrawString で描く
            }
        }

        /// <summary>帯のタイマーを捨てる（Dispose から）。</summary>
        private void DisposeNotice()
        {
            _noticeTimer?.Dispose();
            _noticeTimer = null;
        }
    }
}
