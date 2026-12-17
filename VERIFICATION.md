# Orbit 1.1.0 verification and references

Orbit is an original C# launcher for the Windows x64 Store installation of ChatGPT. It has its own UI, profile routing, package helper, settings, diagnostics, handoff editor and local checks. It includes no third-party switcher scripts, binaries or accounts.

## Project threads in 1.1.0

Orbit offers a local, persistent project log independent of Codex history. The launcher uses a project marker bound to the selected directory and creates each update with a fresh name. An existing unrecognized folder is refused. The marker guards against common folder mistakes. It is not a security credential. Anyone able to change project files can change the notes.

Each generated prompt is reviewed and sent by the user. Orbit cannot verify agent compliance, read the selected account identity, or move a native Codex thread between logins. Local mode uses the project directly. Separate worktrees have separate working directories, and should be used for simultaneous code edits.

- [Codex local and cloud environments](https://learn.chatgpt.com/docs/environments/modes)
- [Codex worktrees](https://learn.chatgpt.com/docs/environments/git-worktrees)
- [Codex snapshot sharing](https://learn.chatgpt.com/docs/get-started-with-chatgpt)

## Reopening a profile in 1.0.2

Version 1.0.1 could refuse to reopen a profile when it found a process but could not activate a window. This release enumerates visible top-level windows for matching profile processes. It tries to restore a minimized window. When only a background process remains, it rechecks and can request the same profile again once per click. It limits repeated requests while that process remains in the background. Whether ChatGPT responds depends on the installed build. Orbit also tries to bring an existing copy of the launcher to the front when opened twice from the same path.

## Startup compatibility repair retained from 1.0.1

The original assembly referenced String.TrimEnd(Char) in the UI action dispatcher and package helper, as well as String.Split(Char, StringSplitOptions) in the package parser. Both exact overloads are absent from Microsoft's .NET Framework 4.8 reference assembly. The previous Linux test host had those overloads, which hid the problem. The abbreviated Windows dialog matches this failure, although the exception stack from the PC was not available.

The new build uses explicit character arrays and was compiled with the default compiler libraries disabled, against Microsoft's Microsoft.NETFramework.ReferenceAssemblies.net48 version 1.0.3. Inspection of the compiled program verified every TrimEnd and Split call now targets the Char[] overload present in that reference assembly. The new UI displays missing-method details and includes a version number in the title bar. There is no change to storage paths or profile layout.

## What passed here

- Compiled the .NET Framework-compatible C# sources with Mono 6.8 in a Linux build workspace, targeting x86-64 Windows GUI. The application build passed with warnings treated as errors. Orbit.exe is unsigned.
- Ran the 46 tests in Checks.cs on Mono using temporary synthetic folders. These cover separate per-profile storage paths, passing arguments with spaces and ampersands, process argument classification, persistence, version mismatches, malformed requests, selection and control hit areas and rendering. Seven checks exercise reopen decisions, repeat requests, window ranking and invalid handles with synthetic inputs. Sixteen checks cover the project log, including opt-in, stale or missing markers, a simulated external update, persistence across profiles, an altered ignore rule and ten concurrent writes. The Linux tests skip Windows ACL creation. The optional local build runs the same cases with the Windows ACL branch enabled.
- Ran the project log in an independent temporary Git repository. A normal git add -A staged an ordinary project file and skipped the thread directory, including both generated notes, the marker and the ignore file.
- Rendered the main board offscreen from its drawing code with sample values for all five selections.
- During the initial release, ran discovery and activation argument logic with PowerShell 7.4 on a synthetic AppX manifest, a mock activation command and the host's path separator. The mock exercised matching an app among multiple executables and a package path with spaces. No real AppX activation was possible.
- Verified the package contents against the release files. No private machine inventory, account snapshots or conversation data is included.

## What remains to be tested on the actual Windows desktop

The Linux checks cannot test real Windows package launch, sign-in callbacks, WMI detection, native window enumeration and focus, a second Orbit launch, tray behavior, clipboard operations, high DPI, Windows ACLs, a local Microsoft compiler rebuild the actual Windows dialog, an agent following a pasted prompt, or login persistence. No guarantee can be made for the reported version 26.1212.5555.0 or later builds. The launcher checks a process argument and the presence of entries in both profile directories. These are diagnostic signals. They do not attest to the signed-in identity, the storage backend used for every type of data or the validity of a login session.

Check that each profile shows its intended identity after a complete exit and restart. Use the first two slots before adding further accounts.

## Technical choices

Slot 1 uses the registered app ID from Windows. Four additional slots use stable directories beneath the user's profile. Orbit uses a fixed local Windows PowerShell command to locate the installed package and its manifest. It requests activation of its own helper in the package context. The helper checks the package family and version and sets the app's child process environment before starting ChatGPT. It supplies CODEX_HOME, CODEX_SQLITE_HOME, CODEX_ELECTRON_USER_DATA_PATH and a Chromium user-data directory argument. No global environment changes are made. The optional direct route uses the current installed executable with the same overrides. Neither route edits Microsoft Store permissions, copies credentials, forces authentication into plaintext storage, or writes to a shared chat database.

Orbit checks only matching ChatGPT processes. It does not kill ChatGPT, editors or extension hosts. It can stop its own PowerShell task on timeout. It makes no network requests. The opt-in thread feature stores plain-text updates under .orbit-local. ChatGPT can process the notes after a user authorizes access to the folder and sends a prompt. Copying text to the clipboard is explicit. System clipboard sync and other software may still have access.

## Reference research

- Microsoft documents [top-level window enumeration](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-enumwindows) and [foreground activation restrictions](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow).

- [trevor-west/chatgpt-switcher](https://github.com/trevor-west/chatgpt-switcher) and [phoem/Codex-Profile-Launcher](https://github.com/phoem/Codex-Profile-Launcher) describe separate desktop and Codex directories. The former's launch script was inspected. Orbit does not implement its shared-auth mode.
- [Community MSIX investigation](https://community.openai.com/t/running-multiple-isolated-codex-desktop-profiles-on-windows-store-msix/1400772) reports that the environment needs to be set inside the package context on some builds. This is a community experiment.
- The published descriptions of [liuzhao1225](https://github.com/liuzhao1225/codex-account-switcher), [ZOONGG](https://github.com/ZOONGG/codex-swap-account), [korsun009](https://github.com/korsun009/app-svichka) and [Tinkerzyx](https://github.com/Tinkerzyx/Codex-Switch) include credential file replacement, which the previous trial could not reliably use. This comparison is not a security audit of their binaries.
- [Microsoft package activation](https://learn.microsoft.com/en-us/powershell/module/appx/invoke-commandindesktoppackage), [OpenAI environment variable reference](https://learn.chatgpt.com/docs/config-file/environment-variables), [desktop commands](https://learn.chatgpt.com/docs/app/commands) and [official account switching](https://help.openai.com/en/articles/20001068-using-multiple-chatgpt-accounts-on-web-and-mobile). The documented scope of CODEX_HOME does not guarantee full desktop profile isolation.
