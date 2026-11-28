using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// タイル表示（F90 の D6）の動画の 1 コマ。1 枚表示で動画を止めたまま開いたときと同じ最初のフレームを、同じ基準で取り出す:
    /// VLC を使う設定で VLC があれば VLC（書庫の中の動画も。上限とメモリの判定は 1 枚表示と同じ）、無ければ Windows の標準
    /// （Media Foundation。書庫の外のファイルだけ）。背景で 1 本ずつ開き、1 コマ受け取ったらすぐ閉じて、取れた順に出す。
    /// </summary>
    public partial class FormMain
    {
        private bool _vlcFrameWarned, _mfFrameWarned, _archiveFrameWarned;

        /// <summary>動画のマスに、1 つずつ 1 コマを入れる。取れなければ仮の絵のまま。</summary>
        private async Task LoadTileVideosAsync(List<ListRow> rows, TileCell[] cells, List<int> videos, Size cellSize, CancellationToken token)
        {
            string vlcDirectory = AppSettings.Instance.UseVlc ? VlcLocator.Find(out _) : null;   // 1 枚表示と同じく、設定で使わないなら探さない
            foreach (int i in videos)
            {
                ListRow row = rows[i];
                string path = PathOfTag(row.Tag);
                string key = TileCache.KeyOf(path, row.Modified, row.Size, cellSize);
                Bitmap thumb = _tileCache.TryGetCopy(key, out _, out Size original);
                if (thumb == null)
                {
                    try
                    {
                        using Bitmap raw = await GetVideoFrameAsync(row, path, vlcDirectory, cellSize, token);
                        if (raw == null)
                        {
                            continue;   // 取れなかった（仮の絵のまま）
                        }
                        original = raw.Size;
                        thumb = ShrinkToCell(raw, cellSize);
                        _tileCache.Add(key, thumb, TileMark.Video, original);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
                if (token.IsCancellationRequested || IsDisposed)
                {
                    thumb.Dispose();
                    return;
                }
                cells[i].Thumb = thumb;
                cells[i].Original = original;
                pictureBox1.InvalidateTile(i);
            }
        }

        /// <summary>1 本の最初のフレーム。取れなければ null（失敗の警告は、種類ごとにログに 1 度だけ）。</summary>
        private async Task<Bitmap> GetVideoFrameAsync(ListRow row, string path, string vlcDirectory, Size cellSize, CancellationToken token)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            Bitmap frame = null;
            try
            {
                frame = await GetVideoFrameCoreAsync(row, path, vlcDirectory, cellSize, token);
                return frame;
            }
            finally
            {
                RecordTileVideo(path, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    vlcDirectory != null ? "vlc" : "mf", row.Tag is ArchiveEntryItem, frame != null);   // 処理時間の記録（T7）
            }
        }

        private async Task<Bitmap> GetVideoFrameCoreAsync(ListRow row, string path, string vlcDirectory, Size cellSize, CancellationToken token)
        {
            if (row.Tag is ArchiveEntryItem entry)
            {
                return vlcDirectory != null ? await GetArchiveVideoFrameAsync(entry, vlcDirectory, cellSize, token) : null;   // 書庫の中は VLC のときだけ（1 枚表示と同じ）
            }
            try
            {
                if (vlcDirectory != null)
                {
                    return await Task.Run(() => VlcFrameGrabber.Grab(vlcDirectory, path, null, cellSize, token), token);
                }
                return await Task.Run(() => MfFrameGrabber.Grab(path, token), token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (vlcDirectory != null)
                {
                    WarnOnce(ref _vlcFrameWarned, $"VLC で動画の 1 コマを取り出せません（以後は記録しません）: {path}", ex);
                }
                else
                {
                    WarnOnce(ref _mfFrameWarned, $"Windows の標準の方法で動画の 1 コマを取り出せません（以後は記録しません）: {path}", ex);
                }
                return null;
            }
        }

        /// <summary>
        /// 書庫の中の動画の最初のフレーム（VLC）。取り出してよいかは 1 枚表示と同じ判定で、すぐ取り出せるものだけ
        /// （大きすぎる・メモリの空きが少ないものは仮の絵のまま。タイル表示では再生の操作を待たない）。取り出したバイト列はすぐ手放す。
        /// </summary>
        private async Task<Bitmap> GetArchiveVideoFrameAsync(ArchiveEntryItem entry, string vlcDirectory, Size cellSize, CancellationToken token)
        {
            try
            {
                ArchiveVideoLoader.Plan plan = await ArchiveVideoLoader.MakePlanAsync(entry);
                if (plan.Decision != ArchiveVideoLoader.Decision.Load || token.IsCancellationRequested)
                {
                    return null;
                }
                byte[] bytes = await ArchiveVideoLoader.ReadAsync(entry, token);
                if (bytes == null || token.IsCancellationRequested)
                {
                    return null;
                }
                return await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes, false);
                    return VlcFrameGrabber.Grab(vlcDirectory, null, stream, cellSize, token);
                }, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WarnOnce(ref _archiveFrameWarned, $"書庫の中の動画の 1 コマを取り出せません（以後は記録しません）: {entry.FullPath}", ex);
                return null;
            }
        }

        /// <summary>動画ごとに出すと多すぎる警告を、1 度だけログに残す。</summary>
        private static void WarnOnce(ref bool warned, string message, Exception ex)
        {
            if (!warned)
            {
                warned = true;
                AppLog.Warn("FormMain.TileVideo", message, ex);
            }
        }
    }
}
