# 既存の Discord 通話に対するローカル連携の再評価

2026-12-06。対象は Windows 上で既に参加中のサーバー音声、1 対 1 DM、グループ DM。一般利用者が VoiceDock を起動する利用形態を想定する。ここでの「確認」は公開仕様・公開コード・作者の製品説明の照合を指す。今回は実通話試験を行っていない。

## 技術判断

**個別 PCM は外部アプリへの受け渡し口が未確認。個別音量は承認付き RPC に候補がある。** 後者は Discord 自身のミキサーを使えるので、独立 PCM の成否を待たずに評価できる。既存クライアントを使い続けたまま個別 OBS トラックまで提供できるという判断には至らない。

## 受信から再生まで

| 経路 | 公開情報で確認できること | 推定・未検証 |
| --- | --- | --- |
| 共通 | Discord は SFU によるメディア転送、発話通知を含むシグナリングを説明している。Voice の Speaking メッセージにはユーザーと SSRC の対応がある。DAVE の復号は受信端末でコーデックによるデコードより前に行う | SSRC は接続上の識別子で、永続設定のキーとして使う Discord ID とは別。パケットや発話通知があるだけで、外部プロセスに PCM が渡る仕組みにはならない |
| デスクトップ | Discord の技術記事は独自 C++ WebRTC エンジン、受信ストリーム、OS 全体から独立した音量制御を説明。上流 WebRTC の固定リビジョンでは NetEq から PCM を取得し、必要な再サンプリング、任意の受信 sink、ストリームのゲイン適用を経てミキサーへフレームを返す | 「参加者別受信 → 復号・デコード → 個別ゲイン → ミックス → Windows 出力」が整合するモデル。Discord の現行バイナリでの関数、ゲイン曲線、ミキサーの場所、sink の外部公開は未確認。2018 年の記事を現行の暗号方式の根拠には使わない |
| Web | Discord はブラウザーの WebRTC と DAVE の Encoded Transform を使う構成を公表。標準では接続の所有者が RTCRtpReceiver.track を取得できる。Vencord の Web 向けコードはストリームの音声要素と Web Audio ゲインを扱う | ページ内にある個別トラックと、Windows アプリが外部から取得できる音は別の境界にある。WebRTC 標準に Discord ID の対応表はなく、VoiceDock から既存ページの全受信トラックを列挙できる公開 API も確認できなかった |

