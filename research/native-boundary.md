# Windowsネイティブ音声取得候補の判定

本ページはエクスポート表を確認した時点の記録。録音の音源、PCMの合成前後、個別ゲインの適用位置については、後続の[バイナリ本体の検証結果](native-pcm-flow.md)を参照。

2026-12-06。既存通話への接続境界を判定するため、インストール済みの discord_voice.node について Windows ローダーが読む PE のインポート・エクスポート表と署名を調べた。署名確認は実機の Get-AuthenticodeSignature、名前付きエクスポートの計数は GNU objdump の PE ヘッダー表示を使った。[再現用 PowerShell](native-exports.ps1) は WSL Ubuntu の objdump を使用する。配布物を実行・変更せずに動作する。

| 配布フォルダーの版 | サイズ | SHA-256 | 結果 |
| --- | ---: | --- | --- |
| 1.0.9270 | 22,627,768 B | D281F8F49E3A806CDBEF019E410ED648BB91BCDBCEF214D17938E78894498ED4 | 署名 Valid、Discord Inc.、名前付きエクスポート275個 |
| 1.0.9271 | 22,641,080 B | 8ABFC33CB78063411E43E8BBFC43FFF3C92665310821830C2B4DE6EE8F3A02E7 | 署名 Valid、Discord Inc.、276個。前版から名前の追加は GetSpatialAudioStats の1個、削除0個 |

## 実際に見つかった候補

