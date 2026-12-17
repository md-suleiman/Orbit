# Orbit

A Windows x64 launcher for five ChatGPT logins and local Codex projects. Use the normal ChatGPT workspace menu for Personal and Business workspaces on one login.

**Current version 1.1.0** brings a persistent project log to the profile launcher. Orbit is independent software. Desktop profile overrides are experimental and can change with ChatGPT updates.

## Build and run

1. Download the source or clone the private repository on Windows. Review the code and close older Orbit windows. Keep ChatGPT signed in.
2. Run **Build-from-source.cmd** from the extracted directory. It uses the installed .NET Framework C# compiler, runs the checks, builds the launcher under your local application data and opens it. No package restore or administrator access is required by the launcher.
3. Slot 1 opens the normal Windows app. Select row 2 and choose **Open profile**. Sign in through ChatGPT if needed. Use **Refresh** and **Details** in Orbit, then confirm the email and workspace inside ChatGPT.
4. Finish active tasks and test both profiles after a full exit. **Reopen window** requests a window when only a background process remains. **Focus window** tries to restore an existing window. Test two logins before adding the rest.

Requires the Windows x64 OpenAI.Codex Store package with ChatGPT.exe, .NET Framework 4.8, Windows PowerShell 5.1 and WMI. The repository contains source, build instructions, tests and the launcher icon. Build outputs and user data are excluded.

## Pick up a task in another account

Open the same authorized folder in both local Codex chats. Choose **This computer** and use the same checkout for sequential work.

1. In Orbit, choose the project folder and click **Project thread**. Enable it only when all participating workspaces may access the project.
2. Add a short manual update, or click **Copy save prompt** and send that prompt to the original Codex chat. Click **Refresh** in the thread dialog and review the result.
3. Finish edits in the first chat. Open the second profile and verify the account. Open the same project folder. Use **Copy continue prompt** in Orbit, paste it into a new Codex chat, add your next task and send.
4. Refresh the thread to check for a new update. Each generated prompt requests a separate note, so agents can contribute without replacing each other's entries.

| What carries over | What stays separate |
| --- | --- |
| The same project files and uncommitted edits on disk | Native Codex conversation, sign-in, tools and approvals |
| Updates saved in the local project thread | Unshared chat messages and agent working context |
| Notes in this exact checkout after restart | Other clones, Git worktrees and cloud environments |

Use **Handoff note** for a short, temporary summary in memory. Use separate Git worktrees for parallel code edits and transfer only approved summaries between them. Orbit does not merge changes.

## Local data

- Launcher settings and additional app profiles live under `%USERPROFILE%\.orbit-desktop`. Never publish that directory. Orbit does not read or exchange authentication files.
- **Project thread** creates `.orbit-local` in the selected project only after opt-in. Its Markdown notes are plain text. Anyone with access to that folder may read or change them. Check the folder before sharing it. Keep credentials and private workspace data out.
- A nested Git ignore rule excludes new notes from ordinary staging. It cannot prevent forced adds, backups or cloud sync. Review staged files before committing.
- Orbit does not send messages or read native chat history. User-submitted prompts let the chosen Codex chat work with the files under that account's permissions. ChatGPT may require authentication again.

See [the user guide](START-HERE.txt) for recovery steps and [verification notes](VERIFICATION.md) for the tested scope and limitations.
