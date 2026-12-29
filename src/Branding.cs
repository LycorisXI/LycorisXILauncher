namespace LycorisXILauncher
{
    /// <summary>サーバごとに変えたくなる名前や既定値。まずここを編集する。</summary>
    internal static class Branding
    {
        public const string AppName = "LycorisXILauncher";
        public const string Tagline = "Private Server Launcher";

        /// <summary>新しいアカウントに最初から入れておく接続先（ホスト名またはIPv4）。空なら空欄。</summary>
        public const string DefaultServer = "";

        /// <summary>アカウントのiniのファイル名: iniフォルダの (これ)(ユーザー名).ini</summary>
        public const string IniPrefix = "vanacore.lycorisxi.";

        /// <summary>デスクトップのショートカットの名前: (これ)(アカウントの表示名)</summary>
        public const string ShortcutPrefix = "LycorisXI - ";

        /// <summary>VanaCoreの取得元（GitHubの 所有者/リポジトリ）。最新リリースの VanaCore-(版).zip を使う。</summary>
        public const string VanaCoreRepository = "CatsAndBoats/VanaCore";

        /// <summary>VanaCore.exeとVanaCore.Core.dllの署名者。違えば入れない。署名のない自前のビルドを配るときだけ空にする。</summary>
        public const string VanaCoreSigner = "Vekien Ltd";
    }
}
