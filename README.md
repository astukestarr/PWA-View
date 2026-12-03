# PWA View

Merge separate PWA windows into one tabbed window on Windows, and unmerge them anytime.

PWA View adds a row of tabs above your installed web apps. Merged apps share one position and size, and clicking a tab brings that app to the front.

## Requirements

- 64-bit Windows 11. Windows 10 has not been tested.
- .NET Framework 4.x, which comes with Windows 11.
- PWAs installed from Chrome. Edge and other Chromium browsers may work but have not been tested.

## Build and run

There is nothing to install. The build uses the C# compiler that comes with .NET Framework. Run these in PowerShell from the project folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

```powershell
.\PwaView.exe
```

PWA View runs as an icon near the clock.

## How to use it

| To do this | Do this |
|---|---|
| Merge all open PWAs | Double-click the PWA View icon near the clock |
| Merge one PWA | Click **+** on the tab row, or drag the PWA's title bar onto the tab row |
| Open an installed PWA and add it | Click **+**, then **Open and add** |
| Switch apps | Click a tab |
| Change the tab order | Drag a tab sideways |
| Move the merged window | Drag an empty part of the tab row, or the app's title bar |
| Fill the screen, or go back | Double-click an empty part of the tab row, or use the app's maximize button |
| Unmerge one app | Drag its tab off the row, or right-click it and choose **Unmerge this app** |
| Unmerge everything | Right-click the icon near the clock and choose **Unmerge all** |
| Close an app | Middle-click its tab |
| Bring back the last group | Right-click the icon near the clock and choose **Restore last group** |
| Start PWA View when you sign in | Right-click the icon near the clock and turn on **Start with Windows** |
| Quit PWA View | Right-click the icon near the clock and choose **Exit**. Your apps stay open. |

## Remembering your group

PWA View remembers which apps are merged, their tab order, the front tab, and the window size and position. When it starts, it merges them again and opens any that are closed. To stop this, turn off **Reopen my group at start** in the menu of the icon near the clock.

- Unmerging an app takes it out of the remembered group.
- Closing one app takes it out after about 30 seconds. Closing all of them keeps the group.
- After **Unmerge all**, nothing reopens at the next start, but **Restore last group** still works.

## How it works

PWA View keeps the merged windows lined up behind one tab row. It does not embed or hide them. If PWA View stops unexpectedly, your apps stay open as normal windows.

It finds PWAs by the app ID that Chromium browsers put on their windows. It makes no network connections. The remembered group is saved in `%APPDATA%\PwaView`. **Start with Windows** adds one entry to your user's Windows startup list.

## Limitations

- There is one merged group at a time.
- Each app keeps its own title bar and taskbar button.
- Other window managers may interfere with it.

## Files

- `PwaView.cs`: the app
- `app.manifest`: display scaling settings
- `build.ps1`: builds `PwaView.exe`
