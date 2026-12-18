# Orbit

A Windows launcher for five ChatGPT profiles and a shared, local Codex project chat.

![Orbit 2.0 with five sample profiles, usage windows and a shared project](Orbit-preview.png)

*Dashboard rendered with example data. This is an independent, unsigned Windows app.*

[Get the Windows build](https://github.com/md-suleiman/Orbit/releases) · [First run and recovery](START-HERE.txt) · [Tests and limitations](VERIFICATION.md)

## Start a project

1. Extract the whole release ZIP and open **Orbit.exe** as your regular Windows user. Upgrading from 1.2 or 2.0 preview preserves existing profile directories and project checkpoints.
2. Choose **Separate windows**. Set up each authorized profile in ChatGPT. Profile 1 opens the Windows default. Profiles 2–5 request their own app data and Codex folders.
3. Choose **Usage** to check limits. Automatic monitoring is optional. For chat and usage, Orbit looks for the official native Codex executable inside the Store package. If needed, install the [official CLI](https://developers.openai.com/codex/cli/) and select its native `codex.exe` using **Browse**. Orbit remembers the path and file hash. Reselect a manually configured executable after an update.
4. Choose **New project** or **Open folder → Project chat**. Select a profile, type your goal, and click **Review & send**. Check the actual destination and prompt before sending. Use **Save + connect** in Settings if that Codex profile needs a browser login.
5. If a turn stops, wait for previous work to finish. Pick another authorized profile in the same chat and select **Continue**. Confirm the destination before sending. Use **Recent** to return later.

## Pick the right workflow

| What you want | Control | What happens |
| --- | --- | --- |
| Multiple independent desktop windows | Separate windows | Launch or focus a named desktop profile. Select Personal or Business in ChatGPT. |
| One default Codex sign-in at a time | Switch login → Default login vault | Opt in to saving and replacing a compatible default Codex login, with a pending recovery copy. |
| Continue work in one conversation | Project chat | Orbit records messages locally and gives the selected Codex profile a reviewed prompt in the same folder. |
| Resume work from an existing ChatGPT conversation | Desktop handoff | Paste the original task once. Review and copy a prompt for a new desktop chat in the same project folder. |
| Save a milestone or add context from another window | Notes | Append a project-local note or ask the desktop agent to write one. |
| Check limits | Usage or Ctrl+U | See live readings, local reset times and connection help. Use Settings for five-minute updates and a low-usage notification. |

### What transfers between accounts?

Only work you deliberately share. Project chat uses a new ephemeral Codex turn for each request. Orbit sends your original task, a bounded excerpt of recent conversation (about 24,000 characters), file observations and the current instruction. The full Orbit timeline stays on this PC. Review the text before sending. The agent can read and edit the selected project and is asked to check actual changes, run appropriate tests and leave progress notes. The sandbox can allow reads outside the working directory. Orbit declines unsupported external approval requests. No automatic account rotation, background resubmission or reset redemption.

Native ChatGPT history, private messages, unsent drafts and hidden reasoning are outside the shared timeline. If work began in another app, bring the original request or a summary. File changes cannot establish whether a task is complete. Projects may be subject to workspace restrictions. Only use accounts and data you are authorized to use together.

### Usage and subscriptions

Choose **Usage** to request a reading for all profiles. Pick a profile in that window to see whether Codex returned a login and limits. **Refresh**, **F5** and the tray's **Refresh usage** action work with scheduled monitoring disabled. Opening Orbit starts automatic checks only if you enabled them in Settings. Manual and scheduled checks ask the official Codex app server for the current account and its usage windows. They do not send a model prompt.

| What you see | What to do |
| --- | --- |
| Remaining percentages and reset times | Check the workspace and reading time. Orbit uses the reported window lengths, including short, weekly and nonstandard windows. Percentages round down to whole points remaining. |
| Check CLI | Select **Profile settings → Browse**. Confirm the path of the official native Codex CLI you installed. If you updated a manually chosen CLI, reselect it. |
| Connect Codex | Use **Profile settings → Save + connect**. This starts the official browser sign-in for that profile and can change its Codex login. |
| A dash or no current windows | Refresh after a reset. Some accounts never report a specific window. Orbit cannot infer missing limits from a subscription name. |
| A value with ~ | Optional estimate from a recent local session. It can belong to a different account or workspace. Always check the date. |

Session estimates are off by default. The opt-in applies to all five profiles. When a live reading is unavailable, Orbit can scan up to 512 KiB from the end of each of six recent Codex rollout files per profile. These files may include chat text. Orbit only uses usage events, keeps no copy of the file and sends none of the log to another account. It discards estimates over 24 hours old, those preceding the current auth file's modification time and windows without a future reset. A local estimate never authorizes a chat or triggers an alert.

The optional renewal date is a reminder you enter yourself. No billing endpoint is used. Windows notification settings can suppress alerts.

### Taskbar and tray

Minimizing keeps the taskbar button by default. On the first upgrade from the 2.0 preview, choose **Minimize to tray** again if you prefer that behavior. Right-click the tray icon or open Settings to change this. Click the icon or launch Orbit again to restore the window. Closing Orbit exits it. Keys 1–5 select profiles, F2 renames the selection and Ctrl+U opens usage.

### Switch login is experimental

The first click asks for consent and opens the local vault. The current file marker identifies a match in the default Codex file. You must still verify the actual account and workspace in ChatGPT. An unconfirmed switch pauses profile 1 usage reads, browser sign-in and Project chat until you verify or restore it. It changes the default file-backed Codex sign-in only after explicit action. It may affect other Codex clients sharing that login. It cannot control the desktop browser session, keyring, MFA, enterprise rules or token validity. Some desktop versions may show the old account or a login screen. **Verify the account and workspace before sharing anything.** Follow [the recovery steps](START-HERE.txt) if switching fails. A saved login may require a fresh official sign-in. Keep the app closed during a switch. Orbit checks for conflicting processes and never kills the user's ChatGPT or editor processes.

### Local data and security

- `%USERPROFILE%\.orbit-desktop` holds settings, additional desktop and Codex profiles, project bindings, saved tasks and metadata indexes. Project chat records use Windows current-user data protection. Labels, settings, original tasks and file indexes are local plaintext. Apps running under your Windows account can access your data.
- A startup privacy prompt can remove a specific local CodexSandboxUsers read grant on the root with consent. It does not grant wider access or disable the Codex sandbox. The grant can return. Other unexpected allow entries still block startup. This is a root check, not an audit of every child.
- The optional sign-in vault uses Windows current-user encryption at `%LOCALAPPDATA%\CodexSwitcher\vault.bin`. It recognizes earlier compatible preview entries. The active file is `%USERPROFILE%\.codex\auth.json`. Treat both as secrets. Forgetting an entry does not revoke the session.
- Project notes in `.orbit-local` are readable by anyone with folder access. A Git ignore file protects ordinary new additions. Forced staging, sync, backups or clipboard history can still expose data. Keep secrets out of your prompts and notes.
- The optional file scan checks names, sizes and modification times about every 20 seconds while the dashboard is idle. It skips common generated or sensitive names, keeps 12 change events and records at most 40 names per event. Project chat checks at turn boundaries. These are checkpoints, not backups.

## Build

Windows x64, .NET Framework 4.8, Windows PowerShell 5.1 and WMI. Profile launching targets the OpenAI.Codex Store package containing ChatGPT.exe. Use **Build-from-source.cmd** for a local build with synthetic tests. Pass `--test-only` to build without launching. No third-party switcher or package restore is required. Live usage and in-app chat require the official Codex CLI, either bundled with the Store app or installed separately. Windows checks also run on GitHub after code changes to main.
