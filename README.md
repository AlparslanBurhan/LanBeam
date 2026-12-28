<p align="center"><picture>
<source media="(max-width: 600px) and (prefers-color-scheme: light)" srcset="docs/assets/hero-phone-day.svg">
<source media="(max-width: 600px)" srcset="docs/assets/hero-phone-dusk.svg">
<source media="(prefers-color-scheme: light)" srcset="docs/assets/hero-day.svg">
<img src="docs/assets/hero-dusk.svg" width="100%" alt="LanBeam. Two lighthouses face each other across the water, joined by a beam of light.">
</picture></p>

<p align="center"><b>Send files straight from one computer to another, over the network you already have or a USB4 cable between the two. Windows and macOS.</b></p>

<p align="center"><a href="https://github.com/AlparslanBurhan/LanBeam/releases/latest">Download</a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#not-connecting">Not connecting?</a> &nbsp;·&nbsp; <a href="README.tr.md">Türkçe</a></p>

<p align="center"><a href="docs/assets/demo-en.webp"><picture>
<source media="(prefers-reduced-motion: reduce)" srcset="docs/assets/demo-still-en.webp">
<source media="(max-width: 600px)" srcset="docs/assets/demo-phone-en.webp">
<img src="docs/assets/demo-en.webp" width="100%" alt="LanBeam looks for a device, finds one over a USB4 cable and starts sending. The cable is unplugged and the transfer finishes over Ethernet.">
</picture></a></p>

<p align="center"><sub>The app in demo mode: search, found, send, cable pulled, finished over Ethernet. Names and speeds are sample data, not a measurement.</sub></p>

Open LanBeam on both computers and they find each other. Drop a file or a folder, accept it on the other side, and it goes there directly: no account, no cloud, no server in between.

## It picks the path

<img src="docs/assets/link-usb4.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **USB4 or Thunderbolt cable** between the two computers. Used first when it is there.

<img src="docs/assets/link-ethernet.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **Ethernet**, through your router or switch.

<img src="docs/assets/link-wifi.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **Wi-Fi**, when both are on the same network.

<img src="docs/assets/link-lost.svg" width="132" align="absmiddle" alt="">&nbsp;&nbsp; **A path is lost.** The transfer carries on over the one that is left, from where it was.

LanBeam uses the fastest path and adds a second one when it brings meaningful speed. You can also hold it to the fastest path, or use them all at once. Using several paths together needs 0.5.0 on both computers. If only one path was in use when it dropped, expect a few seconds of reconnecting.

**Tried with a real cable:** a 101 GB game folder went from an Apple silicon Mac to a Windows 11 PC over a 20 Gb/s USB4 link in 5 minutes 26 seconds, about 310 MB/s on average. The receiving SSD set the pace; in short bursts the cable carried around 2 GB/s.

## Every computer in view

The selected computer stands across the water; others nearby are smaller lighthouses on the hills. The first transfer asks for a six-digit code, and after that the two computers know each other. The receiving side sees who is sending, what and how much, and chooses where it goes.

<p align="center"><picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/nearby-day-en.webp"><img src="docs/assets/nearby-dusk-en.webp" width="408" alt="The selected computer, Studio, with Laptop and Living room as small lighthouses on the hills behind it"></picture>
<picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/list-day-en.webp"><img src="docs/assets/list-dusk-en.webp" width="408" alt="Device list: nearby computers with their connection and pairing state, and a paired computer that is not in view"></picture>
<picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/code-day-en.webp"><img src="docs/assets/code-dusk-en.webp" width="408" alt="Pairing window showing a six-digit code"></picture>
<picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/offer-day-en.webp"><img src="docs/assets/offer-dusk-en.webp" width="408" alt="Incoming transfer: sender, name, size, file count and destination folder, with Reject and Accept"></picture></p>

- **Pause and resume.** A dropped connection reconnects on its own and continues in the same folder.
- **Checked on arrival.** Every chunk is verified, and a damaged one is sent again.
- **Nothing overwritten.** If the name is taken, the new copy becomes "name (2)".
- **Stays awake** while a transfer runs, and keeps receiving from the tray or menu bar.
- **Encrypted** with TLS between the two computers. [How security works](docs/security.md)

## Install

**Windows 10 / 11 (x64).** Download `LanBeam.App.exe` from [Releases](https://github.com/AlparslanBurhan/LanBeam/releases/latest) and run it. There is no installer and no .NET to set up. Allow the firewall rule when asked, otherwise the computer can send but may not receive. To keep the app, choose **Settings → Install to a fixed location with a desktop shortcut**; the right-click menu is on the same page.

**macOS 12 or later.** Download `LanBeam-apple-silicon.dmg` (M series) or `LanBeam-intel.dmg` from [Releases](https://github.com/AlparslanBurhan/LanBeam/releases/latest) and drag LanBeam to Applications. The app is not notarized by Apple, so the first launch is blocked. Try to open it once, then go to **System Settings → Privacy & Security**, choose **Open Anyway** and confirm. Allow local network access when macOS asks. Microsoft supports .NET 10, which LanBeam is built on, only on macOS 15 and later.

**Then:** open LanBeam on both computers, drop your files on the window, and enter the code the other screen shows. The code is asked once.

**Coming from 0.4.x?** Computers that are already paired keep working with each other. Pairing a new one needs 0.5.0 on both.

## Not connecting?

**Connections → Troubleshoot** checks the computer, says what is wrong and, where it can, offers the fix.

- **USB 3 cable.** A plain USB 3 cable cannot link two computers, because each one expects to be the host. You need a USB4 or Thunderbolt port on both and a cable made for it. Without one, use the same network, or a USB-Ethernet adapter.
- **Cable plugged in while the Mac was locked.** macOS keeps it off, and unlocking later is not enough. Unlock the Mac, unplug the cable, plug it back in, and choose Allow if it asks.
- **Windows can send but not receive.** The firewall rule is missing, or Windows treats the network as Public. Troubleshoot can fix both. If you added the rule before 0.5.1, renew it once so it also covers a USB4 cable: **Settings → Repair firewall rule**.
- **The cable takes about 18 seconds to connect to a Mac.** macOS first waits to be given an address. Troubleshoot on the Mac can set a fixed one.
- **The Mac sees nobody.** Allow LanBeam under **Privacy & Security → Local Network**.
- **Same Wi-Fi, still nothing.** Guest networks often keep devices apart, and a VPN can too.

<p align="center"><picture><source media="(prefers-color-scheme: light)" srcset="docs/assets/check-day-en.webp"><img src="docs/assets/check-dusk-en.webp" width="680" alt="Troubleshoot results: Windows treats Ethernet as a Public network, with a Set network to Private button; the cable is connected but LanBeam is not seen on the other side"></picture></p>

## More

- [How it works](docs/how-it-works.md): discovery, paths, chunks, resume
- [Security](docs/security.md): identity, pairing, limits
- [Building on macOS](src/LanBeam.Avalonia/macos/README-macos.md)

<details><summary>Build from source</summary>

Needs the .NET 10 SDK.

```bash
dotnet run --project src/LanBeam.Avalonia              # run
dotnet run --project src/LanBeam.Avalonia -- --demo    # sample devices, no network
dotnet publish src/LanBeam.Avalonia -p:PublishProfile=win-x64   # publish/LanBeam.App.exe
```

`src/LanBeam.Core` is the engine, `src/LanBeam.Avalonia` the interface for both systems.

</details>

## License

[MIT](LICENSE). Third-party components and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
