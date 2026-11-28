using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 画像表示部の描画の時間を数える（処理時間の記録。T7 の paint）。MeasurePaint が true の間だけ測る。
    /// </summary>
    public partial class PictureViewBox
    {
        private int _paintCount;
        private double _paintTotal;
        private double _paintMax;

        /// <summary>描画の時間を数えるか（記録が ON のときだけ true にする）。</summary>
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool MeasurePaint { get; set; }

        /// <summary>描画を 1 回測り終えたとき（MeasurePaint のときだけ。引数は描画の時間 ms。T31 の最初の描画）。</summary>
        public event Action<double> PaintMeasured;

        /// <summary>今の倍率（表示の幅 / 画像の幅）。画像が無ければ 0。</summary>
        public double ShownScale => Image != null && Image.Width > 0 ? (double)ImageBounds.Width / Image.Width : 0;

        /// <summary>前に取り出してからの描画の回数・合計・最大（ms）を返し、数え直す。</summary>
        public (int Count, double Total, double Max) TakePaintStats()
        {
            var stats = (_paintCount, _paintTotal, _paintMax);
            _paintCount = 0;
            _paintTotal = 0;
            _paintMax = 0;
            return stats;
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            long started = MeasurePaint ? Stopwatch.GetTimestamp() : 0;
            PaintContent(pe);
            if (MeasurePaint)
            {
                double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                _paintCount++;
                _paintTotal += ms;
                _paintMax = Math.Max(_paintMax, ms);
                PaintMeasured?.Invoke(ms);
            }
        }
    }
}
