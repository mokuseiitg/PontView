using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PontView
{
    /// <summary>
    /// 検索のプリセット 1 件（F86）。検索のパネルの条件すべて（検索欄の文字・検索場所とその場所・対象・オプション）に名前を付けたもの。
    /// </summary>
    public sealed class SearchPreset
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("query")] public string Query { get; set; } = "";
        [JsonPropertyName("underLocation")] public bool UnderLocation { get; set; }
        [JsonPropertyName("location")] public string Location { get; set; } = "";
        [JsonPropertyName("pictures")] public bool Pictures { get; set; } = true;
        [JsonPropertyName("archives")] public bool Archives { get; set; } = true;
        [JsonPropertyName("folders")] public bool Folders { get; set; } = true;
        [JsonPropertyName("matchCase")] public bool MatchCase { get; set; }
        [JsonPropertyName("wholeWord")] public bool WholeWord { get; set; }
        [JsonPropertyName("matchPath")] public bool MatchPath { get; set; }
        [JsonPropertyName("regex")] public bool Regex { get; set; }
        [JsonPropertyName("diacritics")] public bool Diacritics { get; set; }

        /// <summary>写し（整理の画面は写しの上で直し、取りやめたら元のまま残すため）。</summary>
        public SearchPreset Clone()
        {
            return (SearchPreset)MemberwiseClone();
        }
    }

    /// <summary>
    /// 検索のプリセットの一覧と、config\search_presets.json の読み書き（F86）。本棚と同じく、利用者が登録したものなので平文で保存する
    /// （別の PC に持ち運んで使えるように。F9 の例外）。履歴の削除・履歴の ON/OFF の対象にしない。
    /// </summary>
    public sealed class SearchPresetDocument
    {
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        [JsonPropertyName("presets")] public List<SearchPreset> Presets { get; set; } = new List<SearchPreset>();

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping   // ファイルに保存するだけなので、HTML 向けのエスケープは要らない
        };

        public static string FilePath
        {
            get { return Path.Combine(AppSettings.Instance.SettingFileDirectory, "search_presets.json"); }
        }

        /// <summary>名前の同じプリセット（大文字と小文字は区別しない）。無ければ null。</summary>
        public SearchPreset Find(string name)
        {
            return Presets.Find(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 読み込む。ファイルが無いときは空。壊れているときは、元のファイルを .bad に残して空を返し、error に理由を入れる
        /// （呼び出し側が利用者に知らせる。本棚と同じ）。
        /// </summary>
        public static SearchPresetDocument Load(out string error)
        {
            error = null;
            string path = FilePath;
            if (!File.Exists(path))
            {
                return new SearchPresetDocument();
            }
            try
            {
                var document = JsonSerializer.Deserialize<SearchPresetDocument>(File.ReadAllText(path, Encoding.UTF8), Options) ?? new SearchPresetDocument();
                // 手で書き換えたファイルの欠け（null・名前の無いもの）を除く
                document.Presets ??= new List<SearchPreset>();
                document.Presets.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Name));
                foreach (SearchPreset preset in document.Presets)
                {
                    preset.Query ??= "";
                    preset.Location ??= "";
                }
                return document;
            }
            catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                AppLog.Error("SearchPreset", "search_presets.json を読めません", ex);
                error = ex.Message;
                try
                {
                    File.Copy(path, path + ".bad", true);
                }
                catch (Exception copyEx) when (copyEx is IOException || copyEx is UnauthorizedAccessException)
                {
                    AppLog.Warn("SearchPreset", "読めないプリセットのファイルを .bad に残せません", copyEx);
                }
                return new SearchPresetDocument();
            }
        }

        /// <summary>保存する。一時ファイルに書いてから置き換える。失敗したときは例外を呼び出し側へ返す。</summary>
        public void Save()
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options), new UTF8Encoding(false));
            File.Move(temp, path, true);
        }
    }
}
