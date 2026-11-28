using System;
using System.Diagnostics;
using System.IO;

namespace PontView
{
    /// <summary>
    /// 利用者の PC にある Everything.exe を探して起動する（F38）。起動は利用者がボタンを押したときだけ行う。
    /// 場所は既定のインストール先だけを見る（場所の指定は初版では作らない）。
    /// </summary>
    public static class EverythingLauncher
    {
        /// <summary>Everything.exe のフルパス。見つからなければ null。</summary>
        public static string FindExe()
        {
            string[] bases =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };
            foreach (string dir in bases)
            {
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }
                string path = Path.Combine(dir, "Everything", "Everything.exe");
                if (File.Exists(path))
                {
                    return path;
                }
            }
            return null;
        }

        /// <summary>
        /// Everything をトレイに常駐する形（-startup。窓を出さない）で起動する。失敗したら理由を返す（成功は null）。
        /// </summary>
        public static string Start(string exePath)
        {
            try
            {
                var info = new ProcessStartInfo(exePath) { UseShellExecute = false };
                info.ArgumentList.Add("-startup");
                Process.Start(info)?.Dispose();
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Error("EverythingLauncher", $"Everything を起動できません: {exePath}", ex);
                return ex.Message;
            }
        }
    }
}
