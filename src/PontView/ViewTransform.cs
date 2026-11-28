using System;
using System.Drawing;

namespace PontView
{
    /// <summary>画像表示部の表示モード（F61 の D1）。設定には名前で保存する。</summary>
    public enum ViewFitMode
    {
        /// <summary>全体を表示部に収める（既定。F61 より前と同じ）。</summary>
        Whole,

        /// <summary>幅を表示部に合わせる（縦にはみ出す分はスクロール）。</summary>
        Width,

        /// <summary>高さを表示部に合わせる（横にはみ出す分はスクロール）。</summary>
        Height,

        /// <summary>倍率を指定する（Percent）。</summary>
        Percent
    }

    /// <summary>
    /// 画像の表示の計算（F61）。表示モード・一時的な倍率・スクロールの位置から、画像を描く四角（表示部の座標）を出す。
    /// 画面には依存しない（描くのは PictureViewBox）。四角は整数にそろえ、収まる向きは中央に、はみ出す向きはスクロールの位置に置く。
    /// </summary>
    internal sealed class ViewTransform
    {
        public const float MinScale = 0.01f;   // 1%
        public const float MaxScale = 8f;      // 800%
        public const float Step = 1.25f;       // 拡大縮小の 1 回の倍率（D3）

        public ViewFitMode Mode = ViewFitMode.Whole;
        public bool NoEnlarge;        // 合わせるモードで、小さい画像は拡大しない（D1）
        public float Percent = 100;   // 倍率を指定のモードの倍率（%）

        private float? _tempScale;      // 拡大縮小・実サイズの一時的な倍率（D2。次の画像で消える）
        private float? _beforeActual;   // 実サイズにする前の一時的な倍率（もう一度で戻す。D5）
        private bool _actualSize;       // 実サイズ中
        private int _x, _y;             // 描く四角の左上（動かした直後は、直す前の値）
        private int _lastX, _lastY;     // 前の Bounds で決めた左上
        private bool _placed;           // 最初の位置（D8）を決めたか
        private bool _shifted;          // 拡大縮小で位置を決めた（中央・端へ寄せ直さない。D3 の追記）
        private bool _accept;           // 次の Bounds は _x・_y をそのまま使う（拡大縮小の直後。点を保つ）
        private bool _moved;            // 開いたあと、拡大縮小・実サイズ・スクロールをした（D19 のボタン）

        /// <summary>
        /// 合わせるモードのまま（利用者が拡大縮小・倍率の指定・実サイズをしていない）か。このときの拡大は今までと同じ補間で描く
        /// （小さい画像を全体に合わせたときの見た目を変えないため。検証 #1）。
        /// </summary>
        public bool IsFitting => !_tempScale.HasValue && Mode != ViewFitMode.Percent;

        /// <summary>開いたときの表示から変えたか（拡大縮小・実サイズ・スクロール）。D19 の「表示を戻す」を押せるか。</summary>
        public bool IsChanged => _moved || _tempScale.HasValue || _actualSize;

        /// <summary>実サイズ（D5）にしているか。</summary>
        public bool IsActualSize => _actualSize;

        /// <summary>次の画像のために、一時的な倍率と位置を捨てる（D2・D8）。</summary>
        public void Reset()
        {
            _tempScale = null;
            _beforeActual = null;
            _actualSize = false;
            _placed = false;
            _shifted = false;
            _moved = false;
        }

        /// <summary>表示モードを変えた。一時的な倍率を捨て、最初の位置から見せ直す。</summary>
        public void SetMode(ViewFitMode mode, float percent)
        {
            Mode = mode;
            Percent = Math.Clamp(percent, MinScale * 100, MaxScale * 100);
            Reset();
        }

        /// <summary>今の倍率（1 = 100%）。表示部か画像が空なら 0。</summary>
        public float Scale(Size client, Size image)
        {
            if (client.Width <= 0 || client.Height <= 0 || image.Width <= 0 || image.Height <= 0)
            {
                return 0;
            }
            if (_tempScale.HasValue)
            {
                return _tempScale.Value;
            }
            float fit;
            switch (Mode)
            {
                case ViewFitMode.Width:
                    fit = (float)client.Width / image.Width;
                    break;
                case ViewFitMode.Height:
                    fit = (float)client.Height / image.Height;
                    break;
                case ViewFitMode.Percent:
                    return Percent / 100f;
                default:
                    fit = Math.Min((float)client.Width / image.Width, (float)client.Height / image.Height);   // PictureBox の Zoom と同じ
                    break;
            }
            return NoEnlarge ? Math.Min(fit, 1f) : fit;
        }

