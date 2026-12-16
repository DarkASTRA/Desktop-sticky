# Build the Sticky installer

Use the .NET 8 SDK and Inno Setup 6.7.2 or later.

```powershell
dotnet publish Sticky.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o obj/InstallerPayload
ISCC.exe installer/Sticky.iss
```

The installer is written to `publish\installer\Setup.exe`. It installs for the current Windows user under `%LOCALAPPDATA%\Programs\Sticky` by default and creates a Start menu shortcut.

Installation enables **Start with Windows** and registers the installed executable with `--startup` in the current user's Run key. Uninstall removes that registration if it still points to this installation. Saved notes in `%LOCALAPPDATA%\Sticky` are preserved.
