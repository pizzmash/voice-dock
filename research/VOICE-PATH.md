# 個別PCMとゲインの観測境界（2026-12-06）

## デスクトップ版

Windowsのインストール済みDiscord 1.0.9270、modules/discord_voice-1/discord_voice を読み取り、通常のOSモジュール一覧を照合した。平文index.jsのSHA-256は 9D4FC3E5EF779628FDAD96669C9D4743A37EEFBFFED102F041A6BE841052E108。このビルド固有の結果であり、実通話への接続、バイナリの逆コンパイル、非公開関数の呼び出しは行っていない。

| 段階 | 確認済み | 推定・未検証 |
| --- | --- | --- |
| 構成とロード | 同梱index.jsの6–16行付近ではElectronレンダラーを判定し、この配布版はRUN_MEDIA_HOST=falseで discord_voice.node をロードする。起動中のDiscordプロセス1個に同名モジュールのロードを確認。音声効果・映像エンコード用の補助実行ファイルも同梱 | ファイルの存在だけでは通話中の補助プロセス使用や全処理の所在を断定できない |
| JSとネイティブ | 196–205行付近で接続オプションとコールバックからネイティブVoiceConnectionを生成し、bindConnectionInstanceでJS側の操作を束ねる。122–159行付近に参加者管理、個別音量、ミュート、パン、発話通知がある | これはDiscordプロセス内のオブジェクト境界。外部アプリが既存接続のインスタンスを取得できる公開IPCは確認できていない |
| 個別音量 | 140行では setLocalVolume(userId, volume) が同じ2引数を接続インスタンスに渡す。音量設定が相手のIDと一緒にネイティブへ渡る点は、OSSの型宣言に加え、実機の同梱コードで確認できた | UI値からこの引数への変換曲線、適用タイミング、内部ミキサーでの正確な位置は実測していない |
| 受信と識別 | mergeUsers、destroyUser、setRemoteUserSpeakingStatusを別々に扱う。公式Voice仕様では発話通知にユーザーとSSRCの対応がある。DAVEはコーデックの前段で受信メディアを復号する | 既存接続でのID→受信ストリーム→PCMの対応表は未観測。発話イベントにはPCM本体は含まれない |
| フレームの出口 | 同梱JSの接続ラッパーには統計取得、ユーザー指定のクリップ収録設定、サンプルのローカル再生がある。明示的に配るフレームsinkのコードはvideoStreamsを扱う | クリップ収録設定や映像sinkはユーザー別ライブ音声の出口を示さない。確認したラッパーでは受信者別PCMフレームをJSへ渡すコールバックを特定できなかった。バイナリ内部での存在・不在は未判定 |

**OSSとの照合。** 上流WebRTCの受信コードではNetEqのデコード済みフレームを任意の音声sinkへ渡した後、ストリームの出力ゲインを適用する。AudioMixerは複数ソースから10 ms分ずつ取得してミックスする。再生側のAudioTransportImplではデバイスの追加サンプル要求からMixを呼ぶ。Discordが独自のWebRTCエンジンと音量制御を実装する説明、実機で確認したID指定の個別ゲインと整合する。ただし上流sinkをDiscordが公開すること、同じクラス・順序・フレーム長で動くことまでは示さない。デスクトップ方式1の残課題は、参加中の接続と結び付いた、許諾されたミックス前の読み出し口、および原音の制御。技術可否と一般配布の許諾は別々に判定する。[Discordのエンジン設計](https://discord.com/blog/how-discord-handles-two-and-half-million-concurrent-voice-users-using-webrtc) · [DAVE](https://discord.com/blog/bringing-dave-to-all-discord-platforms) · [Voice仕様](https://docs.discord.com/developers/topics/voice-connections) · [WebRTCの受信実装](https://webrtc.googlesource.com/src/+/558c2dc5397cbb85db138ef17e36c816c4dad50e/audio/channel_receive.cc) · [上流ミキサー](https://webrtc.googlesource.com/src/+/HEAD/modules/audio_mixer/g3doc/index.md) · [デバイスへの再生](https://webrtc.googlesource.com/src/+/e8fbc5d7026e1d49121b1410318c1324e6bfedcd/audio/audio_transport_impl.cc)

## Web版

VolumeBoosterの公開実装はWebの場合にストリームごとの元audio要素の直接音量を0にし、そのストリームに対してWeb AudioのSource → GainNode → 出力を接続する。ミュート時はゲイン0、それ以外は内部音量/100を適用し、対応環境では出力デバイスも合わせる。ストリーム単位で原音と加工音を切り替える実例だが、対象ストリームはプラグインが変更したクライアントコードから受け取る。構造体のidをDiscordユーザーIDと同一視する根拠はそこにはない。通話音声・カメラ・画面共有の識別と、再参加で変わる接続上の識別子から永続ユーザーIDへの対応が別途要る。第三者の型定義にある参加者別音量とSSRC情報も、Web標準APIで両者の関連を公開するものではない。[VolumeBoosterの実装](https://raw.githubusercontent.com/Vendicated/Vencord/main/src/plugins/volumeBooster/index.ts) · [MediaEngineStoreの型](https://github.com/Vendicated/Vencord/blob/main/packages/discord-types/src/stores/MediaEngineStore.d.ts)

**今回の実験。** 同じWebRTC接続で2本の合成音を同時に受信し、診断拡張が実行する計測ファイルをChromiumの分離環境で評価した。音声要素をDOMに置いたときの3値は2/2/2。2要素とも取り除くと0/0/0になったが、接続を所有するテストページは getReceivers() で同じ2トラックを利用できた。600 Hz側を0.25倍にすると −12.08 dB、1500 Hz側の変化は0.01 dB未満。前者の観測境界はDOM、後者は参照を持つページ。参加者名は実験用の既知対応を利用した。実Discordの拡張から既存のPeerConnectionを取得した結果ではない。

Windowsでリポジトリ直下から `node research/rtc-test.mjs` で再現できる。実験で分かったのは「DOMが0件でも受信トラックが残る場合がある」こと。Discord Webでの次の切り分けは[実通話チェック](CALL-CHECK.md)の受信統計と参加・退出試験。技術検証と別に、ページ内部に依存する連携の許諾と配布条件は未確認。[WebRTC仕様](https://www.w3.org/TR/webrtc/) · [Discord利用規約](https://discord.com/terms)
