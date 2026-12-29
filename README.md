# LycorisXILauncher

VanaCoreを使ってプライベートサーバに接続するためのWindows用ランチャーです。`LycorisXILauncher.exe` 1つで動きます。

## 使い方

1. 新しいフォルダ（例: `C:\FFXI\LycorisXI`）を作り、`LycorisXILauncher.exe` を置いて起動します。`Program Files` の下には置けません。
2. VanaCoreがなければ「VanaCoreをインストール」を押します。すでにある場合は、`VanaCore.exe` と同じフォルダに `LycorisXILauncher.exe` を置いてください。
3. 「共通設定」で、クライアントのリージョン、PlayOnlineとFFXIのフォルダを確認します。
4. アカウントを追加し、接続先とログイン情報を入力して「起動」を押します。複数のアカウントを続けて起動できます。

アカウントが2つ以上あるときは、一覧の右上の上下のボタンで、選択中のアカウントの順番を変えられます。

アカウントごとの設定:

| タブ | 内容 | iniのキー |
|---|---|---|
| 接続とログイン | 接続先、ログイン情報、使用するxiloader.exe（空欄ならVanaCore内蔵のブートローダー） | `[client] bootloader` |
| ゲーム設定 | 表示言語、FFXI Configにあたる設定 | `[language] playonline`、`[ffxi]` |
| VanaCore | レンダラー、VSync、最大FPS（通常・カットシーン・非アクティブ時）、FPS表示、個別のboot.txt | `[graphics] renderer`・`vsync`、`[client] fps.max`・`fps.cutscene`・`fps.background`・`fps.display`、`[addons] boot` |
| Pivot | 使用の有無、DATファイルの格納フォルダ、使うフォルダと優先順位 | `[pivot] enabled`・`rootfolder`、`[pivot.order]` |

「ゲームの表示言語」が「既定」のときは、「共通設定」のリージョンが日本版なら日本語、それ以外なら英語になります。iniに値がないとVanaCoreはPCのレジストリに関係なく英語にするため、ランチャーが実際の言語をiniに書きます。

「個別のboot.txtを使用する」には、`scripts` フォルダのファイル名を指定します。空欄なら `scripts\boot.txt` です。ないファイル名を入力すると、`boot.txt` を複製して作ります。指定した後は、ゲーム内でのアドオンの追加や削除もそのファイルに記録されます。既定に戻しても、作ったファイルは残ります。

「接続とログイン」タブの「デスクトップにショートカットを作成」を押すと、ランチャーを通さずにそのアカウントでゲームを起動するショートカットができます。

- パスワードが平文で入ります。ほかの人に渡さないでください。
- 接続先、ユーザー名、パスワード、クライアントのリージョン、「管理者として実行」を変えたときや、フォルダを移動したときは作り直します。ゲーム設定、VanaCore、Pivot、xiloader.exe、PlayOnlineとFFXIのフォルダの変更は、作り直さなくても反映されます（FFXIのフォルダをProgram Filesの内と外の間で変えたときは、管理者として実行するかどうかが変わるので作り直します）。
- ショートカットから起動したゲームは、ランチャーの画面では「プレイ中」になりません。
- ユーザー名やパスワードに `%TEMP%` のような環境変数と同じ並びがあると、Windowsが置き換えてしまうため作成できません。

格納フォルダに `catseyexi` という名前のフォルダがあると、VanaCoreは順位の指定にかかわらず最優先で使います（`src\core\pivot.cpp`）。一覧でも先頭に固定されます。

動作環境: Windows 10（1803以降）またはWindows 11。.NET Framework 4.7.2以降はWindowsに含まれています。

## 管理者として実行

FFXIがProgram Filesの下にあると、管理者として実行しない限り `FINAL FANTASY XI\USER`（コンフィグ、マクロなど）に書き込めません。そのため、FFXIのフォルダが `C:\Program Files` または `C:\Program Files (x86)` の下にあるときは、`VanaCore.exe` を管理者として実行します。起動のたびにWindowsの確認画面が出ます。ショートカットにも同じ設定が入ります。

