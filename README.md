<p align="center"><img src="assets/readme-header.svg" alt="VoiceDock" width="100%"></p>

<p align="center"><strong>English</strong> · <a href="README.ja.md" lang="ja">日本語</a></p>

<p align="center">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-34534b?style=flat-square">
  <a href="https://github.com/pizzmash/voice-dock/releases/latest/download/VoiceDock-Setup.exe"><img alt="VoiceDock 0.3.4" src="https://img.shields.io/badge/VoiceDock-0.3.4-f59c76?style=flat-square"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-39785f?style=flat-square"></a>
</p>

<h2 align="center">A quieter friend shouldn’t disappear from the conversation.</h2>

<p align="center">VoiceDock learns how loud each person sounds and gently adjusts their Discord volume.<br>Audio plays through Discord. A live speaker overlay brings the call into OBS.</p>

<p align="center"><strong><a href="https://github.com/pizzmash/voice-dock/releases/latest/download/VoiceDock-Setup.exe">Download for Windows</a></strong> &nbsp;·&nbsp; <a href="https://github.com/pizzmash/voice-dock/releases/latest/download/VoiceDock.exe">Portable EXE</a></p>

![The VoiceDock mixer in demo mode, with three participants at different levels.](assets/en/mixer.png)

## Inside the mixer

- **Per-person leveling.** VoiceDock measures Discord’s output while one person speaks. When voices overlap, it holds the current settings until it can measure one voice again.
- **Your mix, remembered.** Give a quiet voice a little extra gain, set a fixed volume, or mute someone locally. Preferences follow their Discord ID into the next call.
- **Tray controls.** Close the window to keep leveling in the background. Quit from the tray to restore the settings VoiceDock changed. If someone has left, restoration resumes when you share a call again.

## Take it for a spin

Run the installer or open the portable EXE on **Windows x64 with .NET Framework 4.8**. Choose **Try demo** to explore a silent three-person mix without signing in. VoiceDock follows your Windows display language (English or Japanese). Use `--lang=en` or `--lang=ja` at startup to choose a language.

For a live call, open Discord desktop, choose **Connect to Discord** in VoiceDock, and authorize the connection. Discord RPC access for this preview has been tested with the developer account. The demo works independently of RPC access.

## Put the speakers on stream

Copy the URL from **OBS overlay** into an OBS **Browser** source. Pick a layout, set the highlight color, or fade quiet participants. Changes appear in the scene as you edit.

If OBS starts first and the overlay stays blank, start VoiceDock, select the browser source in OBS and click **Refresh**.

The overlay is silent. For the call audio, add **Application Audio Capture** and select Discord, or use **Desktop Audio** to capture the whole PC.

![The OBS overlay editor with a live speaker preview, layout controls and accent colors.](assets/en/overlay.png)

## Match your stream microphone to the call

Enable the server under **Tools → WebSocket Server Settings** in OBS. In VoiceDock **Settings**, enable **Automatically level the stream microphone**, enter the local OBS port and password, choose your microphone with **Select from OBS**, then select **Apply**. You can also type the input name.

![Settings for participant defaults and automatic stream microphone leveling.](assets/en/settings.png)

During your Discord speaking turns, VoiceDock measures the filtered microphone and moves its OBS fader toward the default participant target. Pausing measurement, entering demo mode or leaving the call suspends adjustment. Disabling the feature or quitting leaves the fader at its last position.

## Build from source

From the repository root on Windows, run:

```cmd
build.cmd test
```

This builds `dist\VoiceDock.exe` and runs the product tests. For a closer look at the implementation, see the [architecture](docs/DESKTOP-PLAN.md) and [test notes](docs/PRODUCT-STATUS.md) (Japanese).

Publishing a GitHub Release builds the tagged source on Windows and attaches the portable executable and installer to that release.
