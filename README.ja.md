<p align="center"><img src="assets/readme-header.svg" alt="VoiceDock" width="100%"></p>

<p align="center"><a href="README.md" lang="en">English</a> · <strong>日本語</strong></p>

<p align="center">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-34534b?style=flat-square">
  <a href="https://github.com/pizzmash/voice-dock/releases/latest/download/VoiceDock-Setup.exe"><img alt="VoiceDock 0.3.3" src="https://img.shields.io/badge/VoiceDock-0.3.3-f59c76?style=flat-square"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-39785f?style=flat-square"></a>
</p>

<h2 align="center">Discordの通話で、小さな声まで聞きやすく。</h2>

<p align="center">相手がひとりで話したときの音量をもとに、Discordの個別音量を少しずつ調整。<br>通話の音はそのままDiscordから。配信には、いま話している人のアイコンを。</p>

<p align="center"><strong><a href="https://github.com/pizzmash/voice-dock/releases/latest/download/VoiceDock-Setup.exe">Windows版をダウンロード</a></strong> &nbsp;·&nbsp; <a href="https://github.com/pizzmash/voice-dock/releases/latest/download/VoiceDock.exe">ポータブル版</a></p>

![デモ通話のミキサー。3人それぞれの推定レベルと適用音量を表示。](assets/mixer.png)

## 通話ミキサー

- **ひとりずつ、自動調整。** 相手が単独で話している間にDiscordの再生音から声量を推定します。声が重なる間は音量を保ち、ひとりに戻ったら測定を再開します。
- **次の通話も、好みのバランスで。** 少し大きめに聞きたい相手にはゲインを足し、手動で固定したい相手には音量を％で指定。ミュートも含めてDiscordのユーザーIDごとに記憶します。
- **閉じたあとは通知領域へ。** ウィンドウを閉じても補正は続きます。トレイから終了すると、変更した設定を元に戻します。先に退出した相手の設定は、次に同じ通話に入ったときに復元を試みます。

## まずはデモから

**Windows x64／.NET Framework 4.8** でセットアップ版またはポータブル版を起動し、**「デモで試す」**を押します。サインインせずに、3人のデモ参加者でミキサーの操作感を試せます。デモは無音です。表示言語はWindowsに合わせて選ばれます。起動時に `--lang=en` または `--lang=ja` で指定できます。

通話に接続するには、Discordデスクトップ版を開き、VoiceDockの**「Discord と連携」**から認可します。現在のプレビューでRPC認証を確認できているのは開発者アカウントです。デモはRPC認証なしで利用できます。

## 話している人を配信に映す

**「OBS オーバーレイ」**でURLをコピーし、OBSの**「ブラウザ」**ソースに貼り付けます。縦横の並び、発話時の強調色、待機中の透明度を変えると、その場で配信画面に反映されます。

OBSを先に起動して表示が空のままの場合は、VoiceDockの起動後にOBSで対象のブラウザソースを選び、**「再読み込み」**を押してください。

オーバーレイは映像専用です。通話音声はOBSの**「アプリケーション音声キャプチャ」**でDiscordを指定するか、PC全体を取り込む**「デスクトップ音声」**を使います。

![OBSオーバーレイの編集画面。発話者のプレビューを見ながら配置と色を調整できます。](assets/overlay.png)

## 配信で自分の声もそろえる

OBS の「ツール」→「WebSocket サーバー設定」でサーバーを有効にします。VoiceDock の「設定」で「配信マイクの自動調整」をオンにし、OBS のポートとパスワードを入力し、「OBS から選択」でマイクを選んで「適用」を押します。入力名は手入力もできます。

![設定画面。参加者の初期設定と配信マイクの自動調整。](assets/settings.png)

Discord が自分の発話を検出している間、VoiceDock はマイクのフィルター適用後の音量を測り、「参加者の初期設定」の目標レベルに合わせます。変更するのは OBS のマイクフェーダーだけです。測定の一時停止中・デモ中・通話外は調整を休止します。無効化や終了後は最後のフェーダー位置が残ります。

## ソースからビルド

Windowsでリポジトリのルートから実行します。

```cmd
build.cmd test
```

`dist\VoiceDock.exe` を生成し、製品の自動テストを実行します。実装の詳細は[アーキテクチャ](docs/DESKTOP-PLAN.md)と[テスト記録](docs/PRODUCT-STATUS.md)にまとめています。

GitHub Release を公開すると、GitHub Actions がそのタグのソースを Windows 上でビルドし、ポータブル版とインストーラーをリリースに添付します。
