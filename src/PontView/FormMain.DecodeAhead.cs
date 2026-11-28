using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 1 枚表示の先読みのデコード（F59 の D7・T29）。進む向きの先の画像（設定の枚数まで）を同時にデコードして持ち、表示の側へ渡す。
    /// デコード中のものは、表示の側が作り直さずに待って使う。直前に表示していた静止画も 1 枚持つ（1 枚戻るとき。T29 の D9）。
    /// 持ち物の出し入れは UI のスレッドだけで行う（背景で動くのはバイト列の読み込みとデコードだけ）。
    /// </summary>
    public partial class FormMain
    {
        private const long MaxDecodedPixels = 50_000_000;   // これを超える画像はデコード済みで持たない（巨大画像。F59 の D7）

        /// <summary>デコードまでして持っている画像。持ち主を表示へ移したら、表示の側が破棄する。</summary>
        private sealed class DecodedPicture
        {
            public string Path;
            public ImageBytes Bytes;
            public LoadedPicture Picture;
            public double DecodeMs;   // デコードにかかった時間（処理時間の記録。T7）
            public bool Waited;       // 表示の側が、デコード中のものを待って受け取った
            public double WaitMs;     // そのとき待った時間
            public bool Behind;       // 直前に表示していた画像（先読みでデコードしたものではない。D9）
        }

        private enum DecodeJobState { Reading, Decoding, Done }

        /// <summary>先の 1 枚のデコードの仕事（T29 の 5.1）。</summary>
        private sealed class DecodeJob
        {
            public string Path;
            public ImageSource Source;
            public string Name;
            public DecodeJobState State;
            public bool Wanted = true;   // false: 範囲から外れた（出来上がったら捨てる。D3）
            public bool Claimed;         // 表示の側が持ち主になった（出来上がったら渡す。D1）
            public readonly CancellationTokenSource Cts = new CancellationTokenSource();   // 読み込み中だけ効く（デコードは止められない）
            public Task<DecodedPicture> Task;
            public DecodedPicture Result;   // 済みで持っているもの
        }

        private readonly Dictionary<string, DecodeJob> _decodeJobs = new Dictionary<string, DecodeJob>();
        private DecodedPicture _behind;      // 直前に表示していた静止画（D9）
        private ImageBytes _shownBytes;      // 表示中の画像のバイト列（次の差し替えで直前の画像として持つため。D9）
        private int _requestsWhileLoading;   // 今の表示の読み込みの間に、別の画像へ送られた回数（D4）

        /// <summary>今の設定とメモリで、デコードまでしておく枚数（空き実メモリが 1 GB を切ったら 0。F59 の D7）。</summary>
        private int DecodeAheadCount()
        {
            var st = AppSettings.Instance;
            return st.PrefetchEnabled ? _imageLoad.AllowedDecodeAhead(Math.Clamp(st.PrefetchDecode, 0, 2)) : 0;
        }

        /// <summary>表示の要求を受けたとき（ShowPicture から。_desiredItem を替える前）。読み込み中に別の画像へ送られた回数を数える（D4）。</summary>
        private void NoteRequestWhileLoading(string path)
        {
            if (_loadingPicture && path != PathOfTag(_desiredItem))
            {
                _requestsWhileLoading++;
            }
        }

        /// <summary>
        /// 表示を差し替えた直後（失敗を出した直後）に呼ぶ（D5）。持ち物を整理し、足りない先の画像のデコードを同時に始める（D6）。
        /// 残すのは、先の n 枚と、表示がこれから読む画像（D2）。前の読み込みの間に n 回より多く送られていたら、新しくは始めない（D4）。
        /// </summary>
        private void StartDecodeAhead()
        {
            int count = DecodeAheadCount();
            List<(string Path, ImageSource Source, string Name)> targets = _decodeTargets.Take(count).ToList();
            var keep = new HashSet<string>(targets.Select(t => t.Path));
            string desired = PathOfTag(_desiredItem);
            if (desired != null && desired != _shownPath)
            {
                keep.Add(desired);   // 完了優先で前の表示を待つ間に送られた画像（次に表示する）は捨てない
            }
            if (count == 0)
            {
                DropBehind();   // 先読みを切った・空き実メモリが少ない（D10）
            }

            // 範囲から外れたものをやめる・捨てる。範囲に戻ったデコード中のものは、また持つ
            foreach (DecodeJob job in _decodeJobs.Values.ToList())
            {
                if (keep.Contains(job.Path))
                {
                    job.Wanted = true;
                }
                else
                {
                    CancelDecodeJob(job);
                }
            }
            if (_requestsWhileLoading > count)
            {
                Debug.WriteLine($"[T29] 速く送られている（読み込みの間に {_requestsWhileLoading} 回）ので、先読みのデコードを新しく始めない");
                return;
            }

            // 足りないものを始める（同時に。読み込みは ImageLoadService が 1 つずつにする）
            foreach (var target in targets)
            {
                if (!_decodeJobs.ContainsKey(target.Path) && target.Path != _shownPath && target.Path != _behind?.Path)
                {
                    var job = new DecodeJob { Path = target.Path, Source = target.Source, Name = target.Name, State = DecodeJobState.Reading };
                    _decodeJobs[job.Path] = job;
                    job.Task = RunDecodeJobAsync(job);
                }
            }
        }

        /// <summary>範囲から外れた仕事をやめる（D3）。読み込み中なら取り消し、デコード中なら出来上がってから捨て、済みなら捨てる。</summary>
        private void CancelDecodeJob(DecodeJob job)
        {
            switch (job.State)
            {
                case DecodeJobState.Reading:
                    _decodeJobs.Remove(job.Path);
                    job.Cts.Cancel();   // デコードは始めない（記録は仕事の側で skipped）
                    break;
                case DecodeJobState.Decoding:
                    job.Wanted = false;   // 止められない。それまでに表示の側が求めたら使う
                    break;
                default:
                    _decodeJobs.Remove(job.Path);
                    DecodedPicture d = job.Result;
                    RecordDecodeAhead(d.Path, d.DecodeMs, d.Picture.Decoder, d.Bytes.Data, "dropped");
                    d.Picture.Dispose();
                    Debug.WriteLine($"[F59] デコード済みを捨てた（範囲の外）: {System.IO.Path.GetFileName(d.Path)}");
                    break;
            }
        }

        /// <summary>
        /// 1 枚の仕事: バイト列を得て（先読みの番。表示の読み込みが先）、背景でデコードする。UI のスレッドで始め、続きも UI のスレッドで動く。
        /// 表示の側が持ち主なら必ず渡す（大きくても・静止画でなくても。D10）。そうでなければ静止画だけを持つ。
        /// </summary>
        private async Task<DecodedPicture> RunDecodeJobAsync(DecodeJob job)
        {
            ImageBytes bytes = await GetAheadBytesAsync(job);
            if (bytes == null || job.Cts.IsCancellationRequested || IsDisposed)
            {
                ForgetDecodeJob(job);
                if (job.Cts.IsCancellationRequested)
                {
                    RecordDecodeAhead(job.Path, 0, null, null, "skipped");   // 追い越した。デコードは始めない（D3）
                    Debug.WriteLine($"[T29] デコードの先読みを始める前にやめた: {System.IO.Path.GetFileName(job.Path)}");
                }
                return null;
            }
            job.State = DecodeJobState.Decoding;
            double decodeMs = 0;   // 背景でのデコードだけの時間（UI のスレッドへ戻るまでの待ちは入れない。T7 の記録の意味を保つ）
            LoadedPicture picture;
            try
            {
                picture = await Task.Run(() =>
                {
                    long started = Stopwatch.GetTimestamp();
                    try
                    {
                        return PictureLoader.Decode(bytes.Data, job.Name);   // 破損の判定は始めない（表示したときだけ。F59 の D11）
                    }
                    finally
                    {
                        decodeMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    }
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[F59] デコードの先読みに失敗（表示のときに知らせる）: {System.IO.Path.GetFileName(job.Path)} {ex.GetType().Name}");
                RecordDecodeAhead(job.Path, decodeMs, null, bytes.Data, "failed");
                ForgetDecodeJob(job);
                return null;
            }
            job.State = DecodeJobState.Done;
            var result = new DecodedPicture { Path = job.Path, Bytes = bytes, Picture = picture, DecodeMs = decodeMs };
            if (job.Claimed)
            {
                return result;   // 表示の側が待っている
            }
            string reason = !job.Wanted || IsDisposed ? "範囲が変わった"
                : picture.Playback != null || picture.Image == null ? "静止画でない"
                : (long)picture.Image.Width * picture.Image.Height > MaxDecodedPixels ? "5,000 万画素を超える" : null;
            if (reason != null)
            {
                RecordDecodeAhead(job.Path, result.DecodeMs, picture.Decoder, bytes.Data, "notkept-" + reason);
                picture.Dispose();
                ForgetDecodeJob(job);
                Debug.WriteLine($"[F59] デコード済みで持たない（{reason}）: {System.IO.Path.GetFileName(job.Path)}");
                return null;
            }
            job.Result = result;
            Debug.WriteLine($"[F59] デコード済みで持つ: {System.IO.Path.GetFileName(job.Path)} {picture.Image.Width}x{picture.Image.Height} {decodeMs:0} ms");
            return result;
        }

        /// <summary>先読みとしてバイト列を得る。取り消し・読めないときは null（読めないことは表示のときに知らせる）。</summary>
        private async Task<ImageBytes> GetAheadBytesAsync(DecodeJob job)
        {
            try
            {
                return await _imageLoad.GetAheadAsync(job.Source, job.Cts.Token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.DecodeAhead", $"デコードの先読みのバイト列を読めない（表示のときに知らせる）: {job.Path}", ex);
                return null;
            }
        }

        /// <summary>仕事を持ち物の一覧から外す（まだその仕事が載っていれば）。</summary>
        private void ForgetDecodeJob(DecodeJob job)
        {
            if (_decodeJobs.TryGetValue(job.Path, out DecodeJob listed) && listed == job)
            {
                _decodeJobs.Remove(job.Path);
            }
        }

        /// <summary>先読みが今この画像をデコードしているか（表示の側が二重にデコードしたかを記録で見るため。T7 の aheadBusySame）。</summary>
        private bool IsDecodingAhead(string path)
        {
            return _decodeJobs.TryGetValue(path, out DecodeJob job) && job.State == DecodeJobState.Decoding;
        }

        /// <summary>
        /// 表示する画像を、先読みの持ち物から受け取る（D1・D9）。済みならすぐ、デコード中なら出来上がるのを待つ。読み込み中なら、
        /// その先読みをやめて null（表示の側が読む）。元のファイルが変わっていたら捨てて null。「元画像を表示」（F67）のときは使わない。
        /// </summary>
        private async Task<DecodedPicture> ClaimDecodedAsync(string path, object item, bool developRaw, CancellationToken token)
        {
            if (developRaw)
            {
                return null;
            }
            DecodedPicture ready = TakeBehind(path);
            if (ready == null && _decodeJobs.TryGetValue(path, out DecodeJob job))
            {
                _decodeJobs.Remove(path);   // 持ち主を表示へ（整理で捨てられないように）
                if (job.State == DecodeJobState.Reading)
                {
                    job.Cts.Cancel();   // 表示の読み込みを先にする（デコードは始まっていない）
                    return null;
                }
                job.Claimed = true;
                ready = job.Result ?? await WaitDecodeJobAsync(job, token);
            }
            if (ready == null)
            {
                return null;
            }
            ImageSource source = item is ArchiveEntryItem entry ? ImageSource.FromEntry(entry) : ImageSource.FromFile(path);
            ImageKey now = await _imageLoad.KeyOfAsync(source);
            if (!now.Equals(ready.Bytes.Key))
            {
                ready.Picture.Dispose();
                Debug.WriteLine($"[F59] デコード済みを捨てた（元のファイルが変わった）: {System.IO.Path.GetFileName(path)}");
                return null;
            }
            Debug.WriteLine($"[F59] デコード済みの当たり（{(ready.Behind ? "直前の画像" : ready.Waited ? $"デコード中を {ready.WaitMs:0} ms 待った" : "済み")}）: {System.IO.Path.GetFileName(path)}");
            if (!ready.Behind)
            {
                RecordDecodeAhead(path, ready.DecodeMs, ready.Picture.Decoder, ready.Bytes.Data, "used");
            }
            if (ready.Picture.IntegrityCheck == null)
            {
                ready.Picture.StartIntegrityCheck(ready.Bytes.Data, false);   // 破損の判定は表示したときに始める（B16。F59 の D11）
            }
            return ready;
        }

        /// <summary>デコード中の仕事が出来上がるのを待つ。表示を取り消したら null を返し、出来上がった絵はあとで捨てる。</summary>
        private async Task<DecodedPicture> WaitDecodeJobAsync(DecodeJob job, CancellationToken token)
        {
            var watch = Stopwatch.StartNew();
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => cancelled.TrySetResult(true)))
            {
                await Task.WhenAny(job.Task, cancelled.Task);
            }
            if (!job.Task.IsCompleted)
            {
                _ = DisposeWhenDoneAsync(job);
                return null;
            }
            DecodedPicture result = await job.Task;   // 仕事の側は例外を返さない（失敗は null）
            if (result != null)
            {
                result.Waited = true;
                result.WaitMs = watch.Elapsed.TotalMilliseconds;
            }
            return result;
        }

        /// <summary>表示を取り消したあとに出来上がった絵を捨てる。</summary>
        private async Task DisposeWhenDoneAsync(DecodeJob job)
        {
            DecodedPicture late = await job.Task;
            if (late != null)
            {
                RecordDecodeAhead(late.Path, late.DecodeMs, late.Picture.Decoder, late.Bytes.Data, "notkept-表示を取り消した");
                late.Picture.Dispose();
            }
        }

        /// <summary>
        /// 差し替えで外した画像を、直前の画像として持つか（ShowLoadedPicture から。D9）。持ったら true（呼ぶ側は破棄しない）。
        /// 持つのは、設定の枚数が 1 以上・空き実メモリが 1 GB 以上・5,000 万画素以下・RAW でない静止画のとき。前に持っていたものは捨てる。
        /// </summary>
        private bool KeepAsBehind(LoadedPicture old)
        {
            DropBehind();
            bool keep = old != null && _shownPath != null && _shownBytes != null && old.Playback == null && old.Image != null
                && old.Message == null && old.Decoder != "raw" && (long)old.Image.Width * old.Image.Height <= MaxDecodedPixels
                && DecodeAheadCount() > 0;
            if (!keep)
            {
                return false;
            }
            _behind = new DecodedPicture { Path = _shownPath, Bytes = _shownBytes, Picture = old, Behind = true };
            return true;
        }

        /// <summary>直前の画像がこの画像なら取り出す（持ち主を表示の側へ移す）。</summary>
        private DecodedPicture TakeBehind(string path)
        {
            DecodedPicture behind = _behind;
            if (behind == null || behind.Path != path)
            {
                return null;
            }
            _behind = null;
            return behind;
        }

        private void DropBehind()
        {
            if (_behind != null)
            {
                Debug.WriteLine($"[T29] 直前の画像を捨てた: {System.IO.Path.GetFileName(_behind.Path)}");
                _behind.Picture.Dispose();
                _behind = null;
            }
        }

        /// <summary>先読みのデコードをすべてやめ、持ち物を捨てる（ClearPrefetch から。表示を消した・場所を離れた・設定を OFF にした）。</summary>
        private void ClearDecodeAhead()
        {
            foreach (DecodeJob job in _decodeJobs.Values.ToList())
            {
                CancelDecodeJob(job);
            }
            DropBehind();
            _shownBytes = null;
        }
    }
}