        /// <summary>
        /// 画像を描く四角。はみ出す向きは、初めは横が中央・縦が上端（D8）、以後はスクロールの位置を画像の外へ行き過ぎない範囲に直して使う。
        /// </summary>
        public Rectangle Bounds(Size client, Size image)
        {
            float scale = Scale(client, image);
            if (scale <= 0)
            {
                return Rectangle.Empty;
            }
            int width = Math.Max(1, (int)(image.Width * scale));    // PictureBox の Zoom と同じく切り捨て
            int height = Math.Max(1, (int)(image.Height * scale));
            _x = _lastX = Place(client.Width, width, _x, (client.Width - width) / 2, _lastX);
            _y = _lastY = Place(client.Height, height, _y, 0, _lastY);
            _placed = true;
            _accept = false;
            return new Rectangle(_x, _y, width, height);
        }

        /// <summary>
        /// 1 つの向きの位置。普通は、収まれば中央、はみ出すなら（初めは first）表示部の中に余白ができない範囲に直す。
        /// 拡大縮小で位置を決めたあと（D3 の追記）は、その直後は点を保つ位置のまま、以後は余白・はみ出しが減る向きにだけ動かす
        /// （普通の範囲を、前の位置 previous まで広げた範囲に直す）。
        /// </summary>
        private int Place(int client, int size, int current, int first, int previous)
        {
            int lo = Math.Min(0, client - size);   // 普通の範囲（収まる: 0〜client-size、はみ出す: client-size〜0）
            int hi = Math.Max(0, client - size);
            if (!_shifted || !_placed || IsFitting)   // 合わせるモードに戻ったら普通の置き方へ
            {
                return size <= client ? (client - size) / 2 : Math.Clamp(_placed ? current : first, lo, hi);
            }
            if (_accept)
            {
                return current;
            }
            return Math.Clamp(current, Math.Min(lo, previous), Math.Max(hi, previous));
        }

        /// <summary>
        /// 倍率を変える。anchor（表示部の座標）の下の画像の点が動かないように位置を直す（D3）。
        /// keep が true なら一時的な倍率ではなく「倍率を指定」のモードにする（D2 の「倍率を保つ」）。
        /// </summary>
        public void ZoomTo(float scale, Point anchor, Size client, Size image, bool keep)
        {
            Rectangle before = Bounds(client, image);
            if (before.IsEmpty)
            {
                return;
            }
            float old = Scale(client, image);
            scale = Math.Clamp(scale, MinScale, MaxScale);
            float u = (anchor.X - before.X) / old;   // anchor の下の、画像の画素の座標
            float v = (anchor.Y - before.Y) / old;
            if (keep)
            {
                Mode = ViewFitMode.Percent;
                Percent = scale * 100;
                _tempScale = null;
            }
            else
            {
                _tempScale = scale;
            }
            _actualSize = false;
            _beforeActual = null;
            _x = (int)Math.Round(anchor.X - u * scale);
            _y = (int)Math.Round(anchor.Y - v * scale);
            _shifted = true;          // 小さい向き・はみ出す境目でも anchor の点を保つ（D3 の追記）
            _moved = true;
            _accept = true;
            Bounds(client, image);   // 点を保つ位置で決める（D3 の追記）
        }

        /// <summary>実サイズ（100%）と元の表示を切り替える（D5）。中心は表示部の中央。</summary>
        public void ToggleActualSize(Size client, Size image)
        {
            var center = new Point(client.Width / 2, client.Height / 2);
            if (_actualSize)
            {
                float? back = _beforeActual;
                Rectangle before = Bounds(client, image);
                float old = Scale(client, image);
                _tempScale = back;
                _actualSize = false;
                _beforeActual = null;
                MoveAround(before, old, center, client, image);
                return;
            }
            float? keepTemp = _tempScale;
            ZoomTo(1f, center, client, image, false);
            _beforeActual = keepTemp;
            _actualSize = true;
        }

        /// <summary>倍率を変えたあと、center の下の点が動かないように位置を直す。</summary>
        private void MoveAround(Rectangle before, float old, Point center, Size client, Size image)
        {
            if (before.IsEmpty || old <= 0)
            {
                return;
            }
            float scale = Scale(client, image);
            _x = (int)Math.Round(center.X - (center.X - before.X) / old * scale);
            _y = (int)Math.Round(center.Y - (center.Y - before.Y) / old * scale);
            _accept = true;   // 点を保つ（合わせるモードに戻ったときは Place が中央・端へ置く）
            Bounds(client, image);
        }

        /// <summary>スクロールする（画像を dx・dy だけ動かす）。動いたら true。</summary>
        public bool ScrollBy(int dx, int dy, Size client, Size image)
        {
            Rectangle before = Bounds(client, image);
            _x += dx;
            _y += dy;
            bool moved = Bounds(client, image).Location != before.Location;
            _moved |= moved;
            return moved;
        }
    }
}
