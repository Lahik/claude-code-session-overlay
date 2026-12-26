# Claude Session Overlay

**See every running Claude Code session on Windows at a glance, on every virtual desktop.**

[![Latest release](https://img.shields.io/github/v/release/Lahik/claude-code-session-overlay)](https://github.com/Lahik/claude-code-session-overlay/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform: Windows](https://img.shields.io/badge/platform-Windows-0078D6)

Claude Session Overlay is a small always-on-top window that lists all your Claude Code sessions with their live status: working, waiting for you, done or idle. Click a session to jump straight to its VS Code or terminal window, even if it is on another virtual desktop.

![Claude Session Overlay showing the live status of four Claude Code sessions on Windows](docs/claude-session-overlay.png)

## Why

Running Claude Code in several VS Code windows spread over several virtual desktops means switching back and forth just to find out who is finished and who is stuck on a permission prompt. This puts the answer in one corner of the screen, everywhere.

## Features

- **Live status** of every Claude Code session, updated each second
- **Shows on all Windows virtual desktops**, always on top
- **Click to jump** to the right window and desktop
- **Current step** for each session, such as "Run the test suite" or "Editing theme.ts"
- **Flashes** when a session needs you or finishes
- **Shrinks to a small pill** when you want the space back
- **Dark and light mode**, follows your Windows setting
- **Tray icon** in the colour of the most urgent session
- **No setup**: no hooks, no changes to your Claude Code settings, nothing to install
- **Private**: reads local files only and never uses the network
- **Light**: one small `.exe`, under 3% of one processor core while open and under 1% as a pill on the PC it was built on

## Install

1. Download `ClaudeSessionOverlay.exe` from the [latest release](https://github.com/Lahik/claude-code-session-overlay/releases/latest).
2. Run it. The overlay appears in the bottom-right corner.
3. To start it with Windows, right-click the overlay and choose **Start with Windows**.

The file is not code-signed, so Windows SmartScreen may warn you the first time. If you would rather not run a downloaded file, [build it yourself](#build-from-source). It takes one command.

**Requirements:** 64-bit Windows 10 and Claude Code. Windows 11 should work too, but has not been tested yet.

## How to use

| Do this | What happens |
| --- | --- |
| Click a session | Go to its window, on whichever desktop it is |
| Point at a session | See your last prompt and the current step |
| Click the top bar | Shrink to a pill, or expand again |
| Drag the top bar | Move it (the position is remembered) |
| Right-click | Menu: hide, reset position, start with Windows, exit |
| `Ctrl`+`Alt`+`C` | Show or hide the overlay |
| `Ctrl`+`Alt`+`J` | Go to the next session that needs you or just finished |

### Status colours

| Colour | Status | Meaning |
| --- | --- | --- |
| 🟠 Orange | Needs you | Waiting for a permission or an answer |
| 🔵 Blue | Working | Claude is busy |
| 🟢 Green | Done | Finished, and you have not looked at it yet |
| ⚪ Grey | Idle | Finished and seen, or running only a background task |

## Build from source

No Visual Studio, SDK or packages needed. It builds with the C# compiler that is already part of Windows.

```bat
git clone https://github.com/Lahik/claude-code-session-overlay.git
cd claude-code-session-overlay
.\build.cmd
```

The app is written to `bin\ClaudeSessionOverlay.exe`.

## How it works

Claude Code keeps a small status file for each running session in `%USERPROFILE%\.claude\sessions`. The overlay reads those once a second, takes the current step from the end of the session transcript, and matches each session to its window. It follows the `CLAUDE_CONFIG_DIR` variable if you have set it.

It never writes to Claude Code's files. Its own settings and error log are in `%APPDATA%\ClaudeSessionOverlay`.

## FAQ

**Does it work with the VS Code extension as well as the terminal?**
Yes, though it is mainly tested with terminal sessions. Extension sessions are listed once you have sent a first message.

**Why does it open the right VS Code window but not the right terminal tab?**
Windows can bring a window to the front, but it cannot see the tabs inside VS Code.

**A session says "Window not found". Why?**
VS Code windows are recognised by the folder name in the title bar. If you changed the `window.title` setting, make sure it still includes the folder name.

**Could a Claude Code update break it?**
Possibly. The session files are not an official interface. If the overlay stops showing sessions after an update, please [open an issue](https://github.com/Lahik/claude-code-session-overlay/issues).

**Is there a macOS or Linux version?**
No, it is built for Windows.

## More tools

[Why Is My PC Slow?](https://github.com/Lahik/why-is-my-pc-slow) is a tiny Windows tray app that tells you what is slowing your PC down. It opens beside this overlay.

## Contributing

Issues and pull requests are welcome. If this saves you some desktop switching, a ⭐ helps other people find it.

## License

[MIT](LICENSE)

This is an independent project. It is not made by, affiliated with or endorsed by Anthropic. Claude is a trademark of Anthropic.
