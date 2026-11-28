using System;
using System.Collections.Generic;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 画像の先読み（F59）のつなぎ。ページ送り（ShowPicture）のたびに、進む向きに n 枚・戻る向きに m 枚の範囲を
    /// ImageLoadService.SetWindow へ渡す（バイト列。T21 のキャッシュへ入る）。進む向きの先（設定で 0〜2 枚）は、
    /// 表示を差し替えたあとにデコードまでして持つ（D7。FormMain.DecodeAhead.cs）。
    /// </summary>
    public partial class FormMain
    {
        private static readonly TimeSpan FastPagingSettle = TimeSpan.FromMilliseconds(300);   // 最新優先で速く送っている間は始めない（D8）

        private List<(string Path, ImageSource Source, string Name)> _decodeTargets = new List<(string, ImageSource, string)>();   // デコードまでする候補（進む向き。近い順）
        private int _prefetchDirection = 1;    // 進む向き（D4。最初は次）
        private int _prefetchIndex = -1;       // 前に範囲を決めたときの位置
        private List<ListRow> _prefetchItems;  // 前に範囲を決めたときの並び（替わったら、向きを「次」に戻す）
        private int? _pageDirectionHint;       // ページ送りの操作の向き（ループで端を越えたときも、押した向きを使う）
        private IReadOnlyList<ImageSource> _plannedWindow = Array.Empty<ImageSource>();   // 決めたが、まだ渡していない範囲（T24）
        private TimeSpan _plannedSettle;
        private object _plannedFor;            // 範囲を決めたときの画像（一覧の行の Tag）
        private bool _windowPending;

        /// <summary>ページ送りの操作の向きを覚える（Page から呼ぶ）。</summary>
        private void NotePageDirection(PageCommand command)
        {
            _pageDirectionHint = command == PageCommand.Next || command == PageCommand.First ? 1 : -1;
        }

        /// <summary>
        /// 先読みの範囲を決め直す（ShowPicture から呼ぶ）。渡すのは表示のあと（ApplyPlannedPrefetch。T24）。
        /// 向きは、ページ送りなら押した向き、一覧・シークバーで飛んだならその向き（D4）。
        /// ネットワークの場所は、進む向きの 1 枚だけ（バイト列。D2）。設定が OFF なら先読みをやめる。
        /// </summary>
        private void UpdatePrefetch()
        {
            var st = AppSettings.Instance;
            List<ListRow> items = GetPageItems();
            int index = GetCurrentIndex();
            if (!st.PrefetchEnabled || index < 0)
            {
                ClearPrefetch();
                return;
            }
            if (!ReferenceEquals(items, _prefetchItems))
            {
                // 場所が替わった・並べ替えた: 前の位置とは比べられないので、最初の向き（次）にする（D4）
                _prefetchItems = items;
                _prefetchIndex = -1;
                _prefetchDirection = 1;
            }
            if (_pageDirectionHint.HasValue)
            {
                _prefetchDirection = _pageDirectionHint.Value;
            }
            else if (_prefetchIndex >= 0 && index != _prefetchIndex)
            {
                _prefetchDirection = index > _prefetchIndex ? 1 : -1;
            }
            _pageDirectionHint = null;
            _prefetchIndex = index;

            bool remote = IsRemoteTag(items[index].Tag);
            int ahead = remote ? Math.Min(1, st.PrefetchAhead) : Math.Clamp(st.PrefetchAhead, 0, 10);
            int behind = remote ? 0 : Math.Clamp(st.PrefetchBehind, 0, 5);
            var window = new List<ImageSource>();
            var targets = new List<(string, ImageSource, string)>();
            foreach (int i in PrefetchPlanner.Plan(items.Count, index, _prefetchDirection, ahead, behind))
            {
                object tag = items[i].Tag;
                string path = PathOfTag(tag);
                if (path == null || st.IsVideo(path))
                {
                    continue;   // 動画は先読みしない（T21 のキャッシュにも入れない）
                }
                ImageSource source = tag is ArchiveEntryItem entry ? ImageSource.FromEntry(entry) : ImageSource.FromFile(path);
                window.Add(source);
                if (!remote && (i - index) * _prefetchDirection > 0)
                {
                    targets.Add((path, source, tag is ArchiveEntryItem e ? e.Name : path));   // 進む向き（近い順）
                }
            }
            bool fast = st.PictureLoadMode == PictureLoadMode.LatestFirst;
            // 範囲を渡すのは、表示する画像の読み込みのあと（T24 の案 2。先読みが表示の読み込みより先に書庫の番を取らないように）
            _plannedWindow = window;
            _plannedSettle = fast ? FastPagingSettle : TimeSpan.Zero;
            _plannedFor = items[index].Tag;
            _windowPending = true;
            _decodeTargets = targets;
        }

        /// <summary>
        /// 決めておいた先読みの範囲を ImageLoadService へ渡す（T24 の案 2）。範囲を決めた画像 item の表示が済んだとき・
        /// 読み込みに失敗したとき・表示中の画像を選び直して読み込みが要らないときに呼ぶ。
        /// 別の画像（表示が追いつく途中の画像）なら渡さない（次の画像の読み込みより先に、先読みが書庫の番を取らないように）。
        /// </summary>
        private void ApplyPlannedPrefetch(object item)
        {
            if (!_windowPending || !ReferenceEquals(item, _plannedFor))
            {
                return;
            }
            _windowPending = false;
            _imageLoad.SetWindow(_plannedWindow, _plannedSettle);
        }

        private static bool IsRemoteTag(object tag)
        {
            return tag is ViewItem item ? item.IsRemote : FileSystemItem.IsRemotePath(PathOfTag(tag) ?? "");
        }

        /// <summary>先読みをやめ、デコード済みの持ち物を捨てる（表示を消した・場所を離れた・設定を OFF にした）。</summary>
        private void ClearPrefetch()
        {
            _windowPending = false;
            _imageLoad.SetWindow(Array.Empty<ImageSource>(), TimeSpan.Zero);
            _decodeTargets = new List<(string, ImageSource, string)>();
            ClearDecodeAhead();   // デコードの先読み（直前の画像も。FormMain.DecodeAhead.cs）
        }

        /// <summary>分類「表示」に、先読みの設定を足す（D9。メニューには出さない）。</summary>
        private void AddPrefetchSettings(SettingsPage page)
        {
            var st = AppSettings.Instance;
            page.Items.Add(new CheckSetting
            {
                Title = "先読みする",
                Description = "表示している画像の先（と後ろ）の画像を、背景で読み込んでおき、ページ送りを速くします。",
                Get = () => st.PrefetchEnabled,
                Set = v => { st.PrefetchEnabled = v; if (!v) { ClearPrefetch(); } }
            });
            page.Items.Add(PrefetchNumber("進む向きに先読みする枚数", "枚", 0, 10, () => st.PrefetchAhead, v => st.PrefetchAhead = v,
                "最後に送った向き（次・前）の先を、この枚数まで読み込んでおきます。ネットワークの場所では 1 枚だけです。"));
            page.Items.Add(PrefetchNumber("戻る向きに先読みする枚数", "枚", 0, 5, () => st.PrefetchBehind, v => st.PrefetchBehind = v,
                "送った向きと反対の側を、この枚数まで読み込んでおきます。"));
            page.Items.Add(PrefetchNumber("表示の準備（デコード）までする枚数", "枚", 0, 2, () => st.PrefetchDecode, v => st.PrefetchDecode = v,
                "進む向きの先のこの枚数は、表示の準備までしておきます（すぐ出せます）。2 枚のときは同時に準備します（CPU を 2 本使います）。"
                + "直前に表示していた画像も、すぐ戻れるように持ちます（0 枚のときは持ちません）。空いている実メモリが少ないときはしません。"));
        }

        private static NumberSetting PrefetchNumber(string title, string unit, int min, int max, Func<int> get, Action<int> set, string description)
        {
            return new NumberSetting
            {
                Title = title, Unit = unit, Min = min, Max = max, Description = description,
                Get = get, Set = set, Enabled = () => AppSettings.Instance.PrefetchEnabled
            };
        }
    }
}