- **音量・発話**。両版でネイティブの接続クラスに GetUserPlayoutVolume、SetUserPlayoutVolume、IsRemoteUserSpeaking がある。個別音量設定がネイティブまで伝わる先行のJS観測と整合する。ただし C++ メンバーの公開名を呼べること、実行中クライアントが所有する接続を外部から取得できること、別プロセスで音声フレームを読めることはそれぞれ別条件である。
- **生サンプルの候補**。両版で StartRecordingRawSamples と StartLocalAudioRecording を確認した。前者の修飾名は接続クラスとは別のエンジン側にあり、整数サンプルのベクトルと追加の数値を受けるコールバックを示す。数値の意味は格納型からは判別できない。受信者選択、マイク・ミックス・個別受信のどれか、実行中接続への登録方法、原音ゲインの前後、作動中のユーザー同意の扱いは不明。第三者の型定義の RawSamplesOptions にはチャンネル数とサンプルレート、AudioRecordingOptions にはエコーキャンセルとノイズ抑制の項目がある。いずれも対象の Discord ユーザー ID を指定する公開された外部契約を示さない。[公開型定義](https://github.com/Vendicated/Vencord/blob/main/packages/discord-types/src/stores/MediaEngineStore.d.ts)
- **その他の境界**。SetAudioMixerOptions はミキサー設定、SetClipRecordUser はクリップ対象指定、SetVideoOutputSink は映像側の出力という名前で存在する。これらの戻りにユーザー別ライブ音声が含まれる証拠は得られなかった。Node-APIモジュール登録名が両版にあることはアドオンとしての登録機構の裏付けになるが、既存のDiscord通話へ後付けするOSの購読機構を示さない。[Node-APIのモジュール登録](https://nodejs.org/api/n-api.html#module-registration)
- **Windows側からの取得**。Windowsのプロセスループバックが選択する単位はプロセスツリーで、メタデータにDiscordの参加者IDを渡す契約はない。OSセッションの観測は出力経路の検査には使えても、上記の生サンプル候補にアクセスしたことにはならない。[Windowsのプロセスループバック](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)

## SDKのPCMコールバックと既存通話

Discord Social SDK の UserAudioReceivedCallback は userId と16ビットPCMを渡し、コールバック後に再生する音を抑制できる。登録入口の StartCallWithAudioCallbacks は指定ロビーの通話を開始・参加する操作で、すでにそのチャンネルに参加している場合は null を返すと明記されている。既存のデスクトップ通話への後付け登録をこのAPIで行える根拠はない。[Discord Social SDK の Client リファレンス](https://discord.com/developers/docs/social-sdk/classdiscordpp_1_1Client.html)

## 製品への判断

技術的には、ネイティブ内部でユーザーを区別するという根拠が強まった。新たに特定した生サンプル処理候補は、受信・ID対応・原音抑止との独立性を満たすとは未確認である。別のプロセスが同じライブラリをロードしても、既存プロセスの接続インスタンスは引き継がれない。ユーザーID付きPCMの製品アダプターへの接続に成功したという結果はない。

許諾については、Discordの規約で改変や逆解析に制限があり、逆解析には書面同意または適用法の例外がある。提供元の許諾・適用根拠が確認できていない非公開コールバックの実行や、稼働中プロセスへの変更による確認は行っていない。配布前に確認すべき事項は「外部から参加済み通話へ登録できるか」「PCMの向きとID・タイムスタンプの契約」「原音だけを停止・復帰できるか」「互換性・一般配布の条件」。参加者が同意した通話だけでは、提供元とのAPI契約は確定しない。[Discord利用規約](https://discord.com/terms)

保守面では、隣接する2版でもネイティブ公開名に差がある。署名とエクスポート件数の照合は認識違いを避ける手段で、互換性試験や許諾の代わりにはならない。

## 診断録音・Clips で既存接続を保てるか

2版の配布済み `discord_voice/index.js` では `setClipRecordUser(userId, dataType, shouldRecord)` が接続インスタンスにその3引数を転送した。両版の同ファイルには `startRecordingRawSamples`、`stopRecordingRawSamples`、`startLocalAudioRecording`、`stopLocalAudioRecording`、`saveClip`、`exportClip` の明示的な記述は0件。これは同ファイルの文字列照合で、動的な実装の有無は未検証。

| 入口 | 確認した出力・時点 | 残る不明点 |
| --- | --- | --- |
| Discord のマイクテスト・デバッグログ | マイクテストは本人のマイク入力を再生する。サポート用デバッグログの提出手順はファイル単位 | このマイクテストは受信者別音声の取得手段から除外。サポート資料には診断録音ファイルの音源・参加者ID・フレーム購読の仕様なし |
| ローカル録音・生サンプル | 第三者型ではローカル録音開始はエコーキャンセル・ノイズ抑制の設定を取り、停止コールバックが成功フラグとファイルパスを返す。生サンプル録音開始はチャンネル数・サンプルレートを取り、開始・停止とも戻り値は void | 停止時のファイルパスはライブ配信契約として除外。生サンプル自体の向き、同時に複数の受信者を扱えるか、外部購読の可否は未確認 |
| Discord Clips | 対応する Windows/Nitro でゲーム中または配信中に、通常UIから直前の区間をローカルに保存できる。通話終了まで待つ必要はない。編集UIにはゲーム音・通話音の選択がある。第三者型の保存範囲・出力パスがあるほか、省略可能な `userId` は保存者側の識別子と記述されている | 対象ユーザーの録音許可や参加者一覧から、保存トラックと発話者の1対1対応は導けない。公開操作は過去区間のクリップ保存なので、任意の既存通話での連続・低遅延入力から除外。保存原本での音声分離は未検証 |

出典は[Discord マイクテスト](https://support.discord.com/hc/en-us/articles/360020641332-Mic-Testing)、[公式デバッグログの扱い](https://support.discord.com/hc/en-us/articles/1500006052822-How-to-Report-a-Bug)、[Clips の対応条件・保存・音声参加の設定](https://support.discord.com/hc/en-us/articles/16861982215703-Clips-and-Auto-Clips-FAQ)、[公開されている第三者の型定義](https://github.com/Vendicated/Vencord/blob/main/packages/discord-types/src/stores/MediaEngineStore.d.ts)。旧版の保存物に話者別トラックがあったという[利用者自身の観察](https://www.reddit.com/r/discordapp/comments/171v37m/)もある。報告に使った個体、現在の版、音声IDタグについては追試できていない。

### クリップ保存原本で分離だけを確かめる

1. WindowsデスクトップのClipsが利用できる場合に、同意した試験参加者2人と通話する。各自がClipsに音声を含める設定を確認し、ゲームまたは配信を起動する。受信側のマイクはミュートし、Aから600 Hz、Bから1500 Hzを低音量で数秒間同時に送る。両音が重なった後、手動保存の既定キー Alt+C を押す。録音用以外の相手・音源を含めない。
2. Clips の設定で保存先を確認し、今回保存した原本1ファイルを指定する。編集・共有前後で音声構成が変わる可能性がある。以下はこのリポジトリの WSL と、Windows の `C:\VoiceDockTest\clip.mp4` に試験原本を置いた例。第1コマンドは音声トラック構成のみ、第2コマンドは両音が安定して重なる時刻から1秒を判定する。例の12秒は実際のクリップ内時刻に合わせて変更する。Node.js と FFmpeg/ffprobe を PATH に追加した Windows でも同じ .mjs を実行できる。

```powershell
wsl -d Ubuntu --cd /home/daxubar/codex/voice-dock -- node research/clip-tracks.mjs /mnt/c/VoiceDockTest/clip.mp4
wsl -d Ubuntu --cd /home/daxubar/codex/voice-dock -- node research/clip-tracks.mjs /mnt/c/VoiceDockTest/clip.mp4 --consented-tones-at 12
```

3. `audioStreamCount` はファイル内の音声ストリーム数。`separateTones: true` は、別々の2ストリームで各試験音を同じ50フレームすべてで検出し、もう片方の周波数成分が振幅の10%以下だったことを示す。無音、ノイズ抑制、指定時刻のずれ、単一ストリーム内の左右別収録などでも false になり得る。タグに使われるIDの根拠がないため、トラック番号・タイトル・識別子はDiscordユーザーIDに割り当てない。結果に原音や参加者情報は含まない。共有する必要があれば結果のJSONのみで足りる。

実装は[クリップ確認コマンド](clip-tracks.mjs)。[回帰試験](clip-tracks.test.mjs)と既存の音声分離判定をUbuntuのFFmpeg 4.4.2で実行し、計6テスト合格。人工AACの別トラックで合格、ミックスを2本へ複製したもの、別時刻の音声、範囲外で不合格になった。実クリップの音声内容や利用者の録音ディレクトリにはアクセスしていない。
