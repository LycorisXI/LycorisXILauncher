using System;
using System.Collections.Generic;

namespace LycorisXILauncher
{
    /// <summary>「VanaCore」タブの項目一覧。値の範囲と既定値は src\core\framerate.cpp、graphics.cpp、overlay.cpp による。user: アカウントのユーザー名。</summary>
    internal static class CoreSettings
    {
        public static List<SettingGroup> Create(Func<string> user) => new List<SettingGroup>
        {
            new SettingGroup("描画",
                new ChoiceItem("renderer", "レンダラー", "VanaCoreのグラフィック機能を使うには、DirectX 12または11を選びます。12が不安定なときは11を試してください。",
                    "DirectX 8", false, new[]
                    {
                        new Choice("d3d12", "DirectX 12"),
                        new Choice("d3d11", "DirectX 11"),
                        new Choice("d3d9", "DirectX 9"),
                        new Choice("d3d8", "DirectX 8（ゲーム本来の描画）"),
                    }, s => s.ToLowerInvariant()) { Section = "graphics" },
                OnOff("graphics", "vsync", "VSync（垂直同期）", "画面のちらつき（ティアリング）を防ぎます。操作への反応は少し遅くなります。", "オフ")),
            new SettingGroup("フレームレート",
                new TextItem("fps.max", "最大FPS（通常）", "1～1000で指定します。0は無制限です。", "既定（60）",
                    s => FfxiSettings.Range(s, 0, 1000), "30", "60", "120", "144", "0") { Section = "client" },
                new TextItem("fps.cutscene", "最大FPS（カットシーン）", "イベントやNPCとの会話中のFPSです。1～1000で指定します。0は無制限です。", "既定（通常時と同じ）",
                    s => FfxiSettings.Range(s, 0, 1000), "30", "60", "120", "144", "0") { Section = "client" },
                new TextItem("fps.background", "最大FPS（非アクティブ時）", "ほかのウィンドウを操作している間のFPSです。1～60で指定します。0は通常時と同じです。", "既定（30）",
                    s => FfxiSettings.Range(s, 0, 60), "10", "15", "30", "60", "0") { Section = "client" },
                OnOff("client", "fps.display", "FPS表示", "ゲーム画面の隅に現在のFPSを表示します。", "オン")),
            new SettingGroup("アドオンとプラグイン", new BootItem(user)),
        };

        private static ChoiceItem OnOff(string section, string key, string label, string help, string defaultLabel) =>
            new ChoiceItem(key, label, help, defaultLabel, false, new[] { new Choice("1", "オン"), new Choice("0", "オフ") }) { Section = section };
    }
}
