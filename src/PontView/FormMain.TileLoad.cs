using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;
using Timer = System.Windows.Forms.Timer;

namespace PontView
{
    /// <summary>
    /// タイル表示（F90）の読み込み。並べるマスを用意し、1 ページを作る処理（FormMain.TilePage.cs。T30 で並べて作る）を始める。
    /// JPEG・PNG・WebP は原寸を作らずに縮めながら読む（T28）。ページが替わったら読み途中の分を取りやめる。
    /// 縮めた絵はメモリのキャッシュ（TileCache）に覚える。
    /// </summary>
    public partial class FormMain
    {
        private const long TileCacheLimitBytes = 64L * 1024 * 1024;   // 縮めた絵のキャッシュの上限（D7 の考えと同じ 64 MB）

        private readonly TileCache _tileCache = new TileCache(TileCacheLimitBytes);
        private TileCell[] _tileCells = Array.Empty<TileCell>();
        private List<ListRow> _tileRows = new List<ListRow>();
        private CancellationTokenSource _tileCts;
        private Size _tileLoadedCell;   // 読み込んだときのマスの大きさ（大きさが変わったら読み直す）
        private Timer _tileResizeTimer;

        /// <summary>画像表示部の大きさの変化を見張る（マスの大きさが変わったら、落ち着いてから読み直す）。</summary>
        private void InitTileLoad()
        {
            _tileResizeTimer = new Timer { Interval = 300 };
            _tileResizeTimer.Tick += (s, e) =>
            {
                _tileResizeTimer.Stop();
                if (_tileMode && _tileRows.Count > 0 && pictureBox1.TileCellSize != _tileLoadedCell)
                {
                    LoadTiles(_tileRows, true);
                }
            };
            pictureBox1.Resize += (s, e) =>
            {
                if (_tileMode)
                {
                    _tileResizeTimer.Stop();
                    _tileResizeTimer.Start();
                }
            };
        }

        /// <summary>
        /// rows を並べて読み始める。keepThumbs なら、読み直すまで前の絵をそのまま出しておく（大きさを変えたとき）。
        /// </summary>
        private void LoadTiles(List<ListRow> rows, bool keepThumbs = false)
        {
            _tileCts?.Cancel();
            var cts = new CancellationTokenSource();
            _tileCts = cts;
            TileCell[] old = _tileCells;
            var cells = new TileCell[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                cells[i] = new TileCell { Name = rows[i].Name };
                if (keepThumbs && i < old.Length && ReferenceEquals(rows[i], _tileRows[i]))
                {
                    cells[i].Thumb = old[i].Thumb;   // 持ち主を移す
                    cells[i].Mark = old[i].Mark;
                    cells[i].Original = old[i].Original;
                    cells[i].Loading = old[i].Loading;
                    cells[i].Failed = old[i].Failed;
                    old[i].Thumb = null;
                }
            }
            _tileRows = rows;
            _tileCells = cells;
            pictureBox1.ShowTiles(cells, TileCount, TileRightToLeft);
            DisposeTileCells(old);
            _tileLoadedCell = pictureBox1.TileCellSize;
            BeginTileWaiting(cts.Token);   // マスが出そろうまで、表示が済むまで次へ送らないモードでは送りを捨てる（F91）
            _ = LoadTileCellsAsync(rows, cells, _tileLoadedCell, cts.Token);
        }

        /// <summary>並べている分をやめて捨てる（場所を移った・タイル表示を切った）。</summary>
        private void ClearTiles()
        {
            _tileCts?.Cancel();
            _tileCts = null;
            CancelTileWaiting();   // 送りを受け付ける（F91）
            TileCell[] old = _tileCells;
            _tileCells = Array.Empty<TileCell>();
            _tileRows = new List<ListRow>();
            _tileTop = -1;
            _tileShown = 0;
            if (_tileMode)
            {
                pictureBox1.ShowTiles(_tileCells, TileCount, TileRightToLeft);
            }
            DisposeTileCells(old);
        }

        private static void DisposeTileCells(TileCell[] cells)
        {
            foreach (TileCell cell in cells)
            {
                cell.Thumb?.Dispose();
                cell.Thumb = null;
            }
        }

        /// <summary>
        /// 送る向きの次のページの画像を、バイト列だけ先読みしてキャッシュ（T21）に入れる（D8。デコードはしない）。
        /// 同じ書庫の項目は、書庫を 1 回開いてまとめて取り出す（T33）。ページが替わったら取りやめる。
        /// </summary>
        private async Task PrefetchNextTilePageAsync(CancellationToken token)
        {
            List<ListRow> items = GetPageItems();
            int target = TilePageTarget(_tileDirection > 0 ? PageCommand.Next : PageCommand.Prev, items.Count, Math.Max(0, _tileTop), TileCount, _navigator.Loop);
            if (target < 0 || target == _tileTop || token.IsCancellationRequested)
            {
                return;
            }
            int end = Math.Min(items.Count, target + TileCount);
            var sources = new List<ImageSource>();
            for (int i = target; i < end; i++)
            {
                string path = PathOfTag(items[i].Tag);
                if (path != null && !AppSettings.Instance.IsVideo(path))
                {
                    sources.Add(items[i].Tag is ArchiveEntryItem entry ? ImageSource.FromEntry(entry) : ImageSource.FromFile(path));
                }
            }
            if (sources.Count == 0)
            {
                return;
            }
            try
            {
                await _imageLoad.GetManyAsync(sources, (k, bytes, error) =>
                {
                    if (error != null)
                    {
                        AppLog.Warn("FormMain.TileLoad", $"タイルの先読みで読めません: {sources[k].Path}", error);   // 表示するときに、もう一度読んで知らせる
                    }
                }, token, "tile-ahead");   // 記録の role（T7）
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.TileLoad", "タイルの先読みをまとめて読めない", ex);
            }
        }

        /// <summary>
        /// マスの大きさに縮めながら読む（タイルのスレッドで呼ぶ。T28 の D2）。対象外なら Thumb が null。
        /// 読めなければ Error に例外を入れて返す（呼ぶ側が今の道で読み直す。D6）。
        /// </summary>
        private static (Bitmap Thumb, Size Original, string Decoder, Exception Error) DecodeTileFast(byte[] data, Size cellSize)
        {
            try
            {
                Bitmap thumb = StillImageDecoder.DecodeToFit(data, cellSize, out Size original, out string decoder);
                return (thumb, original, decoder, null);
            }
            catch (Exception ex)
            {
                return (null, Size.Empty, null, ex);
            }
        }

        /// <summary>並べたタイルを、画面に描いている大きさのまま 1 枚の絵にしてクリップボードへ（4.6）。</summary>
        private void CopyTiles()
        {
            try
            {
                using Bitmap bitmap = pictureBox1.RenderTiles();
                if (bitmap == null || _tileShown == 0)
                {
                    return;
                }
                Clipboard.SetImage(bitmap);
                _statusLabel.Text = "並べた画像をコピーしました";
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.TileLoad", "並べた画像をコピーできません", ex);
                _statusLabel.Text = $"画像をコピーできません: {ex.Message}";
            }
        }

        /// <summary>縦横比を保ってマスに収まる大きさに縮めた写しを作る（元より大きくはしない）。</summary>
        private static Bitmap ShrinkToCell(Image image, Size cell)
        {
            Size fit = StillImageDecoder.FitSize(image.Size, cell);   // 縮めながら読むとき（T28）と同じ大きさ
            int w = fit.Width;
            int h = fit.Height;
            var thumb = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, new Rectangle(0, 0, w, h));
            }
            return thumb;
        }
    }
}
