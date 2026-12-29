using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LycorisXILauncher
{
    /// <summary>
    /// [addons] boot: scripts\boot.txt の代わりに使うファイル。空欄はboot.txt。
    /// VanaCoreはファイルがないと何も言わずに何も読み込まないので、指定した時点でboot.txtを複製して作る。
    /// </summary>
    internal sealed class BootItem : TextItem
    {
        private const string Standard = "boot.txt";
        private static readonly string Folder = Path.Combine(Store.Dir, "scripts");
        private readonly Func<string> _user;
        private IReadOnlyList<string> _presets = new string[0];

        public BootItem(Func<string> user) : base("boot", "個別のboot.txtを使用する",
            "起動時にアドオンやプラグインを読み込むファイルを、このアカウントだけ別のものにします。scriptsフォルダにあるファイル名（.txt）を指定します。ないファイル名を入力すると、boot.txtを複製して作ります。",
            "既定（boot.txt）", Prepare)
        {
            Section = "addons";
            _user = user;
        }

        /// <summary>このアカウント用の名前の案と、scriptsフォルダにあるファイル</summary>
        public override IReadOnlyList<string> Presets => _presets;

        public override void Load(string raw)
        {
            var names = new List<string>();
            var own = "boot." + _user() + ".txt";
            if (_user() != "" && Problem(own) == null)
                names.Add(own);
            if (Directory.Exists(Folder))
                names.AddRange(new DirectoryInfo(Folder).GetFiles("*.txt").Select(f => f.Name)
                    .Where(n => Problem(n) == null && !Same(n, Standard) && !Same(n, own)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
            _presets = names;
            Raise(nameof(Presets)); // 欄の文字が消えないように、値より先に
            base.Load(raw);
            if (raw != "")
                Error = Problem(raw) is { } problem ? problem + "。boot.txtが使われます"
                    : File.Exists(Path.Combine(Folder, raw)) ? null : "scripts\\" + raw + " がないため、アドオンが読み込まれません。「開く」を押すと、boot.txtを複製して作ります";
        }

        /// <summary>編集するファイルのフルパス。なければ作る。入力に問題があればnull（理由は欄の下に出る）。</summary>
        public string? FileToEdit()
        {
            var name = Text == "" ? Standard : Text;
            var problem = name == Standard ? Make(name) : Prepare(name);
            Error = problem;
            if (problem == null && Text != "")
                Commit(Text); // 前に作成できず、保存していなかったとき
            return problem == null ? Path.Combine(Folder, name) : null;
        }

        protected override string Clean(string text) => Same(text, Standard) ? "" : text;

        private static string? Prepare(string name) => Problem(name) ?? Make(name);

        // VanaCoreのboot_name（src\core\addon_boot.h）が受け付ける名前か。それ以外は黙ってboot.txtになる
        private static string? Problem(string name) =>
            name.Length <= 4 || !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? "末尾が .txt のファイル名を入力してください"
            : name.Length > 100 ? "ファイル名が長すぎます"
            : name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains("..") || name.Contains(";") ? "フォルダ名や、ファイル名に使えない文字（; など）は指定できません"
            : Encoding.Default.GetString(Encoding.Default.GetBytes(name)) != name ? "VanaCoreが扱えない文字が含まれています"
            : Same(name, "keybinds.txt") ? "keybinds.txt はキー割り当ての保存に使われるため、指定できません" : null;

        private static string? Make(string name)
        {
            try
            {
                var file = Path.Combine(Folder, name);
                var standard = Path.Combine(Folder, Standard);
                if (File.Exists(file))
                    return null;
                Directory.CreateDirectory(Folder);
                if (File.Exists(standard))
                    File.Copy(standard, file);
                else
                    File.WriteAllText(file, "");
                return null;
            }
            catch (Exception e) when (MainVm.IsFileProblem(e))
            {
                return "scripts\\" + name + " を作成できませんでした: " + e.Message;
            }
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
