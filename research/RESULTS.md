# 既存通話への連携をどこまで実証できたか

2026-12-06、Windows、Chrome 158.0.8127.107、Discord 1.0.9270。方式1（参加者別PCM）、方式2（既存の個別音量制御）、方式3（ミックス補正）の順で評価した。実通話・課金・アカウント認可は行っていない。

## 1. こえなぎの連携方式

| 問い | 公開資料から分かったこと |
| --- | --- |
| 利用者の操作 | 個別音量自動調整はPro機能。利用者はアプリの「Discord連携」にある「設定方法…」を開く。更新履歴には再認証画面の入力欄と接続ボタン、連携したアカウントの起動待ち、再接続が記載される。別途VB-CABLEを入れて出力先を変更する操作は、通話ミックスを補正するための設定 |
| DiscordのOAuth認可画面 | **未確認**。こえなぎ自身の再認証画面の記述はある。Discordが表示する同意画面、要求スコープ、入力欄の種類を確認できる公開手順は見つからなかった。このPCではKoenagi名のStoreパッケージは検出されず、Proの実画面は未検証 |
| RPC・パートナー承認 | **不明**。公式FAQでは切断後も変更値が保持される。認証や再接続の存在、配布実績、値の残り方のいずれもRPCの採用・不採用や承認の証明にはならない。承認済みアプリ、利用者が用意した開発用アプリ、別の操作経路を公開資料から識別できない |
| UI Automation | **仮説**。画面に露出したスライダーを書き換える方式なら、利用者から見える音量は変わり得る。こえなぎがUIAを使用するという作者の説明・ソースは確認できなかった |

