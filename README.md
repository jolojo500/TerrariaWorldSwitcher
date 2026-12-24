# Terraria World Switcher

A cross-platform desktop app that simplifies hosting Terraria worlds with friends via **direct peer-to-peer transfer** — no Discord file uploads, no manual file management.

Works with **vanilla Terraria** and **tModLoader**.

Built with **.NET 10** and **Avalonia UI** for a modern, native experience on Windows, Linux, and macOS.

> **Status: pre-release (0.1.0).** The transfer is covered by automated tests, but it has not been used on real play sessions yet. Windows is the main target, the Linux and macOS builds are untested. Your worlds are never deleted by the app (see [What happens to your world](#what-happens-to-your-world)), but keep your own backup the first times.

---

## Features

- 🗺️ **Automatic world detection** for vanilla and tModLoader, with the real in-game world names
- 🚀 **One-click host transfer** via TCP (no third-party services)
- ✅ **Confirmed hand-off**: your copy is only disabled once your friend's app confirms the world arrived intact
- 🔁 **Hosting rotation**: every world carries the list of who hosted it and when
- 👥 **Remembered friends**: receive from someone you already played with in one click
- 📦 **Automatic archiving** of every version that gets handed over or replaced
- 🔄 **Restore** a handed-over world or any saved version
- 📊 **Real-time progress**, cancel at any time
- 🎨 **Modern dark UI** with smooth navigation

---

## Why?

Playing Terraria with friends using native Host&Play like with "Play via Steam" requires the **original host to always be online**. This app lets you:

1. Transfer world hosting to another player
2. Archive the previous version automatically
3. Continue playing without the original host

No more Discord file limits, no manual zip management, no confusion about who has the latest version.

---

## How It Works

Pick **tModLoader** or **Vanilla** at the top left, and set your name at the top right (it is what your friends see in the hosting history).

### **Sending a world (current host):**
1. Save and exit the world in game
2. Select your world from the list
3. Click "Start Transfer" — the app waits for your friend and shows the address to give them
4. Once their app confirms it has the world, yours is archived and moved out of the game's folder

### **Receiving a world (next host):**
1. Click "Receive World"
2. Enter the host's address (or click their name if you already exchanged a world)
3. The world is downloaded, verified, installed in the right game folder, and ready to play

When the world comes back to you later, it simply replaces your old copy.

That's it. Clean, simple, direct.

### Same network or not?

| Situation | What to do |
| --- | --- |
| Same home network / LAN | Use the address shown by the app. Allow the app when the firewall asks. |
| Different networks, shared VPN (Tailscale, ZeroTier, Radmin VPN, Hamachi) | Use the host's VPN address. Easiest way to play over the internet. |
| Different networks, no VPN | The **sender** must forward TCP port `7777` on their router to their computer and give their public IP. |

The app uses port `7777`, the same as a Terraria server, so a group that already opened it to play can reuse it. Terraria must be closed during a transfer anyway.

The transfer is not encrypted and anyone who can reach the port while you are on the "waiting" screen could download the world. Keep that screen open only while your friend is connecting.

---

## What happens to your world

Nothing is ever deleted when you send or receive:

- **When you send**, your copy is zipped into the archive and then moved to a "disabled" folder. It shows up under *Handed over* with a **Restore my copy** button.
- **When you receive** a world and one with the same file name is already there, the existing one is archived first.
- **When you restore** a saved version, the current one is archived first.
- If anything fails before your friend's app confirms (connection lost, cancelled, damaged download), your world is left exactly as it was.

The last 10 archived versions of each world are kept. Everything lives in:

| System | Folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\TerrariaWorldSwitcher` |
| Linux | `~/.local/share/TerrariaWorldSwitcher` |
| macOS | `~/Library/Application Support/TerrariaWorldSwitcher` |

Known limits:

- Two different worlds that share a file name (for example two `World1`) are treated as the same world. The one that was there is archived, not lost, but only one can be active.
- Only the standard `tModLoader` save folder is read, not `tModLoader-preview` or `tModLoader-dev`.
- Worlds stored in the Steam cloud are not seen, move them to local first.
- Players, maps and mods are not transferred. With tModLoader everybody still needs the same mods.

---

## Install

Download the file for your system from the [Releases](https://github.com/jolojo500/TerrariaWorldSwitcher/releases) page and run it. There is nothing else to install.

- **Windows:** unzip and run `TerrariaWorldSwitcher.exe`. Windows may warn that the app is not signed (More info → Run anyway).
- **Linux / macOS:** extract the `.tar.gz` and run `./TerrariaWorldSwitcher`. On macOS the app is not notarized, you have to allow it in System Settings → Privacy & Security.

---

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project UI        # the desktop app
dotnet run --project Cli       # the command line version (interactive menu)
dotnet test                    # all the tests
```

### Command line

```bash
tws list --edition vanilla
tws send My_World --name Alice
tws receive 192.168.1.20 --name Bob
tws disabled
tws restore My_World
tws archives
```

### Testing a transfer on one computer

Two instances can pretend to be two computers with their own folders:

```bash
# terminal 1, "Alice"
TWS_TERRARIA_DIR=/tmp/alice/Terraria TWS_DATA_DIR=/tmp/alice/data dotnet run --project UI
# terminal 2, "Bob"
TWS_TERRARIA_DIR=/tmp/bob/Terraria TWS_DATA_DIR=/tmp/bob/data dotnet run --project UI
```

Bob then receives from `127.0.0.1`. `TWS_TERRARIA_DIR` also helps if your Terraria save folder is somewhere unusual.

### Releasing

Pushing a tag like `v0.1.0` builds the app for Windows, Linux and macOS and creates a **draft** GitHub release with the files attached (`.github/workflows/release.yml`).

---

## Project Structure
```text
TerrariaWorldSwitcher/
├── Core/                        # Business logic (class library)
│   ├── WorldScanner.cs          # Detects worlds (vanilla / tModLoader)
│   ├── WorldFiles.cs            # Which files belong to a world
│   ├── WorldHeaderReader.cs     # Reads the in-game name from a .wld
│   ├── WorldZipper.cs           # Creates archives
│   ├── WorldArchiver.cs         # Manages saved versions
│   ├── WorldDisabler.cs         # Moves worlds out of the game's folder
│   ├── WorldInstaller.cs        # Validates and installs a world zip
│   ├── WorldRestorer.cs         # Restores archived/disabled worlds
│   ├── WorldHistoryStore.cs     # Hosting rotation of each world
│   ├── SettingsStore.cs         # Player name, edition, friends
│   │
│   ├── WorldTransfer/           # Network & transfer
│   │   ├── TransferProtocol.cs  # Handshake, framing, timeouts
│   │   ├── TransferMessages.cs  # Hello / Offer / Receipt
│   │   ├── WorldSender.cs       # TCP server for sending
│   │   └── WorldReceiver.cs     # TCP client for receiving
│   │
│   ├── Models/                  # WorldInfo, GameEdition, WorldHistory, UserSettings
│   └── Utils/                   # AppPaths, AppState, NetworkInfo, GameProcess
│
├── Cli/                         # Command line app (tws)
│
├── UI/                          # Avalonia desktop app
│   ├── Assets/                  # Logos, icon
│   ├── Views/                   # Page components
│   └── Models/                  # UI-specific display data
│
└── Tests/                       # Storage, transfer (two simulated machines) and headless UI tests
```

---

## Technical Details

- **Framework:** .NET 10
- **UI:** Avalonia 11.3 (cross-platform native UI)
- **Transfer:** Raw TCP sockets, SHA-256 verified, confirmed by the receiver before the sender lets go
- **Compression:** Built-in .NET `ZipFile`
- **Storage:** Local file system (no database)

### Protocol

```text
receiver -> sender    "TWS1" + Hello    who I am
sender -> receiver    Offer             world, size, checksum, hosting history
sender -> receiver    the zip
receiver -> sender    Receipt           checksum matched and the world is installed
```

---

## Planned Features

- [ ] Steam integration for friend discovery and other utils
- [x] World history viewer with restore from any version
- [ ] QR code for easy IP sharing
- [x] Auto-detect local network IPs
- [ ] Port forwarding helper for internet transfers
- [x] Vanilla Terraria support
- [x] User name and hosting rotation
- [ ] Single invite code instead of an IP address
- [ ] Encrypted transfer with a pairing code
- [ ] Tell apart two worlds with the same file name
- [ ] Custom save folders and tModLoader preview/dev folders

### Possible avenues for transfers over the internet

Today a transfer between two different networks needs the sender to forward a port on their router, or both players on the same VPN. Most people who play with "Play via Steam" never touched their router, so this is the main thing left to make simpler. Ideas, from least to most work:

- **UPnP (automatic port forwarding).** Most home routers let a program ask them to open a port by itself, and close it again afterwards. The app would do that when you click "Start Transfer" and show your public address, so nobody has to open the router's settings. It works on many home routers but not all (some have it turned off, and it does not work behind a provider-level NAT, common on mobile and some fiber connections). This is the "port forwarding helper" above.
- **Either side can be the one that listens.** Right now the sender always waits and the receiver always connects. If the app allowed the opposite, a transfer would work as soon as **one** of the two players can be reached, whichever it is.
- **Steam networking.** Steam can relay a connection between two friends without any open port, the same way "Play via Steam" does, and it knows your friends list. It is the most complete answer and goes with the Steam integration above, but it is also the biggest piece of work.

---

## Disclaimer

This project is a fan tool for Terraria/tModLoader.  
Not affiliated with Re-Logic or tModLoader team.

World files remain your property. Transfer at your own risk.

---

## License

**Custom Open Source License with Commercial Restriction**

Copyright © 2025-2026 jolojo500

### ✅ What you CAN do (Free & Open):
- Use the software personally
- Modify and fork the code
- Share your modifications (must remain open source)
- Use for education, research, or non-profit purposes

### ❌ What you CANNOT do:
- **Use commercially without permission** (selling, paid services, monetization)
- Remove attribution or license terms
- Close-source your modifications

### 📝 Requirements:
**ALL forks and derivatives MUST:**
1. Credit **jolojo500** as the original author
2. Link to: [github.com/jolojo500/TerrariaWorldSwitcher](https://github.com/jolojo500/TerrariaWorldSwitcher)
3. Keep this license intact
4. Share modifications publicly

### Commercial Use (Contact Required)
Want to use this in a:
- 💰 Paid product or service?
- 💰 Monetized platform (ads, subscriptions)?
- 💰 For-profit company?

**Contact me first**

**You need permission.** Contact me via:
- **GitHub Issues:** [Open a discussion](https://github.com/jolojo500/TerrariaWorldSwitcher/issues)
- **Discord:** jolojo500

I'm reasonable and open to collaboration — just don't use my work to make money without talking to me first. 🤝

**This license covers ALL code from 2025 onwards.**

---

**Bottom line:** Free for everyone except people trying to profit from my work without contributing back.
