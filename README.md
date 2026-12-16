# Sticky

Offline desktop notes for Windows 10 and Windows 11 x64. Notes resize to fit their text and can be edited from the tray.

## Install

Download `Setup.exe` from this repository's GitHub Releases page. Setup installs for the current user and enables Sticky at Windows sign-in. Use **Start with Windows** in the tray to change that setting. Uninstall preserves saved notes.

## Build from source

Use the .NET 8 SDK.

```powershell
dotnet build Sticky.csproj -c Release
```

See [installer build instructions](installer/README.md) to build `Setup.exe` with Inno Setup.

## Local data

Sticky stores saved notes and settings under `%LOCALAPPDATA%\Sticky`.