[Discord のクライアント・SFU 設計](https://discord.com/blog/how-discord-handles-two-and-half-million-concurrent-voice-users-using-webrtc) · [DAVE のブラウザー実装](https://discord.com/blog/bringing-dave-to-all-discord-platforms) · [Discord Voice](https://docs.discord.com/developers/topics/voice-connections) · [WebRTC の受信コード](https://webrtc.googlesource.com/src/+/558c2dc5397cbb85db138ef17e36c816c4dad50e/audio/channel_receive.cc) · [W3C の受信トラック仕様](https://www.w3.org/TR/webrtc/#dom-rtcpeerconnection-getreceivers)

## ローカルで取得・変更できるもの

| インターフェース | 音声・識別の単位 | 利用条件と制限 |
| --- | --- | --- |
| Discord RPC / Windows 名前付きパイプ | 選択中の通話、voice_states、参加・退出と発話イベント。SET_USER_VOICE_SETTINGS は user_id を指定して音量 0–200 またはミュートを変更 | デスクトップクライアントと OAuth 認可が必要。rpc、rpc.voice.read、rpc.voice.write は承認対象。利用者の初回同意と開発者側の承認は別。PCM を配信するコマンドは公開一覧で確認できない。ユーザー音量の排他制御、切断時復元、再接続時の再適用は文書化されている |
| Social SDK | GetVoiceSettings は接続先デスクトップの設定読み取り。ギルド音声状態の購読にはアクセス条件あり。StartCallWithAudioCallbacks のユーザー別サンプルと再生抑止は SDK が参加するロビー通話で提供 | 既存のデスクトップ通話にこのコールバックを登録する API は未確認。SDK 内の Call.SetParticipantVolume も対象の Call が必要 |
| Windows Core Audio | セッション音量、エンドポイント全体のループバック、指定プロセスと子プロセスのレンダー音を取り込むプロセスループバック | 公開される選択キーはセッション・デバイス・プロセス。Discord ID は付かない。Microsoft のプロセスキャプチャサンプルの要件は build 20348 以降。同じプロセス木の通知・画面共有も混ざり得る。キャプチャの開始だけで元の再生は止まらない |
| Chrome 拡張 tabCapture | ユーザーが拡張を起動して選択中のタブ音声を取得。取得中は元のタブ音が直接再生されなくなり、補正した音だけを Web Audio で再生する構成が可能 | ミックスの二重再生を避ける候補。拡張導入とユーザー操作が必要。タブ内の参加者識別・個別 PCM・個別音量の書き込みはこの API の対象外 |
| 仮想ケーブル | Discord の出力を専用デバイスへ振り分け、ミックスを VoiceDock で補正してヘッドホンへ戻す | 通話種別に依存しにくいが、ドライバー導入と設定変更が必要。アプリ異常終了時の音声復帰も要設計 |

[Discord RPC](https://docs.discord.com/developers/topics/rpc) · [OAuth2 スコープ](https://docs.discord.com/developers/topics/oauth2) · [Social SDK API](https://discord.com/developers/docs/social-sdk/classdiscordpp_1_1Client.html) · [音声セッション](https://learn.microsoft.com/en-us/windows/win32/coreaudio/audio-sessions) · [プロセスループバックの実装例](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) · [Chrome tabCapture](https://developer.chrome.com/docs/extensions/reference/api/tabCapture)

## 公開実装とこえなぎ

- **Vencord VolumeBooster** の公開ソースは個別音量スライダーと Web 版の再生ゲインを変更する。関連する型定義には userId を受ける setLocalVolume がある。前者はクライアント変更を伴う実装例、後者は第三者による型記述であり、Discord が外部アプリ向けに保証する ABI や PCM 配信契約を示すものではない。[プラグイン本体](https://raw.githubusercontent.com/Vendicated/Vencord/main/src/plugins/volumeBooster/index.ts) · [MediaEngineStore 型定義](https://github.com/Vendicated/Vencord/blob/main/packages/discord-types/src/stores/MediaEngineStore.d.ts)
- **OBS Studio** の Application Audio Capture はアプリ単位で音源を分ける。Discord を一つのソースにする先例であり、そのソースを複数トラックに割り当てても全トラックに同じミックスが入る。[OBS のガイド](https://obsproject.com/kb/application-audio-capture-guide)
- **こえなぎで確認済みの製品仕様。** Windows 11 x64 で VB-CABLE を別途導入し、Discord の出力を CABLE Input、こえなぎの入力を CABLE Output、出力を物理デバイスにする。作者は通話音を PC 内でまとめて補正し、混ざった複数人の声・BGM を分離できないと明記している。Pro の個別音量自動調整は別機能で、連携切断後も変更値を保持するという。自分のマイクと合成した録音・OBS 出力にも対応する。[公式製品ページ・FAQ](https://chappy-studio.com/apps/koenagi/) · [作者の技術説明の公開部分](https://note.com/bernchan07/n/nd2c3d9387243)
- **こえなぎで未確認の点。** Discord 個別音量を書き込む API、測定を特定話者に対応づける方法、同時発話時の制御則、DM 対応範囲は参照した公開情報から特定できない。FAQ の切断後の挙動と RPC 仕様の記述も異なり、RPC 採用を断定する根拠にはならない。

## 通話種別と製品としての成立条件

| 既存通話 | デスクトップで評価する候補 | Web で評価する候補 |
| --- | --- | --- |
| サーバー音声 | 承認付き RPC で参加者・発話・個別音量を操作し、Windows でミックスを測定 | ユーザー操作でタブミックスを取得 |
| 1 対 1 DM | 同じ RPC の適用を実機確認。相手が 1 人なら単独発話時のミックスを相手音量の近似にできるが、通知・共有音は残る | 同じタブ取得。相手が 1 人でもトラックに Discord ID は付かない |
| グループ DM | 通話メンバー列挙・発話購読・書き込みのすべてが通るか要確認。同時発話時の個人別測定は保留 | 同じタブ取得。同時発話の個別出力は未確認 |

RPC の SELECT_VOICE_CHANNEL はギルド・DM・グループ DM を明示する。一方、チャンネルへの参加、現在の通話状態の読取、発話購読、個別音量の書き込みは別コマンドであり、参加可能という記載だけでは残りの権限・動作を証明できない。Web 単独利用者の通話を Windows の Discord IPC が代理制御できる根拠も確認できなかった。[Discord RPC の各コマンド](https://docs.discord.com/developers/topics/rpc)

**設計上の推定。** デスクトップで RPC が使えれば、Windows のミックスを測定にだけ使い、安定して 1 人だけ話す区間の平均レベルから、その人の Discord ゲインをゆっくり更新する構成が最も起動だけの体験に近い。発話の開始・終了と音の到着には時間差があるため、切替直後・重なり・無音を除き、通知音や画面共有を除外できない場合は更新を保留する。再生は Discord に任せるので二重再生を増やさない。既にかかっている個別ゲインを含む測定値を使うため、上限・更新間隔・収束を実測する。この方式で得られる OBS 音源はミックス 1 本。

## 規約と未検証事項

Discord の規約はソフトウェア改変等を制限し、リバースエンジニアリングについて書面同意や適用法の例外を定める。公開 OSS の存在だけでは VoiceDock の配布許諾は得られない。音声処理をローカルに置くことと、Discord API の利用承認・参加者の音声を配信する権利は別の論点。製品候補は公開 API と正規 OAuth の範囲で評価し、配布前に用途・スコープと参加者への案内を確認する。[Discord 利用規約](https://discord.com/terms) · [Developer Policy](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy)

1. **PCM の合格条件**は、既存通話で 2 人が異なる既知音を同時に出したとき、公式に利用できる境界から ID 付き独立波形を 2 本取得し、片方だけに各テスト音が現れること。対象の外部インターフェースが判明するまでは未達。
2. **個別制御の合格条件**は、承認されたテストアプリで通話種別ごとに既存通話を読み、対象者だけのゲインを変更し、本人の聞こえ方と他の参加者の不変を確認すること。明示的復元、強制終了、Discord 再起動、再接続、手動設定との競合を記録する。
3. **ミックス補正の合格条件**は、通知・共有音・同時発話で誤調整せず、デバイス変更やアプリ終了でも通話を継続できること。Windows のセッションミュート中にも期待するループバック信号が残るという仮定は置かない。Web のタブ取得終了時も再生復帰を実測する。

現段階の判定は、デスクトップ版の個別音量制御は条件付きの検証候補、ミックス取得は OS・ブラウザーに公開手段あり、既存通話のユーザー別 PCM は製品要件を満たす手段が未確認。Bot PoC は過去の独立した検証記録として保留する。
