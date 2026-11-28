using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PontView
{
    /// <summary>
    /// 読み込み済みの画像。静止画は Image、アニメ画像（GIF・アニメ WebP）は Animation、動画は Video と VideoView を持つ（F18）。
    /// 再生できないときは Message（画像表示部に出す理由）だけを持つ。一緒に破棄する。
    /// </summary>
    public sealed class LoadedPicture : IDisposable
    {
        /// <summary>静止画。アニメ画像のときは null。</summary>
        public Image Image { get; private set; }

        /// <summary>
        /// デコードの方法（処理時間の記録。T7）。wic（JPEG・PNG〔T28〕と WIC だけで読む形式）・skia（WebP・プログレッシブの JPEG）・
        /// gdi・gdi-retry（WIC・Skia で読めず GDI+ で読み直した。T28）・wic-avif・raw・anim。動画・知らせは null。
        /// </summary>
        public string Decoder { get; internal set; }

        /// <summary>アニメ画像のプレーヤー。静止画のときは null。</summary>
        public AnimatedImagePlayback Animation { get; private set; }

        /// <summary>動画のプレーヤーと、映像を描く部品（画像表示部に重ねる）。動画でなければ null。</summary>
        public IPlayback Video { get; private set; }
        public System.Windows.Forms.Control VideoView { get; private set; }

        /// <summary>画像表示部に出す知らせ（動画を再生できない理由など）。無ければ null。</summary>
        public string Message { get; private set; }

        /// <summary>カメラの RAW のとき、元の大きさ（向きを当てたあと）。RAW でなければ Size.Empty（F67）。</summary>
        public Size RawOriginalSize { get; private set; }

        /// <summary>RAW の埋め込みのプレビューを出している（「元画像を表示」で現像できる。F67 の D10）。</summary>
        public bool IsRawPreview { get; private set; }

        /// <summary>RAW を現像して縮めて持っている（F67 の D5）。</summary>
        public bool IsRawScaled { get; private set; }

        /// <summary>RAW を読んだ結果から作る（F67）。</summary>
        internal static LoadedPicture FromRaw(WicRawDecoder.Result raw)
        {
            return new LoadedPicture(raw.Bitmap) { RawOriginalSize = raw.OriginalSize, IsRawPreview = raw.IsPreview, IsRawScaled = raw.IsScaled };
        }

        /// <summary>
        /// 表示に使ったバイト列の、途切れの判定（背景で動いている。B16）。調べないとき（設定が OFF・対象外の形式）は null。
        /// 呼ぶ側は、表示を済ませてから待つ。
        /// </summary>
        public Task<ImageProblem> IntegrityCheck { get; private set; }

        /// <summary>途切れの判定を、デコードに使ったバイト列で背景で始める（設定が ON で、調べられる形式のときだけ。B16）。</summary>
        internal void StartIntegrityCheck(byte[] bytes, bool large)
        {
            if (!AppSettings.Instance.CheckImageIntegrity || !ImageIntegrity.CanCheck(bytes))
            {
                return;
            }
            IntegrityCheck = Task.Run(() =>
            {
                ImageProblem problem = ImageIntegrity.Check(bytes);
                if (large)
                {
                    GC.Collect();   // バイト列は判定が終わるまで持っているので、大きなものは判定のあとに回収を促す
                }
                return problem;
            });
        }

        public LoadedPicture(Image image)
        {
            Image = image;
        }

        public LoadedPicture(AnimatedImagePlayback animation)
        {
            Animation = animation;
        }

        public LoadedPicture(IPlayback video, System.Windows.Forms.Control view)
        {
            Video = video;
            VideoView = view;
        }

        /// <summary>表示するものが無く、知らせだけを出す。</summary>
        public static LoadedPicture FromMessage(string message)
        {
            return new LoadedPicture((Image)null) { Message = message };
        }

        /// <summary>再生できるもの（アニメ画像・動画）のプレーヤー。静止画・知らせだけなら null。</summary>
        public IPlayback Playback => (IPlayback)Animation ?? Video;

        public void Dispose()
        {
            Image?.Dispose();
            Image = null;
            Animation?.Dispose();
            Animation = null;
            Video?.Dispose();   // 映像の部品も、プレーヤーが破棄する
            Video = null;
            VideoView = null;
        }
    }

    /// <summary>
    /// 画像ファイルを背景スレッドで読み込む。ファイルは読み切って閉じるので、表示中の画像をロックしない（B15）。
    /// 静止画は描画できる状態（デコード済み）にしてから返すので、UI スレッドで重いデコードをしない。
    /// JPEG・PNG は WIC、プログレッシブの JPEG は Skia で読み、読めなければ GDI+ で読み直す（T28）。
    /// </summary>
    public static class PictureLoader
    {
        /// <summary>このバイト数以上の画像は、デコードのあとにメモリの回収を促す（64MB）。</summary>
        private const int LargeBytes = 64 * 1024 * 1024;

        /// <summary>
        /// 画像を読み込む。取り消されたら null を返す（高速なページ送りで毎回例外が出ないよう、例外は使わない）。
        /// 壊れた画像などの失敗は、そのまま例外として呼び出し側へ返す。
        /// </summary>
        /// <param name="developRaw">true なら、カメラの RAW をプレビューを見ずに現像する（「元画像を表示」。F67 の D10）</param>
        public static Task<LoadedPicture> LoadAsync(string path, CancellationToken token, bool developRaw = false)
        {
            return LoadAsync(() => File.ReadAllBytes(path), token, path, developRaw);   // 読み切って閉じる
        }

        /// <summary>
        /// 画像のバイト列を返す関数（ファイルの読み込み、書庫からの取り出しなど）を背景で呼び、画像にする。
        /// 取り消されたら null を返す。
        /// </summary>
        /// <param name="name">ファイル名かパス（拡張子で、OS のコーデック〔WIC〕で読むかを決める。B25）。分からなければ null</param>
        /// <param name="developRaw">true なら、カメラの RAW をプレビューを見ずに現像する（F67 の D10）</param>
        public static Task<LoadedPicture> LoadAsync(Func<byte[]> readBytes, CancellationToken token, string name = null, bool developRaw = false)
        {
            return Task.Run(() => Load(readBytes, token, name, true, developRaw));
        }

        /// <summary>
        /// バイト列を、表示と同じ経路でデコードしてみる（まとめてのチェック。F8）。途切れの判定は始めない。
        /// 失敗は例外のまま返す。呼ぶ側は、返したものをすぐ破棄する。背景のスレッドで呼ぶ。
        /// </summary>
        internal static LoadedPicture Decode(byte[] bytes, string name)
        {
            return Load(() => bytes, CancellationToken.None, name, false, false);
        }

        /// <param name="checkIntegrity">true なら、デコードのあとに途切れの判定を背景で始める（設定が ON のとき。B16）</param>
        private static LoadedPicture Load(Func<byte[]> readBytes, CancellationToken token, string name, bool checkIntegrity, bool developRaw)
        {
            if (token.IsCancellationRequested)
            {
                return null;
            }
            byte[] bytes = readBytes();
            if (bytes == null || token.IsCancellationRequested)
            {
                return null;   // 取り消された（読み込み関数が null を返した場合を含む）
            }

            bool large = bytes.Length >= LargeBytes;

            // GIF・WebP は、2 フレーム以上ならアニメ画像として SkiaSharp で再生する（F18）。再生しない設定なら最初のフレームの静止画（F35）
            if (AppSettings.Instance.PlayAnimation && (SkiaImageDecoder.IsGif(bytes) || SkiaImageDecoder.IsWebP(bytes)))
            {
                AnimatedImagePlayback animation = AnimatedImagePlayback.TryCreate(bytes);
                if (animation != null)
                {
                    var animated = new LoadedPicture(animation) { Decoder = "anim" };
                    if (checkIntegrity)
                    {
                        animated.StartIntegrityCheck(bytes, large);
                    }   // 表示のあと、背景で途切れを調べる（B16）
                    bytes = null;
                    if (large)
                    {
                        GC.Collect();
                    }
                    if (token.IsCancellationRequested)
                    {
                        animated.Dispose();
                        return null;
                    }
                    return animated;
                }
            }

            // WebP は GDI+ が読めないので、SkiaSharp でデコードする（B10）
            if (SkiaImageDecoder.IsWebP(bytes))
            {
                try
                {
                    Bitmap webp = SkiaImageDecoder.DecodeFirstFrame(bytes);
                    if (token.IsCancellationRequested)
                    {
                        webp.Dispose();
                        return null;
                    }
                    return new LoadedPicture(webp) { Decoder = "skia" };
                }
                finally
                {
                    bytes = null;
                    if (large)
                    {
                        GC.Collect();
                    }
                }
            }

            // AVIF と、WIC でしか読まない拡張子（JPEG XR・HEIF など）は、OS のコーデック（WIC）で読む（B25）
            string ext = string.IsNullOrEmpty(name) ? null : Path.GetExtension(name).ToLowerInvariant();
            bool avif = WicImageDecoder.IsAvif(bytes);
            if (avif || (AppSettings.Instance.UseWicCodecs && WicCodecs.IsWicOnly(ext)))
            {
                if (!avif && WicCodecs.IsRawExtension(ext))
                {
                    return LoadRaw(bytes, ext, developRaw, large, token);   // カメラの RAW（F67）
                }
                return LoadWithWic(bytes, ext, avif, large, token);
            }

            // JPEG・PNG は WIC で、プログレッシブの JPEG は Skia で原寸に読む（T28。絵は GDI+ と同じで速い）。対象外なら下の GDI+ で読む
            Exception fastError = null;
            try
            {
                Bitmap fast = StillImageDecoder.DecodeFull(bytes, out string fastDecoder);
                if (fast != null)
                {
                    return FinishFast(fast, fastDecoder, bytes, token, checkIntegrity, large);
                }
            }
            catch (Exception ex)
            {
                fastError = ex;   // 今の GDI+ で読み直す（T28 の D6）
            }

            var stream = new MemoryStream(bytes, false);
            Image source = null;
            try
            {
                source = Image.FromStream(stream, false, true);
                if (token.IsCancellationRequested)
                {
                    return null;
                }

                // デコード済みのコピーを作り、元のストリームとの結び付きを切る
                var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
                copy.SetResolution(source.HorizontalResolution, source.VerticalResolution);
                using (Graphics g = Graphics.FromImage(copy))
                {
                    g.DrawImage(source, 0, 0, source.Width, source.Height);
                }
                copy.RotateFlip(GetExifRotation(source));   // EXIF の向きを反映する（B11）
                var picture = new LoadedPicture(copy) { Decoder = fastError == null ? "gdi" : "gdi-retry" };
                if (fastError != null)
                {
                    AppLog.Warn("PictureLoader", $"[T28] WIC・Skia で読めないので、GDI+ で読み直した: {name}", fastError);
                }
                if (checkIntegrity)
                {
                    picture.StartIntegrityCheck(bytes, large);   // 表示のあと、背景で途切れを調べる（B16）
                }
                return picture;
            }
            finally
            {
                if (source != null)
                {
                    source.Dispose();
                }
                if (stream != null)
                {
                    stream.Dispose();
                }
                bytes = null;
                if (large)
                {
                    // 大きなバイト列（LOH）は、世代ごとの回収を待つと、使い終わっても長く残る。
                    // 巨大な画像を続けて表示してもメモリが膨らまないよう、デコードのあとに回収を促す
                    GC.Collect();
                }
            }
        }

        /// <summary>
        /// WIC・Skia で読めた原寸の絵を返す形にする（T28）。取り消されていれば捨てて null。
        /// 破損の判定（B16）と、大きなバイト列のあとの回収は、GDI+ の道と同じ。
        /// </summary>
        private static LoadedPicture FinishFast(Bitmap bitmap, string decoder, byte[] bytes, CancellationToken token, bool checkIntegrity, bool large)
        {
            if (large)
            {
                GC.Collect();
            }
            if (token.IsCancellationRequested)
            {
                bitmap.Dispose();
                return null;
            }
            var picture = new LoadedPicture(bitmap) { Decoder = decoder };
            if (checkIntegrity)
            {
                picture.StartIntegrityCheck(bytes, large);   // 表示のあと、背景で途切れを調べる（B16）
            }
            return picture;
        }

        /// <summary>WIC で 1 枚目を読む。コーデックが無いときは、画像表示部に理由を出す（D7・D8。落とさない）。</summary>
        private static LoadedPicture LoadWithWic(byte[] bytes, string ext, bool avif, bool large, CancellationToken token)
        {
            System.Diagnostics.Debug.WriteLine($"[B25] WIC で読む {ext}（AVIF: {avif}）");   // 確かめ用（今の形式が WIC に回らないこと）
            try
            {
                Bitmap bitmap = WicImageDecoder.DecodeFirstFrame(bytes, ext, avif);
                if (token.IsCancellationRequested)
                {
                    bitmap.Dispose();
                    return null;
                }
                return new LoadedPicture(bitmap) { Decoder = avif ? "wic-avif" : "wic" };
            }
            catch (CodecMissingException ex)
            {
                return LoadedPicture.FromMessage(ex.Message);   // ログは形式ごとに 1 度だけ（WicImageDecoder）
            }
            finally
            {
                if (large)
                {
                    GC.Collect();
                }
            }
        }

        /// <summary>カメラの RAW を読む（F67）。コーデックが無いときは、画像表示部に理由を出す（D8。落とさない）。</summary>
        private static LoadedPicture LoadRaw(byte[] bytes, string ext, bool develop, bool large, CancellationToken token)
        {
            var st = AppSettings.Instance;
            try
            {
                WicRawDecoder.Result raw = WicRawDecoder.Decode(bytes, ext, develop, st.RawUsePreview, Math.Clamp(st.RawPreviewMinSize, 500, 20000));
                if (token.IsCancellationRequested)
                {
                    raw.Bitmap.Dispose();   // 現像は途中で止められないので、終わってから捨てる（D9）
                    return null;
                }
                LoadedPicture picture = LoadedPicture.FromRaw(raw);
                picture.Decoder = "raw";
                return picture;
            }
            catch (CodecMissingException ex)
            {
                return LoadedPicture.FromMessage(ex.Message);   // ログは形式ごとに 1 度だけ
            }
            finally
            {
                if (large)
                {
                    GC.Collect();
                }
            }
        }

        /// <summary>
        /// EXIF の向き（Orientation、0x0112）を、画像を正しい向きにするための回転・反転に変える。
        /// 情報が無い・1 のときは何もしない。
        /// </summary>
        private static RotateFlipType GetExifRotation(Image image)
        {
            const int OrientationTag = 0x0112;
            try
            {
                if (Array.IndexOf(image.PropertyIdList, OrientationTag) < 0)
                {
                    return RotateFlipType.RotateNoneFlipNone;
                }
                PropertyItem item = image.GetPropertyItem(OrientationTag);
                if (item?.Value == null || item.Value.Length < 2)
                {
                    return RotateFlipType.RotateNoneFlipNone;
                }
                return RotationForOrientation(BitConverter.ToUInt16(item.Value, 0));
            }
            catch (Exception)
            {
                return RotateFlipType.RotateNoneFlipNone;   // 向きが読めない画像は、そのまま表示する
            }
        }

        /// <summary>
        /// EXIF の向きの値（1〜8）を、画像を正しい向きにするための回転・反転にする。1・範囲外は何もしない。
        /// </summary>
        public static RotateFlipType RotationForOrientation(int orientation)
        {
            switch (orientation)
            {
                case 2: return RotateFlipType.RotateNoneFlipX;
                case 3: return RotateFlipType.Rotate180FlipNone;
                case 4: return RotateFlipType.RotateNoneFlipY;
                case 5: return RotateFlipType.Rotate90FlipX;
                case 6: return RotateFlipType.Rotate90FlipNone;
                case 7: return RotateFlipType.Rotate270FlipX;
                case 8: return RotateFlipType.Rotate270FlipNone;
                default: return RotateFlipType.RotateNoneFlipNone;
            }
        }
    }
}
