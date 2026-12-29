using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace LycorisXILauncher
{
    internal abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void Raise([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    internal sealed class Choice
    {
        public Choice(string value, string label) { Value = value; Label = label; }
        public string Value { get; }
        public string Label { get; }
        // コンボボックスは選択中の項目を一覧からEqualsで探す（カスタムの項目は毎回作り直される）
        public override bool Equals(object? other) => other is Choice c && c.Value == Value && c.Label == Label;
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Label; // スクリーンリーダーが読む名前
    }

    internal sealed class SettingGroup
    {
        public SettingGroup(string title, params SettingItem[] items) { Title = title; Items = items; }
        public string Title { get; }
        public IReadOnlyList<SettingItem> Items { get; }
        public bool IsGamepad { get; set; }
    }

    /// <summary>iniの1つのキー（とくに書かなければ[ffxi]のもの）。変更した瞬間に、そのキーだけがiniに書かれる。空は「書かない」= VanaCoreの既定値。</summary>
    internal abstract class SettingItem : Observable
    {
        private string _raw = "";
        private string? _error;

        protected SettingItem(string key, string label, string help) { Key = key; Label = label; Help = help; }

        public string Section { get; set; } = "ffxi";
        public string Key { get; }
        public string Label { get; }
        public string Help { get; }
        public bool IsSet => _raw != "";
        public string? Error { get => _error; protected set { _error = value; Raise(); } }
        protected string Raw => _raw;

        /// <summary>iniへの書き込み。失敗すれば理由を返す。</summary>
        public Func<SettingItem, string, string?>? Writer { get; set; }

        public virtual void Load(string raw)
        {
            _raw = raw;
            Error = null;
            Changed();
        }

        protected void Commit(string raw)
        {
            if (raw != _raw)
            {
                Error = Writer?.Invoke(this, raw);
                if (Error == null)
                    _raw = raw;
            }
            Changed();
        }

        protected virtual void Changed() => Raise(nameof(IsSet));
    }

    internal sealed class ChoiceItem : SettingItem
    {
        private readonly List<Choice> _choices;
        private readonly Func<string, string> _normalize;

        public ChoiceItem(string key, string label, string help, string defaultLabel, bool ownOption,
                          IEnumerable<Choice> choices, Func<string, string>? normalize = null) : base(key, label, help)
        {
            _choices = new List<Choice> { new Choice("", "既定（" + defaultLabel + "）") };
            _choices.AddRange(choices);
            if (ownOption)
                _choices.Add(new Choice("-1", "FFXI Configの設定に従う"));
            _normalize = normalize ?? (s => s);
        }

        /// <summary>手で書かれた一覧にない値も、消さずにそのまま見せる。</summary>
        public IReadOnlyList<Choice> Choices =>
            _choices.Any(c => c.Value == Current) ? _choices : _choices.Concat(new[] { new Choice(Current, "カスタム: " + Raw) }).ToList();

        private string Current => _normalize(Raw);

        public Choice? Selected
        {
            get => Choices.First(c => c.Value == Current);
            set
            {
                if (value != null && value.Value != Current)
                    Commit(value.Value);
            }
        }

        protected override void Changed()
        {
            base.Changed();
            Raise(nameof(Choices));
            Raise(nameof(Selected));
        }
    }

    internal class TextItem : SettingItem
    {
        private readonly Func<string, string?> _check;
        private readonly IReadOnlyList<string> _presets;
        private string _text = "";

        public TextItem(string key, string label, string help, string placeholder, Func<string, string?> check, params string[] presets)
            : base(key, label, help)
        {
            Placeholder = placeholder;
            _presets = presets;
            _check = check;
        }

        public string Placeholder { get; }
        public virtual IReadOnlyList<string> Presets => _presets;

        public string Text
        {
            get => _text;
            set
            {
                var text = Clean((value ?? "").Trim());
                if (text == _text && Error == null)
                    return;
                _text = text;
                var problem = text == "" || (text == "-1" && Section == "ffxi") ? null : _check(text);
                if (problem != null)
                {
                    Error = problem + "（保存していません）"; // 入力はそのまま残す
                    return;
                }
                Error = null;
                Commit(text);
            }
        }

        protected virtual string Clean(string text) => text;

        protected override void Changed()
        {
            base.Changed();
            if (Error == null)
                _text = Raw;
            Raise(nameof(Text));
        }
    }

    internal sealed class FolderItem : TextItem
    {
        private readonly string? _default;

        /// <summary>defaultFolder: 空欄のときに使われるフォルダ。同じフォルダを選んだら空欄（既定）にする。</summary>
        public FolderItem(string key, string label, string help, string placeholder, string? defaultFolder = null)
            : base(key, label, help, placeholder, s => Store.FolderExists(s) ? null : "フォルダが見つかりません") => _default = defaultFolder;

        /// <summary>「参照」で最初に開くフォルダ</summary>
        public string Start => Text != "" ? Store.FullPath(Text) : _default ?? "";

        protected override string Clean(string text)
        {
            var path = text.Trim('"');
            return _default != null && string.Equals(path.TrimEnd('\\', '/'), _default, StringComparison.OrdinalIgnoreCase) ? "" : path;
        }
    }

    /// <summary>gamepad.mode: 0/1が6つ並んだ値を、6つのスイッチにする。</summary>
    internal sealed class SwitchesItem : SettingItem
    {
        public sealed class Switch : Observable
        {
            private readonly SwitchesItem _owner;
            private bool _on;
            public Switch(SwitchesItem owner, string label) { _owner = owner; Label = label; }
            public string Label { get; }
            public bool On
            {
                get => _on;
                set { if (_on != value) { _on = value; _owner.Store(); } }
            }
            public void Show(bool on) { _on = on; Raise(nameof(On)); }
        }

        private const string Initial = "1,0,0,0,1,1"; // VanaCoreの例にある、ゲーム自体の初期値
        public IReadOnlyList<Switch> Switches { get; }

        public SwitchesItem(string key, string label, string help, params string[] labels) : base(key, label, help) =>
            Switches = labels.Select(l => new Switch(this, l)).ToList();

        public bool Custom
        {
            get => IsSet;
            set { if (value != IsSet) Commit(value ? Initial : ""); }
        }

        private void Store() => Commit(string.Join(",", Switches.Select(s => s.On ? "1" : "0")));

        protected override void Changed()
        {
            base.Changed();
            var parts = Raw.Split(',');
            for (var i = 0; i < Switches.Count; i++)
                Switches[i].Show(i < parts.Length && parts[i].Trim() == "1");
            Raise(nameof(Custom));
        }
    }

    /// <summary>「ゲーム設定」タブの項目一覧。[ffxi]のキー、取りうる値、既定値は VanaCore の src\core\registry.cpp（kNamed）と vanacore.example.ini による。</summary>
    internal static class FfxiSettings
    {
        public static List<SettingGroup> Create()
        {
            return new List<SettingGroup>
            {
                new SettingGroup("言語",
                    new ChoiceItem(AccountVm.LanguageKey, "ゲームの表示言語", "起動したときにゲーム内で使う言語です。既定では、共通設定のリージョンが日本版なら日本語、それ以外なら英語になります。", "クライアントに合わせる", false, new[]
                        { new Choice("1", "日本語"), new Choice("2", "英語") }, s => s == "0" ? "" : s) { Section = AccountVm.LanguageSection }),
                new SettingGroup("画面",
                    new ChoiceItem("mode", "ウィンドウモード", "ゲーム画面の表示方法です。", "ボーダーレスフルスクリーン", true, new[]
                    {
                        new Choice("fullscreen", "フルスクリーン"),
                        new Choice("windowed", "ウィンドウ"),
                        new Choice("borderless", "ボーダーレスウィンドウ"),
                        new Choice("borderless fullscreen", "ボーダーレスフルスクリーン"),
                    }, NormalizeMode),
                    new TextItem("resolution.game", "ゲーム解像度", "ウィンドウ表示ではウィンドウの大きさにもなります。autoは画面の解像度、auto-75はその75%です。",
                        "既定（画面の解像度）", s => Size(s, false),
                        "auto", "auto-75", "auto-50", "auto-taskbar", "1280x720", "1600x900", "1920x1080", "2560x1440", "3840x2160"),
                    new TextItem("resolution.ui", "メニュー解像度", "小さくするほど、文字やメニューが大きく表示されます。window-75はゲーム画面の75%です。",
                        "既定（ゲーム解像度と同じ）", s => Size(s, true),
                        "window", "window-75", "window-50", "1280x720", "1600x900", "1920x1080", "2560x1440"),
                    new TextItem("resolution.background", "3D背景解像度", "大きいほど鮮明で重くなります。VanaCoreの描画がDirect3D 11/12のときは使われません（[graphics] backgroundが優先）。",
                        "既定（2048x2048）", s => Size(s, false), "1024x1024", "2048x2048", "3072x3072", "4096x4096"),
                    new TextItem("gamma", "ガンマ", "明るさの基準値です。0がゲームの初期値です。", "既定（ゲーム側の設定）", Number)),
                new SettingGroup("グラフィック",
                    new ChoiceItem("mipmap", "ミップマップ", "遠くのテクスチャの品質です。", "6 最高品質", true, new[]
                    {
                        new Choice("0", "0 オフ"), new Choice("1", "1 最低品質"), new Choice("2", "2"), new Choice("3", "3"),
                        new Choice("4", "4"), new Choice("5", "5"), new Choice("6", "6 最高品質"),
                    }),
                    new ChoiceItem("texture_compression", "テクスチャ圧縮", "非圧縮がもっとも高品質です。", "非圧縮", true, new[]
                        { new Choice("0", "高圧縮"), new Choice("1", "低圧縮"), new Choice("2", "非圧縮") }),
                    new ChoiceItem("map_compression", "マップ圧縮", "画面に表示する地図の品質です。", "2 最高品質", true, new[]
                        { new Choice("0", "0 圧縮"), new Choice("1", "1 非圧縮"), new Choice("2", "2 最高品質") }),
                    new ChoiceItem("font_compression", "フォント品質", "ゲーム内の文字の品質です。", "圧縮", true, new[]
                        { new Choice("0", "圧縮"), new Choice("1", "非圧縮"), new Choice("2", "高品質") }),
                    new ChoiceItem("env_anim_mode", "環境アニメーション", "草木や水面などの動きです。", "なめらか", true, new[]
                        { new Choice("0", "オフ"), new Choice("1", "標準"), new Choice("2", "なめらか") }),
                    OnOff("bump_mapping", "バンプマッピング", "表面の凹凸を表現します。", "オフ", true)),
                new SettingGroup("サウンド",
                    OnOff("sound.enabled", "サウンド", "ゲームの音を鳴らします。", "ゲーム側の設定", false),
                    new TextItem("sound.max_sounds", "同時発音数", "同時に鳴らす音の最大数です（12～100）。", "既定（20）", s => Range(s, 12, 100),
                        "12", "20", "32", "64", "100"),
                    OnOff("sound.background", "非アクティブ時のサウンド", "ほかのウィンドウを操作している間も音を鳴らします。", "オフ", true)),
                new SettingGroup("操作とその他",
                    OnOff("hardware_mouse", "ハードウェアマウス", "Windowsのマウスカーソルを使います。", "ゲーム側の設定", false),
                    new ChoiceItem("ime_mode", "日本語入力モード", "日本語入力（IME）の方式です。", "ゲーム側の設定", false, new[]
                        { new Choice("0", "v1"), new Choice("1", "v2") }),
                    OnOff("opening_movie", "オープニングムービー", "起動時にムービーを再生します。", "ゲーム側の設定", false),
                    OnOff("simple_char_creation", "キャラクター作成の簡易表示", "キャラクター作成画面の表示を軽くします。", "ゲーム側の設定", false),
                    new FolderItem("screenshot.path", "スクリーンショットの保存先", "ゲーム標準の撮影機能の保存先です。VanaCoreの撮影機能には影響しません。",
                        @"既定（ドキュメント\My Games\FINAL FANTASY XI）"),
                    OnOff("screenshot.screen_resolution", "画面解像度で撮影", "ゲーム標準の撮影機能で、画面の解像度のまま保存します。", "ゲーム側の設定", false)),
                new SettingGroup("ゲームパッド",
                    new SwitchesItem("gamepad.mode", "動作モード", "オフの場合は、FFXI Gamepad Configの設定を使います。",
                        "ゲームパッドを使う", "振動", "スライダー", "ハットスイッチ", "非アクティブ時も操作", "XInput"),
                    new TextItem("gamepad.buttons", "ボタン割り当て", "ゲームの操作ごとのボタン番号です。-1は割り当てなしです。",
                        "既定（ゲーム側の設定）", Numbers),
                    new TextItem("gamepad.buttons_ex", "ボタン割り当て（拡張）", "同じ並びの2つ目の割り当てです。", "既定（ゲーム側の設定）", Numbers),
                    new TextItem("gamepad.guid", "コントローラーのGUID", "割り当ての対象になるコントローラーです。", "既定（ゲーム側の設定）",
                        s => Guid.TryParseExact(s, "B", out _) ? null : "{00000000-0000-0000-0000-000000000000} の形で入力してください"))
                { IsGamepad = true },
                new SettingGroup("詳細",
                    new ChoiceItem("registry.override", "値が重複したときの優先順位", "iniの[ffxi]と[ffxi.registry]の両方に同じ設定がある場合の扱いです。",
                        "この画面の設定を優先", false, new[]
                        { new Choice("0", "この画面の設定を優先"), new Choice("1", "[ffxi.registry]を優先") })),
            };
        }

        private static ChoiceItem OnOff(string key, string label, string help, string defaultLabel, bool own) =>
            new ChoiceItem(key, label, help, defaultLabel, own, new[] { new Choice("1", "オン"), new Choice("0", "オフ") });

        // VanaCoreのwindow::parse_modeと同じ読み方
        private static string NormalizeMode(string raw)
        {
            if (raw.StartsWith("-"))
                return raw;
            return Regex.Replace(raw.ToLowerInvariant(), "[ _-]", "") switch
            {
                "0" or "fullscreen" => "fullscreen",
                "1" or "windowed" => "windowed",
                "2" or "borderless" or "borderlesswindowed" => "borderless",
                "3" or "borderlessfullscreen" => "borderless fullscreen",
                _ => raw,
            };
        }

        internal static string? Size(string text, bool menu)
        {
            var fixedSize = Regex.Match(text, @"^([0-9]{1,5}) *[xX] *([0-9]{1,5})$");
            if (fixedSize.Success)
                return Enumerable.Range(1, 2).All(i => int.Parse(fixedSize.Groups[i].Value) is >= 1 and <= 16384)
                    ? null : "幅と高さは1～16384で入力してください";
            if (text.Equals("auto-taskbar", StringComparison.OrdinalIgnoreCase))
                return null;
            var share = Regex.Match(text, menu ? "^(?:auto|window)(?:-([0-9]{1,3})%?)?$" : "^auto(?:-([0-9]{1,3})%?)?$", RegexOptions.IgnoreCase);
            if (share.Success && (!share.Groups[1].Success || int.Parse(share.Groups[1].Value) is >= 1 and <= 100))
                return null;
            return menu ? "1920x1080、auto-75、window-75 のように入力してください" : "1920x1080、auto、auto-75 のように入力してください";
        }

        internal static string? Range(string text, int low, int high) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= low && n <= high
                ? null : $"{low}～{high}の整数で入力してください";

        private static string? Number(string text) =>
            float.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)
                ? null : "数値で入力してください";

        private static string? Numbers(string text) =>
            Regex.IsMatch(text, @"^-?[0-9]+(,-?[0-9]+){31}$") ? null : "カンマ区切りの整数32個で入力してください";
    }
}
