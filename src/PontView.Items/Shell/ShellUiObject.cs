using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Vanara.PInvoke;

namespace PontView.Items
{
    /// <summary>
    /// 項目（同じフォルダの中の 1 つ以上）の、シェルの UI オブジェクト（IContextMenu・IDropTarget など）を得て、使い終えたら片付ける（T16）。
    /// PIDL は SHParseDisplayName で自分で作り、Dispose で自分で解放する（Vanara の PIDL・ShellContextMenu に預けない。
    /// 2026-10-31、Vanara の ShellContextMenu の後片付けでヒープが壊れて落ちたため）。UI スレッド（STA）で作り、同じスレッドで使う。
    /// </summary>
    public sealed class ShellUiObject : IDisposable
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

        [DllImport("shell32.dll")]
        private static extern int SHBindToParent(IntPtr pidl, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object folder, out IntPtr childPidl);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr p);

        private static readonly Guid IidShellFolder = typeof(Shell32.IShellFolder).GUID;

        private readonly List<IntPtr> _pidls = new List<IntPtr>();
        private object _parent;

        private ShellUiObject()
        {
        }

        /// <summary>得た UI オブジェクト（呼んだ側が使う型に変えて使う）。</summary>
        public object Object { get; private set; }

        /// <summary>
        /// items（同じフォルダの中の項目）の UI オブジェクトを得る。得られなければ、理由を書いた InvalidOperationException
        /// （書庫の中・260 文字を超えるパス・シェルが受け付けない項目）。
        /// </summary>
        public static ShellUiObject Create(IReadOnlyList<ViewItem> items, Guid iid, IntPtr hwnd)
        {
            var ui = new ShellUiObject();
            try
            {
                var children = new IntPtr[items.Count];
                for (int i = 0; i < items.Count; i++)
                {
                    ViewItem item = items[i];
                    if (!ShellBridge.IsShellItem(item))
                    {
                        throw new InvalidOperationException("書庫の中の項目には、この操作はできません。");
                    }
                    IntPtr pidl = Parse(item);
                    ui._pidls.Add(pidl);
                    // 親フォルダは 1 つ目の項目から得る（ほかの項目も同じ親の中にある前提。子の PIDL は各項目の PIDL の中を指す）
                    Guid folderIid = IidShellFolder;
                    int hr = SHBindToParent(pidl, ref folderIid, out object parent, out children[i]);
                    if (hr != 0)
                    {
                        throw new InvalidOperationException($"「{item.DisplayName}」の親フォルダをシェルで開けません（0x{hr:X8}）。");
                    }
                    if (i == 0)
                    {
                        ui._parent = parent;
                    }
                    else
                    {
                        Marshal.ReleaseComObject(parent);
                    }
                }
                var folder = (Shell32.IShellFolder)ui._parent;
                HRESULT result = folder.GetUIObjectOf(hwnd, (uint)children.Length, children, iid, IntPtr.Zero, out object obj);
                if (result.Failed || obj == null)
                {
                    throw new InvalidOperationException($"この項目には、この操作はできません（0x{(int)result:X8}）。");
                }
                ui.Object = obj;
                return ui;
            }
            catch
            {
                ui.Dispose();
                throw;
            }
        }

        /// <summary>項目の PIDL を作る（呼んだ側が CoTaskMemFree で解放する）。</summary>
        private static IntPtr Parse(ViewItem item)
        {
            string name = item.FullPath;
            int hr = SHParseDisplayName(name, IntPtr.Zero, out IntPtr pidl, 0, out _);
            if (hr != 0 && name.StartsWith("::", StringComparison.Ordinal))
            {
                hr = SHParseDisplayName("shell:" + name, IntPtr.Zero, out pidl, 0, out _);   // クイック アクセスなど
            }
            if (hr != 0 || pidl == IntPtr.Zero)
            {
                if (name.Length >= 260)
                {
                    throw new InvalidOperationException("パスが長すぎるため、この操作はできません。名前を短くしてください。");
                }
                throw new InvalidOperationException($"「{item.DisplayName}」をシェルで開けません（0x{hr:X8}）。");
            }
            return pidl;
        }

        /// <summary>UI オブジェクト・親フォルダを解放し、PIDL を解放する（この順。UI オブジェクトが PIDL を使い終えてから）。</summary>
        public void Dispose()
        {
            if (Object != null)
            {
                Marshal.ReleaseComObject(Object);
                Object = null;
            }
            if (_parent != null)
            {
                Marshal.ReleaseComObject(_parent);
                _parent = null;
            }
            foreach (IntPtr pidl in _pidls)
            {
                CoTaskMemFree(pidl);
            }
            _pidls.Clear();
        }
    }
}
