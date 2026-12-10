# The Terraria 1.4.6.2 test server

TShock has no release for Terraria 1.4.6 yet, so the plugin is tested on a TShock built from the two open 1.4.6 pull requests. This folder holds what's needed to rebuild that server; the server itself lives outside the repo, in `C:\projects\tshock-server\` (next to this repo). See `TShock Port Plan.md` (Progress) for why it's set up this way.

- `tshock-146-x86.patch`: the changes on top of the pull requests. It moves OTAPI to 3.3.18 (Terraria 1.4.6.2, matching Steam's client), and lets a 32-bit TShock load Re-Logic's 32-bit `GNS_Wrapper.dll`, which 1.4.6 networking (and every console player) needs.
- `start-146.ps1`: starts the server. Copy it to `tshock-server\`.

## Rebuilding it

1. **TShock from the pull requests.** In `tshock-server\src`:
   ```powershell
   git clone https://github.com/Pryaxis/TShock.git; cd TShock
   git fetch origin pull/3331/head:pr-3331; git checkout f1bfe699e4ef5c6bca83c12542f299342bc29191
   git submodule update --init
   git -C TerrariaServerAPI fetch origin pull/286/head:pr-286; git -C TerrariaServerAPI checkout bd5ac83440b7ed33ad8ee841aa11b4107140481d
   git apply <this folder>\tshock-146-x86.patch
   ```
   The commits are the ones tested (Dec 9, 2026); the pull requests may have moved on since.
2. **Re-Logic's DLLs.** From the official Terraria 1.4.6.2 dedicated server download (terraria.org), copy `GNS_Wrapper.dll` and `steamnetworkingsockets.dll` into `prebuilts\native\win-x86\`, and `OpenNAT.dll` into `prebuilts\`. Leave `prebuilts\native\win-x64\` empty, so a 32-bit process never finds a 64-bit DLL. Git ignores these files.
3. **Build:** `dotnet build TShockLauncher -c Release`, then copy `TShockLauncher\bin\Release\net9.0\` to `tshock-server\server-146\`.
4. **32-bit .NET 9,** installed privately so nothing else on the PC changes:
   ```powershell
   Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
   .\dotnet-install.ps1 -Runtime dotnet -Version 9.0.23 -Architecture x86 -InstallDir C:\projects\tshock-server\dotnet-x86
   ```
5. **A world:** copy one to `tshock-server\worlds\testworld-146.wld`. Use a copy: a world opened in 1.4.6 can't go back to 1.4.5.
6. **The plugin:** from this repo, `dotnet build plugin-tshock -p:TShockPath=..\..\tshock-server\server-146`, and copy `TerrariaBuilder.TShock.dll` into `server-146\ServerPlugins\`.

## Running it

```powershell
.\start-146.ps1
```
That's for this PC only. Add `-Lan` to open it to your wifi, for consoles and other PCs; they join at this PC's wifi address, port 7777, with Crossplay turned on. The first time, Windows asks to let `dotnet-x86\dotnet.exe` through the firewall. Type `exit` in the server window to save and stop.

The script sets `TERRARIA_BUILDER_TEST=1`, which turns on the plugin's test-only listener commands. Leave it out of a server friends play on.
