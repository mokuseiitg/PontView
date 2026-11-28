using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace PontView
{
    /// <summary>
    /// 検索のプリセット（F86）。検索欄の下の「プリセット ▾」のメニューで、呼び出し（条件を入れてすぐ検索）・今の条件の保存・整理を行う。
    /// プリセットは config\search_presets.json に保存する（SearchPreset.cs）。
    /// </summary>
    public partial class FormMain
    {
        private SearchPresetDocument _searchPresets = new SearchPresetDocument();
        private readonly ContextMenuStrip _presetMenu = new ContextMenuStrip();

        /// <summary>プリセットを読み、「プリセット ▾」をつなぐ。InitSearch（検索のパネルを作った後）から呼ぶ。</summary>
        private void InitSearchPresets()
        {
            _searchPresets = SearchPresetDocument.Load(out string error);
            if (error != null)
            {
                AddStartupNotice($"検索のプリセット（search_presets.json）を読めません。空で始めます（元のファイルは search_presets.json.bad）: {error}");   // 起動の復元の後に出す（B60）
            }
            _searchPanel.PresetRequested += (s, e) => ShowPresetMenu();
        }

        /// <summary>「プリセット ▾」のメニューを、ボタンの下に出す。上からプリセットの名前・―・保存・整理。</summary>
        private void ShowPresetMenu()
        {
            _presetMenu.Items.Clear();
            foreach (SearchPreset preset in _searchPresets.Presets)
            {
                SearchPreset target = preset;
                var item = new ToolStripMenuItem(preset.Name.Replace("&", "&&")) { ToolTipText = PresetSummary(preset) };
                item.Click += (s, e) => ApplySearchPreset(target);
                _presetMenu.Items.Add(item);
            }
            if (_searchPresets.Presets.Count == 0)
            {
                _presetMenu.Items.Add(new ToolStripMenuItem("（プリセットなし）") { Enabled = false });
            }
            _presetMenu.Items.Add(new ToolStripSeparator());
            var save = new ToolStripMenuItem("今の条件を保存(&S)...");
            save.Click += (s, e) => SaveCurrentSearchPreset();
            var organize = new ToolStripMenuItem("プリセットの整理(&M)...") { Enabled = _searchPresets.Presets.Count > 0 };
            organize.Click += (s, e) => OrganizeSearchPresets();
            _presetMenu.Items.Add(save);
            _presetMenu.Items.Add(organize);
            Control button = _searchPanel.PresetButton;
            _presetMenu.Show(button, new System.Drawing.Point(0, button.Height));
        }

        /// <summary>メニューのツールチップ: 検索欄の文字と場所。</summary>
        private static string PresetSummary(SearchPreset preset)
        {
            string place = preset.UnderLocation ? preset.Location : "すべて";
            return $"{preset.Query}\n場所: {place}";
        }

        /// <summary>プリセットの条件をすべてパネルに入れ、すぐ 1 回検索する（自動検索の設定に関わらない。D3）。</summary>
        private void ApplySearchPreset(SearchPreset preset)
        {
            _settingShelfSearch = true;   // 条件を入れている間は、条件の変更による自動検索をしない（F72 と同じ）
            try
            {
                _searchPanel.ApplyConditions(preset);
            }
            finally
            {
                _settingShelfSearch = false;
            }
            _ = RunSearchAsync();
            // 場所が無くなっていても、そのまま検索する（0 件になる）。理由はステータスバーで知らせる（D7）
            if (preset.UnderLocation && preset.Location.Length > 0 && !Directory.Exists(preset.Location) && !File.Exists(preset.Location))
            {
                _statusLabel.Text = $"プリセット「{preset.Name}」の場所が見つかりません: {preset.Location}";
            }
            else
            {
                _statusLabel.Text = $"プリセット「{preset.Name}」で検索しました";
            }
        }

        /// <summary>今の条件に名前を付けて保存する。同じ名前があれば、置き換えてよいか聞く（D4）。</summary>
        private void SaveCurrentSearchPreset()
        {
            string initial = _searchPanel.QueryText.Length > 0 ? _searchPanel.QueryText : UniquePresetName();
            string name;
            using (var dialog = new FormShelfName("検索のプリセットを保存", initial, null, "プリセットの名前(&N):"))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                name = dialog.ShelfName;
            }
            SearchPreset preset = _searchPanel.CaptureConditions(name);
            SearchPreset same = _searchPresets.Find(name);
            if (same != null)
            {
                if (!ConfirmReplacePreset(this, same.Name))
                {
                    return;
                }
                _searchPresets.Presets[_searchPresets.Presets.IndexOf(same)] = preset;   // 並びの位置はそのまま
            }
            else
            {
                _searchPresets.Presets.Add(preset);
            }
            if (SaveSearchPresets())
            {
                _statusLabel.Text = $"検索のプリセット「{name}」を保存しました";
            }
        }

        /// <summary>「プリセット n」のうち、まだ無い名前（検索欄が空のときの初めの名前）。</summary>
        private string UniquePresetName()
        {
            for (int n = _searchPresets.Presets.Count + 1; ; n++)
            {
                string name = $"プリセット {n}";
                if (_searchPresets.Find(name) == null)
                {
                    return name;
                }
            }
        }

        /// <summary>同じ名前のプリセットを置き換えてよいか聞く（保存・整理の名前の変更で共通）。</summary>
        internal static bool ConfirmReplacePreset(IWin32Window owner, string name)
        {
            return MessageBox.Show(owner, $"プリセット「{name}」はもうあります。置き換えますか。", "検索のプリセット",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        /// <summary>整理の画面を出す。OK なら、名前の変更・削除・並べ替えを反映して保存する（D5）。</summary>
        private void OrganizeSearchPresets()
        {
            using (var dialog = new FormSearchPresets(_searchPresets.Presets))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                _searchPresets.Presets = new List<SearchPreset>(dialog.Result);
            }
            if (SaveSearchPresets())
            {
                _statusLabel.Text = "検索のプリセットを整理しました";
            }
        }

        /// <summary>保存する。失敗したらログに残し、ステータスバーで知らせて false。</summary>
        private bool SaveSearchPresets()
        {
            try
            {
                _searchPresets.Save();
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                AppLog.Error("FormMain.SearchPreset", "search_presets.json を保存できません", ex);
                _statusLabel.Text = $"検索のプリセットを保存できません: {ex.Message}";
                return false;
            }
        }
    }
}
