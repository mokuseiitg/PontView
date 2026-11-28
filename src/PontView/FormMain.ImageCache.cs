using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 画像の読み込みとキャッシュ（T21）のつなぎ。ImageLoadService を作り、表示の流れ（LoadAndShowAsync）にバイト列を渡す。
    /// 表示中の画像は捨てない印を付け、今の場所が外で変わったら（B24）その分を捨てる。上限は設定と空き実メモリで 10 秒ごとに見直す。
    /// </summary>
    public partial class FormMain
    {
        private const int ByteCacheMinMB = 64;
        private const int ByteCacheMaxMB = 4096;

        private ImageLoadService _imageLoad;
        private System.Windows.Forms.Timer _budgetTimer;

        /// <summary>サービスを作り、上限の見直しのタイマーを始める。</summary>
        private void InitImageCache()
        {
            var budget = new MemoryBudget(() => Math.Clamp(AppSettings.Instance.ByteCacheLimitMB, ByteCacheMinMB, ByteCacheMaxMB));
            _imageLoad = new ImageLoadService(new MemoryByteCache(), new IImageReader[] { new ArchiveEntryReader(), new FileImageReader() }, budget);
            _budgetTimer = new System.Windows.Forms.Timer { Interval = 10_000 };
            _budgetTimer.Tick += (s, e) => _imageLoad.RefreshBudget(false);
            _budgetTimer.Start();
            FormClosed += (s, e) =>
            {
                _budgetTimer.Dispose();
                ClearPrefetch();   // デコード済みの持ち物を捨てる（F59。FormMain.Prefetch.cs）
            };
        }

        /// <summary>
        /// 表示する画像のバイト列（キャッシュか、ファイル・書庫から）。書庫から取り出すときは展開の進捗バー（F65）を出す。
        /// 取り消されたら null。読めないときは例外（今までと同じ）。
        /// </summary>
        /// <param name="item">一覧の行の Tag（ViewItem か、検索の結果の SearchHit。F38）</param>
        /// <param name="stats">渡せば、読み込みの内訳を入れる（処理時間の記録。T7）</param>
        private async Task<ImageBytes> LoadImageBytesAsync(string path, object item, CancellationToken token, LoadStats stats = null)
        {
            if (item is ArchiveEntryItem entry)
            {
                using ArchiveProgressScope extracting = BeginArchiveProgress(entry.Name);   // 取り消したらすぐ消す
                using CancellationTokenRegistration endExtracting = token.Register(extracting.Dispose);
                return await _imageLoad.GetAsync(ImageSource.FromEntry(entry), extracting, token, stats);
            }
            return await _imageLoad.GetAsync(ImageSource.FromFile(path), null, token, stats);   // ファイル・検索の結果（D7）
        }

        /// <summary>表示した画像のバイト列を、キャッシュから捨てない印にする（D5）。</summary>
        private void ProtectShownBytes(ImageBytes bytes)
        {
            _imageLoad.Protect(bytes);
        }

        /// <summary>今の場所が外で変わった（B24 の見張り）。その場所の分をキャッシュから捨てる（D6）。</summary>
        private void ForgetImageBytes(ViewItem location)
        {
            if (location != null && !string.IsNullOrEmpty(location.FullPath))
            {
                _imageLoad.Forget(location.FullPath);
            }
        }

        /// <summary>分類「表示」に、画像のキャッシュの上限を足す（D9）。</summary>
        private void AddImageCacheSettings(SettingsPage page)
        {
            var st = AppSettings.Instance;
            page.Items.Add(new NumberSetting
            {
                Title = "画像のキャッシュの上限",
                Unit = "MB", Min = ByteCacheMinMB, Max = ByteCacheMaxMB,
                Description = "表示した画像のファイルの中身を、この大きさまでメモリに覚えておき、前の画像へ戻るときに読み直さずに出します。"
                    + "空いている実メモリが少ないときは、その 1/8 までにします。",
                Get = () => st.ByteCacheLimitMB,
                Set = v => { st.ByteCacheLimitMB = v; _imageLoad.RefreshBudget(true); }
            });
        }
    }
}
