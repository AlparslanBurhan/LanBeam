# How LanBeam works

[Türkçe](how-it-works.tr.md) · [Back to README](../README.md)

Two parts: `src/LanBeam.Core` (discovery, security, protocol, transfers; no interface) and `src/LanBeam.Avalonia` (one interface for Windows and macOS).

## Finding devices

Each device announces itself every 5 seconds on every network interface, by UDP multicast (`239.255.42.99:45654`) and broadcast, and answers the ones it hears. A path that goes quiet for 15 seconds is dropped. Plugging or unplugging a cable triggers a new announcement right away.

LanBeam remembers which interface each device was seen on. That is how one computer can be reachable over USB4, Ethernet and Wi-Fi at the same time.

## Choosing paths

Paths are ranked with USB4 first, then by link speed, and virtual adapters (VPN) last. **Connections** offers three modes:

| Mode | What it does |
|---|---|
| Automatic | Uses the fastest path. A second one joins if it has at least a tenth of the fastest one's link speed. |
| Fastest | Uses one path only. |
| All at once | Splits files across every separate path. |

Connections are tied to the chosen interface, so traffic does not drift to another one. If a path fails while another is in use, unfinished chunks go to the remaining path. If it was the only one in use, the sender reconnects over the next available path and continues. If a path at least twice as fast comes back (a cable plugged in again), the sender first checks that it can connect there, then moves the transfer over from where it was. A transfer with less than 10 seconds left stays where it is.

With a 0.4.x receiver, one path is used.

## Moving data

- One TLS control connection over TCP 45655, plus parallel TLS data connections (4 by default, 1 to 8 in Settings).
- Files are cut into 16 MB chunks. All connections draw from the same queue.
- Every chunk carries an xxHash3 checksum. The receiver asks again for any chunk that does not match.
- Free disk space is checked before anything is accepted.

## Pausing and resuming

The receiver keeps a record of finished chunks for each sender and content. When the same content arrives again after a pause or a lost connection, it continues in the same folder without asking. If the sender had cancelled it, the receiver is asked again. If a partly received file has changed on disk in the meantime, its chunks are checked again before they are skipped.

If you cancelled the transfer yourself, sending it again asks first.
