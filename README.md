# Timeline Notice Editor for ACT

SPESPE / ACT.HojoringのタイムラインXMLを開き、`i-notice`の画像を見ながら表示位置を調整するACTプラグインです。

v1.1.3ではXMLの重複解析をなくし、複数の通知をまとめて保存するときのメモリ使用量を削減しました。絞り込み後に同じ通知が選択されていれば、表示中の画像を再利用します。画像の検索中も選択切替や終了によるキャンセルに対応します。[計測条件と結果](https://github.com/Roxyz0501/timeline-notice-editor-act/blob/v1.1.3/TIMELINE_PERFORMANCE.md)

v1.1.2では複数プレビューの画像バッファを合計256MiBまでに制限します。非表示画像は最大4件・8MiBまで再利用し、古いものから解放します。上限に達した場合は表示中の画像を保持したまま案内します。他のプレビューをOFFにして対象を選び直してください。倍率の表示更新は80ms周期に集約し、変更値は即時反映します。[計測結果と予算の範囲](https://github.com/Roxyz0501/timeline-notice-editor-act/blob/v1.1.2/PREVIEW_PERFORMANCE.md)を参照してください。

v1.1.1では設定を60秒周期で差分保存し、正常終了時に最終保存します。更新通信や画像読み込みを終了前にキャンセルして完了を待ち、再読み込み前の画面更新を防ぎます。強制終了・電源断では最後の保存以後の設定変更が失われることがあります。タイムラインXMLは従来どおり保存ボタンで保存します。

## インストール

1. [Releases](https://github.com/Roxyz0501/timeline-notice-editor-act/releases/latest)から`TimelineNoticeEditor-vX.Y.Z.zip`をダウンロードし、任意の専用フォルダへ展開します。
2. Windowsのプロパティに「許可する」が表示される場合はZIPを許可してから展開してください。
3. ACTのPluginsで`TimelineNoticeEditor.dll`を選び、Add/Enable Pluginで追加します。
4. 「編集」タブからタイムラインフォルダまたはXMLを開きます。標準的な`ACT.Hojoring*/resources/timeline`は初回に検出します。複数のHojoringがある場合は使用中のフォルダを選択してください。

Windows / ACT / .NET Framework 4.8が必要です。Hojoring DLLへの直接参照は不要です。プラグイン自体はFFXIVのログ、スクリプト、音声を実行しません。

## 編集と保存

v1.0.1以降はi-notice専用です。既存XML内のv-noticeは保持し、一覧・編集・プレビューの対象にしません。Timeline.configの読み書きも行いません。

- ファイル一覧からXMLを開き、行番号・セクション・時刻・通知内容から目的の通知を選びます。絞り込み検索もできます。
- 画像はXMLと同じフォルダ、Hojoringの`resources/images`のサブフォルダから検索します。絶対パス・相対パス・追加画像フォルダにも対応します。同名が複数で曖昧な場合は通知します。
- **i-notice**：プレビューの金枠をドラッグ、またはX・Y・倍率を入力します。矢印キーは1、Shift+矢印は10移動します。選択通知の`left`・`top`・`scale`だけを変更します。両座標が`-1`の場合はSPESPEと同様に中央配置としてプレビューします。
- 一覧の各通知のチェックをONにすると、複数画像をデスクトップへ同時表示できます。行の選択を切り替えてもチェックした画像は残り、各画像を直接ドラッグして個別に位置を調整できます。「選択項目をプレビュー」も選択中の1件だけをON/OFFします。「全プレビューを固定・クリック透過」は表示中の全画像に適用します。
- 「画像を拡大して確認」は画面内で選択画像を大きく表示します。プレビューのON/OFF、固定切替、保存では同じウィンドウを維持します。表示は静止画で、継続的な再描画タイマーはありません。ファイルを切り替えるとプレビューを終了します。
- 「バックアップしてXML保存」は開いているXMLの変更をまとめて保存します。「位置を元に戻す」は選択通知を最後の読み込み時点へ戻します。ファイルを切り替える前に未保存変更があれば確認します。タイムラインXMLはこの保存ボタンで明示保存してください。プラグイン設定は変更時にメモリへ即時反映し、1分ごとの差分保存と正常終了時の最終保存を行います。
- XML保存後はSPESPEでタイムラインを再読み込みしてください。SPESPEの自動再読み込み設定によっては自動反映されます。

### バックアップと復元

v1.1.0以降、タイムラインのバックアップは**このプラグインDLLの配置フォルダ内の`Backups/Timeline`にのみ**作成します。ACTの登録情報から実際の配置先を取得します。元のタイムラインフォルダにはバックアップも一時ファイルも作成しません。同名XMLが別フォルダにある場合も、元パスごとの識別子で分離します。各バックアップフォルダの`source-path.txt`で元ファイルを確認でき、日時と識別子付きの`.bak`に保存前の完全な内容が入っています。

元XMLを排他的に開き、バックアップの書き込み・ディスクへの反映・内容検証を済ませてからXMLを書き込みます。バックアップできなければ保存を中止します。書き込みエラー時は元データに復元します。異なるドライブ間でも同じ方式です。強制終了・停電中の原子的な置換は保証しないため、その場合はプラグイン内のバックアップから復元してください。コメント、CDATA、スクリプト、改行、BOM、選択外の属性は保持します。UTF-8 / UTF-16に対応します。DTD・外部エンティティは拒否します。

外部ソフトによる変更を検出した場合は上書きを止めます。「再読み込み」で最新を開いてから調整してください。保存先に書き込み権限がなければ元ファイルを変更しません。

復元はSPESPEをアンロードした状態で、プラグイン内の対象`.bak`を`source-path.txt`が示す元のXML名へコピーし、SPESPEを再ロードしてください。復元前の現行ファイルもプラグイン内へ保存できます。バックアップは自動削除しません。旧バージョンが元フォルダに作ったバックアップは自動移動・削除しません。

### プレビューの範囲

- i-noticeは画像のピクセル寸法×倍率、SPESPEの3 DIP枠余白、WPFのデスクトップ座標を使用します。画像ファイル自体は変更しません。
- 複数モニターの縮小図はACTのDPI基準で描画します。モニターごとにDPIが異なる場合はデスクトッププレビューを使って最終確認してください。
- URLの画像は自動取得しません。「HTTPS画像を取得」を押した場合に限り取得します。認証情報を含まない直接HTTPS URLのみ対応し、リダイレクトは拒否します。画像は20 MB、32メガピクセルまで、静止画の先頭フレームを表示します。画像が見つからない場合は参照文字列を表示します。
- タイムラインの内容を操作指示として扱いません。XML内のコードやリンクの自動実行はありません。

## 言語と支援

英語・日本語・簡体字中国語・韓国語に対応します。初回はOSのUI言語を参照し、それ以降は保存した選択を使用します。未翻訳キーは英語へフォールバックします。

支援は完全に任意です。支援しなくてもすべての機能を同じように利用できます。[Roxyz0501の開発をKo-fiで支援](https://ko-fi.com/roxyz0501)。支援タブのボタンを明示的に押したときだけブラウザを開きます。

## 更新と配布仕様

専用の「更新」タブに現在版、最新版、更新内容、確認状態を表示します。起動時確認は既定ONで変更可能です。通信エラーでも編集は継続できます。draft・prereleaseを除外し、SemVerで安定版を比較します。「後で」でその版の通知を保留できます。

「更新準備」を選んだときだけGitHub Release assetをダウンロードします。HTTPS、所有者・リポジトリ・タグ・asset名、ZIPのSHA-256、ファイル一覧、DLL／Updaterのアセンブリ名・会社名・バージョンを検証します。トークンは不要で、プラグインへ資格情報を埋め込みません。

Releaseのファイル名は`TimelineNoticeEditor-vX.Y.Z.zip`と`TimelineNoticeEditor-vX.Y.Z.sha256`です。マニフェストは`sha256  ZIPファイル名`の1行です。ZIP直下には次の3ファイルのみを含みます。

- `TimelineNoticeEditor.dll`
- `TimelineNoticeEditor.Updater.exe`
- `README.md`

「更新する」でパッケージと補助アップデータを検証し、ACTの終了を待ちます。終了後に実登録先DLLをバックアップして自動置換し、失敗時は復元します。準備後に登録先DLLが変更されていれば中止します。補助アップデータだけが終了後処理の例外で、置換または失敗後に終了します。完了後はACTを再起動してください。更新タブに作者・現在版・GitHubリンクを表示し、4言語のタブは共通PluginTabs.csを使用します。

## ビルド・テスト・Release

```powershell
./build.ps1 -ActPath 'path/to/Advanced Combat Tracker.exe'
```

.NET SDKと.NET Framework 4.8の開発環境が必要です。ビルド、テスト、ZIP作成、SHA-256作成、配布物の検証を実行します。ACT本体は同梱しません。

任意の追加検証：

```powershell
./tests/TimelineNoticeEditor.Tests/bin/Release/net48/TimelineNoticeEditor.Tests.exe --ui
./tests/TimelineNoticeEditor.Tests/bin/Release/net48/TimelineNoticeEditor.Tests.exe --timeline 'path/to/timeline.xml'
./tests/TimelineNoticeEditor.Tests/bin/Release/net48/TimelineNoticeEditor.Tests.exe --release
```

`--ui`は4言語の画面画像を`artifacts/`へ生成します。`--timeline`は参照画像を読み込み、コピーに保存テストを行います。元のXMLは変更しません。`--release`は実際の公開Release ZIPとSHA-256を取得・検証します。

バージョンを本体とUpdaterのcsprojで揃え、`main`へpushした後に`vX.Y.Z`タグをpushします。GitHub Actionsはビルド・テスト・配布物検証が成功した場合だけ安定版Releaseを公開します。外部ActionsはコミットSHA固定、ビルド権限はread、Releaseジョブのみcontents:writeです。

## English summary

An ACT plugin for selecting SPESPE timeline notices, resolving their referenced images, and adjusting positions with numeric controls or draggable previews. Only i-notice elements are listed and edited. Existing v-notice elements and Timeline.config are left untouched. Every save creates a backup. External modifications stop saving. A separate Update tab downloads only explicitly requested, verified GitHub Release packages. Support through Ko-fi is optional and does not change feature availability.

## Compatibility references

Behavior was checked against the public Hojoring implementation: [image notices](https://github.com/anoyetta/ACT.Hojoring/blob/master/source/ACT.SpecialSpellTimer/ACT.SpecialSpellTimer.Core/RaidTimeline/TimelineImageNoticeModel.cs), [image overlay](https://github.com/anoyetta/ACT.Hojoring/blob/master/source/ACT.SpecialSpellTimer/ACT.SpecialSpellTimer.Core/RaidTimeline/Views/TimelineImageNoticeOverlay.xaml), [visual overlay](https://github.com/anoyetta/ACT.Hojoring/blob/master/source/ACT.SpecialSpellTimer/ACT.SpecialSpellTimer.Core/RaidTimeline/Views/TimelineNoticeOverlay.xaml). Hojoring source, timelines, images and ACT binaries are not distributed in this repository. No license has been selected for this new project.

### GitHub API利用制限への対応

起動時設定がONの場合と「今すぐ確認」の操作時だけ、専用リポジトリの `releases/latest` をHEADで確認します。同版・インストール済み版が新しい場合はREST APIを呼びません。更新ありの場合だけAPIで更新内容を取得します。403/429でも公式latestで検証済みの安定版タグを保持し、明示操作でタグ固定ZIP・SHA-256をダウンロードして従来と同じ検証・自動置換を行います。HTTP制限と通常の通信失敗は4言語で区別します。自動リトライ・定期ポーリングはありません。API本文は4MiB、ZIPは100MiB、マニフェストは1MiBまでに制限します。

模擬HTTPの実測: 同版 HEAD 1回／API 0回／配布物0回。更新あり HEAD 1回／API 1回／確認時の配布物0回。API 403/429の更新準備ではZIP・SHA-256各1回、API再試行0回。不正な転送先・プレリリースタグ・破損配布物の拒否も検証しています。公開Releaseとの実通信検証は別に行います。

### ポータルと言語タブ

単体では「編集」「言語」「更新」「支援」を表示します。言語は専用タブで切り替え、支援は機能タブ追加後も右端です。共通の `PluginTabs.cs`、`PluginLanguagePage.cs`、`PluginUpdatePage.cs` を同一ソースで使用しています。

ポータルはACTエントリーの `SetHostedLanguage(string code)` に `en`／`ja`／`zh-CN`／`ko` を渡せます。表示言語だけをメモリ上で上書きし、単体で保存した言語は変更しません。設定、通知、画像なしプレビューの文言へ即時反映します。ホスト側で言語・更新・支援タブを非表示にでき、再読み込み時は保存済みの単体言語に戻ります。
