# File Renamer Portable

File Renamer Portable is a single-file Windows app for batch-renaming TV episodes in your browser. It runs locally and works offline.

## Download and use

1. Download [File Renamer Portable.exe](dist/File%20Renamer%20Portable.exe) using the download button on its GitHub file page.
2. Double-click the executable. It opens the renamer in your default browser.
3. Add files or a folder, or drag them into the preview area from File Explorer.
4. Choose a naming preset or enter a pattern. Check the preview, then click **Rename selected** or **Rename all ready**.

You can move the executable by itself. The project currently supports Windows.

## Features

- Detect episode and season numbers from common filename formats. Set the episode manually when needed.
- Preserve the original extension, including its capitalization. Keep detected seasons or apply a season across the batch.
- Sort the preview by original name, type, episode, new name, or status. Folders appear as their own type.
- Flag filename conflicts before renaming. Use **Undo last rename** to restore names during the current session.
- Save and delete named presets. Presets live in `%LOCALAPPDATA%\File Renamer Portable\presets.json`, outside the browser's history and site data.

For example, the default pattern turns `They Are My Noble Masters 11.mp4` into `They Are My Noble Masters S01E11.mp4` when the fallback season is 1.

## Build from source

On Windows, run `.\build-browser.ps1` in PowerShell from the project directory. It uses the Windows .NET Framework C# compiler, embeds the HTML interface, and writes `dist\File Renamer Portable.exe`.
