# Claude Switcher

Switch between Claude accounts in the Claude desktop app on Windows. Sign in once per account, then switch
from the window, the tray icon, or by holding a keyboard shortcut (Win+Shift+X by default).

Unofficial, and not made by Anthropic. It relies on how the Claude app works today, so an update could break it.

## Build and install

No tools to install: it uses the C# compiler that comes with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
.\ClaudeSwitcher.exe
```

The first run offers to install itself to `%USERPROFILE%\ClaudeProfiles`, with shortcuts.

## How it works

- Each added account gets its own Claude data folder, passed to the app with `--user-data-dir`. The main account
  keeps Claude's normal folder, which is never moved or changed.
- Windows sends every `claude://` link, such as the end of a browser sign-in, to the main profile. While an added
  account is in use, the switcher stands in for the main profile and passes those links on, so keep it running.
- To switch, it asks Claude to quit the way an installer would, and never forces it.

Profile folders hold sign-ins. Never commit or share anything from `ClaudeProfiles`.

## Code

| File | What it does |
| --- | --- |
| `src/Core.cs` | Profiles, finding, starting and closing Claude, passing links on |
| `src/Hotkey.cs` | The shortcut and what the keys do while it is held |
| `src/App.cs` | Switching, starting with Windows, installing |
| `src/Ui.cs`, `src/ui/` | Windows, toast and tray icon |
| `tests/test.ps1` | Tests, on throwaway profiles |
