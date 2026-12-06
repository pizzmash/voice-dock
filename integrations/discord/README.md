# Discord デスクトップ入力

2026-12-06、Windows・Discordデスクトップで検証。参加者と発話イベントを既存のVoiceDock入力へ送る開発版。ユーザー別PCMの取得元は未接続。

## 同じ端末で起動する

Windows版Node.js 22以降を使用する。リポジトリ直下で実行する。アプリIDの既定値は所有者が登録したVoiceDockの `1579131076796883156`。OAuth2のRedirectsに `http://127.0.0.1:43821/callback` が登録済み。この構成のPKCEコード交換と認証は実機で成功した。依存パッケージの追加は不要。

1. 常駐中の旧VoiceDockがあればトレイの「終了」で閉じる。Discordデスクトップにログインする。
2. 同じWindowsセッションで次のコマンドを実行する。今回の単体EXEと入力ヘルパーが起動する。疑似入力はオフにする。Discordが認可を求めたら、アプリ名と権限を確認して同意する。通常モードが要求するのは `rpc` と `rpc.voice.read`。VoiceDockの表示が「参加者・発話状態を受信中（PCM未接続）」になれば接続完了。未参加なら表示人数は0。ヘルパーだけ再接続するには `node integrations/discord/connect.mjs` を実行する。終了は Ctrl+C。

```powershell
node integrations/discord/start.mjs
```

本体は同じWindowsユーザーの名前付きパイプで名簿を受け取る。ヘルパーは公式のローカルDiscord IPCとOAuth2コード交換を使用する。認可コードとアクセストークンはプロセス内で扱い、保存しない。VCからの退出・切断、入力停止時に名簿を消去する。アダプターの上限は自分を除く64人。上限を超える名簿はエラーになる。接続前から継続している発話は、新しい発話イベントを受けるまで識別できない。このモードで音量メーターにPCM入力はなく、VoiceDockのフェーダーはDiscordの設定に書き込まない。

## 何を確認できたか

| 検証対象 | 結果と条件 |
| --- | --- |
| 新規登録アプリ・リダイレクト設定前 | IPC READY。未認証の音声照会は4006。AUTHORIZEは5000でリダイレクト設定に関するエラー。 |
| URI保存後の実クライアント | 所有者の端末でPKCEとClient Secretなしのコード交換・AUTHENTICATEに成功。返されたアプリID、有効期限、スコープを照合。`rpc`単独と`rpc + rpc.voice.read`で選択中通話、音声設定を照会し、通話選択イベントの購読・解除に成功。`rpc.voice.read`単独はスコープエラー。`rpc + rpc.voice.read + rpc.voice.write`の3権限も同じ端末で付与された。読み取り成功時の選択中通話はnull。 |
| 実Discord → Windows名前付きパイプ → VoiceDockのStudio | `verify.mjs --idle` にて実RPCから得た通話未参加状態を転送。製品と同じ入力・Studioでメタデータを受信し人数0、発話なし。その後の単体EXEでの空名簿試験は、選択中の通話を検出し、参加者を列挙・購読する前に停止した。 |
| 参加・退出、途中接続、並行発話、切替、古いイベントの破棄 | 模擬RPCで回帰試験。生成した名簿を使う `--fixture` でWindowsパイプ越しに製品のStudioで1人の発話開始・停止を確認。単体EXEも `--portable-fixture` で名前付きパイプの受信表示まで確認した。実通話でのID・発話・3通話種別の受信は未検証。 |
| 原音の抑制と復元 | WindowsでDiscord所有の再生セッションを1件検出、アクティブ0件。独立した検証用音声セッションで1秒ミュートと復元、子プロセス異常終了時の復元、開始時ミュートと音量値の維持を実測。RPCでの相手個別ミュート・復元は模擬RPCで検証。実Discord通話への書き込みは未実施。 |
| ユーザーID付きミックス前PCM | 未取得。実機ネイティブの録音・発話・音量関数の存在、Clips、Social SDKの適用範囲は[ネイティブ検証記録](../../research/native-boundary.md)に記載。 |

Discordは音声RPCスコープに承認条件を記載し、RPC開発中のテスター利用を別途説明している。この端末で返されたスコープだけでは一般利用者への配布可否を確定できない。[OAuth2スコープ](https://docs.discord.com/developers/topics/oauth2)・[RPCの開発・認証条件](https://docs.discord.com/developers/topics/rpc)

## 同意済み通話を用意できるとき

以下はWindowsのリポジトリ直下で実行する。実通話・原音の試験は参加者全員が同意した場合に限る。最初に `.\build.cmd test` で検証ホストを作成する。上記の本体とヘルパーで表示を確認することもできる。

1. サーバーVC・1対1 DM・グループDMそれぞれで、既存の通話に参加した状態から `node integrations/discord/verify.mjs --consented-call` を実行する。30秒の計測中、相手に2秒以上発話・停止を繰り返してもらう。出力は人数の最大値と発話開始・停止の観測有無だけ。人数は自分を除く。同時発話や途中参加、退出は本体でも表示の追従を確認する。たとえば相手1名なら `membersMax=1 speaking=True speakingStop=True` が期待値。無発話で終了してもコマンドは観測値を返すため、表示された値で判定する。
2. 原音試験に同意が得られ、相手1名で個別ミュートが解除されている場合は `node integrations/discord/connect.mjs --consented-mute-test` を実行する。相手が発話中に1秒間音が止まって戻ることを聞き、コンソールの設定読戻し結果も確認する。元からミュートなら試験をスキップする。復元を確認できなかった場合はDiscordの対象者の個別ミュートを確認する。
3. Windows側の別経路を試す場合は `node integrations/discord/render-session.mjs probe-discord`。アクティブで単独所有のDiscord再生セッションが1件のときだけ一時消音する。同じセッションの通知音にも作用する。試験中のWindows音量操作は避ける。スキップ時は消音成功に数えない。読戻し成功でも、将来のPCMが消音から独立して取得できるかは別試験になる。

通話なしの再現には `node integrations/discord/connect.mjs --check --silent` または `node integrations/discord/verify.mjs --idle`。プロトコルと制御の回帰試験は `node --test integrations/discord/*.test.mjs`。今回のWindows実行で連携の回帰試験20件が合格した。製品テスト、単体EXEへのテスト用名簿の転送、専用Windows再生セッションでの復元試験も成功した。テストホストは一時フォルダーを使う。単体EXEのスモーク試験は製品を終了した状態で `dist\VoiceDock.Tests.exe --portable-fixture`、空の実通話状態だけを対象にする場合は `--portable-idle` で実行する。
