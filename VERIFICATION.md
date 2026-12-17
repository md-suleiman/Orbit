# Orbit 1.2.0 verification

## What was tested

The release candidate and test executable were compiled with Mono's C# compiler in a Linux workspace using the Microsoft .NET Framework 4.8 reference assemblies. Both target x64. Compiler warnings were treated as errors. The application is unsigned.

All 65 checks in Checks.cs passed under Mono. The suite uses temporary projects and synthetic process and window data. It does not require an OpenAI login.

| Area | Coverage |
| --- | --- |
| Profiles | Storage paths, quoted arguments, child environment, labels, settings, version checks and helper validation |
| Windows | Decisions for background processes, hidden windows, minimized windows, focus failures and repeated launch requests |
| Local notes | Explicit opt-in, project binding, Unicode, note isolation, ten concurrent writes, ignore rule and marker changes |
| Checkpoints | Missing notes, recovery after reopening, a different profile, stale notes, add/edit/delete detection, excluded names, pause and resume, bounded history, corrupt data and project separation |
| UI | Main board rendering, profile selection, keyboard targets and control geometry |

A separate test started the checkpoint engine in one process and recovered it in a second process using a temporary Git checkout. The fixture included staged and unstaged changes, an untracked file, a new file, an edit, a deletion, an excluded key file, a directory link and a simulated agent note. The index and working tree remained intact. Ordinary Git staging excluded the local note directory.

The README preview comes from an offscreen render of the application board with sample labels. It contains no real project or account data.

## What still requires Windows

The tests did not run on a Windows PC. They do not validate the full dialogs, native focus, clipboard, Windows permissions, the local Microsoft compiler script, Store activation, successful sign-in or isolation after a restart. The Windows branch of the suite also checks initialization of the private storage directory. Actual agent compliance with checkpoint instructions is not guaranteed.

To test with non-sensitive data, create an empty local project and save a sample task. Add one file, wait for a scan, close Orbit, edit the file and reopen Orbit. Select another profile and inspect the preview. Verify that the task and the changed file appear even if the first agent did not leave a note. Check the email and workspace before sending anything.

## How it works

Slot 1 uses normal Windows app activation. Slots 2 through 5 use stable per-profile folders. A fixed Windows PowerShell script discovers the installed package. Orbit verifies its package identity and version, then passes CODEX_HOME, CODEX_SQLITE_HOME, CODEX_ELECTRON_USER_DATA_PATH and a Chromium profile argument to the child process. The optional direct route uses the same overrides. These are experimental desktop overrides. They cannot guarantee separate cookies, credentials, callbacks or native history.

Window detection checks session, installed executable, profile arguments and visible top-level windows. No ChatGPT process is killed. The launcher can stop its own PowerShell helper on timeout.

Project tracking uses file metadata. It does not invoke Git or run project scripts. Scans stop on oversized projects or time limits. A failed scan leaves the previous index in place. The clipboard prompt asks the selected agent to check the local marker and inspect the actual project. The marker reduces folder mistakes and does not confer access. Treat files, notes and paths as untrusted data.

## References

- [Codex storage settings](https://learn.chatgpt.com/docs/config-file/environment-variables), [local environments](https://learn.chatgpt.com/docs/environments/modes) and [Git worktrees](https://learn.chatgpt.com/docs/environments/git-worktrees)
- [Microsoft package activation](https://learn.microsoft.com/en-us/powershell/module/appx/invoke-commandindesktoppackage), [window enumeration](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-enumwindows) and [foreground focus](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow)
- Earlier design research included [chatgpt-switcher](https://github.com/trevor-west/chatgpt-switcher), [Codex-Profile-Launcher](https://github.com/phoem/Codex-Profile-Launcher) and a [community discussion of Windows Store profiles](https://community.openai.com/t/running-multiple-isolated-codex-desktop-profiles-on-windows-store-msix/1400772). Orbit uses its own C# implementation and does not bundle another switcher's executables or scripts.
