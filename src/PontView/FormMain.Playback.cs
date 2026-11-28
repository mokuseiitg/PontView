using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 再生のつなぎ役（F18）。表示の流れ（FormMain.SortPaging）から読み込んだ画像・動画を受け取り、
    /// プレーヤーを画像表示部と再生バーにつなぐ。どの動画のプレーヤーを作るか（VLC・OS の標準・書庫の中の動画）、
    /// Space の意味の切り替え、止めた状態の引き継ぎも、ここで行う。
    /// </summary>
    public partial class FormMain
    {
        private IPlayback _playback;   // 表示中の再生できるファイルのプレーヤー。静止画のときは null
        // 止めた状態。次の再生できるファイルも止めたまま開く（アニメ画像と動画で共有）。
        // 起動したときの値は設定で決める（既定は止めた状態。InitPlayback）
        private bool _pausedByUser = true;
        private ArchiveEntryItem _waitingVideo; // メモリの空きが少ないので、再生の操作を待っている書庫の中の動画
        private ArchiveEntryItem _forceVideo;   // 再生の操作で、待たずに取り出す書庫の中の動画
        private PlaybackBar _playbackBar;
        private ToolStripMenuItem _playMenu;
        private ToolStripMenuItem _playPauseItem;
        private ToolStripMenuItem _rewindItem;
        private ToolStripMenuItem _muteItem;
        private ToolStripMenuItem _playAnimationItem;   // アニメーションを再生する（F35。設定画面からもこの項目を通して変える）
        private ToolStripMenuItem _useVlcItem;          // VLC を使う（F35）
        // ループ・自動ループ・速度（F37）は FormMain.PlaybackLoop.cs

        /// <summary>再生バー（画像表示部の下端）とメニュー「再生」を作る。</summary>
        private void InitPlayback()
        {
            _playbackBar = new PlaybackBar { Name = "playbackBar", Dock = DockStyle.Bottom };
            _playbackBar.PlayPauseRequested += (s, e) => TogglePlayback();
            pictureBox1.PlayPauseRequested += (s, e) => TogglePlayback();

            // 起動したときの再生（F18 の 4.2 の c）: 既定は止めた状態。「前回に合わせる」なら、終了時に覚えた状態から始める
            var st = AppSettings.Instance;
            _pausedByUser = st.StartupPlayback == StartupPlayback.Paused || st.LastPlaybackPaused;
            FormClosing += (s, e) => st.LastPlaybackPaused = _pausedByUser;   // 設定の保存（FormClosed）より前に覚える
            pictureBox1.ImageClicked += (s, e) =>
            {
                if (_loadedPicture?.Animation != null)
                {
                    TogglePlayback();   // アニメ画像の左クリックで再生／一時停止（F36。動画は映像の窓で受ける）
                }
            };
            splitContainer1.Panel2.Controls.Add(_playbackBar);   // 画像表示部（Fill）の下端に置く

            // メニュー「再生」（「移動」の右）。Space は画像表示部のキーなので、表示だけにする
            _playPauseItem = new ToolStripMenuItem("再生／一時停止(&P)") { ShortcutKeyDisplayString = "Space" };
            _playPauseItem.Click += (s, e) => TogglePlayback();
            _rewindItem = new ToolStripMenuItem("先頭へ(&B)");
            _rewindItem.Click += (s, e) => _playback?.Seek(TimeSpan.Zero);
            _muteItem = new ToolStripMenuItem("ミュート(&M)") { CheckOnClick = true };
            _muteItem.Click += (s, e) =>
            {
                if (_playback != null)
                {
                    _playback.Muted = _muteItem.Checked;
                    _playbackBar.RefreshState();
                }
            };
            var vlcItem = new ToolStripMenuItem("VLC の場所(&V)...");
            vlcItem.Click += (s, e) => ChooseVlcDirectory();

            // 再生の設定（F35）。切り替えたら、表示中のファイルを開き直して反映する
            _playAnimationItem = new ToolStripMenuItem("アニメーションを再生する(&A)") { CheckOnClick = true, Checked = AppSettings.Instance.PlayAnimation };
            _playAnimationItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.PlayAnimation = _playAnimationItem.Checked;
                ReopenShownFile();
            };
            _useVlcItem = new ToolStripMenuItem("VLC を使う(&U)") { CheckOnClick = true, Checked = AppSettings.Instance.UseVlc };
            _useVlcItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.UseVlc = _useVlcItem.Checked;
                ReopenShownFile();
            };
            _playMenu = new ToolStripMenuItem("再生(&P)");
            _playMenu.DropDownItems.AddRange(new ToolStripItem[] { _playPauseItem, _rewindItem, _muteItem, new ToolStripSeparator() });
            _playMenu.DropDownItems.AddRange(BuildLoopMenuItems());   // ループ・自動ループ・速度（F37）
            _playMenu.DropDownItems.AddRange(new ToolStripItem[] { new ToolStripSeparator(), _playAnimationItem, _useVlcItem, vlcItem });
            _playMenu.DropDownOpening += (s, e) => UpdatePlayMenu();
            int moveIndex = menuStrip1.Items.IndexOf(_viewMenu) + 1;   // 「表示」の次が「移動」
            menuStrip1.Items.Insert(moveIndex + 1, _playMenu);
            UpdatePlayMenu();
        }

        /// <summary>メニュー「再生」の項目を、再生できるファイルを表示しているときだけ使えるようにする。</summary>
        private void UpdatePlayMenu()
        {
            bool any = _playback != null;
            _playPauseItem.Enabled = any || _waitingVideo != null;
            _rewindItem.Enabled = any;
            _muteItem.Enabled = any && _playback.HasAudio;
            _muteItem.Checked = any && _playback.HasAudio && _playback.Muted;
        }

        /// <summary>
        /// 再生と一時停止を切り替える（ボタン・メニュー・Space）。止めたら、次の再生できるファイルも止めたまま開く。
        /// 再生したら、以後はまた自動で再生する。読み込みを待っている書庫の中の動画なら、取り出して再生する。
        /// </summary>
        private void TogglePlayback()
        {
            if (_playback == null)
            {
                LoadWaitingVideo();
                return;
            }
            if (_playback.IsPlaying)
            {
                _playback.Pause();
                _pausedByUser = true;
            }
            else
            {
                _playback.Play();
                _pausedByUser = false;
            }
        }

        /// <summary>
        /// 表示する画像を差し替える（null で表示を消す）。差し替えてから前の画像を破棄する（表示中の画像を破棄しない）。
        /// アニメ画像・動画なら、プレーヤーをつなぎ、利用者が止めていなければ再生する。
        /// </summary>
        /// <param name="keepOld">true なら、前の画像が静止画のとき、破棄せずに直前の画像として持つ（1 枚戻るとき。T29 の D9）</param>
        private void ShowLoadedPicture(LoadedPicture picture, bool keepOld = false)
        {
            RecordPaintOf(_shownPath);   // 表示していた画像の描画の合計（処理時間の記録。T7）
            LoadedPicture old = _loadedPicture;
            // 差し替えの間は、画像表示部の入れ物の並べ直しを止め、最後に 1 回だけ並べ直す（映像の窓の付け外し・
            // 再生バーの出し入れのたびに、イメージバー・再生バーが描き直されてちらつくため。実機の確認で発見）
            Control box = splitContainer1.Panel2;
            box.SuspendLayout();
            try
            {
                DetachPlayback(old, picture?.Playback != null);   // 再生できるものどうしなら、再生バーは出したまま
                _loadedPicture = picture;
                AnimatedImagePlayback animation = picture?.Animation;
                pictureBox1.ResetView();   // 一時的な倍率と位置を捨てる（F61 の D2・D8。アニメのコマの差し替えでは呼ばない）
                pictureBox1.Image = animation != null ? animation.CurrentFrame : picture?.Image;
                pictureBox1.Message = picture?.Message;
                pictureBox1.HideNotice();   // 前の画像の破損の帯（B16）
                if (picture?.Message == null)
                {
                    _waitingVideo = null;   // 読み込みを待つ知らせは、別のものを表示したら取りやめる
                }
                AttachPlayback(picture);
                if (!keepOld || !KeepAsBehind(old))   // FormMain.DecodeAhead.cs
                {
                    old?.Dispose();
                }
            }
            finally
            {
                box.ResumeLayout();
            }
        }

        /// <summary>
        /// プレーヤーを、画像表示部と再生バーにつなぐ。Space を再生／一時停止にする。
        /// アニメ画像は自動で再生するが、利用者が止めていたら止めたまま（最初のフレーム）にする（動画は開くときに決めてある）。
        /// </summary>
        private void AttachPlayback(LoadedPicture picture)
        {
            IPlayback playback = picture?.Playback;
            pictureBox1.SpacePlaysPause = playback != null || _waitingVideo != null;
            if (playback == null)
            {
                UpdatePlayMenu();
                ContinueFolderLoop();   // フォルダ全体のループで進んだ先が静止画なら、さらに次へ（F37）
                return;
            }
            if (picture.Animation != null)
            {
                picture.Animation.FrameChanged += OnAnimationFrameChanged;
            }
            if (picture.VideoView != null)
            {
                // 画像表示部の上に重ねる。クリックでは画像表示部にフォーカスを移し、キー・ホイールは画像表示部が受ける。ドロップも同じ
                Control view = picture.VideoView;
                view.MouseDown += OnVideoMouseDown;
                // Windows はホイールを「マウスの下の窓」へ送るので、映像の上で回したホイールは映像の窓に届く
                // （VLC の窓は親の Panel へ渡す）。画像表示部と同じページ送りにつなぐ（実機の確認で発見）
                view.MouseWheel += OnVideoMouseWheel;
                view.AllowDrop = true;
                view.DragEnter += OnDropDragEnter;
                view.DragDrop += OnDropDragDrop;
                // 表示する前に、画像表示部と同じ位置・大きさに置いて前面へ出す（作ったときの大きさのまま出すと、
                // 並べ直すまでの一瞬、入れ物の左上に小さな黒い窓が出て、イメージバーのボタンを覆う。実機の確認で発見）
                view.Bounds = pictureBox1.Bounds;
                view.BringToFront();
                view.Visible = true;
            }
            playback.Failed += OnPlaybackFailed;
            ApplyLoopSettings(picture, playback);   // ループの制御・自動ループ・速さ（F37）
            _playback = playback;
            _playbackBar.Playback = playback;
            UpdatePlayMenu();
            if (picture.Animation != null && !_pausedByUser)
            {
                picture.Animation.Play();
            }
        }

        /// <summary>プレーヤーを画像表示部と再生バーから外す（破棄は LoadedPicture が行う）。</summary>
        private void DetachPlayback(LoadedPicture picture, bool keepBar)
        {
            IPlayback playback = picture?.Playback;
            if (playback == null)
            {
                return;
            }
            if (picture.Animation != null)
            {
                picture.Animation.FrameChanged -= OnAnimationFrameChanged;
            }
            playback.Failed -= OnPlaybackFailed;
            ReleaseLoopSettings(playback);
            _playback = null;
            if (!keepBar)
            {
                _playbackBar.Playback = null;   // 次も再生できるものなら隠さない（つなぎ替えで済む。隠すと画像表示部の高さが変わってちらつく）
            }
            pictureBox1.SpacePlaysPause = false;
            UpdatePlayMenu();
        }

        /// <summary>
        /// 映像の上のクリック: 画像表示部にフォーカスを移す（キー・ホイールを受けるため）。
        /// 左クリックなら、再生と一時停止を切り替える（F36。再生バーのボタン・Space と同じ処理）。
        /// </summary>
        private void OnVideoMouseDown(object sender, MouseEventArgs e)
        {
            pictureBox1.Focus();
            if (e.Button == MouseButtons.Left)
            {
                TogglePlayback();
            }
        }

        /// <summary>映像の上のホイール: 下へ回すと次、上へ回すと前（画像表示部と同じ）。</summary>
        private void OnVideoMouseWheel(object sender, MouseEventArgs e)
        {
            if (e.Delta != 0)
            {
                Page(e.Delta < 0 ? PageCommand.Next : PageCommand.Prev);
            }
            if (e is HandledMouseEventArgs handled)
            {
                handled.Handled = true;   // 親へは渡さない
            }
        }

        private void OnAnimationFrameChanged(object sender, EventArgs e)
        {
            pictureBox1.Image = ((AnimatedImagePlayback)sender).CurrentFrame;
        }

        /// <summary>再生できなかった。理由（各プレーヤーが利用者向けの文で渡す）を状態バーに出し、動画なら映像を隠して画像表示部の中央にも出す。</summary>
        private void OnPlaybackFailed(object sender, string message)
        {
            _statusLabel.Text = message;
            if (_loadedPicture?.VideoView != null)
            {
                _loadedPicture.VideoView.Visible = false;
                pictureBox1.Message = message;
            }
        }

        // ---- 動画を開く ----

        /// <summary>
        /// 動画のプレーヤーを作る。VLC があれば VLC、無ければ OS の標準（書庫の中の動画は VLC のときだけ）。
        /// 再生できないときは、理由の知らせだけを返す。取り消されたら null。UI スレッドで呼ぶ（重い I/O は背景で行う）。
        /// </summary>
        /// <param name="item">一覧の項目。検索の結果（F38）は null（書庫の外のファイルとして path から開く）。</param>
        private async Task<LoadedPicture> LoadVideoAsync(string path, ArchiveEntryItem item, CancellationToken token)
        {
            // VLC を使わない設定（F35）なら探さない
            bool useVlc = AppSettings.Instance.UseVlc;
            string vlcMissing = null;
            string vlcDirectory = useVlc ? VlcLocator.Find(out vlcMissing) : null;
            if (item != null)
            {
                if (vlcDirectory != null)
                {
                    return await LoadArchiveVideoAsync(item, vlcDirectory, token);
                }
                return LoadedPicture.FromMessage(useVlc
                    ? $"書庫の中の動画は、VLC（64 ビット版）があれば再生できます（{vlcMissing}）。"
                    : "書庫の中の動画は、VLC を使う設定にすると再生できます（メニュー「再生 → VLC を使う」）。");
            }

            // ファイルは削除を許す共有モードで開いて渡す（表示中も外部から削除できるように）。開くのは背景で
            Stream stream = null;
            if (vlcDirectory != null)
            {
                stream = await Task.Run(() => (Stream)new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                if (token.IsCancellationRequested)
                {
                    stream.Dispose();
                    return null;
                }
                try
                {
                    var vlc = new VlcPlayback(splitContainer1.Panel2, vlcDirectory, stream, _pausedByUser);
                    return new LoadedPicture(vlc, vlc.View);
                }
                catch (Exception ex)
                {
                    // VLC を読み込めない（壊れている・版が合わないなど）ときは、OS の標準で代わりに再生する
                    AppLog.Error("FormMain.Playback", $"VLC を使えません: {vlcDirectory}", ex);
                    stream.Dispose();
                    vlcMissing = $"VLC を読み込めません: {ex.Message}";
                }
            }
            if (vlcMissing != null)
            {
                _statusLabel.Text = $"{vlcMissing}。Windows の標準の方法で再生します";   // VLC を使わない設定のときは、利用者が選んだので知らせない
            }
            var os = new OsVideoPlayback(splitContainer1.Panel2, path, _pausedByUser);
            return new LoadedPicture(os, os.View);
        }

        /// <summary>
        /// 書庫の中の動画を、上限とメモリの空きを確かめてから取り出し、VLC で再生する。
        /// 大きすぎるときは知らせだけ、メモリの空きが少ないときは再生の操作を待つ知らせを返す。
        /// </summary>
        private async Task<LoadedPicture> LoadArchiveVideoAsync(ArchiveEntryItem item, string vlcDirectory, CancellationToken token)
        {
            bool force = ReferenceEquals(_forceVideo, item);
            _forceVideo = null;
            ArchiveVideoLoader.Plan plan = await ArchiveVideoLoader.MakePlanAsync(item);
            string size = $"{plan.Cost / (1024 * 1024)}MB";
            if (plan.Decision == ArchiveVideoLoader.Decision.TooLarge)
            {
                return LoadedPicture.FromMessage($"書庫の中の大きな動画は再生できません（{size}）。「アプリケーションから開く」で外部のプレーヤーへ渡せます。");
            }
            if (plan.Decision == ArchiveVideoLoader.Decision.WaitForPlay && !force)
            {
                _waitingVideo = item;
                return LoadedPicture.FromMessage($"書庫の中の動画（{size}）は、メモリの空きが少ないので、Space（またはメニュー「再生 → 再生／一時停止」）で読み込みます。");
            }
            byte[] bytes;
            using (ArchiveProgressScope extracting = BeginArchiveProgress(item.Name))   // 展開の進捗バー（F65）
            using (token.Register(extracting.Dispose))
            {
                bytes = await ArchiveVideoLoader.ReadAsync(item, token, extracting);
            }
            if (bytes == null || token.IsCancellationRequested)
            {
                return null;
            }
            var vlc = new VlcPlayback(splitContainer1.Panel2, vlcDirectory, new MemoryStream(bytes, false), _pausedByUser);
            return new LoadedPicture(vlc, vlc.View);
        }

        /// <summary>読み込みを待っている書庫の中の動画を、メモリに余裕があれば取り出して再生する。</summary>
        private async void LoadWaitingVideo()
        {
            ArchiveEntryItem item = _waitingVideo;
            if (item == null)
            {
                return;
            }
            ArchiveVideoLoader.Plan plan = await ArchiveVideoLoader.MakePlanAsync(item);
            if (!ReferenceEquals(item, _waitingVideo))
            {
                return;   // 見積もる間に、別のものを表示した
            }
            if (!ArchiveVideoLoader.CanLoadOnRequest(plan.Cost))
            {
                _statusLabel.Text = "メモリの空きが足りないので、書庫の中の動画を読み込めません";
                return;
            }
            _pausedByUser = false;
            _forceVideo = item;
            _shownPath = null;   // 同じ項目を、もう一度読み込む
            ShowPicture(item);
        }

        /// <summary>表示中のファイルを開き直す（再生の設定を変えたとき。F35）。</summary>
        private void ReopenShownFile()
        {
            if (PathOfTag(_currentRow?.Tag) != null && _shownPath != null)
            {
                _shownPath = null;
                ShowPicture(_currentRow.Tag);
            }
        }

        /// <summary>VLC を探し直し、結果を知らせる（設定画面のボタン。F35）。</summary>
        private void RescanVlc()
        {
            IWin32Window owner = Form.ActiveForm ?? this;
            try
            {
                string result = VlcLocator.Rescan();
                if (VlcPlayback.LoadedDirectory != null && VlcLocator.Find(out _) is string dir
                    && !string.Equals(dir, VlcPlayback.LoadedDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    result += "\nPontView を起動し直すと、この VLC を使います。";
                }
                MessageBox.Show(owner, result, "VLC を探し直す", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(owner, $"VLC の場所の指定を消せません（config/apps.xml）: {ex.Message}", "VLC を探し直す", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>表示中の動画のフレームを画像にする（画像のコピー用）。動画でなければ handled は false。</summary>
        private Image TakeVideoFrame(out bool handled)
        {
            handled = _loadedPicture?.Video != null;
            return (_loadedPicture?.Video as VlcPlayback)?.TakeSnapshot();   // OS の標準では撮れない
        }

        /// <summary>VLC のフォルダを利用者が指定する（config/apps.xml に保存）。</summary>
        private void ChooseVlcDirectory()
        {
            using (var dialog = new FolderBrowserDialog { Description = "VLC（64 ビット版）のフォルダ（libvlc.dll のあるフォルダ）を選んでください", UseDescriptionForTitle = true })
            {
                IWin32Window owner = Form.ActiveForm ?? this;   // 設定画面から開いたときは、設定画面の前に出す
                if (dialog.ShowDialog(owner) != DialogResult.OK)
                {
                    return;
                }
                if (!File.Exists(Path.Combine(dialog.SelectedPath, "libvlc.dll")))
                {
                    MessageBox.Show(owner, "このフォルダには libvlc.dll がありません。", "VLC の場所", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                try
                {
                    ExternalAppStore.SaveVlcDirectory(dialog.SelectedPath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show(owner, $"保存できません: {ex.Message}", "VLC の場所", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                bool restart = VlcPlayback.LoadedDirectory != null
                    && !string.Equals(VlcPlayback.LoadedDirectory, dialog.SelectedPath, StringComparison.OrdinalIgnoreCase);
                _statusLabel.Text = "VLC の場所を保存しました";
                if (restart)
                {
                    MessageBox.Show(owner, "VLC の場所を保存しました。PontView を起動し直すと、新しい場所の VLC を使います。", "VLC の場所", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }
    }
}
