# Sofa Keyboard

A big, simple on-screen keyboard for using a Windows PC on a TV with a mouse.

![Sofa Keyboard in three themes](docs/screenshot.png)

## Download

Get the latest version from [Releases](https://github.com/Old-Wood/SofaKeys/releases/latest), or from the Microsoft Store.

| Your PC | Installer (updates itself) | Portable (no install) |
| --- | --- | --- |
| Most PCs (Intel or AMD) | `SofaKeyboard-win-x64-Setup.exe` | `SofaKeyboard-win-x64-Portable.zip` |
| ARM PCs (Snapdragon, Surface Pro X) | `SofaKeyboard-win-arm64-Setup.exe` | `SofaKeyboard-win-arm64-Portable.zip` |

Not sure? Pick x64. To check: Settings > System > About > System type.

If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**.

## Features

- Large keys you can read from the sofa, in Small, Medium and Large sizes
- Opens by itself when you click in a text box
- Word suggestions, smart arrow keys and an optional number pad
- Hotkeys for copy, paste, switching apps, media and more
- Light, dark and retro themes

## Privacy

Nothing you type is saved or sent anywhere. Suggestions come from a built-in word list and nothing is learned. The only network use is the GitHub version checking for updates.

## Known limits

- Can't type into apps running as administrator, UAC prompts or the sign-in screen (Windows blocks this).
- Some games with anti-cheat ignore on-screen keyboards.
- Chinese, Japanese and Korean input aren't supported yet.

## For developers

Open `SofaKeys.sln` in Visual Studio 2022 with the .NET desktop and Windows application workloads. WPF on .NET 8.

To release: set `<Version>` in `SofaKeys/SofaKeys.csproj` (for example `1.3.1`), commit and push, then push a matching tag (`git tag v1.3.1`, `git push origin v1.3.1`). GitHub Actions builds and publishes the release.

Published by J_Studio.
