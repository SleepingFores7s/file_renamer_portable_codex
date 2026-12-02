# File Renamer Portable

Batch-rename TV episodes on Windows. The portable executable opens **Episode Renamer** in your default browser. It can run with your internet connection disconnected, and it renames files in their original folders.

## Download and run

1. Open [File Renamer Portable.exe](dist/File%20Renamer%20Portable.exe) on GitHub and click **Download raw file**.
2. Double-click the downloaded executable.
3. Choose **Add files** or **Add folder**, or drag files or folders from File Explorer into the preview area. If the drop misses, hold the files over the area briefly before releasing or use the picker.
4. Choose a naming preset or edit the filename pattern. Check the **New name** and **Status** columns. Click a column heading to sort the preview.
5. Check specific rows and click **Rename selected**, or click **Rename all**. Review the count in the confirmation dialog, then click **Rename files**.

Use **Clear selected** or **Clear all** to remove rows from the queue. These controls leave the files on disk. Use **End session** to stop the launcher when finished.

## How episode detection works

The app looks at the existing filename without its extension. It recognizes tags such as `S02E07`, `2x07`, `Episode 7`, `EP07`, and `E07`. For tagged names, the text before the tag becomes the title, with trailing separator characters removed. The app can also recognize a trailing episode number of up to three digits, as in `Moonlight Relay 11.mp4` or `Moonlight Relay 11 [1080p].mp4`.

When a number is missing or ambiguous, the preview shows **Set episode**. This includes common multi-episode names such as `S02E07-E08` and `S02E07E08`. Check one file, click **Set episode**, and enter up to nine digits. Save an empty value to return to automatic detection. The override applies to that file in the current session.

With the default **Season & episode** pattern, a fallback season of 1, and two episode digits, `Moonlight Relay 11.mp4` becomes `Moonlight Relay S01E11.mp4`. With **Keep detected seasons** checked, `Moonlight Relay 2x07.mp4` becomes `Moonlight Relay S02E07.mp4`.

## Create and reuse a naming preset

The built-in **Season & episode** preset uses `{title} S{season}E{episode}`. **Episode number** uses `{title} - Episode {episode}`. Choosing either built-in preset changes the pattern and keeps the current number settings.

1. Choose **Custom** or edit the **Filename pattern** directly. For example, enter `{title} - S{season} - Part {episode}`.
2. Set **Episode digits** to the minimum width you want. With three digits, episode 7 becomes `007`. Numbers wider than the chosen width keep all their digits.
3. Set **Fallback season** to the season to use when the filename supplies none. Turn off **Keep detected seasons** to apply your chosen season to every file.
4. Check the preview. With three episode digits and detected seasons enabled, `Moonlight Relay 2x07.mp4` becomes `Moonlight Relay - S02 - Part 007.mp4`.
5. Click **Save preset** and enter a name of 1–60 characters. The preset appears under **Saved presets** and restores the pattern, season, episode width, and detected-season setting when selected.

| Token | What it inserts |
| --- | --- |
| `{title}` | The title derived from the original filename |
| `{season}` | The detected or configured season, padded to at least two digits |
| `{episode}` | The detected or manually entered episode number, padded to the chosen width |

A pattern can be up to 240 characters and must contain `{episode}` exactly once. The tokens are case-sensitive. `{title}` and `{season}` are optional, so a fixed title such as `Moonlight Relay - {episode}` also works. The app appends the original extension automatically. Valid season values are 0–999 and episode widths are 1–9.

To update a preset, save using the same name. Names match regardless of capitalization. Editing a pattern switches the dropdown to **Custom**, so re-enter the saved name when replacing it. To remove a preset, select it under **Saved presets** and click **Delete preset**.

## Where presets are stored

Paste this folder into the File Explorer address bar.

```text
%LOCALAPPDATA%\File Renamer Portable
```

The full path is **`%LOCALAPPDATA%\File Renamer Portable\presets.json`**, typically `C:\Users\<your Windows username>\AppData\Local\File Renamer Portable\presets.json`. The app creates the file when you first save a custom preset. It belongs to your Windows user profile, so moving the executable or clearing browser history and site data leaves your presets available.

