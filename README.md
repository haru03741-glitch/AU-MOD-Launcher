# AU MOD Launcher

Among Us の MOD を、入れる・外す・切り替えて遊ぶためのランチャーです（Windows 10 / 11）。

## 入れ方

1. [Releases](https://github.com/haru03741-glitch/AU-MOD-Launcher/releases/latest) から `AUModLauncherSetup.exe` をダウンロードする
2. 開いて「入れる」を押す

一度入れたら、そのあとは開くたびにランチャー自身が最新版へ自動で入れ替わります。入れ直す必要はありません（設定の「ランチャーの更新」で止めることもできます）。

## できること

- いろいろな MOD を一覧から選んで、ボタン 1 つで入れる・最新にする
- MOD の切り替え：今の MOD を設定ごと保存してから、別の MOD を入れる。戻す時は保存した物をそのまま戻すので、設定は消えません
- お気に入り・並べ替え・検索・絞り込み
- 切り替えごとの設定のバックアップと、そこからの復元
- プラグインのオン / オフ、設定ファイルの編集、設定セットの保存と切り替え、ログの表示
- 遊んだ時間の記録、ゲームが起動しない時の手当て、本体の設定の保存、いらないファイルのおそうじ
- GitHub の `owner/repo` を指定して、一覧にない MOD を足す
- 開発が終わった MOD は入れられないようにしています

## 一覧にある MOD

More Roles Plus / Extreme Roles / SuperNewRoles 2 / TheOtherRoles GMIA / Nebula on the Ship / The Other Roles / Town of Us Mira / TownOfHost-K / TownOfHost_Y / TownOfHost_L / TownOfHost_ForEver / TheMegaHostRoles / EndlessHostRoles / TownOfHost-Shell / Town Of Host / Submerged / LevelImposter / TownOfHost-Enhanced / Aeterna End-K-not

各 MOD は、それぞれの作者の GitHub リリースから直接ダウンロードします。このランチャーは MOD のファイルを配っていません。

## ビルド

.NET SDK があれば、次のコマンドでビルドできます。

```
dotnet build MrpLauncher.csproj -c Release
```

`bin/Release/AUModLauncher.exe` と `dist/AUModLauncherSetup.exe` ができます。

## 新しい版の出し方

1. `MrpLauncher.csproj` の `<Version>` を上げてビルドする
2. タグ `v<版>` でリリースを作り、`dist/AUModLauncherSetup.exe` を添付する

入れてある人のランチャーは、次に開いた時に自動でその版へ入れ替わります。

## ライセンス

GPL-3.0

Among Us は Innersloth LLC の商標です。このランチャーは Innersloth とは関係ありません。
