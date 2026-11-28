using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 処理時間の記録（T7）のつなぎ役。記録が ON のときだけ、各処理の時間を PerfLog へ渡す（OFF なら何もしない）。
    /// 1 枚表示の内訳は ShowTiming、記録の書き出しは PerfLog、部品の中（読み込み・目録）は PerfProbe。
    /// </summary>
    public partial class FormMain
    {
        private long _showRequestedAt;          // 1 枚表示を求められた時刻（Stopwatch の値）
        private object _showRequestedItem;      // そのときの項目
        private int _tileCacheHits;             // タイルの 1 ページで、縮めた絵のキャッシュに当たった数
        private ShowTiming _paintPending;       // 差し替えたあと、最初の描画を待っている 1 枚の記録（T31 の D2）
        private bool _paintHooked;              // 画像表示部の描画の知らせを受けているか
        private int _rejectedWhileLoading;      // F14 のモードで、今の読み込みの間に捨てた送りの回数（T31 の D3）

        /// <summary>設定画面の分類「全般」に、処理時間の記録の項目を足す（BuildGeneralPage から）。</summary>
        private void AddPerfSettings(SettingsPage page)
        {
            page.Items.Add(new CheckSetting
            {
                Title = "処理時間を記録する（速さの調べ用）",
                Description = "画像の読み込み・書庫からの取り出し・デコード・描画などにかかった時間を、PontView の隣の log フォルダの perf_日付.tsv に記録します。"
                    + "ファイル・フォルダの名前は書かず、この PC だけで使う鍵で作った ID にします（書庫・画像の形式と大きさ、ドライブの種類は書きます）。"
                    + "表示が遅いときの調べ用です。ふだんは切っておいてください。7 日より古い記録は消します。",
                Get = () => AppSettings.Instance.PerfLogEnabled,
                Set = SetPerfLogEnabled
            });
            var files = new ActionSetting
            {
                Title = "処理時間の記録",
                Description = "タブ区切りの文字なので、メモ帳や表計算ソフトで中身を確かめられます。削除すると、ID を作る鍵も作り直します。",
                Status = PerfLog.DescribeFiles
            };
            files.Buttons.Add(new KeyValuePair<string, Action>("記録を削除...", DeletePerfLogs));
            page.Items.Add(files);
        }

        /// <summary>記録の ON/OFF（すぐ効く）。</summary>
        private void SetPerfLogEnabled(bool enabled)
        {
            AppSettings.Instance.PerfLogEnabled = enabled;
            PerfLog.SetEnabled(enabled);
            pictureBox1.MeasurePaint = PerfLog.Enabled;
        }

        private static void DeletePerfLogs()
        {
            if (MessageBox.Show(Form.ActiveForm, "処理時間の記録をすべて削除しますか（ID を作る鍵も作り直します）。", "記録を削除",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }
            string reason = PerfLog.DeleteAll();
            if (reason != null)
            {
                MessageBox.Show(Form.ActiveForm, reason, "記録を削除", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>1 枚表示を求められた（ShowPicture から）。要求の時刻を覚える。</summary>
        private void NoteShowRequest(object item)
        {
            if (PerfLog.Enabled && !ReferenceEquals(item, _showRequestedItem))
            {
                _showRequestedAt = Stopwatch.GetTimestamp();
                _showRequestedItem = item;
            }
        }

        /// <summary>
        /// 1 枚の読み込みの内訳を始める（LoadAndShowAsync から）。要求した画像なら要求の時刻から、でなければ今から数える。
        /// 設定が変わっていれば先に env を書き直し、区切りの時刻（tLoad〜）を書くようにする（T31）。
        /// </summary>
        private ShowTiming BeginShowTiming(string path, object item)
        {
            _rejectedWhileLoading = 0;
            if (!PerfLog.Enabled)
            {
                return null;
            }
            PerfLog.RecordEnvIfChanged();
            long requested = ReferenceEquals(item, _showRequestedItem) ? _showRequestedAt : Stopwatch.GetTimestamp();
            ShowTiming timing = ShowTiming.Begin(path, item, requested);
            if (timing != null)
            {
                timing.Stages = true;
                timing.Mark("tLoad");
                if (!_paintHooked)
                {
                    pictureBox1.PaintMeasured += OnPaintMeasured;
                    _paintHooked = true;
                }
            }
            return timing;
        }

        /// <summary>その場でのデコード。記録が ON なら、背景での始めと終わりの時刻も残す（T31 の tDec0・tDec1）。</summary>
        private static Task<LoadedPicture> DecodeTimedAsync(ShowTiming timing, byte[] data, CancellationToken token, string name, bool developRaw)
        {
            if (timing == null)
            {
                return PictureLoader.LoadAsync(() => data, token, name, developRaw);
            }
            return timing.TrackDecode(PictureLoader.LoadAsync(() => timing.DecodeInput(data), token, name, developRaw));
        }

        /// <summary>差し替えが済んだ（LoadAndShowAsync から）。静止画・アニメ画像なら、最初の描画を待つ記録にする（T31 の D2）。</summary>
        private void EndUiTiming(ShowTiming timing, LoadedPicture picture)
        {
            if (timing == null)
            {
                return;
            }
            timing.EndUi(picture);
            if (picture?.Video == null)
            {
                _paintPending = timing;
            }
        }

        /// <summary>画像表示部の描画が終わった。差し替えたあとの最初の描画なら、その記録へ渡す。</summary>
        private void OnPaintMeasured(double ms)
        {
            ShowTiming pending = _paintPending;
            _paintPending = null;
            pending?.Painted(ms);
        }

        /// <summary>1 枚の記録を終える（LoadAndShowAsync の finally から）。送りの回数を足して 1 行にする（T31 の D3）。</summary>
        private void FinishShowTiming(ShowTiming timing, string outcome, bool isVideo)
        {
            if (timing == null)
            {
                return;
            }
            timing.Note("during", _requestsWhileLoading);
            if (AppSettings.Instance.PictureLoadMode == PictureLoadMode.WaitShown)
            {
                timing.Note("rejected", _rejectedWhileLoading);
            }
            _ = timing.FinishAsync(outcome, isVideo ? "video" : "show");   // 背景で目録を引き、最初の描画を待って 1 行にする
        }

        /// <summary>先読みのデコードの行（その後が決まったとき: used・dropped・notkept-理由）。</summary>
        private static void RecordDecodeAhead(string path, double ms, string decoder, byte[] data, string result)
        {
            if (!PerfLog.Enabled)
            {
                return;
            }
            var details = new List<(string, object)> { ("result", result), ("decoder", decoder) };
            details.AddRange(ImageFormatProbe.Describe(data));
            PerfLog.Record("decode-ahead", path, ms, PerfProbe.Details(details.ToArray()));
        }

        /// <summary>表示していた画像の描画の合計を 1 行にする（画像を替えるとき。ShowLoadedPicture から）。</summary>
        private void RecordPaintOf(string path)
        {
            _paintPending?.PaintMissed();   // 最初の描画の前に差し替えた・消した（その画像は描かれなかった。T31）
            _paintPending = null;
            if (!PerfLog.Enabled || string.IsNullOrEmpty(path))
            {
                return;
            }
            (int count, double total, double max) = pictureBox1.TakePaintStats();
            if (count > 0)
            {
                PerfLog.Record("paint", path, total, PerfProbe.Details(("count", count), ("max", max),
                    ("scale", pictureBox1.ShownScale), ("loupe", pictureBox1.LoupeEnabled)));
            }
        }

        /// <summary>場所を開いて一覧を出した（ShowLocation から）。</summary>
        private static void RecordOpen(ViewItem location, int count, long loadMs, long totalMs)
        {
            if (!PerfLog.Enabled || location == null)
            {
                return;
            }
            string disk = location is ArchiveItem a ? a.DiskPath : location is ArchiveEntryItem e ? e.Archive.DiskPath : location.FullPath;
            PerfLog.Record("open", location.FullPath, totalMs, PerfProbe.Details(("kind", location.Kind), ("rows", count),
                ("load", loadMs), ("nested", location is ArchiveItem n && n.Outer != null), ("drive", PerfEnvironment.DriveOf(disk))));
        }

        /// <summary>タイル表示の 1 ページを読み終えた（FormMain.TileLoad.cs から）。</summary>
        private void RecordTilePage(List<ListRow> rows, int videos, double ms)
        {
            if (PerfLog.Enabled && rows.Count > 0)
            {
                PerfLog.RecordEnvIfChanged();   // 設定が変わっていれば先に env を書き直す（T31 の D4）
                PerfLog.Record("tile", PathOfTag(rows[0].Tag), ms, PerfProbe.Details(("cells", rows.Count), ("cacheHits", _tileCacheHits),
                    ("videos", videos), ("count", TileCount), ("rejected", _tileRejected)));   // 捨てた送り（F91 の D6）
            }
        }

        /// <summary>タイル表示の動画の 1 コマ（FormMain.TileVideo.cs から）。</summary>
        private static void RecordTileVideo(string path, double ms, string method, bool inArchive, bool ok)
        {
            if (PerfLog.Enabled)
            {
                PerfLog.Record("tile-video", path, ms, PerfProbe.Details(("method", method), ("inArchive", inArchive), ("ok", ok)));
            }
        }
    }
}
