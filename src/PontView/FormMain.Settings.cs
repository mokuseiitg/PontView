using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 設定画面のつなぎ（F13）。分類ごとに、どの項目をどの設定につなぐかを書き、設定画面（FormSettings）を開く。
    /// メニューにある設定は、メニューの項目のチェックを通して変える（メニューの反映の処理を使い回し、食い違いを防ぐ）。
    /// </summary>
    public partial class FormMain
    {
        private ToolStripMenuItem _pageButtonsItem;   // 画面にページ送りのボタンを出す（F1）

        /// <summary>メニュー「ツール → オプション」（Ctrl+,）をつなぐ。ツールバーの歯車は FormMain.Toolbar.cs でつなぐ。</summary>
        private void InitSettings()
        {
            // メニュー「表示」の、画面のページ送りのボタン（F1）
            _pageButtonsItem = new ToolStripMenuItem("画面にページ送りのボタンを出す(&G)") { CheckOnClick = true, Checked = AppSettings.Instance.ShowPageButtons };
            _pageButtonsItem.CheckedChanged += (s, e) =>
            {
                AppSettings.Instance.ShowPageButtons = _pageButtonsItem.Checked;
                pictureBox1.ShowPageButtons = _pageButtonsItem.Checked;
            };
            pictureBox1.ShowPageButtons = AppSettings.Instance.ShowPageButtons;
            _viewMenu.DropDownItems.Insert(_viewMenu.DropDownItems.IndexOf(_autoShowItem) + 1, _pageButtonsItem);
            ApplyPictureBackground();   // 画像表示部の背景の色と市松模様（F64）

            オプションOToolStripMenuItem.Text = "オプション(&O)...";
            オプションOToolStripMenuItem.ShortcutKeys = Keys.Control | Keys.Oemcomma;
            オプションOToolStripMenuItem.ShortcutKeyDisplayString = "Ctrl+,";
            オプションOToolStripMenuItem.Click += (s, e) => OpenSettings();
        }

        /// <summary>設定画面を開く（閉じるまで本体は触れない）。</summary>
        private void OpenSettings()
        {
            using (var form = new FormSettings(BuildSettingsPages()))
            {
                form.ShowDialog(this);
            }
        }

        private List<SettingsPage> BuildSettingsPages()
        {
            var st = AppSettings.Instance;
            var display = new SettingsPage { Name = "表示" };
            display.Items.Add(MenuCheck(_autoShowItem, "開いたとき最初の画像を表示する",
                "フォルダや書庫を開いたとき、最初の画像（動画）を自動で表示します。"));
            display.Items.Add(MenuCheck(_pageButtonsItem, "画面にページ送りのボタンを出す",
                "画像の左右の端にマウスを近づけると、「前」「次」のボタンを出します。動画の上には出ません。"));
            display.Items.Add(MenuCheck(_menuBarItem, "メニューバーを表示する",
                "切ると、メニューバーを隠します。Alt キーで一時的に出せます。"));
            display.Items.Add(MenuCheck(_addressBarItem, "アドレスバーを表示する",
                "切ると、アドレスバーを隠し、その分だけ画像表示部（左ペインの幅のときはツリー）を広げます。"));
            display.Items.Add(MenuCheck(_addressInLeftItem, "アドレスバーを左ペインの幅にする",
                "切ると、アドレスバーをウィンドウの幅いっぱいにします。"));
            AddBackgroundSettings(display);   // 背景の色と市松模様（F64）
            AddZoomSettings(display);         // 拡大しない・倍率を保つ（FormMain.Zoom.cs。F61）
            AddLoupeSettings(display);        // ルーペ（FormMain.Loupe.cs。F62）
            AddRawSettings(display);          // カメラの RAW のプレビュー（FormMain.Raw.cs。F67）
            AddImageCheckSettings(display);   // 表示した画像の破損を調べる（FormMain.ImageCheck.cs。B16）
            AddImageCacheSettings(display);   // 画像のキャッシュの上限（FormMain.ImageCache.cs。T21）
            AddPrefetchSettings(display);     // 先読み（FormMain.Prefetch.cs。F59）

            var move = new SettingsPage { Name = "移動" };
            move.Items.Add(MenuCheck(_loopItem, "端に着いたら反対の端へ戻る（ループ）",
                "最後の画像で「次」を押すと最初の画像へ、最初の画像で「前」を押すと最後の画像へ移ります。"));
            move.Items.Add(new ChoiceSetting
            {
                Title = "ホイールなどで続けて送るときの表示",
                Choices = new[] { "読み込めた画像を順に表示する", "最後に送った画像だけを表示する", "表示が済むまで次へ送らない" },
                Description = "1 つ目は、送っている途中の画像も表示します（大きな画像では表示が追いつかず、途中の画像が飛ぶことがあります）。2 つ目は、途中の画像を飛ばし、止めたところの画像だけを読み込みます。3 つ目は、今の画像の表示が済むまで次へ送らず、1 枚ずつ必ず表示します（読み込み中の送りは捨てます）。",
                Get = LoadModeIndex,
                Set = v => SetPictureLoadMode(LoadModeChoices[v].Mode)   // メニューを正とする（F14。FormMain.WaitPaging.cs）
            });
            move.Items.Add(new CheckSetting
            {
                Title = "Backspace キーで戻る",
                Description = "Backspace キーで、前にいた場所へ戻ります（エクスプローラと同じ）。文字の入力中は、文字の削除になります。Alt+← でも戻れます。",
                Get = () => st.BackspaceGoesBack,
                Set = v => { st.BackspaceGoesBack = v; UpdateBackToolTip(); }   // F48
            });

            var types = new SettingsPage { Name = "ファイルの種類" };
            types.Items.Add(ExtentionsSetting("画像の拡張子", st.ViewExtentions, AppSettings.DefaultViewExtentions,
                "一覧に出して表示する画像の拡張子。空白で区切ります（例: jpg png gif）。"));
            types.Items.Add(ExtentionsSetting("動画の拡張子", st.VideoExtentions, AppSettings.DefaultVideoExtentions,
                "一覧に出して再生する動画の拡張子。"));
            types.Items.Add(ExtentionsSetting("書庫の拡張子", st.ArchveExtentions, AppSettings.DefaultArchveExtentions,
                "フォルダのように開く書庫の拡張子。7-Zip が読める形式にしてください。"));

            var archive = new SettingsPage { Name = "書庫" };
            archive.Items.Add(new NumberSetting
            {
                Title = "外部アプリへ渡す前に確かめる大きさ",
                Unit = "MB", Min = 0, Max = 100000,
                Description = "書庫の中のファイルを外部アプリで開くとき、一時フォルダへ取り出す大きさがこれを超えたら、確かめてから取り出します。0 は確かめません。",
                Get = () => st.ArchiveExtractWarnMB,
                Set = v => st.ArchiveExtractWarnMB = v
            });

            // 検索は FormMain.Search.cs（F38）、全般は FormMain.Log.cs（F52）
            // 履歴は FormMain.RecentMenu.cs（F9）
            return new List<SettingsPage> { BuildGeneralPage(), display, move, BuildHistoryPage(), BuildPlaybackPage(), BuildSearchPage(), types, archive };
        }

        /// <summary>分類「再生」（F35・F18）。</summary>
        private SettingsPage BuildPlaybackPage()
        {
            var st = AppSettings.Instance;
            var page = new SettingsPage { Name = "再生" };
            page.Items.Add(MenuCheck(_playAnimationItem, "アニメーションを再生する",
                "GIF・WebP のアニメーションを再生します。切ると、最初のフレームを静止画として表示します（Space は次の画像）。"));
            page.Items.Add(new ChoiceSetting
            {
                Title = "起動したときの再生",
                Choices = new[] { "止めた状態で始める", "前回終了したときの状態に合わせる" },
                Description = "PontView を起動して最初に開いた動画・アニメ画像を、再生して開くか。ファイルを切り替えたときは、どちらでも前の状態（再生中か止めているか）を引き継ぎます。",
                Get = () => st.StartupPlayback == StartupPlayback.Paused ? 0 : 1,
                Set = v => st.StartupPlayback = v == 0 ? StartupPlayback.Paused : StartupPlayback.LastState
            });
            page.Items.Add(new ChoiceSetting
            {
                Title = "ループ",
                Choices = new[] { "なし（最後で止まる）", "1 ファイル（同じファイルをくり返す）", "フォルダ全体（次の動画・アニメ画像へ進む）" },
                Description = "動画・アニメ画像を最後まで再生したときの動き。フォルダ全体は、一覧の順に次の動画・アニメ画像へ進み、最後のあとは先頭へ戻ります（静止画は飛ばします）。再生バーのループのボタンでも切り替えられます。",
                Get = () => (int)st.PlaybackLoop,
                Set = v => SetLoopMode((PlaybackLoop)v)
            });
            page.Items.Add(MenuCheck(_autoLoopItem, "自動ループ（アニメ画像）",
                "アニメ画像を、ファイルのループの指定に従ってくり返します（指定が無いときもくり返します）。ファイルがループを指定しているときは、上のループより優先します。切ると、アニメ画像も 1 回再生して、上のループに従います。"));
            page.Items.Add(MenuCheck(_useVlcItem, "VLC を使う",
                "動画を、この PC にある VLC（64 ビット版）で再生します。切ると Windows の標準の方法（Media Foundation）で再生します。その場合、再生できる形式は Windows 次第で、書庫の中の動画は再生しません。"));
            var vlc = new ActionSetting
            {
                Title = "VLC の場所",
                Description = "VLC を入れ直した・移したときは「探し直す」を押してください。別の場所の VLC に替えたときは、PontView を起動し直すと使います。",
                Status = VlcLocator.Describe
            };
            vlc.Buttons.Add(new KeyValuePair<string, Action>("探し直す", RescanVlc));
            vlc.Buttons.Add(new KeyValuePair<string, Action>("場所を指定...", ChooseVlcDirectory));
            page.Items.Add(vlc);
            page.Items.Add(new NumberSetting
            {
                Title = "書庫の中の動画の上限",
                Unit = "MB", Min = 16, Max = 4096,
                Description = "書庫（ソリッドでないもの）の中の動画は、この大きさまでメモリに取り出して再生します。空いているメモリが少ないときは、再生の操作を待ってから読み込みます。",
                Get = () => st.ArchiveVideoLimitMB,
                Set = v => st.ArchiveVideoLimitMB = v
            });
            page.Items.Add(new NumberSetting
            {
                Title = "ソリッド書庫の中の動画の上限",
                Unit = "MB", Min = 16, Max = 4096,
                Description = "ソリッド書庫は前のファイルから順に読むので、その動画までに読む量で比べます。",
                Get = () => st.SolidArchiveVideoLimitMB,
                Set = v => st.SolidArchiveVideoLimitMB = v
            });
            return page;
        }

        /// <summary>メニューのチェック項目につなぐ項目。チェックを変えると、メニューの反映の処理が動く。</summary>
        private static CheckSetting MenuCheck(ToolStripMenuItem menu, string title, string description)
        {
            return new CheckSetting { Title = title, Description = description, Get = () => menu.Checked, Set = v => menu.Checked = v };
        }

        /// <summary>拡張子の一覧を、空白区切りの 1 行で編集する項目。受け付けたら一覧を読み直す。</summary>
        private TextSetting ExtentionsSetting(string title, List<string> target, string[] defaults, string description)
        {
            return new TextSetting
            {
                Title = title,
                Description = description,
                Default = FormatExtentions(defaults),
                Get = () => FormatExtentions(target),
                Set = text =>
                {
                    string reason = ParseExtentions(text, target, out List<string> parsed);
                    if (reason != null)
                    {
                        return reason;
                    }
                    target.Clear();
                    target.AddRange(parsed);
                    RefreshList();   // 一覧に出すファイルが変わる（書庫の中は、開き直したときに反映される）
                    return null;
                }
            };
        }

        private static string FormatExtentions(IEnumerable<string> extentions)
        {
            return string.Join(" ", extentions.Select(e => e.TrimStart('.')));
        }

        /// <summary>
        /// 空白・カンマ区切りの拡張子を、".jpg" の形（小文字・重複なし・並べ替え）にする。
        /// 空・使えない文字・ほかの種類（画像・動画・書庫）と重なるときは、理由を返す。
        /// </summary>
        private static string ParseExtentions(string text, List<string> target, out List<string> parsed)
        {
            parsed = text.Split(new[] { ' ', '　', ',', '、', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => "." + t.Trim().TrimStart('.').ToLowerInvariant())
                .Distinct().OrderBy(e => e, StringComparer.Ordinal).ToList();
            if (parsed.Count == 0)
            {
                return "1 つ以上入力してください";
            }
            string bad = parsed.FirstOrDefault(e => !Regex.IsMatch(e, @"^\.[a-z0-9]{1,10}$"));
            if (bad != null)
            {
                return $"拡張子に使えない文字があります: {bad.TrimStart('.')}（英数字 10 文字まで）";
            }
            var st = AppSettings.Instance;
            foreach (List<string> other in new[] { st.ViewExtentions, st.VideoExtentions, st.ArchveExtentions })
            {
                string dup = ReferenceEquals(other, target) ? null : parsed.FirstOrDefault(other.Contains);
                if (dup != null)
                {
                    return $"ほかの種類の拡張子と重なっています: {dup.TrimStart('.')}";
                }
            }
            return null;
        }

        /// <summary>分類「表示」に、画像表示部の背景の色・市松模様・明るさの差を足す（F64）。変えたらすぐ画像表示部へ反映する。</summary>
        private void AddBackgroundSettings(SettingsPage display)
        {
            var st = AppSettings.Instance;
            display.Items.Add(new ColorSetting
            {
                Title = "背景の色",
                Description = "画像表示部の背景（画像の周りの余白）の色。動画の周りは黒のままです。",
                Get = () => CheckerColors.TryParseHex(st.BackgroundColor, out var c) ? c : CheckerColors.DefaultColor,
                Set = c => { st.BackgroundColor = CheckerColors.ToHex(c); ApplyPictureBackground(); }
            });
            display.Items.Add(new CheckSetting
            {
                Title = "市松模様にする",
                Description = "背景を、上の色の明るさを少し上げ下げした 2 色の市松模様にします。透過のある画像の透けた部分を見分けられます。",
                Get = () => st.CheckerBackground,
                Set = v => { st.CheckerBackground = v; ApplyPictureBackground(); }
            });
            display.Items.Add(new NumberSetting
            {
                Title = "市松模様の明るさの差",
                Unit = "%", Min = 1, Max = 30,
                Description = "市松模様の 2 色を、背景の色の明るさから上下にどれだけ離すか（明るさ 0〜100% のうち）。黒・白に近い色では、片側へまとめてずらします。",
                Get = () => st.CheckerContrast,
                Set = v => { st.CheckerContrast = v; ApplyPictureBackground(); },
                Enabled = () => st.CheckerBackground
            });
        }

        /// <summary>分類「全般」に、OS のコーデック（WIC）で読める形式を開くかと、見つかった形式の一覧のボタンを足す（B25）。</summary>
        private void AddWicSettings(SettingsPage page)
        {
            var st = AppSettings.Instance;
            page.Items.Add(new CheckSetting
            {
                Title = "OS のコーデック（WIC）で読める形式も開く",
                Description = "Windows に入っている画像のコーデックが読める形式（JPEG XR・HEIF・AVIF など）も、一覧に出して表示します。"
                    + "Microsoft Store で画像・動画の拡張機能を入れると、PontView を起動し直したときに対象が増えます。カメラの RAW も対象にします（「Raw Image Extension」があれば、それで読みます）。",
                Get = () => st.UseWicCodecs,
                Set = v => { st.UseWicCodecs = v; RefreshList(); }
            });
            var list = new ActionSetting
            {
                Title = "WIC で読める形式",
                Description = "この PC の WIC のデコーダと、それが読む拡張子を一覧で見ます。",
                Status = () => $"デコーダ {WicCodecs.Codecs.Count} 個"
            };
            list.Buttons.Add(new KeyValuePair<string, Action>("WIC で読める形式...", ShowWicCodecs));
            page.Items.Add(list);
        }

        /// <summary>見つかった WIC のデコーダと拡張子を、一覧で見せる。RAW のデコーダには印を付ける（F67）。</summary>
        private void ShowWicCodecs()
        {
            var text = new System.Text.StringBuilder();
            foreach (WicCodecs.Codec codec in WicCodecs.Codecs)
            {
                text.Append(codec.Name).Append(codec.IsRaw ? "（カメラの RAW）" : "").AppendLine();
                text.Append("    ").AppendLine(string.Join(" ", codec.Extensions.Select(e => e.TrimStart('.'))));
            }
            if (WicCodecs.Codecs.Count == 0)
            {
                text.AppendLine("WIC のデコーダが見つかりません。");
            }
            MessageBox.Show(Form.ActiveForm ?? this, text.ToString(), "WIC で読める形式", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// 画像表示部の背景を設定に合わせる（F64）。色が読めない・差が範囲外のときは既定に直して保存の値もそろえる。
        /// </summary>
        private void ApplyPictureBackground()
        {
            var st = AppSettings.Instance;
            if (!CheckerColors.TryParseHex(st.BackgroundColor, out var color))
            {
                AppLog.Warn("FormMain.Settings", $"背景の色が読めないため、既定の黒にする: {st.BackgroundColor}");
                st.BackgroundColor = CheckerColors.ToHex(CheckerColors.DefaultColor);
            }
            st.CheckerContrast = Math.Clamp(st.CheckerContrast, 1, 30);
            pictureBox1.SetBackground(color, st.CheckerBackground, st.CheckerContrast);
        }
    }
}
