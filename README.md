# Dune Solo Mod Loader

Runs UE4SS Lua mods in Dune: Awakening Singleplayer on UE4SS 4.0.0 and takes everything back out of the game when
you close it. A normal Steam launch with BattlEye stays clean. Reads WPS Lua mods (mod.json) as they are.

## Download

Grab `DuneSoloModLoader-1.0.1.zip` from [Releases](../../releases). The exe is code signed (right click it,
Properties, Digital Signatures). The zip also carries the unmodified UE4SS 4.0.0 release.

This lives here because Nexus's automated checker quarantined it twice, with VirusTotal showing no security vendor
flagging it either time.

Install and use: see [DuneLauncher/README.txt](DuneLauncher/README.txt).

## Build

Needs the .NET 10 SDK on Windows.

```
dotnet test DuneLauncher.Tests
dotnet publish DuneLauncher/DuneLauncher.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

Put UE4SS 4.0.0 (`dwmapi.dll` plus the `ue4ss` folder from the official UE4SS release) next to the exe in a folder
named `ue4ss`, the same layout as the release zip.

## Credits

UE4SS by the UE4SS team (MIT). Idea, testing and every in-game check: Zer0Dark. Code written with Claude (AI).
