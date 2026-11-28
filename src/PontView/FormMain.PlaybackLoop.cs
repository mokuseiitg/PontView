using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 再生のループと速さ（F37。F19・F20 の拡張）。ループの制御（なし・1 ファイル・フォルダ全体）・自動ループ・速さの状態を持ち、
    /// メニュー「再生」・再生バー・設定画面を同じ状態にそろえる。フォルダ全体のループ（終わったら次の再生できるファイルへ進む）もここで行う。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>選べる速さ（F37 の 3.3）。</summary>
        private static readonly double[] Rates = { 0.25, 0.5, 0.75, 1.0, 1.2, 1.5, 2.0 };

        private double _playbackRate = 1.0;               // 選んだ速さ。ファイルを替えても続く。保存しない（起動したら 1 倍）
        private ToolStripMenuItem[] _loopItems;           // ループ: なし・1 ファイル・フォルダ全体（PlaybackLoop の順）
        private ToolStripMenuItem _autoLoopItem;          // 自動ループ（設定画面からもこの項目を通して変える）
        private ToolStripMenuItem[] _rateItems;           // 速度
        private int _folderLoopRemaining = -1;            // フォルダ全体のループで進んでいる途中なら、あと何件まで探すか。-1 は進んでいない

        /// <summary>メニュー「再生」のループ・自動ループ・速度の項目を作り、再生バーのボタンとつなぐ。</summary>
        private ToolStripItem[] BuildLoopMenuItems()
        {
            var st = AppSettings.Instance;
            string[] loopNames = { "なし(&N)", "1 ファイル(&1)", "フォルダ全体(&F)" };
            _loopItems = new ToolStripMenuItem[loopNames.Length];
            for (int i = 0; i < loopNames.Length; i++)
            {
                var mode = (PlaybackLoop)i;
                _loopItems[i] = new ToolStripMenuItem(loopNames[i]);
                _loopItems[i].Click += (s, e) => SetLoopMode(mode);
            }
            var loopMenu = new ToolStripMenuItem("ループ(&L)");
            loopMenu.DropDownItems.AddRange(_loopItems);

            _autoLoopItem = new ToolStripMenuItem("自動ループ（アニメ画像）(&O)") { CheckOnClick = true, Checked = st.AutoLoop };
            _autoLoopItem.CheckedChanged += (s, e) => ApplyAutoLoop(_autoLoopItem.Checked);

            var rateMenu = new ToolStripMenuItem("速度(&S)");
            _rateItems = new ToolStripMenuItem[Rates.Length];
            for (int i = 0; i < Rates.Length; i++)
            {
                double rate = Rates[i];
                _rateItems[i] = new ToolStripMenuItem(rate == 1.0 ? $"{PlaybackBar.FormatRate(rate)}（標準）" : PlaybackBar.FormatRate(rate));
                _rateItems[i].Click += (s, e) => SetPlaybackRate(rate);
            }
            rateMenu.DropDownItems.AddRange(_rateItems);

            // 再生バーのボタン・速さの一覧も、メニューと同じ処理を通す
            _playbackBar.RateChoices = Rates;
            _playbackBar.LoopModeClicked += (s, e) => SetLoopMode((PlaybackLoop)(((int)AppSettings.Instance.PlaybackLoop + 1) % 3));
            _playbackBar.AutoLoopClicked += (s, e) => _autoLoopItem.Checked = !_autoLoopItem.Checked;
            _playbackBar.RateChosen += (s, rate) => SetPlaybackRate(rate);
            SyncLoopControls();
            return new ToolStripItem[] { loopMenu, _autoLoopItem, rateMenu };
        }

        /// <summary>ループの制御を変える。保存し、表示中のファイルにすぐ効かせる。</summary>
        private void SetLoopMode(PlaybackLoop mode)
        {
            AppSettings.Instance.PlaybackLoop = mode;
            if (_playback != null)
            {
                _playback.Repeat = mode == PlaybackLoop.One;
            }
            SyncLoopControls();
        }

        /// <summary>自動ループを変える（メニューのチェックが変わったとき）。保存し、表示中のアニメ画像にすぐ効かせる。</summary>
        private void ApplyAutoLoop(bool on)
        {
            AppSettings.Instance.AutoLoop = on;
            if (_loadedPicture?.Animation != null)
            {
                _loadedPicture.Animation.AutoLoop = on;
            }
            SyncLoopControls();
        }

        /// <summary>再生の速さを選ぶ（F19）。表示中のファイルにすぐ効き、次のファイルにも続く。</summary>
        private void SetPlaybackRate(double rate)
        {
            _playbackRate = rate;
            if (_playback != null && !_playback.TrySetRate(rate))
            {
                _statusLabel.Text = $"このファイルは {PlaybackBar.FormatRate(rate)} で再生できません";
            }
            SyncLoopControls();
        }

        /// <summary>メニューのチェックと再生バーの表示を、今の状態にそろえる。</summary>
        private void SyncLoopControls()
        {
            var st = AppSettings.Instance;
            for (int i = 0; i < _loopItems.Length; i++)
            {
                _loopItems[i].Checked = (int)st.PlaybackLoop == i;
            }
            _autoLoopItem.Checked = st.AutoLoop;   // 同じ値なら CheckedChanged は起きない
            for (int i = 0; i < Rates.Length; i++)
            {
                _rateItems[i].Checked = Rates[i] == _playbackRate;
            }
            _playbackBar.LoopMode = st.PlaybackLoop;
            _playbackBar.AutoLoop = st.AutoLoop;
            _playbackBar.RefreshState();
        }

        /// <summary>つなぐプレーヤーに、ループの制御・自動ループ・速さを合わせる（AttachPlayback から呼ぶ）。</summary>
        private void ApplyLoopSettings(LoadedPicture picture, IPlayback playback)
        {
            var st = AppSettings.Instance;
            playback.Repeat = st.PlaybackLoop == PlaybackLoop.One;
            if (picture.Animation != null)
            {
                picture.Animation.AutoLoop = st.AutoLoop;
            }
            if (_playbackRate != 1.0 && !playback.TrySetRate(_playbackRate))
            {
                _statusLabel.Text = $"このファイルは {PlaybackBar.FormatRate(_playbackRate)} で再生できないので、標準の速さで再生します";
            }
            playback.Ended += OnPlaybackEnded;
            _folderLoopRemaining = -1;   // 再生できるファイルに着いた
        }

        /// <summary>プレーヤーを外すとき（DetachPlayback から呼ぶ）。</summary>
        private void ReleaseLoopSettings(IPlayback playback)
        {
            playback.Ended -= OnPlaybackEnded;
        }

        /// <summary>
        /// 終わりまで再生した。フォルダ全体のループなら、次の再生できるファイルへ進む。
        /// プレーヤーの知らせの中で表示を替える（プレーヤーを破棄する）と、プレーヤーの処理が続けられないので、後で行う。
        /// </summary>
        private void OnPlaybackEnded(object sender, EventArgs e)
        {
            BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(sender, _playback) && AppSettings.Instance.PlaybackLoop == PlaybackLoop.Folder)
                {
                    _folderLoopRemaining = GetPageItems().Count;
                    AdvanceFolderLoop();
                }
            }));
        }

        /// <summary>
        /// 一覧の順で、次の動画・アニメ画像の候補へ進む（最後のあとは先頭へ）。候補が今のファイルだけなら、先頭から再生し直す。
        /// 開いて静止画だったときは、AttachPlayback から呼ばれて、さらに次へ進む（一覧を 1 周したらやめる）。
        /// </summary>
        private void AdvanceFolderLoop()
        {
            List<ListRow> items = GetPageItems();
            int current = GetCurrentIndex();
            for (int step = 1; step <= items.Count && _folderLoopRemaining > 0; step++)
            {
                _folderLoopRemaining--;
                int index = (Math.Max(current, 0) + step) % items.Count;
                if (!IsPlaybackCandidate(PathOfTag(items[index].Tag)))
                {
                    continue;
                }
                if (index == current && _playback != null)
                {
                    _folderLoopRemaining = -1;
                    _playback.Play();   // 再生できるのがこのファイルだけ: 終わりで止まっているので、先頭から再生する
                    return;
                }
                ShowPageAt(items, index);
                return;
            }
            _folderLoopRemaining = -1;   // 1 周しても見つからない
        }

        /// <summary>フォルダ全体のループで、開いたファイルが静止画（または読み込めない）だった。次へ進む。</summary>
        private void ContinueFolderLoop()
        {
            if (_folderLoopRemaining > 0)
            {
                BeginInvoke(new Action(AdvanceFolderLoop));
            }
            else
            {
                _folderLoopRemaining = -1;
            }
        }

        /// <summary>フォルダ全体のループで進む先の候補か（動画、または開いてみないと分からない GIF・WebP）。</summary>
        /// <param name="path">一覧の行のパス（フォルダ表示・検索表示とも。F38）。</param>
        private static bool IsPlaybackCandidate(string path)
        {
            if (path == null)
            {
                return false;
            }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return AppSettings.Instance.IsVideo(path) || ext == ".gif" || ext == ".webp";
        }
    }
}
