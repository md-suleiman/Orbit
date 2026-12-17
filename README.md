# Orbit

A Windows launcher for five ChatGPT profiles. Save the task once and pick it up in another local Codex chat, even if the previous agent stopped mid-edit.

![Orbit 1.2 launcher showing example profiles, a local project and the checkpoint panel](Orbit-preview.png)

*Preview rendered from the Windows launcher with sample data.*

## Pick up interrupted work

1. Open **Choose folder** and select the same checkout the previous agent edited. Select an authorized profile.
2. Click **Continue project**. On first use, review the local storage notice. Paste your original request under **Original task**. A progress note is optional.
3. Choose **Preview prompt**. Check the task, recent file names and instructions. **Copy and open** copies the prompt and asks ChatGPT to open or focus that profile. **Copy only** leaves the current window alone.
4. In Codex, confirm the email and workspace, then open the same local folder. Paste into a new chat, review and send.

The prompt asks the agent to verify the folder, inspect the working tree and available tests, preserve existing edits and continue unfinished requirements. Each handoff needs a new paste and send. Finish or pause other agents editing the same files first.

For a new project, follow the same steps before starting. **Save task** stores the task without opening a chat. Orbit can remember a different task for each project folder.

## What a checkpoint records

| Source | What you can recover |
| --- | --- |
| Saved task | Your original instructions, including constraints |
| Orbit scan | A list of added, edited and removed file names based on size and modification time |
| Agent notes | Milestones, pending work, files, build and test outcomes, and the proposed next action when the agent writes them |
| Current working tree | The code that is actually on disk, including uncommitted work |

With tracking enabled, Orbit checks the selected folder about every 20 seconds while the main window is idle, and again on reopening or preview. The initial scan establishes a baseline. If you start after an interruption, the agent can still inspect the working tree. Scanning skips common dependency, build, credential and internal directories. The last 12 events are retained, with up to 40 paths per event. Names may be sensitive. Review the prompt before sharing it.

A checkpoint cannot restore deleted source files, unsaved edits, hidden reasoning or private conversations. Back up important work separately. File changes do not establish that a task passed its tests. The agent must follow the prompt and have write access to leave milestone notes.

## Install from source

Requires Windows x64, .NET Framework 4.8, Windows PowerShell 5.1, WMI and the OpenAI.Codex Store package with ChatGPT.exe.

1. Download or clone this repository. Extract the whole folder and review the source.
2. Close older Orbit windows. Run **Build-from-source.cmd**. It uses the Windows .NET Framework compiler, runs the checks, builds under your local application data and launches the result. No administrator access or package restore is required by Orbit.
3. Slot 1 uses normal Windows activation. Slots 2 through 5 request separate desktop and Codex storage. Use the official ChatGPT sign-in and its workspace menu. Check the account after every launch, especially after app updates.
4. Use **Refresh** and **Details** to diagnose launch issues. **Focus window** restores an existing window. **Reopen window** requests one for a background process.

## Privacy and limits

- Orbit is independent, experimental software. App updates can affect profile overrides. A profile label or process match cannot verify the signed-in user. If the wrong account or chat history appears, stop using that window and check your account in the official app.
- Settings, saved tasks, indexes and additional app profiles live in `%USERPROFILE%\.orbit-desktop`. Keep the directory private. The launcher does not read chat transcripts, copy credentials, rotate accounts, send prompts or make network requests. ChatGPT handles authentication and agent processing.
- **Continue project** and **Project thread** opt into a project-local `.orbit-local` folder. Its plain-text notes can be read or changed by anyone with folder access. A nested Git ignore rule excludes new notes from normal staging. Forced adds, backups, sync and other software can still copy them. Clipboard history may retain prompts.
- Only use accounts and projects you are authorized to access. Follow usage limits and organization policies. Each chat retains its own account, permissions and native history. Use separate Git worktrees for parallel edits. Each worktree has its own checkpoints.

See [the quick guide](START-HERE.txt) and [verification notes](VERIFICATION.md).
