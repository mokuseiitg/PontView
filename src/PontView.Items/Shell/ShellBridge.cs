using System;
using Vanara.PInvoke;

namespace PontView.Items
{
    /// <summary>
    /// 閲覧項目とシェルの機能の橋渡し（T16 の要件 4.8）。右クリック・ドロップで使う UI オブジェクトは ShellUiObject で、その時だけ作る。
    /// 書庫の中の項目はシェルの項目にならない。UI スレッド（STA）から呼ぶ。
    /// </summary>
    public static class ShellBridge
    {
        /// <summary>シェルの機能が使えるか（ディスク上の項目とシェルの仮想フォルダ。書庫の中は不可）。</summary>
        public static bool IsShellItem(ViewItem item)
        {
            return item != null && !item.IsInArchive;
        }

        /// <summary>
        /// フォルダ（シェルの項目）のドロップ先を得る（中身は Ole32.IDropTarget）。ドロップを受けない項目（7z・rar など）は null。
        /// 呼んだ側が Dispose する。
        /// </summary>
        public static ShellUiObject GetDropTarget(ViewItem folder)
        {
            if (!IsShellItem(folder) || !folder.IsContainer)
            {
                return null;
            }
            try
            {
                ShellUiObject ui = ShellUiObject.Create(new[] { folder }, typeof(Ole32.IDropTarget).GUID, IntPtr.Zero);
                if (ui.Object is Ole32.IDropTarget)
                {
                    return ui;
                }
                ui.Dispose();
                return null;
            }
            catch (InvalidOperationException ex)
            {
                System.Diagnostics.Trace.WriteLine($"[ShellBridge] {folder.FullPath} はドロップを受けない: {ex.Message}");
                return null;
            }
        }
    }
}
