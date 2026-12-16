# Third-party software

None of the software below is included in this repository. JanOS downloads it at install time,
on the user's own PC, from its official source.

## WacOS

- Author: renzyxx. Source and releases: https://github.com/renzyxreal/WacOS (mirror: https://gitlab.com/renzyx/WacOS)
- License: WacOS Source-Available License. It allows personal, non-commercial use and forbids
  redistribution, repacks and reuse of its code. JanOS does not copy, change or redistribute
  any part of WacOS. It downloads the official release package, checks the SHA-256 published with it, and runs
  WacOS's own installer in its own unattended mode (`instalar.ps1 -Silencioso`), keeping what it prints in JanOS's log. It also runs WacOS's own tools on the PC where WacOS is installed:
  tools\icones-sistema.ps1, tools\icones-sistema-extra.ps1, tools\authux, tools\desinstalar.ps1.
- The Mac icon files JanOS converts to .ico are the ones WacOS installed on the same PC. They stay on that PC.
- For anything beyond personal use, ask the author: https://github.com/renzyxx

## HackBGRT

- Author: Lauri Kentta (Metabolix). https://github.com/Metabolix/HackBGRT
- License: MIT. Version 2.6.0, release file HackBGRT-2.6.0.zip,
  SHA-256 6204911D777AC03E514B90126568EF6FAA1D477779B31C536B142DBA92F4A2C0.
- HackBGRT includes the shim boot loader, under its own license (see the HackBGRT package).

## AuthUX

- Authors: the World Windows Federation and contributors. https://github.com/world-windows-federation/AuthUX
- License: GNU General Public License v3.0. It comes inside the WacOS package, and JanOS runs its installer from there.

## PowerToys

- Author: Microsoft and contributors. https://github.com/microsoft/PowerToys
- License: MIT. Used only by `janos keys mac`, which installs it with winget (package Microsoft.PowerToys) when the user
  agrees, and adds shortcut remaps to its Keyboard Manager settings.

## Microsoft Defender

- Part of Windows. JanOS Protect reads its status and starts its quick scan and signature update with MpCmdRun.exe.
- `janos protect folders` turns its Controlled folder access on or off and adds the apps you allow (Set-MpPreference).

## .NET Framework C# compiler

- Part of Windows (`csc.exe` of .NET Framework 4). JanOS uses it on your PC to build `JanOSProtect.exe` and
  `JanOSRun.exe` (starts the JanOS tasks without a terminal window) from `src/*.cs`; the JanOS package ships no
  compiled program. `JanOSSetup.exe`, the setup wizard offered next to the package on the Releases page, is built
  the same way from `setup/JanOSSetup.cs` by the release workflow on GitHub.

## Trademarks

Apple, macOS, Mac, Finder and XProtect are trademarks of Apple Inc. Windows is a trademark of Microsoft Corporation.
JanOS is not affiliated with or endorsed by them.
