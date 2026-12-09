# Phase 0 開発記録

調査日 2026-12-06。開始時の作業ディレクトリは空。Windows 上の Node 24.22.3 と WSL Ubuntu を確認した。Windows の名前付きパイプを列挙した時点で discord-ipc は検出されなかった。

## 既存の Discord 通話で得られるもの

| 方式 | 取得・制御できる範囲 | 適用条件と保守上の制約 |
| --- | --- | --- |
| A・Social SDK | 指定ロビーに参加する StartCallWithAudioCallbacks で、ユーザー ID 付き音声と SDK 再生を抑える outShouldMute を受け取れる | SDK が扱うロビー通話が対象。既存のデスクトップ通話に後付けする受信 API は公開資料から確認できなかった。SDK アクセス条件と配布条件の確認が必要 |
| A・サーバー参加 Bot | 参加した Bot 側でユーザー ID ごとの Opus を購読・復号する候補。参加者のメタデータは GuildVoiceStates とチャンネルのメンバー情報から取得 | サーバーへの招待が必要で、通常の個人 DM・グループ DM は対象外。DAVE 互換性と OSS 受信実装に依存する。受信の安定性をライブラリ作者も保証していない |
| B・RPC とプロセス音声 | 選択中の通話、参加者・発話イベント、個別音量の設定とプロセス単位のミックスを組み合わせる候補 | rpc 系音声スコープにはパートナー承認が必要。単独発話時だけ RMS を測り、同時発話時はゲインを保持する。Discord の再生をそのまま利用できる。独立した OBS トラックは生成できない |
| C・プロセス音声 | WASAPI のプロセスループバックで Discord とその子プロセスの出力を一括補正 | Microsoft のサンプルは Windows build 20348 以降。通知音なども混ざり得る。参加者の識別・個別トラックは得られず、元の再生抑制も別途必要 |

[Social SDK の音声コールバック](https://discord.com/developers/docs/social-sdk/classdiscordpp_1_1Client.html) · [Discord RPC](https://docs.discord.com/developers/topics/rpc) · [OAuth2 の権限](https://docs.discord.com/developers/topics/oauth2) · [Windows プロセスループバック](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)

## PoC の技術選択

既存通話で個別音声を得る仮説を最短で検証するため、Node.js、discord.js、@discordjs/voice、opusscript を使用した。依存バージョンは [Bot 検証用の package-lock.json](bot-probe/package-lock.json) に記録する。Windows 製品版の DSP や UI の技術選択は保留する。サーバー用 Bot は自分の PC 上で動かし、外部中継・保存を行わない。通常のユーザーアカウントの自動操作やクライアント改変は設計に含めない。公開配布前には開発者規約・ポリシー、SDK の利用条件、依存ライセンス、参加者への通知とデータ利用目的を改めて確認する。

[Discord Voice と DAVE](https://docs.discord.com/developers/topics/voice-connections) · [OSS の受信サポート範囲](https://discord.js.org/docs/packages/voice/main) · [ユーザー指定購読 API](https://discord.js.org/docs/packages/voice/main/VoiceReceiver:Class) · [Discord Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy) · [Discord Developer Terms](https://support-dev.discord.com/hc/en-us/articles/8562894815383-Discord-Developer-Terms-of-Service)

## 検証結果

| 対象 | 入力と判定結果 |
| --- | --- |
| 個別 Opus 復号・計測 | Windows Node 24.22.3 でテスト 2 件成功。48 kHz ステレオ、20 ms の 250 Hz と 500 Hz の合成音をそれぞれ 100 パケット交互に供給。入力レベル差 20 dB に対し復号後 RMS 差 19.88 dB。各入力の独立したレベルを保持した |
| 状態管理・境界値 | 同時発話フラグ、発話終了、退出後の遅延パケット無視、再参加時の初期化、無音、負側フルスケール、端数フレームの棄却を自動テストで確認 |
| Discord 実通話 | 未実施。開発用 Bot と参加者のいるテスト通話が必要。実際の話者と ID の対応、途中参加、切断・復帰、DAVE 受信を確認する |
| 元の再生制御 | 未実施。Bot は個人の Discord の再生を操作できない。RPC は個別音量 0–200 と切断時復元を文書化している。承認済みアプリで元音量記録、変更、正常終了・強制終了、再参加、再接続時の設定再適用まで実測する。自声が Bot 経由で返る経路は製品版のローカルミックスから除く |
| OBS・音声デバイス | 未実施。ブラウザソースの再接続、複数ソース、長時間バッファ、WASAPI 切断時の復元、50 ms の遅延目標は後続の実機項目 |

受信と原音復元をそれぞれ実証した段階で製品構成を決める。Bot 導入を許容できるサーバーだけで進める場合には対象範囲の合意が必要。通常の DM も必須なら、方式 B の承認可否と失われる機能を判断してから次フェーズへ進む。
