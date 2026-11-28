namespace PontView
{
    /// <summary>
    /// Delete キーでファイルを削除するかの設定（F51）。切っても、右クリック・メニューの「削除」では削除できる。
    /// 本棚の登録を外す・本棚を削除する Delete（ファイルを消さない）は、この設定に関係なく使える。
    /// </summary>
    public partial class FormMain
    {
        /// <summary>Delete キーでファイル・フォルダを削除するか（設定画面の「全般」）。</summary>
        private static bool DeleteKeyDeletes => AppSettings.Instance.DeleteKeyDeletes;

        /// <summary>ファイルを消す「削除」の項目に出すキーの表示。Delete キーが効かないときは出さない。</summary>
        private static string DeleteKeyLabel => DeleteKeyDeletes ? "Del" : null;

        /// <summary>設定画面の分類「全般」に、Delete キーの設定を足す。</summary>
        private void AddDeleteKeySettings(SettingsPage page)
        {
            page.Items.Add(new CheckSetting
            {
                Title = "Delete キーでファイルを削除する",
                Description = "一覧・検索の結果・親の一覧・フォルダのツリー・本棚の下の階層で Delete キーを押すと、ファイルやフォルダを削除します"
                    + "（ごみ箱へ移すか・確認は、エクスプローラの設定どおり）。切っても、右クリックやメニュー「ファイル」の「削除」では削除できます。"
                    + "本棚の登録を外す Delete キーは、この設定に関係なく使えます。",
                Get = () => AppSettings.Instance.DeleteKeyDeletes,
                Set = v =>
                {
                    AppSettings.Instance.DeleteKeyDeletes = v;
                    _fileDeleteItem.ShortcutKeyDisplayString = DeleteKeyLabel;   // メニュー「ファイル」の「削除」のキーの表示
                }
            });
        }
    }
}
