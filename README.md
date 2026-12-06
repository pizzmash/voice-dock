<p align="center"><img src="assets/readme-header.svg" alt="VoiceDock" width="100%"></p>

<p align="center"><strong>English</strong> · <a href="README.ja.md" lang="ja">日本語</a></p>

<h2 align="center">A quieter friend shouldn’t disappear from the conversation.</h2>

<p align="center">VoiceDock learns how loud each person sounds and gently adjusts their Discord volume.<br>Audio plays through Discord. A live speaker overlay brings the call into OBS.</p>

<p align="center"><strong><a href="https://github.com/pizzmash/voice-dock/raw/refs/heads/main/dist/VoiceDock-Setup.exe">Download for Windows</a></strong> &nbsp;·&nbsp; <a href="https://github.com/pizzmash/voice-dock/raw/refs/heads/main/dist/VoiceDock.exe">Portable EXE</a></p>

![The VoiceDock mixer in demo mode, with three participants at different levels.](assets/mixer.png)

## Inside the mixer

- **Per-person leveling.** VoiceDock measures Discord’s output while one person speaks. When voices overlap, it holds the current settings until it can measure one voice again.
- **Your mix, remembered.** Give a quiet voice a little extra gain, set a fixed volume, or mute someone locally. Preferences follow their Discord ID into the next call.
- **Tray controls.** Close the window to keep leveling in the background. Quit from the tray to restore the settings VoiceDock changed. If someone has left, restoration resumes when you share a call again.

## Take it for a spin

Run the installer or open the portable EXE on **Windows x64 with .NET Framework 4.8**. Choose **デモを開始** to explore a silent three-person mix without signing in. The desktop UI is currently in Japanese.

For a live call, open Discord desktop, choose **Discord と連携** in VoiceDock, and authorize the connection. Discord RPC access for this preview has been tested with the developer account. The demo works independently of RPC access.

## Put the speakers on stream

Copy the URL from **OBS オーバーレイ** into an OBS **Browser** source. Pick a layout, set the highlight color, or fade quiet participants. Changes appear in the scene as you edit.

The overlay is silent. For the call audio, add **Application Audio Capture** and select Discord, or use **Desktop Audio** to capture the whole PC.

![The OBS overlay editor with a live speaker preview, layout controls and accent colors.](assets/overlay.png)

## Build from source

From the repository root on Windows, run:

```cmd
build.cmd test
```

This builds `dist\VoiceDock.exe` and runs the product tests. For a closer look at the implementation, see the [architecture](DESKTOP-PLAN.md) and [test notes](PRODUCT-STATUS.md) (Japanese).
