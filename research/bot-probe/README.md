# Discord Bot 受信 PoC

VoiceDock の Phase 0 で、Discord 通話から参加者ごとの音声を受信できるか検証したときの記録です。

現在の製品方針と検証課題は[既存通話のローカル連携調査](../LOCAL-CALLS.md)に記録しています。

[WebRTC・UI Automation の追加実験と方式別評価](../RESULTS.md)に、合成通話の実測値と実Discordで未確認の点をまとめました。

[実通話の診断手順](../CALL-CHECK.md) ・ [Webとデスクトップの音声処理経路](../VOICE-PATH.md)

## 保留中の Bot 受信 PoC

同じサーバー音声チャンネルに検証用 Bot が参加し、参加者ごとに Opus を購読してローカルで PCM に復号する CLI です。発話開始・終了と参加・退出を追跡し、1 秒ごとに人数と復号パケット数を出力します。ID・表示名・アバター URL はメモリ内で扱います。音声の書き出し、送信、スピーカー再生はありません。

Windows の Node.js 24 LTS と npm を使用し、リポジトリのルートから次のコマンドを順に実行します。音声ライブラリのネイティブ依存があるので npm ci は実行先の OS で行います。

```powershell
cd research/bot-probe
npm ci --ignore-scripts
npm test
```

## サーバー通話での受信検証

1. 自分で管理するテストサーバーと Bot アプリを用意します。Bot を bot スコープで招待し、対象の通常の音声チャンネルに「チャンネルを見る」「接続」の権限を与えます。参加者に受信検証の内容を伝えてください。
2. 検証用 PowerShell セッションで、同じフォルダーから次を実行します。トークンは開発用 Bot のものを手元で入力します。終了時に環境変数を消去します。

```powershell
$secret = Read-Host 'Bot token' -AsSecureString
$env:VOICEDOCK_BOT_TOKEN = [System.Net.NetworkCredential]::new('', $secret).Password
$env:VOICEDOCK_CHANNEL_ID = Read-Host '対象の音声チャンネル ID'
try { node probe.js } finally {
  Remove-Item Env:VOICEDOCK_BOT_TOKEN, Env:VOICEDOCK_CHANNEL_ID
  $secret.Dispose()
}
```

3. 2 人が順に話してから 5 秒間同時に話します。participants が参加人数に一致し、decodedUsersPresent が 2、発話が重なる間 speaking が 2 となり、decodedPackets が増加することを確認します。peakConcurrentSpeakingWithDecodedHistory は発話フラグと過去の復号実績を数える補助値です。音声のサンプル同期は測定しません。
4. 1 人退出・再参加して同じ確認を行います。Ctrl+C で Bot が退出すること、通常の通話が継続することを確認します。通信断では診断を表示して終了するため、再接続の検証は再起動して行います。

通常のサーバー音声チャンネルが検証対象です。Bot 自身の selfMute は Bot の送信にだけ効き、通話者が聞く Discord 本体の再生音量はそのままです。

[方式比較と実機検証の判定条件](../PHASE0.md)
