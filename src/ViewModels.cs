using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace LycorisXILauncher
{
    internal sealed class AccountVm : Observable
    {
        private readonly MainVm _main;
        private GameSession? _session;
        private string? _notice;
        private List<SettingGroup>? _game, _core, _groups;

        public AccountVm(MainVm main, AccountData data) { _main = main; Data = data; Pivot = new PivotVm(this); }

        public AccountData Data { get; }

        public string Name { get => Data.Name ?? ""; set => Set(value, v => Data.Name = v); }
        public string Server { get => Data.Server ?? ""; set => Set(value.Trim(), v => Data.Server = v); }
        public string User { get => Data.User ?? ""; set => Set(value.Trim(), v => Data.User = v); }

        private void Set(string value, Action<string> store)
        {
            store(value);
            foreach (var name in new[] { nameof(Name), nameof(Server), nameof(User), nameof(Title), nameof(Initial), nameof(Summary), nameof(ServerError) })
                Raise(name);
            ShortcutDone = null;
            _main.SaveSoon();
        }

        public void SetPassword(string password)
        {
            Data.SealedPassword = Store.Seal(password);
            Raise(nameof(PasswordError));
            ShortcutDone = null;
            _main.SaveSoon();
        }

        public string Title => Name.Trim() != "" ? Name.Trim() : User != "" ? User : "新しいアカウント";
        public string Initial => new System.Globalization.StringInfo(Title).SubstringByTextElements(0, 1).ToUpperInvariant();
        public string Summary => Server != "" ? Server : "接続先が未設定です";
        public string? ServerError => Server == "" || ValidServer(Server) ? null : "ホスト名またはIPv4アドレスを入力してください（ポート番号は不要です）";
        public string? PasswordError => Store.Unseal(Data.SealedPassword) == null
            ? "保存されたパスワードを読み取れません（別のPCまたは別のWindowsユーザーで保存されたものです）。もう一度入力してください。" : null;

        public SessionState State => _session?.State ?? SessionState.Idle;
        public bool CanLaunch => State == SessionState.Idle && !_main.Updater.Busy;
        public bool CanDelete => State == SessionState.Idle;
        public string LaunchLabel => State switch { SessionState.Starting => "起動中…", SessionState.Running => "プレイ中", _ => "起動" };
        public string? Notice { get => _notice; private set { _notice = value; Raise(); } }

        public string Bootloader
        {
            get => Data.Bootloader ?? "";
            set
            {
                var path = (value ?? "").Trim().Trim('"');
                if (path == Bootloader)
                    return;
                Data.Bootloader = path == "" ? null : path;
                Notice = null;
                RefreshBootloader();
                SyncIni();
                _main.SaveSoon();
            }
        }
        public bool HasBootloader => Bootloader != "";
        public string? BootloaderError => Bootloader == "" || Store.FileExists(Bootloader) ? null : "xiloader.exe が見つかりません。パスを確認するか、空欄にしてください。";
        public void RefreshBootloader()
        {
            Raise(nameof(Bootloader));
            Raise(nameof(HasBootloader));
            Raise(nameof(BootloaderError));
        }

        internal static bool ValidServer(string text)
        {
            // 数字とドットだけならIPv4アドレス。CheckHostNameは「192.168.1」のような省略形も通すので、4つそろっているかを見る
            if (text.All(c => c == '.' || (c >= '0' && c <= '9')))
            {
                var parts = text.Split('.');
                return parts.Length == 4 && parts.All(p => p.Length <= 3 && byte.TryParse(p, out _));
            }
            return Uri.CheckHostName(text) == UriHostNameType.Dns;
        }

        // --- ゲーム設定、VanaCore、Pivot ---

        public string IniName => Data.Ini ?? "";

        /// <summary>このアカウントのini。なければ作り、ユーザー名が変わっていればファイル名を合わせる。</summary>
        public string EnsureIni()
        {
            var before = Data.Ini;
            // ショートカットから起動したゲームはStateではわからないので、VanaCoreのファイルが使用中かも見る
            var path = Store.EnsureIni(Data, _main.AllData, () => State != SessionState.Idle || VanaCorePackage.InUse(Store.Dir));
            if (Data.Ini != before)
            {
                Raise(nameof(IniName));
                _main.SaveSoon();
            }
            return path;
        }

        /// <summary>ランチャーで持つ設定のうち、VanaCoreがiniから読むもの。ショートカットからの起動でも効くように、変えたときにも書く。</summary>
        private string WriteCommon()
        {
            var ini = EnsureIni();
            Ini.Write(ini, "client", "pol", _main.PolFolder);
            Ini.Write(ini, "client", "ffxi", _main.FfxiFolder);
            Ini.Write(ini, "client", "bootloader", Bootloader);
            if (ReadValue(ini, LanguageSection, LanguageKey) is "" or "0")
                WriteValue(ini, LanguageSection, LanguageKey, "");
            return ini;
        }

        // 表示言語の「既定」だけは、空にせず実際の言語を書く。iniに値がないと、VanaCoreはPCのレジストリを見ずに英語にするため
        // （src\core\registry_stand_in.h）。「既定」で書いた値かどうかは、AutoLanguageで見分ける
        public const string LanguageSection = "language";
        public const string LanguageKey = "playonline";

        private string ReadValue(string ini, string section, string key)
        {
            var value = Ini.Read(ini, section, key);
            return section == LanguageSection && key == LanguageKey && value == Data.AutoLanguage ? "" : value;
        }

        private void WriteValue(string ini, string section, string key, string value)
        {
            if (section == LanguageSection && key == LanguageKey)
            {
                var auto = value == "" ? _main.ClientLanguage : null;
                Ini.Write(ini, section, key, auto ?? value);
                if (Data.AutoLanguage != auto)
                {
                    Data.AutoLanguage = auto;
                    _main.SaveSoon();
                }
            }
            else
                Ini.Write(ini, section, key, value);
        }

        public void SyncIni()
        {
            if (Store.IniPath(Data) is { } path && File.Exists(path))
                Attempt("設定を保存できませんでした", () => WriteCommon());
        }

        public PivotVm Pivot { get; }

        /// <summary>表示中のタブ（ゲーム設定またはVanaCore）の項目。タブを開いたときに初めて作り、開くたびにファイルから読み直す（ゲーム内や手で変えた値を反映する）。</summary>
        public List<SettingGroup>? Groups { get => _groups; private set { _groups = value; Raise(); } }

        public void LoadSettings(bool core)
        {
            LoadGroups(core ? _core ??= CoreSettings.Create(() => User) : _game ??= FfxiSettings.Create());
        }

        private void LoadGroups(List<SettingGroup> groups)
        {
            Attempt("設定ファイルを開けませんでした", () =>
            {
                var path = EnsureIni();
                foreach (var item in groups.SelectMany(g => g.Items))
                {
                    item.Writer = WriteSetting;
                    item.Load(ReadValue(path, item.Section, item.Key));
                }
                Groups = groups;
            });
        }

        public string? WriteSetting(SettingItem item, string value)
        {
            try
            {
                WriteValue(EnsureIni(), item.Section, item.Key, value);
                return null;
            }
            catch (Exception e) when (MainVm.IsFileProblem(e))
            {
                return "保存できませんでした: " + e.Message;
            }
        }

        /// <summary>表示中のタブの設定をすべて既定に戻す。</summary>
        public void ResetSettings() => WriteAll(_groups!.SelectMany(g => g.Items).Select(i => (i.Section, i.Key, "")));

        public void ImportGamepad()
        {
            var found = PlayOnlineRegistry.Gamepad(_main.Region.Value);
            if (found.Count == 0)
                Notice = "FFXI Gamepad Configの設定がレジストリに見つかりませんでした。";
            else
                WriteAll(found.Select(p => ("ffxi", p.Key, p.Value)));
        }

        private void WriteAll(IEnumerable<(string Section, string Key, string Value)> values)
        {
            Attempt("設定を保存できませんでした", () =>
            {
                var path = EnsureIni();
                foreach (var (section, key, value) in values)
                    WriteValue(path, section, key, value);
            });
            LoadGroups(_groups!);
        }

        // --- 起動 ---

        public void Launch()
        {
            if (!CanLaunch)
                return;
            if (Ready() is not { } password)
                return;
            Attempt("起動できませんでした", () => _session = GameSession.Start(Data.Id, Arguments(password), _main.RunsAsAdmin, HasBootloader));
            RaiseState();
        }

        private string Arguments(string password) =>
            GameSession.Arguments(Server, User, password, _main.Region.Value, Store.IniArgument(WriteCommon()));

        /// <summary>起動に必要なものがそろっていればパスワードを返す。足りなければ画面に出してnull。</summary>
        private string? Ready()
        {
            Notice = null;
            ShortcutDone = null;
            _main.Refresh();
            RefreshBootloader();
            var password = Store.Unseal(Data.SealedPassword);
            var problem =
                Server == "" ? "接続先サーバを入力してください。"
                : ServerError != null ? ServerError
                : User == "" ? "ユーザー名を入力してください。"
                : password == null ? PasswordError
                : password == "" ? "パスワードを入力してください。"
                : BootloaderError ?? _main.InstallProblem;
            Notice = problem;
            return problem == null ? password : null;
        }

        // --- ショートカット ---

        private string? _shortcutDone;
        public string? ShortcutDone { get => _shortcutDone; private set { _shortcutDone = value; Raise(); } }
        public string ShortcutPath => Shortcut.DesktopPath(Title);

        /// <summary>ランチャーを通さずに起動するショートカットをデスクトップに作る。パスワードは平文で入る。</summary>
        public void CreateShortcut()
        {
            if (Ready() is not { } password)
                return;
            Attempt("ショートカットを作成できませんでした", () =>
            {
                var arguments = Arguments(password);
                if (!Store.IniNameIsCurrent(Data)) // 後で名前が変わり、ショートカットから見つからなくなる
                    Notice = "ユーザー名の変更を設定ファイルに反映できないため、ショートカットを作成できません。ゲームをすべて終了してから、もう一度お試しください。";
                else if (!Shortcut.CanCarry(arguments))
                    Notice = "ユーザー名またはパスワードに「%TEMP%」のような環境変数と同じ並びが含まれています。Windowsが別の文字に置き換えてしまうため、ショートカットは作成できません。";
                else
                {
                    var file = ShortcutPath;
                    Shortcut.Create(file, Store.VanaCoreExe, arguments, Store.Dir, System.Reflection.Assembly.GetExecutingAssembly().Location,
                        Title + " でゲームを起動します", _main.RunsAsAdmin);
                    ShortcutDone = "デスクトップに「" + Path.GetFileNameWithoutExtension(file) + "」を作成しました。";
                }
            });
        }

        public void Poll()
        {
            if (_session == null)
                return;
            var before = _session.State;
            _session.Poll();
            if (_session.State == before)
                return;
            if (_session.State == SessionState.Idle)
            {
                Notice = _session.Error;
                _session = null;
            }
            RaiseState();
        }

        public void RaiseState()
        {
            Raise(nameof(CanDelete));
            Raise(nameof(State));
            Raise(nameof(CanLaunch));
            Raise(nameof(LaunchLabel));
        }

        public void DismissNotice() => Notice = null;

        public void Attempt(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (MainVm.IsFileProblem(e))
            {
                Notice = what + ": " + e.Message;
            }
        }
    }

    internal sealed class MainVm : Observable
    {
        private readonly LauncherConfig _config;
        private readonly DispatcherTimer _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private readonly DispatcherTimer _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private AccountVm? _selected;
        private string? _warning;

        public MainVm()
        {
            _config = Store.Load(out _warning);
            Accounts = new ObservableCollection<AccountVm>(_config.Accounts!.Select(a => new AccountVm(this, a)));
            _selected = Accounts.FirstOrDefault(a => a.Data.Id == _config.LastAccount) ?? Accounts.FirstOrDefault();
            Updater = new Updater(() => Accounts.Any(a => a.State != SessionState.Idle));
            Updater.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != "")
                    return; // 進み具合だけの変化
                Refresh();
                foreach (var account in Accounts)
                    account.RaiseState();
            };
            _save.Tick += (_, _) => SaveNow();
            _poll.Tick += (_, _) => { foreach (var account in Accounts) account.Poll(); };
            _poll.Start();
        }

        public IEnumerable<AccountData> AllData => _config.Accounts!;

        private void SyncInis()
        {
            foreach (var account in Accounts)
                account.SyncIni();
        }

        public Updater Updater { get; }
        public string AppName => Branding.AppName;
        public string Tagline => Branding.Tagline;
        public string Version => "v" + typeof(MainVm).Assembly.GetName().Version.ToString(3);
        public ObservableCollection<AccountVm> Accounts { get; }
        public bool HasAccounts => Accounts.Count > 0;

        /// <summary>設定ファイル全体にかかわる警告（画面上部に出す）</summary>
        public string? Warning { get => _warning; set { _warning = value; Raise(); } }

        public AccountVm? Selected
        {
            get => _selected;
            set
            {
                _selected = value;
                Raise();
                RaiseOrder();
                if (value != null)
                {
                    _config.LastAccount = value.Data.Id;
                    SaveSoon();
                }
            }
        }

        public AccountVm AddAccount()
        {
            // 同じサーバの2つ目のアカウントが多いはずなので、選択中のアカウントの接続先を引き継ぐ
            var data = new AccountData { Id = Store.NewId(), Server = Selected?.Server ?? Branding.DefaultServer };
            var account = new AccountVm(this, data);
            _config.Accounts!.Add(data);
            Accounts.Add(account);
            Raise(nameof(HasAccounts));
            Selected = account;
            return account;
        }

        // --- 並べ替え ---

        private int SelectedAt => _selected == null ? -1 : Accounts.IndexOf(_selected);
        public bool CanSort => Accounts.Count > 1;
        public bool CanMoveUp => SelectedAt > 0;
        public bool CanMoveDown => SelectedAt >= 0 && SelectedAt < Accounts.Count - 1;

        /// <summary>選択中のアカウントを、一覧の中で上（-1）か下（1）に動かす。</summary>
        public void MoveSelected(int by)
        {
            var from = SelectedAt;
            var to = from + by;
            if (from < 0 || to < 0 || to >= Accounts.Count)
                return;
            Accounts.Move(from, to);
            var data = _config.Accounts![from];
            _config.Accounts.RemoveAt(from);
            _config.Accounts.Insert(to, data);
            RaiseOrder();
            SaveSoon();
        }

        private void RaiseOrder()
        {
            Raise(nameof(CanSort));
            Raise(nameof(CanMoveUp));
            Raise(nameof(CanMoveDown));
        }

        public void DeleteAccount(AccountVm account)
        {
            var at = Accounts.IndexOf(account);
            account.Attempt("設定ファイルを削除できませんでした", () =>
            {
                var ini = Store.IniPath(account.Data);
                if (ini != null && File.Exists(ini))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(ini, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                _config.Accounts!.Remove(account.Data);
                Accounts.Remove(account);
                Raise(nameof(HasAccounts));
                Selected = Accounts.Count == 0 ? null : Accounts[Math.Min(at, Accounts.Count - 1)];
                SaveNow();
            });
        }

        // --- 共通設定 ---

        public IReadOnlyList<Choice> Regions { get; } = new[]
            { new Choice("JP", "日本語版（JP）"), new Choice("US", "北米版（US）"), new Choice("EU", "欧州版（EU）") };

        public Choice Region
        {
            get => Regions.First(r => r.Value == _config.Region);
            set { if (value != null) { _config.Region = value.Value; Refresh(); SyncInis(); SaveSoon(); } }
        }

        /// <summary>クライアントの地域に合わせた表示言語（[language] playonlineの値）: 日本版は日本語、それ以外は英語</summary>
        public string ClientLanguage => _config.Region == "JP" ? "1" : "2";

        public string PolFolder
        {
            get => _config.PolFolder ?? PlayOnlineRegistry.PolFolder(_config.Region!);
            set { _config.PolFolder = Custom(value, PlayOnlineRegistry.PolFolder(_config.Region!)); Refresh(); SyncInis(); SaveSoon(); }
        }

        public string FfxiFolder
        {
            get => _config.FfxiFolder ?? PlayOnlineRegistry.FfxiFolder(_config.Region!);
            set { _config.FfxiFolder = Custom(value, PlayOnlineRegistry.FfxiFolder(_config.Region!)); Refresh(); SyncInis(); SaveSoon(); }
        }

        // 空欄やレジストリと同じ値は「レジストリに従う」として扱う
        private static string? Custom(string value, string registry)
        {
            var path = value.Trim().Trim('"');
            if (path.Length > 3)
                path = path.TrimEnd('\\', '/');
            return path == "" || string.Equals(path, registry, StringComparison.OrdinalIgnoreCase) ? null : path;
        }

        public bool PolIsCustom => _config.PolFolder != null;
        public bool FfxiIsCustom => _config.FfxiFolder != null;
        public string PolSource => PolIsCustom ? "手動で指定" : "レジストリから取得";
        public string FfxiSource => FfxiIsCustom ? "手動で指定" : "レジストリから取得";
        public void ResetPol() => PolFolder = "";
        public void ResetFfxi() => FfxiFolder = "";

        public IReadOnlyList<Choice> AdminChoices { get; } = new[]
            { new Choice("", "自動（FFXIがProgram Filesの下にあるときだけ）"), new Choice("always", "常に管理者として実行する"), new Choice("never", "管理者として実行しない") };

        public Choice Admin
        {
            get => AdminChoices.FirstOrDefault(c => c.Value == _config.RunAsAdmin) ?? AdminChoices[0];
            set { if (value != null) { _config.RunAsAdmin = value.Value == "" ? null : value.Value; Refresh(); SaveSoon(); } }
        }

        public bool RunsAsAdmin => Admin.Value == "always" || (Admin.Value == "" && Store.InProgramFiles(FfxiFolder));
        public string AdminStatus =>
            RunsAsAdmin ? "現在の設定では、管理者として実行します。起動のたびにWindowsの確認画面が出ます。"
            : Store.InProgramFiles(FfxiFolder) ? "現在の設定では、管理者として実行しません。FFXIのフォルダに書き込む権限がないと、ログインできなかったり、ゲーム内の設定やマクロが保存されなかったりします。"
            : "現在の設定では、管理者として実行しません。";

        // VanaCoreの--diagnoseが見るファイルと同じ（src\launcher\install.cpp）
        public string? PolError => Check(PolFolder, "PlayOnline Viewer", @"viewer\com\" + (_config.Region == "EU" ? "polcoreeu.dll" : "polcore.dll"));
        public string? FfxiError => Check(FfxiFolder, "FINAL FANTASY XI", "FFXi.dll", "FFXiMain.dll");
        public string? VanaCoreError => File.Exists(Store.VanaCoreExe) ? null
            : "VanaCore.exe が見つかりません。" + AppName + ".exe を VanaCore.exe と同じフォルダに置いてください。";
        public string VanaCoreStatus => VanaCoreError ?? Store.VanaCoreExe;
        public string? InstallProblem => VanaCoreError ?? (PolError ?? FfxiError)?.Insert(0, "共通設定を確認してください。");

        private static string? Check(string folder, string name, params string[] files)
        {
            if (folder == "")
                return name + " のフォルダを指定してください（レジストリに見つかりませんでした）。";
            if (!Directory.Exists(folder) || !Path.IsPathRooted(folder)) // 使えない文字を含むとIsPathRootedは例外になるので、この順
                return name + " のフォルダが見つかりません。";
            var missing = files.FirstOrDefault(f => !File.Exists(Path.Combine(folder, f)));
            return missing == null ? null : $"{name} のフォルダに {missing} がありません。";
        }

        /// <summary>フォルダやVanaCore.exeの状態を見直す。</summary>
        public void Refresh()
        {
            foreach (var name in new[]
                     {
                         nameof(Region), nameof(PolFolder), nameof(FfxiFolder), nameof(PolIsCustom), nameof(FfxiIsCustom), nameof(PolSource),
                         nameof(FfxiSource), nameof(PolError), nameof(FfxiError), nameof(VanaCoreError), nameof(VanaCoreStatus), nameof(InstallProblem),
                         nameof(Admin), nameof(AdminStatus),
                     })
                Raise(name);
        }

        // --- 保存 ---

        public void SaveSoon()
        {
            _save.Stop();
            _save.Start();
        }

        public bool SaveNow()
        {
            _save.Stop();
            try
            {
                Store.Save(_config);
                return true;
            }
            catch (Exception e) when (IsFileProblem(e))
            {
                Warning = "設定を保存できませんでした（" + e.Message + "）。VanaCoreのフォルダに書き込めるか確認してください。";
                return false;
            }
        }

        public static bool IsFileProblem(Exception e) =>
            e is IOException || e is UnauthorizedAccessException || e is Win32Exception || e is OperationCanceledException;
    }
}
