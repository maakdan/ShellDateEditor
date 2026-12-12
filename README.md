# Shell Date Editor
[한국어](README.ko.md)

<img width="464" height="212" alt="Image" src="https://github.com/user-attachments/assets/aa04b50c-23a5-40ce-9ffc-26f3147634d9" />
<br>
<br>
<img width="352" height="91" alt="Menu Image" src="https://github.com/user-attachments/assets/4e7981f8-b63d-46d7-a1b6-cde1b1e8598c" />

Windows 10/11 Explorer utility for editing creation and last-write timestamps of files and folders.

Version 2 adds original-year hints, selection metadata previews, individual editing, Previous navigation, and applying dates or dates and times to remaining items.

## Install / uninstall

1. Extract the complete ZIP to a normal directory. Do not run inside the ZIP viewer.
2. Double-click `Install.cmd` **as the normal Explorer user**, not as administrator. It uses the C# compiler already included in a normal Windows 10 .NET Framework installation. No Visual Studio, Internet download or third-party dependency is required.
3. For an upgrade, close all open editor windows, then run the new installer without uninstalling first. The installer first compiles the executable, runs tests against temporary files/folders, then registers the COM classes, runs a cross-process COM selection test, and publishes the two current-user shell verbs only if activation passes. Read the console output. An installation is reported as successful only when the tests pass. The `self-test.txt` and `com-test.txt` reports are saved in `%LOCALAPPDATA%\ShellDateEditor`.
4. In Explorer, select one or more files/folders, right-click, and choose either of the two Korean date-edit commands. Reopen the context menu or refresh Explorer if necessary. A fresh Explorer window may be needed if the menu is cached.
5. To remove it, close all editor windows and run `Uninstall.cmd`, either from the extracted ZIP or from `%LOCALAPPDATA%\ShellDateEditor`. This removes the two verbs and their private CLSID/AppID keys, and deletes the installed executable and setup files. `LastYear` is retained unless you use `Uninstall.cmd -RemovePreferences`.

Do not install elevated: on Windows, an elevated COM client can ignore per-user COM registrations. The two commands use normal user file permissions. The batch files set PowerShell execution policy to Bypass only for the launched process (not globally). The executable is locally built and unsigned. An organizational device policy may block this type of installation.

## Editor behavior

- The dialog starts in front of Explorer and focuses the year, with its caret after the last digit and no selection. Windows foreground-activation restrictions can still prevent actual keyboard focus in some circumstances.
- Year = last successfully applied year, shared between both commands, or the current local year if never used. A separate read-only original-year prefix is visible until the year textbox changes. Month and day start blank for unconfirmed items; revisiting confirmed items shows their saved values. Year requires four digits, month/day accept one or two. A valid four-digit newly typed year and a valid two-digit month advance automatically; a two-digit day stays focused so Enter can apply.
- Date separators and time separators are static, non-editable labels. Time uses standard WinForms NumericUpDown controls (24-hour, 00 to 23, 00 to 59, 00 to 59). Click the spinner arrows or type digits.
- Backspace deletes a digit normally, including the pre-filled year. Ctrl+A can select a field's text if you want to replace it.
- Enter: year -> month -> day. Enter on a non-empty day validates all fields and applies. Enter on hour/minute advances; Enter on seconds does not apply. The explicitly focused confirmation button also works as a normal button.
- Left/right: previous/next field, with day <-> hour wrapping between the rows. Up/down: the corresponding column in the other row. At edges no movement. Tab/Shift+Tab follow field order and can reach the checkbox/buttons. Escape cancels. Arrow keys navigate, not increment time; the visible spinner buttons increment/decrement.
- One-digit month/day normalizes to two digits when leaving the field or applying; time fields normalize to two digits. Invalid dates (including non-leap February 29) or invalid times are rejected, not silently clamped. Year range 1601-9999 subject to the UTC FILETIME range.
- Single item: its original time of day is displayed. If the entered hour/minute/second are unchanged, its original sub-second ticks are preserved.
- Multiple items: the first item in the Shell-provided selection supplies the displayed time. The default is to preserve EACH selected item's original time of day, including sub-second ticks, while applying the entered date to all. Editing a time value automatically checks the common-time checkbox; you may toggle it manually. With the checkbox checked, all items get the displayed hour/minute/second; unchanged seconds preserve that item's original sub-second ticks. The first item is defined by the Shell's selection ordering, not necessarily the one last clicked.
- Timestamps use the local Windows time zone; DST gaps are rejected, and ambiguous fall-back times use the item's original UTC offset if valid for the new date, otherwise the standard Windows/.NET offset.
- Only the chosen creation or last-write timestamp is explicitly set. Last access is not explicitly set. Filesystem behavior, concurrent operations, and filesystem timestamp resolution can affect observed timestamps. Selecting a folder edits that folder only, not its descendants. A reparse point is opened as the reparse object itself, not its target (some cloud/virtual items may not support the operation).
- If any initial selection item cannot be read, the dialog does not proceed. Invalid target dates are checked for every item before writing. Actual filesystem writes are not atomic; if some fail, a report lists successful and failed counts with the failed paths and errors. Successful writes are not rolled back. The year is saved if at least one write succeeds. In v2, partial multi-item writes retain the successful entries as confirmed and move to the first pending entry.

## Implementation

- `src/Shell.cs`: COM local server (out of Explorer's process), implementing `IExecuteCommand`, `IObjectWithSelection`, `IClassFactory`, and receiving an `IShellItemArray` from Explorer. No per-file process fanout, command-line selection approximation, clipboard dependency, or Explorer DLL injection.
- `src/Editor.cs`: WinForms dialog, message-filter keyboard handling, time spin controls, confirmed/pending sequence state, metadata hover list, remaining-items warning, and draft restoration.
- `src/Native.cs`: local time conversion, input validation, last-year preference and Win32 CreateFile/GetFileTime/GetFileInformationByHandle/SetFileTime calls. Only the requested timestamp pointer is supplied to SetFileTime.
- `src/Program.cs`: executable entry point, file/folder self-tests and COM smoke test.
- `Registry.ps1`: registers `HKCU\Software\Classes\AllFilesystemObjects\shell\ShellDateEditor.Created` and `.Modified`, with `MultiSelectModel=Player`, `NeverDefault`, `DelegateExecute`, two CLSIDs with a shared LocalServer32 command and default launching-user identity. No unrelated registry key is removed or modified.
- `Install.ps1` / `Uninstall.ps1`: local compiler/install/remove scripts. Optional `Install.ps1 -SkipSelfTest` skips only the local logic test; COM activation remains mandatory. The COM class registration is tested before the menu verbs are published. If it fails, setup removes its own registrations and retains diagnostic logs.

## API references

- Microsoft: https://learn.microsoft.com/en-us/windows/win32/shell/samples-executecommandverb
- Microsoft: https://learn.microsoft.com/en-us/windows/win32/shell/how-to-employ-the-verb-selection-model
- Microsoft: https://learn.microsoft.com/en-us/windows/win32/shell/reg-shell-exts
- Microsoft: https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-setfiletime
