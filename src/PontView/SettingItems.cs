using System;
using System.Collections.Generic;

namespace PontView
{
    /// <summary>
    /// 設定画面の 1 項目（F13）。名前と説明を持ち、値の読み書きは呼び出し側（FormMain.Settings）が渡す。
    /// </summary>
    public abstract class SettingItem
    {
        public string Title;
        public string Description;   // 項目の下に出す短い説明

        /// <summary>選べるか。null なら常に選べる。ほかの項目を変えるたびに確かめ直す（市松模様が OFF のときの明るさの差など。F64）。</summary>
        public Func<bool> Enabled;
    }

    /// <summary>色（見本と「変更...」のボタン。Windows の色の選択のダイアログで選ぶ。F64）。</summary>
    public sealed class ColorSetting : SettingItem
    {
        public Func<System.Drawing.Color> Get;
        public Action<System.Drawing.Color> Set;
    }

    /// <summary>チェックボックス。</summary>
    public sealed class CheckSetting : SettingItem
    {
        public Func<bool> Get;
        public Action<bool> Set;
    }

    /// <summary>選択肢（ラジオボタン）。値は選択肢の番号。</summary>
    public sealed class ChoiceSetting : SettingItem
    {
        public string[] Choices;
        public Func<int> Get;
        public Action<int> Set;
    }

    /// <summary>整数（範囲と単位つき）。範囲外は受け付けない。</summary>
    public sealed class NumberSetting : SettingItem
    {
        public int Min;
        public int Max;
        public string Unit;
        public Func<int> Get;
        public Action<int> Set;
    }

    /// <summary>1 行の文字。Set は、受け付けないときに理由を返す（受け付けたら null）。Default があれば「既定に戻す」を出す。</summary>
    public sealed class TextSetting : SettingItem
    {
        public Func<string> Get;
        public Func<string, string> Set;
        public string Default;
    }

    /// <summary>状態の表示とボタン（VLC の状態と探し直しなど）。ボタンを押したあと、状態を出し直す。</summary>
    public sealed class ActionSetting : SettingItem
    {
        public Func<string> Status;
        public List<KeyValuePair<string, Action>> Buttons = new List<KeyValuePair<string, Action>>();
    }

    /// <summary>設定画面の分類（左の一覧の 1 行）と、その項目。</summary>
    public sealed class SettingsPage
    {
        public string Name;
        public List<SettingItem> Items = new List<SettingItem>();
    }
}
