using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using PontView.FolderView;

namespace PontView
{
    /// <summary>
    /// 本棚のテキストの書き出し・取り込み（F39）の操作。形式と文字コードは ShelfText。
    /// 最後に使ったフォルダは shelf.json の textFolder に覚える（パスなので settings.xml には入れない）。
    /// </summary>
    public partial class FormMain
    {
        private const string ShelfTextFilter = "テキスト UTF-8 (*.txt)|*.txt|テキスト Shift_JIS (*.txt)|*.txt";
        private const int MaxRejectedLines = 20;   // 結果に出す、取り込めない行の数

        /// <summary>本棚の登録項目を、1 行 1 パスのテキストに書き出す。shelf が null なら何もしない。</summary>
        private void CmdExportShelf(Shelf shelf)
        {
            if (shelf == null)
            {
                return;
            }
            using (var dialog = new SaveFileDialog
            {
                Title = $"本棚「{shelf.Name}」を書き出す",
                Filter = ShelfTextFilter,
                FileName = ShelfText.SafeFileName(shelf.Name) + ".txt",
                InitialDirectory = ShelfTextFolder(),
                OverwritePrompt = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                bool shiftJis = dialog.FilterIndex == 2;
                int written;
                List<string> unwritable;
                try
                {
                    written = ShelfText.Write(dialog.FileName, shelf.Entries.Select(e => e.Path), shiftJis, out unwritable);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    AppLog.Error("FormMain.ShelfText", "本棚を書き出せません", ex);
                    MessageBox.Show(this, $"本棚を書き出せません。\n{ex.Message}", "本棚の書き出し", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                RememberShelfTextFolder(dialog.FileName);
                _statusLabel.Text = $"本棚を書き出しました: {written} 件（{Path.GetFileName(dialog.FileName)}）";
                if (unwritable.Count > 0)
                {
                    string names = string.Join("\n", unwritable.Take(MaxRejectedLines).Select(ShelfEntry.DefaultName));
                    string more = unwritable.Count > MaxRejectedLines ? $"\n…ほか {unwritable.Count - MaxRejectedLines} 件" : "";
                    MessageBox.Show(this, $"Shift_JIS で書けない文字を含む {unwritable.Count} 件は、書き出しませんでした。\nUTF-8 で書き出すと、すべて書けます。\n\n{names}{more}",
                        "本棚の書き出し", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        /// <summary>テキストから新しい本棚を作る（名前はファイル名。同じ名前の本棚があれば、追加するか確かめる）。</summary>
        private void CmdNewShelfFromText()
        {
            CmdImportShelf(null);
        }

        /// <summary>
        /// 1 行 1 パスのテキストを、本棚（shelf。ふつうは選んでいる本棚）の末尾に取り込む。null なら、ファイル名の本棚を新しく作る
        /// （同じ名前の本棚があれば、そこへ追加するか確かめる。ShelfForText）。
        /// 同じパスは入れない。存在は確かめずに登録し（灰色になりうる）、取り込んだ本棚を展開して背景で確かめる。
        /// </summary>
        private void CmdImportShelf(Shelf shelf)
        {
            string file;
            using (var dialog = new OpenFileDialog
            {
                Title = shelf != null ? $"本棚「{shelf.Name}」に取り込む" : "テキストから新しい本棚を作る",
                Filter = "テキスト (*.txt)|*.txt|すべてのファイル (*.*)|*.*",
                InitialDirectory = ShelfTextFolder()
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                file = dialog.FileName;
            }
            ShelfText.ReadResult read;
            try
            {
                read = ShelfText.Read(file);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                AppLog.Error("FormMain.ShelfText", "本棚のテキストを読めません", ex);
                MessageBox.Show(this, $"テキストを読めません。\n{ex.Message}", "本棚に取り込む", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            RememberShelfTextFolder(file);   // 取り込めた行が無くても、選んだフォルダは覚える
            shelf ??= ShelfForText(Path.GetFileNameWithoutExtension(file));
            if (shelf == null)
            {
                return;   // 同じ名前の本棚への追加を取りやめた
            }
            int added = AddImportedEntries(shelf, read.Paths.Select(l => l.Path), out int duplicated);
            SaveShelf();   // 1,000 件でも保存は 1 回

            // 取り込んだ本棚を選んで展開し、存在の確認（背景）を始める
            FolderNode shelfNode = _shelfTree.FindShelfNode(shelf);
            if (_shelfView && shelfNode != null)
            {
                _shelfTree.Select(shelfNode);
                _shelfTree.Expand(shelfNode);
                _ = CheckShelfAsync(shelf);   // 既に展開していたときも確かめる
            }
            _statusLabel.Text = $"本棚「{shelf.Name}」に {added} 件を取り込みました";
            ShowImportResult(shelf, read, added, duplicated);
        }

        /// <summary>
        /// テキストの取り込み先の本棚（名前はファイル名）。同じ名前（大文字・小文字を区別しない）の本棚があれば、そこへ追加するか確かめ、
        /// 「追加」ならその本棚、「キャンセル」なら null。無ければ本棚の並びの末尾に新しく作る（本棚の名前は重ならない決まり。F32）。
        /// </summary>
        private Shelf ShelfForText(string name)
        {
            name = string.IsNullOrWhiteSpace(name) ? "取り込んだ本棚" : name.Trim();
            Shelf same = _shelfDoc.FindShelf(name);
            if (same != null)
            {
                var add = new TaskDialogButton("追加");
                var page = new TaskDialogPage
                {
                    Caption = "テキストから新しい本棚を作る",
                    Heading = $"同じ名前の本棚「{same.Name}」があります（登録 {same.Entries.Count} 件）。",
                    Text = "この本棚に追加しますか。同じパスの項目は入れません。",
                    Icon = TaskDialogIcon.Information,
                    Buttons = { add, TaskDialogButton.Cancel },
                    DefaultButton = add
                };
                return TaskDialog.ShowDialog(this, page) == add ? same : null;
            }
            var shelf = new Shelf { Name = name };
            _shelfDoc.Shelves.Add(shelf);
            _shelfTree.Sync();
            return shelf;
        }

        /// <summary>本棚の末尾に足す（同じパスは除く）。登録日時は今（F41）。状態は確かめていない（Unknown）まま。保存はしない。</summary>
        private int AddImportedEntries(Shelf shelf, IEnumerable<string> paths, out int duplicated)
        {
            var existing = new HashSet<string>(shelf.Entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            DateTimeOffset now = ShelfEntry.Now();
            int added = 0;
            duplicated = 0;
            foreach (string path in paths)
            {
                if (!existing.Add(path))
                {
                    duplicated++;
                    continue;
                }
                var entry = new ShelfEntry { Path = path, Added = now };
                shelf.Entries.Add(entry);
                added++;
            }
            if (added > 0)
            {
                _shelfTree.Sync();   // 1,000 件でも、ツリーへの反映は 1 回
            }
            return added;
        }

        private void ShowImportResult(Shelf shelf, ShelfText.ReadResult read, int added, int duplicated)
        {
            var text = new StringBuilder();
            text.AppendLine($"本棚「{shelf.Name}」に取り込みました（文字コード: {read.EncodingName}）。");
            text.AppendLine();
            text.AppendLine($"登録: {added} 件");
            if (duplicated > 0)
            {
                text.AppendLine($"既に登録済み: {duplicated} 件");
            }
            if (read.Rejected.Count > 0)
            {
                text.AppendLine($"取り込めない行: {read.Rejected.Count} 件");
                foreach (ShelfText.Rejected rejected in read.Rejected.Take(MaxRejectedLines))
                {
                    text.AppendLine($"  {rejected.Number} 行目: {rejected.Reason}（{rejected.Text}）");
                }
                if (read.Rejected.Count > MaxRejectedLines)
                {
                    text.AppendLine($"  …ほか {read.Rejected.Count - MaxRejectedLines} 件");
                }
            }
            MessageBox.Show(this, text.ToString(), "本棚に取り込む", MessageBoxButtons.OK,
                read.Rejected.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        /// <summary>ダイアログの初めの場所。覚えたフォルダが無い・無くなっていれば「ドキュメント」。</summary>
        private string ShelfTextFolder()
        {
            string folder = _shelfDoc.TextFolder;
            try
            {
                // ネットワークは確かめずに渡す（UI を待たせない。届かなければダイアログが既定の場所で開く）
                if (!string.IsNullOrEmpty(folder) && (ShelfEntryChecker.IsNetwork(folder) || Directory.Exists(folder)))
                {
                    return folder;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                AppLog.Warn("FormMain.ShelfText", "本棚のテキストのフォルダを確かめられません", ex);
            }
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        /// <summary>使ったファイルのフォルダを覚え、変わっていれば shelf.json に保存する。</summary>
        private void RememberShelfTextFolder(string file)
        {
            string folder = Path.GetDirectoryName(file);
            if (string.IsNullOrEmpty(folder) || string.Equals(folder, _shelfDoc.TextFolder, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            _shelfDoc.TextFolder = folder;
            SaveShelf();
        }
    }
}
