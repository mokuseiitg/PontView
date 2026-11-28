using System;
using System.IO;
using System.Windows.Forms;
using PontView.Items;

namespace PontView
{
    /// <summary>
    /// 外部（エクスプローラなど）からのファイル・フォルダのドロップで開く（F12）。
    /// 受けるのは、画像表示部とウィンドウの空き部分だけ。ツリー・一覧へのドロップは、ツリーの部品・一覧のシェルの動作
    /// （コピー・移動）のまま残す。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>
        /// フォームと画像表示部が、ファイルのドロップを受けるようにする。
        /// </summary>
        private void InitDrop()
        {
            AllowDrop = true;
            pictureBox1.AllowDrop = true;
            DragEnter += OnDropDragEnter;
            DragDrop += OnDropDragDrop;
            pictureBox1.DragEnter += OnDropDragEnter;
            pictureBox1.DragDrop += OnDropDragDrop;
        }

        /// <summary>パス（FileDrop）を持つドロップだけを受ける。</summary>
        private void OnDropDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnDropDragDrop(object sender, DragEventArgs e)
        {
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0)
            {
                _statusLabel.Text = "ドロップされた項目は開けません（パスを取得できません）";
                return;
            }
            string first = paths[0];
            // ドロップ元（エクスプローラ）を待たせないよう、開く処理は、ドロップの処理が戻ってから行う
            BeginInvoke(new Action(() =>
            {
                Activate();
                OpenDroppedPath(first);
                if (paths.Length > 1)
                {
                    _statusLabel.Text = $"複数のうち最初の1つを開きました（{paths.Length} 件）";
                }
            }));
        }

        /// <summary>
        /// ドロップされたパスを開く。フォルダ・書庫は、その場所へ移動して先頭の画像を表示する。
        /// 画像ファイルは、親フォルダへ移動して、その画像を選んで表示する。書庫内のパスは、書庫内の場所へ移動する。
        /// </summary>
        private async void OpenDroppedPath(string path)
        {
            string full = (path ?? "").Trim().Trim('"');
            if (full.Length == 0)
            {
                return;
            }
            _statusLabel.Text = "";
            SwitchToFolderViewForOpen();   // ドロップ・「開く」は、フォルダ表示で開く（Leeyes と同じ。F32）

            if (Directory.Exists(full))
            {
                OpenLocation(full, "");   // 先頭の画像
                return;
            }

            if (File.Exists(full))
            {
                string ext = Path.GetExtension(full).ToLowerInvariant();
                if (AppSettings.Instance.ArchveExtentions.Contains(ext))
                {
                    OpenLocation(full, "");   // 書庫を開いて先頭の画像
                }
                else if (AppSettings.Instance.IsShowable(ext))
                {
                    OpenImageFile(full);
                }
                else
                {
                    _statusLabel.Text = $"開けない形式です: {Path.GetFileName(full)}";
                }
                return;
            }

            // 実在しない: 書庫内のパス（書庫.zip\x.jpg の形）として、書庫の目録で解決を試みる
            ViewItem folder = IsInsideArchivePath(full) ? await ResolveArchiveFolderAsync(full) : null;
            if (folder != null)
            {
                string ext = Path.GetExtension(full).ToLowerInvariant();
                bool isImage = AppSettings.Instance.IsShowable(ext);
                _selectAfterNavigate = isImage ? full : "";
                if (!NavigateToPath(folder.FullPath))   // 書庫の中のフォルダ（画像なら、その親）へ
                {
                    _selectAfterNavigate = null;
                    _statusLabel.Text = $"移動できません: {full}";
                }
                return;
            }
            _statusLabel.Text = $"見つかりません: {full}";
        }

        private ViewItemResolver _resolver;

        /// <summary>パスから、場所の閲覧項目を作る（シェルの最上位からの親を持つ）。見つからなければ null。</summary>
        private async System.Threading.Tasks.Task<ViewItem> ToViewItemAsync(string path)
        {
            _resolver ??= new ViewItemResolver(_items);
            ResolveResult result = await _resolver.ResolveAsync(path, System.Threading.CancellationToken.None);
            return result.Complete ? result.Target : null;
        }

        /// <summary>書庫の中のパスを、入れ物（書庫・書庫の中のフォルダ）に解く。ファイルのパスは、その親。解けなければ null。</summary>
        private async System.Threading.Tasks.Task<ViewItem> ResolveArchiveFolderAsync(string path)
        {
            try
            {
                ViewItem target = await ToViewItemAsync(path);
                if (target != null)
                {
                    return target.IsContainer ? target : target.Parent;
                }
                ViewItem parent = await ToViewItemAsync(Path.GetDirectoryName(path));   // ファイルは目録の入れ物だけをたどるので、親で解く
                return parent != null && parent.IsContainer ? parent : null;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FormMain.Drop", $"書庫の中のパスを解けません: {path}", ex);
                return null;
            }
        }

        /// <summary>
        /// 場所（フォルダ・書庫）へ移動し、画像の自動表示で、指定の画像（空なら先頭）を選ぶ。
        /// 設定「開いたとき最初の画像を表示する」が OFF でも、ドロップでは先頭を表示する。
        /// </summary>
        private async void OpenLocation(string path, string selectPath)
        {
            _selectAfterNavigate = selectPath;
            ViewItem before = _location;
            // 移動を待ってから、移動が起きたかを確かめる（ツリーの移動は背景で経路を調べるので、終わりを待つ。T16）
            if (!LooksNavigable(path) || !await NavigateToPathAsync(path))
            {
                _selectAfterNavigate = null;
                _statusLabel.Text = $"移動できません: {path}";
                return;
            }
            // すでにその場所を表示していて、移動が起きなかったときだけ、自動表示を自分で要求する
            // （移動が起きたときは、場所の選択が要求済み。ここで要求し直すと、書庫を開いた直後の展開（F21）の指定を上書きする）
            if (ReferenceEquals(_location, before) && _selectAfterNavigate != null)
            {
                RequestAutoShow();
            }
        }

        /// <summary>
        /// 画像ファイルを開く。親フォルダへ移動し、その画像を選ぶ。すでに親フォルダを表示していれば、移動せずに選ぶ。
        /// </summary>
        private void OpenImageFile(string file)
        {
            string folder = Path.GetDirectoryName(file);
            if (string.IsNullOrEmpty(folder))
            {
                _statusLabel.Text = $"移動できません: {file}";
                return;
            }
            OpenLocation(folder, file);
        }
    }
}
