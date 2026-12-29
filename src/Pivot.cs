using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace LycorisXILauncher
{
    /// <summary>DATファイルの入ったフォルダ1つ。</summary>
    internal sealed class OverlayVm : Observable
    {
        private readonly PivotVm _owner;
        private bool _inUse;

        public OverlayVm(PivotVm owner, string name, string path, bool server) { _owner = owner; Name = name; Path = path; IsServer = server; }

        /// <summary>[pivot.order]に書く名前: 格納フォルダからの相対パス（手で書かれた絶対パスはそのまま）</summary>
        public string Name { get; }
        public string Path { get; }
        /// <summary>VanaCoreが順位の指定にかかわらず最初に使うフォルダ（src\core\pivot.cpp の server_first）</summary>
        public bool IsServer { get; }
        public bool IsFree => !IsServer;
        public bool Missing { get; private set; }
        public int Rank { get; private set; } = -1;
        public bool CanUp { get; private set; }
        public bool CanDown { get; private set; }
        public bool Movable => _inUse && IsFree;
        public string Position => _inUse ? (Rank + 1).ToString() : "";
        public string? Note => IsServer ? "VanaCoreの仕様により、常に最優先で使われます。" : Missing ? "フォルダが見つかりません。" : null;
        public string SwitchName => Name + " を使用する";
        public string UpName => Name + " の優先順位を上げる";
        public string DownName => Name + " の優先順位を下げる";

        public bool InUse
        {
            get => _inUse;
            set { if (value != _inUse) _owner.Use(this, value); }
        }

        /// <summary>rank: 使う順番（0が最優先）。使わないものは-1。</summary>
        public void Show(int rank, bool up, bool down)
        {
            Rank = rank;
            _inUse = rank >= 0;
            CanUp = up;
            CanDown = down;
            Missing = !Directory.Exists(Path);
            Raise(""); // すべて
        }
    }

    /// <summary>「Pivot」タブ: [pivot] enabled・rootfolder と [pivot.order]。</summary>
    internal sealed class PivotVm : Observable
    {
        private readonly AccountVm _account;
        private bool _enabled;
        private string? _empty;

        public PivotVm(AccountVm account)
        {
            _account = account;
            var standard = Path.Combine(Store.Dir, "pivot");
            Root = new FolderItem("rootfolder", "DATファイルの格納フォルダ", "この直下にあるフォルダが下の一覧に並びます。空欄の場合は、VanaCore.exeと同じ場所にあるpivotフォルダを使います。",
                "既定（VanaCore.exeと同じ場所のpivotフォルダ）", standard)
            {
                Section = "pivot",
                Writer = (item, value) =>
                {
                    var error = _account.WriteSetting(item, value);
                    if (error == null)
                        Rescan();
                    return error;
                },
            };
        }

        public FolderItem Root { get; }
        /// <summary>使うフォルダを優先順に、その下に使わないフォルダを名前順に</summary>
        public ObservableCollection<OverlayVm> Overlays { get; } = new ObservableCollection<OverlayVm>();
        public string? Empty { get => _empty; private set { _empty = value; Raise(); } }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                _account.Attempt("設定を保存できませんでした", () =>
                {
                    Ini.Write(_account.EnsureIni(), "pivot", "enabled", value ? "1" : null);
                    _enabled = value;
                });
                Raise();
            }
        }

        public void Load() => _account.Attempt("設定ファイルを開けませんでした", () =>
        {
            var path = _account.EnsureIni();
            _enabled = Ini.Read(path, "pivot", "enabled") is not ("" or "0");
            Raise(nameof(Enabled));
            Root.Load(Trim(Ini.Read(path, "pivot", "rootfolder")));
            Rescan();
        });

        /// <summary>iniの順位とフォルダの一覧を読み直す（入力中の格納フォルダの欄には触らない）。</summary>
        public void Rescan() => _account.Attempt("フォルダの一覧を読み取れませんでした", () =>
        {
            var ini = _account.EnsureIni();
            var folder = Trim(Ini.Read(ini, "pivot", "rootfolder"));
            var root = Store.FullPath(folder == "" ? "pivot" : folder);
            var exists = Directory.Exists(root);

            var used = new List<OverlayVm>();
            foreach (var name in Order(ini).Select(o => o.Name))
                Add(used, name);
            var rest = new List<OverlayVm>();
            if (exists)
                foreach (var found in new DirectoryInfo(root).GetDirectories().Where(d => (d.Attributes & FileAttributes.Hidden) == 0)
                             .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
                    if (!used.Any(o => Same(o.Path, found.FullName)))
                        Add(rest, found.Name);

            // VanaCoreが常に最初に使うフォルダは、一覧でも先頭に固定する
            var server = used.Concat(rest).FirstOrDefault(o => o.IsServer);
            if (server != null)
            {
                used.Remove(server);
                rest.Remove(server);
                used.Insert(0, server);
            }
            Show(used, rest);
            Empty = !exists ? "格納フォルダが見つかりません: " + root
                : used.Count + rest.Count == 0 ? "格納フォルダの中にフォルダがありません: " + root : null;

            void Add(List<OverlayVm> list, string name)
            {
                var path = Full(root, name);
                if (list.Any(o => Same(o.Path, path)))
                    return;
                var isServer = exists && Same(path, Path.Combine(root, "catseyexi")) && Directory.Exists(path);
                list.Add(Overlays.FirstOrDefault(o => o.Name == name && o.Path == path && o.IsServer == isServer) ?? new OverlayVm(this, name, path, isServer));
            }
        });

        public void Use(OverlayVm overlay, bool on)
        {
            var used = Overlays.Where(o => o.InUse && o != overlay).ToList();
            if (on)
                used.Add(overlay);
            Save(used);
        }

        public void Move(OverlayVm overlay, int by)
        {
            var used = Overlays.Where(o => o.InUse).ToList();
            var to = used.IndexOf(overlay) + by;
            if (to < 0 || to >= used.Count || used[to].IsServer)
                return;
            used.Remove(overlay);
            used.Insert(to, overlay);
            Save(used);
        }

        private void Save(List<OverlayVm> used)
        {
            _account.Attempt("優先順位を保存できませんでした", () =>
            {
                var ini = _account.EnsureIni();
                for (var i = 0; i < used.Count; i++)
                    Ini.Write(ini, "pivot.order", i.ToString(), used[i].Name);
                foreach (var (key, number, _) in Order(ini))
                    if (number >= used.Count || key != number.ToString())
                        Ini.Write(ini, "pivot.order", key, null);
            });
            Rescan(); // 保存できなかったときも、画面をファイルに合わせる
        }

        /// <summary>行の部品とフォーカスがなるべく残るように、違うところだけ動かす。</summary>
        private void Show(List<OverlayVm> used, List<OverlayVm> rest)
        {
            var wanted = used.Concat(rest).ToList();
            foreach (var gone in Overlays.Except(wanted).ToList())
                Overlays.Remove(gone);
            for (var i = 0; i < wanted.Count; i++)
            {
                var at = Overlays.IndexOf(wanted[i]);
                if (at < 0)
                    Overlays.Insert(i, wanted[i]);
                else if (at != i)
                    Overlays.Move(at, i);
            }
            var first = used.Count > 0 && used[0].IsServer ? 1 : 0;
            for (var i = 0; i < used.Count; i++)
                used[i].Show(i, i > first, i >= first && i < used.Count - 1);
            foreach (var overlay in rest)
                overlay.Show(-1, false, false);
        }

        // [pivot.order]を番号順に。VanaCoreのread_orderと同じ読み方
        private static List<(string Key, int Number, string Name)> Order(string ini) =>
            Ini.ReadSection(ini, "pivot.order")
                .Select(p => (p.Key, Number: int.TryParse(p.Key, out var n) ? n : -1, Name: Trim(p.Value)))
                .Where(o => o.Number >= 0 && o.Name != "").OrderBy(o => o.Number).ToList();

        // 値の後ろのコメント（「 ; ...」）と引用符を除く
        private static string Trim(string value)
        {
            for (var i = 1; i < value.Length; i++)
                if (value[i] == ';' && char.IsWhiteSpace(value[i - 1]))
                    value = value.Substring(0, i);
            value = value.Trim();
            return value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"' ? value.Substring(1, value.Length - 2) : value;
        }

        private static string Full(string root, string name)
        {
            try { return Store.FullPath(Path.Combine(root, name)).TrimEnd('\\'); }
            catch (ArgumentException) { return name; } // 使えない文字
        }

        private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }
}