The file is a plain JSON array. For example, a file with one saved preset could contain the following.

```json
[
  {
    "name": "Season and part",
    "pattern": "{title} - S{season} - Part {episode}",
    "season": 1,
    "digits": 3,
    "keepDetectedSeason": true
  }
]
```

To back up or transfer your presets, copy `presets.json`. To edit it by hand, end any running sessions, keep a backup, and open the file in a text editor. Keep the outer array, use unique names, and follow the same limits as the preset editor. JSON strings need double quotes, and `true` and `false` are written without quotes. Reopen the executable to load your changes. If a hand edit breaks the JSON, restore the backup or correct the syntax.

When the app saves a change, the launcher reads the current file, writes the updated array to a temporary file in the same folder, then moves or replaces it as a complete file. It serializes preset writes across app instances.

## What happens to your files

- **Adding files.** The executable uses native Windows pickers and a Windows drag-and-drop target to receive paths. Adding a folder queues files in its subfolders too, skipping child folders marked as reparse points, such as junctions. Folder rows are displayed for reference and are excluded from renaming. The queue accepts files regardless of extension and skips `Thumbs.db`.
- **Previewing.** The launcher builds proposed names from the filenames and your settings. It checks for invalid Windows names, existing files or folders at the destination, and queued files targeting the same path. It also flags unchanged names and case-only changes. Only rows marked **Ready** can be renamed.
- **Renaming.** After confirmation, the launcher checks that the current set of ready files and their proposed names still match what you confirmed. It calls Windows .NET's `File.Move` for each file, keeping it in the same folder. It preserves the extension and leaves the contents untouched. Existing destinations are protected from overwrite. A batch can partially succeed if a file becomes unavailable or Windows denies access. Successful renames leave the queue, and the app reports individual failures.
- **Undoing.** **Undo last rename** attempts to restore the previous batch's original filenames and returns restored files to the queue. It checks the renamed file's size and last-write time before restoring it. Missing or changed files, occupied original names, and access errors can prevent individual restores. Failed entries stay in the undo batch for another attempt. The queue, episode overrides, and undo history are held in memory and disappear when the launcher exits.

## Offline operation, privacy, and AI disclosure

**OpenAI Codex helped build this project and draft this README.** The released app's source uses regular expressions and filename rules for episode detection and contains no AI model, AI API calls, or runtime dependency on OpenAI. I originally made the tool for personal use and shared it for anyone who needs to batch-rename TV episodes.

The executable contains the HTML, CSS, and JavaScript for the interface. On launch it opens a temporary HTTP listener bound to `127.0.0.1` on a Windows-assigned port and opens a URL with a per-session token. That loopback address routes traffic to the same computer. The launcher checks the request host and the browser's origin for API calls, and the page's content security policy limits connections to its own origin. **End session** stops the listener. The launcher also exits after five minutes without a request, and the visible tab periodically refreshes its preview over the local connection.

The browser and launcher exchange JSON for naming settings, selected paths, preview rows, and rename or undo results. Full paths and filenames are visible to the browser tab as part of the preview. The app does not send file contents through that connection or upload files, names, paths, or presets to external services. Its source contains no telemetry, analytics, remote assets, cloud sync, account login, or outbound update checks. GitHub is used to distribute the executable and source. Running the app after download requires no connection to GitHub or any other internet service.

Saved presets live in the single local JSON file described above. The app uses no database, browser storage, or persistent rename log. Browser extensions, Windows features, and services that manage a chosen folder operate separately. For example, a sync client may propagate a rename in a folder it already syncs.

## Build and inspect the source

Run this from the project directory in PowerShell on Windows.

```powershell
.\build-browser.ps1
```

The [build script](build-browser.ps1) uses the 64-bit Windows .NET Framework C# compiler, embeds the interface, and writes `dist\File Renamer Portable.exe`. To inspect the implementation or build your own executable, start with these files.

- [Launcher.cs](src/browser/Launcher.cs) implements the loopback API, filename detection, filesystem operations, undo, and preset storage.
- [WindowsInput.cs](src/browser/WindowsInput.cs) implements the native Windows pickers and drag-and-drop target.
- [index.html](src/browser/index.html) contains the interface and its requests to the local launcher.
