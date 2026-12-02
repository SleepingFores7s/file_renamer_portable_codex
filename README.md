# File Renamer Portable

Batch-rename TV episodes on Windows. The portable executable opens the app in your default browser and works offline.

## AI disclaimer

This project was built with the help of OpenAI Codex. I originally made it for personal use and decided to share it publicly in case anyone else needs a tool to batch-rename TV episodes.

## Download and run

1. Open [File Renamer Portable.exe](dist/File%20Renamer%20Portable.exe) on GitHub and click **Download raw file**.
2. Double-click the downloaded executable.
3. Add files or a folder, or drag them from File Explorer into the preview area.
4. Choose a naming preset, check the preview, and click **Rename selected** or **Rename all ready**.

## Naming example

With the **Season & episode** preset and a fallback season of 1, the app renames `Moonlight Relay 11.mp4` to `Moonlight Relay S01E11.mp4`. If the filename already includes a season, **Keep detected seasons** uses it. You can also set an unclear episode number manually.

## Features

- Preview every new name, preserve file extensions, and flag filename conflicts.
- Sort the preview by original name, type, episode, new name, or status.
- Undo rename batches during the current session.
- Save and delete reusable naming presets. They live in `%LOCALAPPDATA%\File Renamer Portable\presets.json` and survive browser history and site-data cleanup.

## Build from source

In PowerShell on Windows, run `.\build-browser.ps1` from the project directory. It uses the Windows .NET Framework C# compiler, embeds the HTML interface, and writes `dist\File Renamer Portable.exe`.
