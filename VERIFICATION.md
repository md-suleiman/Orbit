# Orbit 2.0.1 verification

[Successful Windows run for the release source](https://github.com/md-suleiman/Orbit/actions/runs/50332955647)

The GitHub Windows Server 2022 runner compiled Orbit x64 with the .NET Framework C# compiler. The first run exposed two unsupported asynchronous cleanup statements. The corrected run passed all **148 checks** and built the production program. The ZIP contains a separate unsigned build of that same application source, compiled with Mono against Microsoft .NET Framework 4.8 reference assemblies. Both builds treat warnings as errors.

## What passed

| Environment | Result |
| --- | --- |
| Windows launcher, usage and projects | 118 checks. These include four WinForms checks for taskbar visibility, saving tray preferences, tray-only hiding and restoring the window through the second-instance signal. |
| Windows login and recovery | 30 checks using synthetic data. The suite exercised Windows data protection, encrypted vault replacement, access rules, recovery after interruption and handling of stale or missing files. |
| Portable checks | 114 app checks and 27 login checks passed under Mono. These overlap the Windows suite. |
| Separate protocol harness | Ten simulated runs covered a completed turn, out of usage, wrong profile, wrong project, unsafe sandbox, cancellation, sign-in failure, unsupported usage methods, backoff and access denial. |
| Official CLI | Codex CLI 0.172.0-alpha.2 initialized with an empty temporary home and correctly reported missing sign-in. No customer credentials or real model requests were used. |
| Dashboard | Rendered with sample data and checked controls at all five profile selections. |

Cases include preserving the existing user settings on upgrade, parsing reordered, short, fractional and missing usage windows, reading partial session files, excluding expired samples, selecting a trusted CLI and detecting a changed binary. Project checks cover local conversation recovery, project separation and handoffs.

Run **Build-from-source.cmd --test-only** to compile the Windows application and exercise synthetic checks without opening Orbit. The four additional WinForms checks run only in Windows CI. The production app excludes the test fixture host.

## What still needs a signed-in Windows desktop

The hosted runner does not have a configured ChatGPT Store installation or a signed-in workspace. Live limits, notifications, desktop profile separation, package activation, browser login, the actual account after restoring a sign-in and a real Codex project turn still need a desktop trial. The optional switch can result in the wrong workspace or a login screen. Verify the workspace before sharing a project. Keep using Separate windows if your client retains its own session.

## Suggested smoke test

1. Use a disposable empty project, select an authorized account and click Usage. Check the actual workspace in the review screen.
2. Ask Project chat to create a file called `sample.txt` containing one short line. This uses ordinary Codex usage. Verify the file on disk.
3. Close and reopen Orbit, select the same project, and choose a different authorized profile in Project chat. Ask it to add a second line. Check the preview includes the first request and the account you intended. Confirm the two lines are present. Do not use confidential work for this test.
4. Confirm tray restore, notifications, saved settings and handoff prompts. Never send credentials, vault contents or private chats in a bug report.

## References

- [Codex app-server protocol](https://developers.openai.com/codex/app-server/) and [authentication](https://developers.openai.com/codex/auth/)
- [Windows desktop package activation](https://learn.microsoft.com/en-us/powershell/module/appx/invoke-commandindesktoppackage)
- Earlier profile research included [chatgpt-switcher](https://github.com/trevor-west/chatgpt-switcher), [Codex-Profile-Launcher](https://github.com/phoem/Codex-Profile-Launcher) and the [MSIX profile discussion](https://community.openai.com/t/running-multiple-isolated-codex-desktop-profiles-on-windows-store-msix/1400772). The [Codex Account Switcher feature description](https://github.com/liuzhao1225/codex-account-switcher) informed the usage and tray goals. The optional file switcher comes from our earlier local Windows prototype. The build does not download or bundle another switcher's executable or scripts.