「共通設定」の「管理者として実行」で、常にする、しない、に変えられます。FFXIのフォルダに書き込み権限を付けてある場合は「しない」で構いません。管理者として実行すると、VanaCoreのアドオンやプラグインも管理者の権限で動きます。

## VanaCoreのインストールと更新

起動時に新しい版を確認し、あれば左下に「更新する」ボタンを出します。押さない限り更新しません。

- 取得元は公式の [GitHub Releases](https://github.com/CatsAndBoats/VanaCore/releases) にある `VanaCore-<版>.zip` です。CatsEyeXIのランチャーが使うR2は、CatsEyeXI専用のファイルを含む内部向けの配信先なので使いません。
- GitHubが示すSHA-256と、`VanaCore.exe`・`VanaCore.Core.dll` の署名者（Vekien Ltd）を確かめてから入れます。
- 作業は `.vanacore-update` フォルダで行い、最後にまとめて入れ替えます。途中で失敗したり電源が切れたりした場合は、元の版に戻します。
- zipにあるファイルだけを置き換えます。アカウント、ini、`config`、`pivot`、`logs` には触れず、`scripts\boot.txt` はあればそのまま残します。

## ビルド

.NET SDKを入れて `build.bat` を実行すると、`dist\LycorisXILauncher.exe` ができます。

GitHubの `main` または `master` にpushすると、GitHub Actionsが自動でビルドし、`LycorisXILauncher.exe` をReleasesに公開します（`.github\workflows\release.yml`）。タグは `v0.1.0-build.12` のように、`LycorisXILauncher.csproj` の `Version` と実行番号から付きます。版を上げるときは `Version` を変えます。

## 作成するファイル（exeと同じフォルダ）

| ファイル | 内容 |
|---|---|
| `lycorisxilauncher.json` | 共通設定とアカウント一覧。パスワードはDPAPIで暗号化（同じPCの同じWindowsユーザーだけが復号できる） |
| `ini\vanacore.lycorisxi.<ユーザー名>.ini` | アカウントごとのVanaCoreの設定 |

ユーザー名を変えると、次にiniを使うときにファイル名も変わります（ゲームの起動中は変えません）。ファイル名に使えない文字は `_` になり、同じユーザー名のアカウントが複数あるときは2つ目から `-2`、`-3` が付きます。ユーザー名が未入力の間は、代わりに12桁の英数字を使います。

アカウントのiniは、`vanacore.ini` があればその複製から作ります。このとき `[server]`、`[app]`、`[app.*]` と、`[client]` の `bootloader`、`retail` は取り除きます。

## 起動時の動作

`[client] pol`・`ffxi`・`bootloader` をアカウントのiniに書き、次のように実行します。

```
VanaCore.exe --server <接続先> --user <ユーザー名> --password <パスワード> --lang <JP|US|EU> --ini ini\vanacore.lycorisxi.<ユーザー名>.ini --pid-file <一時ファイル>
```

xiloader.exeを指定したときは、VanaCoreが `--server`、`--user`、`--password`、`--lang` をxiloaderに渡します。

パスワードはVanaCore Appと同じくコマンドラインで渡すため、起動中は同じPCのほかのプログラムから見える場合があります。

## 変更するときの場所

| 変えたいもの | ファイル |
|---|---|
| アプリ名、新規アカウントの接続先の初期値、iniとショートカットの名前 | `src\Branding.cs` |
| 色、部品の見た目 | `src\Theme.xaml` |
| 画面の構成と文言 | `src\MainWindow.xaml` |
| ゲーム設定タブの項目、説明、選択肢 | `src\FfxiSettings.cs` |
| VanaCoreの取得元と署名者 | `src\Branding.cs` |
| VanaCoreのダウンロードと入れ替え | `src\VanaCorePackage.cs` |
| VanaCoreタブの項目 | `src\CoreSettings.cs` |
| 個別のboot.txt | `src\BootScript.cs` |
| Pivotタブの動作 | `src\Pivot.cs` |
| 起動時の引数、終了コードの説明 | `src\GameSession.cs` |
| ショートカット | `src\Shortcut.cs` |
| アイコン | `res\make_icon.ps1` |
