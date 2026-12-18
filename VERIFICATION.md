# Orbit 2.0.0 preview verification

The release targets Windows x64 and .NET Framework 4.8. I compiled the application and test programs with Mono against Microsoft's .NET Framework 4.8 reference assemblies. Compiler warnings are treated as errors. The executable is unsigned.

## Tested here

| Check | Result |
| --- | --- |
| Launcher, project and usage tests | 95 passed under Mono |
| Sign-in manager tests | 27 passed using synthetic accounts and an in-memory host |
| Additional stdio integration tests | Six simulated runs passed for a completed turn, a usage limit, an incorrect profile folder, a wrong working directory, an unsafe sandbox response and cancellation |
| Official Codex app server | Initialized against an empty temporary home and confirmed that missing sign-in was reported. No real user credentials or model requests were used. |
| Dashboard | Rendered offscreen with sample data and checked control geometry at all five profile selections |

Checks include permission filtering, profile routing, ambiguous processes, encrypted conversation round trips, project separation, user and assistant messages across restarts, missing and expired rate limits, interruption recovery, changed markers, external notes, settings and view geometry. The CLI protocol was checked against the schema emitted by Codex CLI 0.172.0-alpha.2. Other client versions can change behavior.

## Windows checks still needed

This build has not run on a Windows PC. The GUI dialogs, system tray, signed-in usage, live model turns, Windows data protection and ACL changes, Store app activation and sign-in restoration need a real Windows test. An attempted live thread initialization in an empty test environment stopped at the host's sandbox boundary. Only simulated turns were completed here. The optional credential switch can still result in the wrong workspace or a login screen. Keep the separate window method as your default until you have verified a round trip. Neither the official desktop app nor its account-scoped conversations are modified to force a shared thread.

To run the bundled checks locally use `Build-from-source.cmd --test-only`. This includes three Windows checks for the current user's data protection and synthetic file/vault replacement. It never uses a real login in the test suite. The command compiles the production executable separately without the test fixture host.

## Suggested smoke test

1. Use a disposable empty project, select an authorized account and enable usage. Check the actual workspace in the review screen.
2. Ask Project chat to create a file called `sample.txt` containing one short line. This uses ordinary Codex usage. Verify the file on disk.
3. Close and reopen Orbit, select the same project, and choose a different authorized profile in Project chat. Ask it to add a second line. Check the preview includes the first request and the account you intended. Confirm the two lines are present. Do not use confidential work for this test.
4. Confirm tray restore, notifications, saved settings and handoff prompts. Never send credentials, vault contents or private chats in a bug report.

## References

- [Codex app-server protocol](https://developers.openai.com/codex/app-server/) and [authentication](https://developers.openai.com/codex/auth/)
- [Windows desktop package activation](https://learn.microsoft.com/en-us/powershell/module/appx/invoke-commandindesktoppackage)
- Earlier profile research included [chatgpt-switcher](https://github.com/trevor-west/chatgpt-switcher), [Codex-Profile-Launcher](https://github.com/phoem/Codex-Profile-Launcher) and the [MSIX profile discussion](https://community.openai.com/t/running-multiple-isolated-codex-desktop-profiles-on-windows-store-msix/1400772). The [Codex Account Switcher feature description](https://github.com/liuzhao1225/codex-account-switcher) informed the usage and tray goals. The optional file switcher comes from our earlier local Windows prototype. The build does not download or bundle another switcher's executable or scripts.