[こえなぎ公式FAQ・更新履歴](https://chappy-studio.com/apps/koenagi/) · [作者による製品説明](https://note.com/bernchan07/n/nd2c3d9387243)

**比較できる実例。** Bitfocus Companion のDiscordモジュールは参加者の音量・発話状態を扱い、公開ヘルプでは利用者ごとに開発用Client IDとSecretを準備するベータ版の構成を説明している。共有アプリの承認待ちと記した時点の資料であり、現在の承認状況は未確認。これは個人の開発試験と一つのアプリIDによる一般配布を区別する実例である。Vencord VolumeBoosterはデスクトップのスライダーとWebのストリーム再生コードに変更を加える。Web向け実装がストリームごとにGainNodeを接続する事実は、無改変クライアントが同じ入口を外部に公開する根拠にはならない。[Companion のREADME](https://raw.githubusercontent.com/bitfocus/companion-module-discord-api/main/README.md) · [利用者向け設定](https://raw.githubusercontent.com/bitfocus/companion-module-discord-api/main/companion/HELP.md) · [VolumeBooster の実装](https://raw.githubusercontent.com/Vendicated/Vencord/main/src/plugins/volumeBooster/index.ts)

## 2. Web版とデスクトップ版の個別PCM

### Webで実証できた範囲

ローカルページで周波数の違う2本の信号を同時に送り、実際のRTCPeerConnectionを通した。受信ページがトラックごとに音声要素をDOMに置いた後、別のJavaScript実行環境（Chromiumのisolated world）から要素のsrcObjectを取得し、個別にWeb Audioのゲインを適用した。マイク入力やDiscordデータは使用しない。テスト用ブラウザーは自動再生を許可しており、通常利用でのユーザー操作・自動再生条件は未検証。

| 測定対象 | 結果 |
| --- | --- |
| 受信 | 1接続に2 receiver。各解析器の主周波数は597.66 Hzと1500 Hz（入力600 Hzと1500 Hz） |
| 1本目だけ振幅を0.25倍にしたとき | 定常部のスペクトルピークは −12.09 dB。2本目の変化は −0.03 dB。合格幅はそれぞれ理論値 −12.04 dB と 0 dB から ±1 dB |
| 補正後の出力 | ユーザー別2系統とミックス1系統のMediaStreamDestinationに各1音声トラックを生成。モニター用にAudioContext.destinationにも接続。物理デバイスでの聴感・遅延、OBSによる受信は未測定 |
| ユーザーとの対応付け | **テストページが明示した仮ID**を使用。WebRTCのtrack.id、stream.id、MID、SSRCからDiscordユーザーIDを生成できるという結果ではない |

再現はWindowsでリポジトリ直下から `node research/rtc-test.mjs`。Node 22以降とChromeを使用し、一時プロファイルとループバックHTTPを作成する。Chromeの場所はCHROME_PATHで変更可能。検証時の実行環境分離はテスト用ブラウザー内だけで行う。[WebRTC標準の受信API](https://www.w3.org/TR/webrtc/#dom-rtcpeerconnection-getreceivers) · [Chrome拡張のisolated world](https://developer.chrome.com/docs/extensions/develop/concepts/content-scripts)

**既存通話への後付けで残る問題。** getReceivers()を呼ぶには当該PeerConnectionへの参照が要る。既存タブの全接続を列挙するWeb標準APIは確認できなかった。一方、ページがDOMに置いた音声要素を通じて別々のMediaStreamを取得できる場合は、今回の手法が使える。音声要素がDOMにない場合、Web Audioだけで再生する場合、あるいは一つの要素に既に混合音が載る場合は成立しない。VolumeBoosterで参照する内部オブジェクトとDOMへの公開は別である。接続作成時点からの観測を必要とする案は、既存通話への後付けという要件を別途評価する必要がある。

**配布用拡張の前段階。** research/visibility-extension はactiveTabとscriptingだけを要求するManifest V3診断拡張。構文・manifestを検査した。手元の同意済み通話で拡張を明示的に起動し、トップフレームのDOM内の音声・動画要素数、MediaStreamを持つ要素数、重複を除いた生存音声トラック数だけを表示する。音声再生、録音、ID表示、外部送信は行わない。実Discord上での実行およびストア審査は未実施。0件はこの観測方法の結果であり、ブラウザー内部のトラック数を示さない。

**ローカル再生・OBSへの設計候補。** トラックとIDが確定した時だけゲインまたはAudioWorkletで独立補正し、物理出力には補正済みミックスを1回だけ流す。元の音声要素を無音にしても処理入力が残り、終了時・クラッシュ時に復帰することを確認する必要がある。OBSへは補正後の各バスからPCMをAudioWorkletで取り出し、ローカルアプリを介し、ループバック専用の認証付きブラウザソースへID別またはミックスで渡せる設計。許可したOriginとセッションを検証し、有界バッファで遅延蓄積を防ぐ。別案として各バスの音声トラックをローカルWebRTCでOBSへ送れる。OBSのCEF、自動再生、再接続、漏話、デバイス切替はどちらも未検証。

### デスクトップで確認できた範囲

実機で公式Discordのインストールディレクトリに discord_voice-1 が存在した。DiscordはネイティブWebRTC受信エンジンを説明し、libdaveを公開している。libdaveの担当は暗号化されたメディアフレームの処理で、復号後の圧縮フレームからPCMを得るコーデックや、別プロセスへのPCM配信は別の段階。上流WebRTCには受信PCMを音量適用前に渡すsinkと、ミキサーへ返す前のゲイン適用がある。**推定**としてこの付近が参加者別処理の適所だが、現行Discordの内部関数や外部から登録できるsinkは確認できなかった。公開RPCの発話通知、OSのプロセスキャプチャ、Social SDKのロビー音声はそれぞれデータの単位や対象通話が異なる。実行中のデスクトップ版からID付きPCMを得た実績はない。[Discordの設計](https://discord.com/blog/how-discord-handles-two-and-half-million-concurrent-voice-users-using-webrtc) · [DiscordのDAVE実装](https://github.com/discord/libdave) · [上流WebRTCの受信コード](https://webrtc.googlesource.com/src/+/558c2dc5397cbb85db138ef17e36c816c4dad50e/audio/channel_receive.cc) · [RPC仕様](https://docs.discord.com/developers/topics/rpc)

## 3. Windows UI Automationの実測

公式Discordを起動し、公開UIAツリーのSlider数だけを読み取った。対象ウィンドウ1、露出したSliderは0。テスト通話と個別音量メニューを開いていない時点の値である。Discordの設定書き換えや入力送信は行っていない。

同じWindowsセッションで、自作のWPFスライダーと独立したChromeプロファイルのHTMLスライダーをRangeValuePattern.SetValueで100→80→60に変更した。アプリ側の変更イベントでウィンドウタイトルを更新し、読み戻して判定した。以下の「背面」「最小化」は操作開始時、フォーカス変化は前後の前面ウィンドウハンドルの比較。各条件1回の観測であり、変化の原因は特定していない。

| 対象 | 開始時 | アプリに値が反映 | 前面ウィンドウ |
| --- | --- | --- | --- |
| WPF | 通常・背面 | 成功 | 変化あり |
| WPF | 最小化・背面判定なし | 成功 | 変化なし |
| Chromium HTML | 通常・前面 | 成功 | 変化なし |
| Chromium HTML | 最小化・背面 | 成功 | 変化あり |

再現用ファイルは uia.ps1 と uia-chromium.ps1。UIAを利用できる対話型Windows PowerShell 5.1で実行する。本環境はファイル実行ポリシーが制限されていたため、テスト本体をWindows PowerShellで直接実行した。実行ポリシーの変更はない。

**製品上の推定と未検証項目。** UIAプロバイダーが書き込み可能なスライダーを公開している間は座標クリックを省ける。ただし、Discordが対象者のメニューを開いたときだけスライダーを生成するなら、メニューを開く操作、他人のメニューへの切り替え、クリックやキーボードとの競合が残る。最小化から復帰せず操作できるか、参加者を表示名の重複に耐えるIDで識別できるか、発話開始・終了がUIAのプロパティ変化として通知されるかは未確認。緑枠だけの描画では発話情報の取得を前提にできない。1対1 DM、グループDM、サーバー音声は別々に試す必要がある。仮想化されたリスト、言語、UI更新はセレクターを変え得るため、対象が一意でない場合に書き込みを止める挙動が必要。今回の測定から無干渉の常時AGCを承認できる段階にはない。[Microsoft RangeValue仕様](https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/implementing-the-ui-automation-rangevalue-control-pattern)

## 4. 技術・規約・配布を独立に評価する

| 方式 | 技術 | 規約・許諾 | 一般配布 |
| --- | --- | --- | --- |
| 1・Web拡張 | 個別ゲインの処理は実証。実Discordのトラック露出とID対応が未達 | 通話参加者の同意・データの扱いとDiscordの利用条件を確認。公開OSSによるクライアント変更は許諾の裏付けにならない | 拡張の導入・利用者操作が増える。Chrome Web Storeの権限・利用目的の開示と審査は未確認 |
| 1・デスクトップ | 内部での個別処理を示す資料あり。既存通話への外部PCM出口は未確認 | Discord規約はソフトウェア改変を制限し、逆解析には書面同意・適用法の例外を定める。今回の観測は公開OSS・公開UI・モジュール名の範囲 | 安定した公開契約または個別の協力・許諾がない内部依存の配布可否は未確定 |
| 2・UIA | RPCを使用しない。合成コントロール成功、実Discordの個別変更・発話検出は未実証 | OSのアクセシビリティAPIが使えることと自動操作がDiscordで許容されることは別。用途・提供形態の確認が必要 | 誤操作、前面化、UI更新への耐性が課題。管理者権限を必要とする構成は今回の検証に含まない |
| 2・RPC | 個別ゲインの公開コマンドあり。一般公開時の承認と各通話種別の挙動に依存 | 音声スコープは承認対象。開発者自身の試験、利用者のOAuth同意、製品の配布承認は別 | 代替候補として保持。利用者ごとの開発アプリ作成は「起動するだけ」の体験を満たさない |
| 3・ミックス | OSのプロセスループバックまたはタブ取得。話者別OBSは提供できない | 取得・配信の対象と同意を確認 | 方式1・2の採否と切り離せる。ローカル原音復帰は独自の実機項目 |

[Discord規約](https://discord.com/terms) · [Discord開発者ポリシー](https://support-dev.discord.com/hc/en-us/articles/8563934450327-Discord-Developer-Policy) · [OAuth2スコープ](https://docs.discord.com/developers/topics/oauth2) · [Chrome Web Storeポリシー](https://developer.chrome.com/docs/webstore/program-policies/) · [Windowsプロセスキャプチャ](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)

**次の判定試験。** 同意済みの3人通話で、参加後に診断拡張を起動し、単独発話・同時発話・退出再参加・画面共有の順で観測する。トラックが2本見えても合格にはしない。既知音での分離、参加者IDとの対応、再参加後の再対応、元音復帰を確認する。UIAは同じ通話で開いた個別メニューの型と書き込み可否を調べ、背面・最小化ごとに値と前面状態を確認する。これらをサーバー、1対1 DM（遠端1人）、グループDMで独立に判定する。
