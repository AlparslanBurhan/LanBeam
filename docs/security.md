# Security

[Türkçe](security.tr.md) · [Back to README](../README.md)

LanBeam is meant for home and office networks you trust. The code has had an internal review; it has not been audited by an outside party.

## Between the two computers

All transfers run inside TLS 1.2 or 1.3, directly from one computer to the other. No server is involved. Discovery announcements are not encrypted: anyone on the same network can see the device name, its address and its certificate fingerprint.

## Identity

Each device creates its own ECDSA P-256 certificate on first run. Its identity is the SHA-256 fingerprint of that certificate, shown in Settings. The private key stays on the device: protected with DPAPI on Windows, readable only by its owner (mode 600) on macOS.

## Pairing

The first time two devices meet, the receiver shows a six-digit code and the sender enters it.

- The code is checked with **J-PAKE**, a password-authenticated key exchange. It is never sent, and recording the exchange does not let anyone try codes offline.
- The exchange is bound to both TLS certificates. Someone sitting between the two devices cannot pair without knowing the code.
- Three attempts per pairing. After three failed pairings in a row, the wait grows from 6 seconds up to 5 minutes, whatever address the requests come from. Someone who keeps failing on purpose can therefore delay new pairings; paired devices are not affected.

After that, each device accepts the other only with the same certificate. If a known name shows up with a different identity, the pairing window says so.

0.5.0 changed the pairing method. Devices paired under 0.4.x keep working; new pairings need 0.5.0 on both.

## Limits on what others can send

- Before pairing, message size, connection count and handshake time are limited.
- Incoming names are checked so files cannot leave the chosen folder.
- Custom avatars are served to paired devices only.
- The Windows firewall rule covers Private and Domain networks. On Public ones it allows only the address range of a direct cable (169.254.0.0/16), because Windows treats a USB4 cable as a Public network.

## Reporting a problem

Open an [issue](https://github.com/AlparslanBurhan/LanBeam/issues). If the details should not be public, say only that and leave them out.
