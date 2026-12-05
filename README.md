# Sofa Keyboard

A big, simple on-screen keyboard for using a Windows PC on a TV with a mouse. Published by J_Studio.

![Sofa Keyboard in three themes](docs/screenshot.png)

## Download

Get the latest version from [Releases](https://github.com/Old-Wood/SofaKeys/releases/latest).

| Your PC | Installer (updates itself) | Portable (no install) |
| --- | --- | --- |
| Most PCs (Intel or AMD) | `SofaKeyboard-win-x64-Setup.exe` | `SofaKeyboard-win-x64-Portable.zip` |
| ARM PCs (Snapdragon, Surface Pro X) | `SofaKeyboard-win-arm64-Setup.exe` | `SofaKeyboard-win-arm64-Portable.zip` |

Not sure? Pick x64. To check: Settings > System > About > System type.

WPF, .NET 8, packaged as MSIX for the Microsoft Store. Same stack as Jake's Shed.

## Open and run

1. Open `SofaKeys.sln` in Visual Studio 2022.
   Workloads needed: **.NET desktop development** and **Windows application development** (for the MSIX packaging project).
2. Quick test: set **SofaKeys** as the startup project, platform **x64**, press F5.
3. Packaged test (closest to the Store build): set **SofaKeys.Package** as the startup project and press F5.
4. Before submitting: right-click SofaKeys.Package > Publish > Associate App with the Store.
   That fills in the real `Identity` (Name and Publisher) in `Package.appxmanifest`.

This code was written and syntax-checked on Linux without the Windows SDK, so it has not been compiled with the full WPF toolchain yet. If the first build shows errors, paste them back and they can be fixed quickly.

## Project layout

| Folder | What's in it |
| --- | --- |
| `SofaKeys/App.xaml(.cs)` | Startup, single instance, styles, wiring between windows |
| `SofaKeys/Views` | Keyboard, settings (main and advanced), hotkey setup, bubble, admin notice |
| `SofaKeys/Input` | Sending keys (SendInput), sticky modifiers, smart arrows, word suggestions, admin-window detection |
| `SofaKeys/Layouts` | UK and US layouts, number pad |
| `SofaKeys/Settings` | All settings with their defaults, saved as JSON |
| `SofaKeys/Services` | Auto-open (UI Automation focus), start with Windows, tray icon, click sound |
| `SofaKeys/Ui` | Key button, no-focus window helper, theme colours, icons |
| `SofaKeys.Package` | MSIX packaging project, manifest and Store images |

## Defaults

Theme matches Windows, Medium size, autocorrect off, all extra keys off (Ctrl, Alt, Win, Delete, \, `), number pad off, Keep on top off, Auto-open on, bubble on, smart arrows on, key repeat on, hold Backspace to delete all on, click sound on at 60%. Transparency goes from 0 to 30%, see-through when not in use is off, and hotkeys show their keys under the icon. Medium is about half the screen width (Small about 38%, Large about 64%). Anyone upgrading from an earlier build has their remembered size reset once, back to Medium.

## Privacy

- The manifest declares only `runFullTrust`. No `internetClient`, so the Store page shows no network access.
- Nothing typed is saved. The current word for suggestions lives in memory and is cleared on every focus change.
- Suggestions come from a fixed built-in list of 40,000 English words. Nothing is learned.
- Auto-open checks what kind of control has focus (text box or not). It never reads the text in it.
- Settings are stored in `%LOCALAPPDATA%\SofaKeys\settings.json` (redirected into the package folder under MSIX).

## Known limits (by Windows design)

- Can't type into apps running as administrator, UAC prompts or the sign-in screen. The app shows a notice instead of failing silently.
- Games with kernel anti-cheat may ignore on-screen keyboards.
- IME languages (Chinese, Japanese, Korean) aren't supported yet.

## Windows test checklist

Core
- [ ] Clicking keys types into Notepad, Word, Chrome, Edge, a Store app and Windows Terminal, and focus stays in that app
- [ ] Shift: one tap gives one capital; double tap locks; tap again unlocks
- [ ] Caps Lock key and a physical Caps Lock both update the key labels
- [ ] Arrow keys move the cursor; holding repeats
- [ ] Double-click left or right arrow jumps a word; turning off Smart arrow keys stops it
- [ ] Shift then arrows selects text
- [ ] Drag empty space to move the keyboard; drag edges and corners to resize
- [ ] Close and reopen: size and position come back; change resolution: it resets to default

Taskbar
- [ ] Sofa Keys has a taskbar button while running (also in VS debug)
- [ ] Clicking it shows the keyboard; clicking again hides it
- [ ] Right-click > Pin to taskbar; the pinned icon starts the app, or shows the keyboard if it's already running
- [ ] Right-click > Close window quits the app

Toolbar
- [ ] On top toggles always-on-top
- [ ] Auto-open toggles opening on text fields
- [ ] Emoji opens the Windows emoji panel in the focused app
- [ ] Hide shows the bubble; clicking the bubble brings the keyboard back; dragging moves it

Settings
- [ ] Every setting applies live and survives a restart
- [ ] Settings and hotkey setup have only a close X, can't be maximised, and Esc closes them
- [ ] With On top switched on, settings and hotkey setup open in front of the keyboard
- [ ] Scroll down the main settings, open Advanced: it starts at the top
- [ ] Appearance is the first section; scroll bars are thin and plain in both themes
- [ ] See-through when not in use: keyboard goes solid when the mouse is on it, fades about a second after it leaves (gaps between keys don't count as leaving)
- [ ] Turning that switch on with transparency at 0% sets it to 20%
- [ ] Hotkeys: Keys / Name / Icon only changes what shows under each icon; long names cut off with "..."
- [ ] Set up hotkeys button sits under its description
- [ ] Small, Medium and Large all fit comfortably; first launch after updating opens at Medium
- [ ] Keyboard top: name tab on the left, button tab on the right, smooth dip between; clicks in the dip go through to the app behind
- [ ] Settings feel compact; Hotkey setup and Advanced settings rows are clickable across the whole row; no % on text size or transparency
- [ ] Switch app hotkey: one click opens Alt+Tab, more clicks within 1.5 s move along, stop clicking and it switches
- [ ] Hotkey setup > Record keys > Add a special key: themed list, opens at the top, first item is Switch app (hold Alt+Tab)
- [ ] Saved setups: click empty Custom 1 to save; change a hotkey; click Custom 1 again and choose Load or Overwrite; Default restores the built-in set (with a warning if the current set isn't saved)
- [ ] Hold Backspace for a second in a search box: the line clears; turn the setting off and it just repeats
- [ ] Number pad and hotkeys widen the keyboard without squashing keys
- [ ] Autocorrect shows three suggestions; clicking one completes the word and adds a space
- [ ] Hotkey setup: change icon, record Ctrl+C with a real keyboard, record with Sofa Keys, add Play/Pause from the special keys list
- [ ] Start with Windows works in the packaged build (Task Manager > Startup apps)
- [ ] Reset to defaults puts everything back

Edge cases
- [ ] Open an admin PowerShell and click a key: the notice appears once
- [ ] Two monitors with different scaling: keyboard looks sharp on both
- [ ] TV at 200 to 300% scaling: text is readable from the sofa
- [ ] Touchscreen: tapping keys doesn't steal focus (if you have one to test)
- [ ] Launching the app again while it's running just shows the keyboard

## Rating prompts

- **Launch prompt:** shown on the 3rd and 5th launch, at least 8 seconds after start and only once the PC has had 5 seconds with no keyboard or mouse input. Rate now opens the Store rating dialog; Don't ask again stops it for good.
- **Settings banner:** top of Settings. Click to rate. The first X hides it until next launch; the second X hides it permanently. Hidden once rated.
- **State:** LaunchCount, HasRated, NeverPromptRating and BannerDismissCount live in settings.json. Reset to defaults leaves them alone.
- **Errors:** Store failures are logged to `%LOCALAPPDATA%\SofaKeys\log.txt` (inside the package folder under MSIX) and never crash the app. Only app errors are logged, never typed text.
- **Testing (Debug builds only):** right-click the tray icon for "Debug: reset rating prompts" and "Debug: show rating prompt now". These items don't exist in Release builds.
- **Note:** the Store rating dialog only works when the app is installed from the Store (or associated with it). In an unassociated debug build the call fails quietly and is logged.

## Version 1.1

- **Settings** is 380 wide and opens beside the keyboard (right, else left, else above) instead of on top of it.
- **Transparent when not in use** (renamed): switching it off puts the transparency slider back where it was.
- **Keyboard bar:** new bubble button (tooltip "Show bubble when hidden"). Show emoji button switch in Settings > Keyboard.
- **Hotkey setup:** "Setup" opens Pick a function (grouped list) or Record keys. Split keys put two functions in one slot: Volume, Zoom, Track, Page up/down.
- **First-run tips:** three short tips on the very first launch only. Debug tray menu can show them again.
- **Advanced:** version number and a rate link at the bottom.

## Pro

- Durable Store add-on. Product ID in Partner Center must be exactly `SofaKeyboardPro`.
- Unlocks the Aluminium and Graphite themes. Anyone can preview them from Settings > Pro themes; the preview ends when Settings closes.
- Ownership is cached in settings.json (`ProUnlocked`) and re-checked with the Store at every start. If Pro is no longer owned, a Pro theme falls back to Match Windows.
- Debug builds: tray menu "Debug: toggle Pro" to test without the Store.

## GitHub build (outside the Store)

Besides the Store, the app is shipped as a normal installer from GitHub Releases, built with [Velopack](https://velopack.io).

- `SofaKeys/Program.cs` runs Velopack before WPF starts. `SofaKeys/Services/UpdateService.cs` checks GitHub Releases about 20 seconds after start, downloads a newer version quietly, and it is applied the next time the app starts. Both do nothing in the Store build.
- The GitHub build talks to the network only for that update check. Pro can't be bought in it, because Pro is a Store add-on.
- To release: set `<Version>` in `SofaKeys/SofaKeys.csproj` (three parts, like `1.3.1`), commit and push, then push a matching tag:
  `git tag v1.3.1` then `git push origin v1.3.1`.
  `.github/workflows/release.yml` builds x64 and ARM64 and publishes the release with `SofaKeyboard-win-x64-Setup.exe` and `SofaKeyboard-win-arm64-Setup.exe`.
- The Store version is still set separately in `SofaKeys.Package/Package.appxmanifest`.
