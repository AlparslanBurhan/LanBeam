# LanBeam on macOS

The macOS and Windows apps are built from the same Avalonia project (`src/LanBeam.Avalonia`) on top of the `LanBeam.Core` engine and speak the same protocol.

## Requirements

- macOS 12 or later to run: the .NET 10 runtime is built for macOS 12 and up. Microsoft supports it on macOS 15 and later.
- The **.NET 10 SDK** to build (`brew install dotnet-sdk` or dotnet.microsoft.com).

## Build the `.app`

```bash
cd src/LanBeam.Avalonia/macos
chmod +x build-macos.sh

./build-macos.sh            # Apple silicon
./build-macos.sh osx-x64    # Intel
```

Output: `src/LanBeam.Avalonia/bin/macos/LanBeam.app`. Drag it into **Applications**.

Optional `.dmg`, from `src/LanBeam.Avalonia`:

```bash
hdiutil create -volname LanBeam -srcfolder bin/macos/LanBeam.app -ov -format UDZO bin/macos/LanBeam.dmg
```

## First launch

The app is ad-hoc signed and not notarized, so macOS blocks a downloaded copy the first time. Try to open it once, then go to **System Settings → Privacy & Security**, choose **Open Anyway** and confirm. After that it opens normally.

macOS may also ask for two permissions. Both are needed:

- **Local network** (macOS 15 and later), to see other computers. If you declined it: **Privacy & Security → Local Network**.
- **Incoming connections**, if the firewall is on, to receive files.

## Notes

- There is no Finder right-click menu. Open the app and drop files on the window, or use **Choose files** / **Choose folder**. To send to another computer, drop the files on its lighthouse or pick it from the list under the name on the right.
- Closing the window keeps LanBeam running in the menu bar. This can be turned off in Settings.
- A USB4 or Thunderbolt cable plugged in while the Mac is locked stays off. Unlock the Mac, then unplug the cable and plug it back in.
- The private key of the device certificate is in the app data folder, readable only by its owner (mode 600).

## Run without bundling

```bash
dotnet run --project src/LanBeam.Avalonia
```

Add `-- --demo` for sample devices and transfers, without touching the network or your settings. A scenario can follow: `find`, `devices`, `switch`, `transfer`, `drop`, `receive`, `several`, `silent`, `lost`, `fail`, `empty`. `--lang tr|en` sets the language.
