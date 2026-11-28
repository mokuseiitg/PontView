using System;
using System.Windows.Forms;
using PontView.Items;
using Vanara.PInvoke;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace PontView.FolderView
{
    /// <summary>
    /// ツリー・一覧の行へのドロップを、そのフォルダのシェルのドロップ先（IDropTarget）へ中継する（ExpTreeLib の CtvDropWrapper の代わり）。
    /// コピー・移動・ショートカットの作成と、その確認・進み具合の表示は、エクスプローラと同じくシェルが行う。
    /// </summary>
    internal sealed class ShellDropHelper : IDisposable
    {
        private ShellUiObject _target;
        private ViewItem _targetItem;

        private Ole32.IDropTarget Target => (Ole32.IDropTarget)_target?.Object;

        /// <summary>
        /// ドラッグがフォルダ folder の上にある（null は落とせない場所）。フォルダが変わればシェルのドロップ先を取り替える。
        /// 戻り値は、シェルが決めた効果（落とせなければ None）。
        /// </summary>
        public DragDropEffects Over(ViewItem folder, DragEventArgs e)
        {
            if (!(e.Data is ComDataObject data))
            {
                return DragDropEffects.None;
            }
            var point = new POINT(e.X, e.Y);
            var keys = (MouseButtonState)e.KeyState;
            var effect = (Ole32.DROPEFFECT)e.AllowedEffect;
            if (!ReferenceEquals(folder, _targetItem))
            {
                Leave();
                _targetItem = folder;
                _target = folder == null ? null : ShellBridge.GetDropTarget(folder);
                if (_target == null)
                {
                    return DragDropEffects.None;
                }
                return Target.DragEnter(data, keys, point, ref effect).Succeeded ? (DragDropEffects)effect : DragDropEffects.None;
            }
            if (_target == null)
            {
                return DragDropEffects.None;
            }
            return Target.DragOver(keys, point, ref effect).Succeeded ? (DragDropEffects)effect : DragDropEffects.None;
        }

        /// <summary>ドラッグが外れた。</summary>
        public void Leave()
        {
            if (_target != null)
            {
                Target.DragLeave();
                _target.Dispose();
            }
            _target = null;
            _targetItem = null;
        }

        /// <summary>落とす。シェルがコピー・移動などを行う。戻り値は行った効果。</summary>
        public DragDropEffects Drop(DragEventArgs e)
        {
            if (_target == null || !(e.Data is ComDataObject data))
            {
                Leave();
                return DragDropEffects.None;
            }
            var effect = (Ole32.DROPEFFECT)e.AllowedEffect;
            try
            {
                Target.Drop(data, (MouseButtonState)e.KeyState, new POINT(e.X, e.Y), ref effect).ThrowIfFailed();
                return (DragDropEffects)effect;
            }
            finally
            {
                _target.Dispose();
                _target = null;
                _targetItem = null;
            }
        }

        public void Dispose()
        {
            Leave();
        }
    }
}
