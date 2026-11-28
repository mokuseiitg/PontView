using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace PontView
{
    /// <summary>複数の項目を選んだときの起動のしかた。</summary>
    public enum MultiSelectMode
    {
        /// <summary>1 件ずつ、アプリを起動する。</summary>
        OneByOne,

        /// <summary>1 回の起動で、すべてのファイルを渡す。</summary>
        Batch
    }

    /// <summary>
    /// 登録した外部アプリ 1 件（F31）。パラメータには、{path} などのプレースホルダを書ける（<see cref="ExternalAppLauncher"/>）。
    /// </summary>
    public class ExternalApp
    {
        /// <summary>メニューに出す名前。</summary>
        public string Name = "";

        /// <summary>実行ファイル。環境変数（%USERPROFILE% など）を使える。</summary>
        public string Executable = "";

        /// <summary>パラメータ（プレースホルダ入り）。</summary>
        public string Arguments = "";

        /// <summary>作業フォルダ。空のときは、渡す最初のファイルの親フォルダ。</summary>
        public string WorkingDirectory = "";

        public MultiSelectMode MultiMode = MultiSelectMode.OneByOne;

        /// <summary>パラメータにプレースホルダが 1 つも無いとき、末尾に {path} を足すか。</summary>
        public bool AutoAppendPath = true;

        public ExternalApp Clone()
        {
            return (ExternalApp)MemberwiseClone();
        }
    }

    /// <summary>登録内容の保存形式（config/apps.xml）。</summary>
    public class ExternalAppList
    {
        public List<ExternalApp> Apps = new List<ExternalApp>();

        /// <summary>利用者が指定した VLC のフォルダ（F18）。空なら既定の場所を探す。パスなので settings.xml ではなく、ここに置く。</summary>
        public string VlcDirectory = "";
    }

    /// <summary>
    /// 外部アプリの登録内容を、本体の設定（settings.xml）とは別のファイル（config/apps.xml、平文）に保存・読み込みする。
    /// </summary>
    public static class ExternalAppStore
    {
        /// <summary>登録できる最大数（Leeyes と同じ）。</summary>
        public const int MaxApps = 10;

        private static string FilePath
        {
            get { return Path.Combine(AppSettings.Instance.SettingFileDirectory, "apps.xml"); }
        }

        /// <summary>読み込む。ファイルが無い・壊れているときは空の一覧を返す（壊れているときは、元のファイルを .bad に残す）。</summary>
        public static List<ExternalApp> Load()
        {
            return LoadList().Apps;
        }

        /// <summary>指定された VLC のフォルダ（F18）。無ければ空。</summary>
        public static string LoadVlcDirectory()
        {
            return LoadList().VlcDirectory ?? "";
        }

        /// <summary>VLC のフォルダを保存する（登録した外部アプリはそのまま）。失敗したときは例外を呼び出し側へ返す。</summary>
        public static void SaveVlcDirectory(string directory)
        {
            ExternalAppList list = LoadList();
            list.VlcDirectory = directory ?? "";
            SaveList(list);
        }

        private static ExternalAppList LoadList()
        {
            string path = FilePath;
            if (!File.Exists(path))
            {
                return new ExternalAppList();
            }
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var list = (ExternalAppList)new XmlSerializer(typeof(ExternalAppList)).Deserialize(stream);
                    if (list.Apps.Count > MaxApps)
                    {
                        list.Apps.RemoveRange(MaxApps, list.Apps.Count - MaxApps);
                    }
                    return list;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("ExternalApp", "apps.xml を読めません", ex);
                try { File.Copy(path, path + ".bad", true); } catch (IOException) { }
                return new ExternalAppList();
            }
        }

        /// <summary>保存する。失敗したときは例外を呼び出し側へ返す（呼び出し側が利用者に知らせる）。</summary>
        public static void Save(List<ExternalApp> apps)
        {
            ExternalAppList list = LoadList();   // VLC のフォルダは残す
            list.Apps = apps;
            SaveList(list);
        }

        private static void SaveList(ExternalAppList list)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            using (var stream = File.Create(FilePath))
            {
                new XmlSerializer(typeof(ExternalAppList)).Serialize(stream, list);
            }
        }
    }
}
