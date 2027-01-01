# About HKMP

This is the text of the original [HKMP](https://github.com/Extremelyd1/HKMP) README, with the parts about skins updated. Its parts about
connecting and port forwarding do not apply to Easy HKMP, see [its own page](../README.md).

## Usage
The main interface of the mod can be found in the pause menu in-game.
There is an option to host a game on the entered port and an option to join a game at the entered address and entered port.
Playing multiplayer with people on your LAN is straightforward, but playing over the internet requires some extra work.
Namely, the port of the hosted game should be forwarded in your router to point to the device you are hosting on.
Alternatively, you could use software to facilitate extending your LAN, such as [Hamachi](https://vpn.net).

The interface can also be hidden by pressing a key-bind (`right ALT` by default). This key-bind can be changed in the config for the mod, which can be found at the following locations depending on OS:

- **Windows**: `%appdata%\..\LocalLow\Team Cherry\Hollow Knight\HkmpMod.GlobalSettings.json`
- **Mac**: `~/Library/Application Support/unity.Team Cherry.Hollow Knight/HkmpMod.GlobalSettings.json`
- **Linux**: `~/.config/unity3d/Team Cherry/Hollow Knight/HkmpMod.GlobalSettings.json`

The key-binds are stored in keycode form, please consult [this list](https://gist.github.com/Extremelyd1/4bcd495e21453ed9e1dffa27f6ba5f69) for all possible keycode options.

In addition to the pause menu UI, there is a chat window that allows users to enter commands.
The chat input can be opened with a key-bind (`T` by default), which feature the following commands:
- `connect <address> <port> <username>`: Connect to a server at the given address and port with the given username.
- `host <start|stop> [port]`: Start a server on the given port or stop an existing server.
- `list`: List the names of the currently connected players.
- `set <setting name> [value]`: Read or write a setting with the given name and given value. For a list of possible
  settings, see the section below.
- `announce <message>`: Broadcast a chat message to all connected players.
- `kick <auth key|username|ip address>`: Kick the player with the given authentication key, username or IP address.
- `ban <auth key|username>`: Ban the player with the given authentication key or username. If given a username, will only
  issue the ban if a user with the given username is currently connected to the server.
- `unban <auth key>`: Unban the player with the given authentication key.
- `banip <auth key|username|ip address>`: Ban the IP of the player with the given authentication key, username or IP address.
  If given an auth key or a username, will only issue the ban if a user with the given auth key or username is currently
  connected to the server.
- `unbanip <ip address>`: Unban the IP of the player with the given IP address.

### Authentication/authorization
Each user will locally generate an auth key for authentication and authorization.
This key can be used to whitelist and authorize specific users to allow them to join
the server or execute commands that require higher permission.

- `whitelist [args]`: Manage the whitelist with following options:
  - `whitelist <on|off>`: Enable/disable the whitelist.
  - `whitelist <add|remove> [name|auth key]`: Add/remove the given username or auth key to/from 
  the whitelist. If given a username that does not correspond with an online player, the username will be
  added to the 'pre-list'. Then if a new player with a username on this list will login, they are automatically
  whitelisted.
  - `whitelist <clear> [prelist]`: Clear the whitelist (or the pre-list if `prelist` was given as argument).
- `auth [name|auth key]`: Authorize the online player with the given username or auth key.
- `deauth [name|auth key]`: De-authorize the online player with the given username or auth key.

### Standalone server
It is possible to run a standalone server on Windows, Linux and Mac built from this same **ThunderConch/EasyHKMP** repository (upstream Extremelyd1/HKMP servers use a different mod version and will reject EasyHKMP clients).
Build `HKMPServer` from source using the instructions below, and deploy the **entire output folder** (`HKMPServer.exe` together with `HKMP.dll`, `Newtonsoft.Json.dll`, and `BouncyCastle.Cryptography.dll`).
For Linux and Mac, the server can be run with [Mono](https://www.mono-project.com) installed using `mono HKMPServer.exe <port>`.
Currently, the only command-line argument is the port that the server should be hosted on.

The server will read/create a settings file called `serversettings.json`, which can be changed to alter the default startup settings of the server.
Alternatively, settings can be changed by running the settings command on the command line.
In addition to the commands described above, the standalone server also has the following commands:
- `exit`: Will gracefully exit the server and disconnect its users.

### Settings
There are a lot of configurable settings that can change how the mod functions.
The client settings are available in the pause menu UI of the mod, while the sever
settings can be changed with the settings command.

#### Client settings
The client settings contain the following entries:
- **Team Selection**: Allows the player to change their current team.
  This setting can only be changed when it is enabled server-side.
- **Skins**: Opens a page for choosing and adding skins, see [Skins](#skins).
  In a multiplayer game, this only has effect if skins are enabled on the server.
- **Display ping**: Whether a ping display is enabled in the top-left side of the in-game screen.
  This will display the current RTT (round trip time) of the client-server connection.

#### Server settings
This section contains the settings for the server. These values can be read and modified by the `set` command described above.
All names for the settings are case insensitive, but are written in case for clarity.
- `IsPvpEnabled`: whether player vs. player damage is enabled.
  - Aliases: `pvp`
- `IsBodyDamageEnabled`: whether contact damage is enabled, namely when player models touch, both of them will be damaged.
  This only has effect if PvP is also enabled.
  - Aliases: `bodydamage`
- `AlwaysShowMapIcons`: whether player's map locations are always shared on the in-game map.
  - Aliases: `globalmapicons`
- `OnlyBroadcastMapIconWithWaywardCompass`: whether a player's map location is only shared when they have the Wayward Compass charm equipped.
  Note that if map locations are always shared, this setting has no effect.
  - Aliases: `compassicon`, `compassicons`, `waywardicon`, `waywardicons`
- `DisplayNames`: Whether overhead names should be displayed.
  - Aliases: `names`
- `TeamsEnabled`: Whether player teams are enabled.
  Players on the same team cannot damage each other.
  Teams can be selected from the client settings menu.
  - Aliases: `teams`
- `AllowSkins`: Whether player skins are allowed.
  If disabled, players will not be able to use a skin on the server, nor will it be transmitted to other players.
  - Aliases: `skins`
- `AllowParries`: Whether Nail slashes and Nail Arts can be parried. Only applicable when `IsPvpEnabled` is true.
  - Aliases: `parries`

The rest of the settings contain entries for damage values of most PvP enabled spells and abilities.
Setting them to a value of `0` will completely disable the damage.
Following is a list of the setting names for these along with their aliases in the parentheses:
- `NailDamage` (`naildmg`)
- `GrubberflyElegyDamage` (`elegydmg`)
- `VengefulSpiritDamage` (`vsdmg`, `fireballdamage`, `fireballdmg`)
- `ShadeSoulDamage` (`shadesouldmg`)
- `DesolateDiveDamage` (`desolatedivedmg`, `ddivedmg`)
- `DescendingDarkDamage` (`descendingdarkdmg`, `ddarkdmg`)
- `HowlingWraithDamage` (`howlingwraithsdamage`, `howlingwraithsdmg`, `wraithsdmg`)
- `AbyssShriekDamage` (`abyssshriekdmg`, `shriekdmg`)
- `GreatSlashDamage` (`greatslashdmg`)
- `DashSlashDamage` (`dashslashdmg`)
- `CycloneSlashDamage` (`cycloneslashdmg`, `cyclonedmg`)
- `SporeShroomDamage` (`sporeshroomdmg`)
- `SporeDungShroomDamage` (`sporedungshroomdmg`, `dungshroomdmg`)
- `ThornOfAgonyDamage` (`thornsofagonydamage`, `thornsofagonydmg`, `thornsdamage`, `thornsdmg`)
- `SharpShadowDamage` (`sharpshadowdmg`)

### Skins
Skins can be installed by dropping a folder into the skins directory (`<steam>/Hollow Knight/hollow_knight_Data/Managed/Mods/HKMP/Skins`).
If this directory structure is not present yet, it should be generated once you have launched the game at least once with HKMP installed.
This folder can be named anything, but the files should be texture sheets that Hollow Knight also normally uses.
The folder needs at least a `Knight.png`, and can also have a `Sprint.png`, and a `DreamArrival.png` for the moment in which you arrive in a dream or a pantheon. Only you see that one. It can also have a `VS.png`, a `Wraiths.png` and a `VoidSpells.png` for the spells and the healing, which your friends see too. Skins that are one folder deeper are found too.
You can also drop a zip file with a skin in there, it is unpacked when the game starts or when you press `Reload Skins`.

The menu of the mod has a page for this under `Your Settings`, `Skins`. It opens the folder, reads it again after you added skins, and lets you choose a skin by name.
The choice is used in every game from then on.

Skins also work when you play alone: open the skin picker from the pause menu, or choose a skin on that page.
The skin picker opens by itself when you enter a multiplayer world. It shows twelve built-in characters, six cloak colors and your own skins, and has four slots for presets.
It can be turned off in the picker itself or on the same page, which can also open it later. It doesn't open near enemies or in a pantheon.

Other players see your skin even if they don't have it: they receive it through the host while you play, which can take a few minutes for large skins.
Until then, they see the default knight. Received skins are kept in the `SkinCache` folder next to the `Skins` folder, which holds at most 400 MB.
Skins can be up to 64 MB and 4096 x 4096 pixels to be sent. Larger ones are only seen by players who have the same skin in their own `Skins` folder. The host can turn all of this off with the rule for skins.

Each skin folder also gets an `id.txt` file with the ID of the skin on your computer, which add-ons use.

## Contributing
There are a few ways you can contribute to this project, which are all outlined below.
Please also read and adhere to the [contributing guide](https://github.com/Extremelyd1/HKMP/blob/master/CONTRIBUTING.md).

### Github issues
If you have any suggestions or bug reports, please leave them at the [issues page of Easy HKMP](https://github.com/ThunderConch/EasyHKMP/issues), not with the HKMP team.
Make sure to label the issues correctly and provide a proper explanation.
Suggestions or feature requests can be labeled with "Enhancement", bug reports with "Bug", etc.

## Build instructions
### Client mod
The HKMP mod can also be built from scratch.
Point `-p:References=<path-to-managed-folder>` directly at the **entire Hollow Knight `Managed` folder** (with Modding API `v78` installed) rather than copying individual DLLs.

For reference, `HKMP/HKMP.csproj` directly references the following assemblies from that `Managed` folder:
- **Modding API**:
  - `Assembly-CSharp.dll` *(modified by the Modding API)*
  - `MMHOOK_Assembly-CSharp.dll`
  - `MMHOOK_PlayMaker.dll`
  - `MonoMod.RuntimeDetour.dll`
  - `MonoMod.Utils.dll`
  - `Mono.Cecil.dll`
  - `MMHOOK_TeamCherry.TK2D.dll` *(Hollow Knight `1.5.12620` only)*
- **Hollow Knight / Unity**:
  - `Assembly-CSharp-firstpass.dll`
  - `Newtonsoft.Json.dll`
  - `PlayMaker.dll`
  - `UnityEngine.dll`
  - `UnityEngine.AnimationModule.dll`
  - `UnityEngine.AudioModule.dll`
  - `UnityEngine.CoreModule.dll`
  - `UnityEngine.IMGUIModule.dll`
  - `UnityEngine.InputLegacyModule.dll`
  - `UnityEngine.JSONSerializeModule.dll`
  - `UnityEngine.ParticleSystemModule.dll`
  - `UnityEngine.Physics2DModule.dll`
  - `UnityEngine.TextRenderingModule.dll`
  - `UnityEngine.UI.dll`
  - `UnityEngine.UIModule.dll`
  - `UnityEngine.UnityWebRequestModule.dll`
  - `TeamCherry.TK2D.dll`, `TeamCherry.Localization.dll`, `TeamCherry.SharedUtils.dll`, `com.rlabrecque.steamworks.net.dll` *(Hollow Knight `1.5.12620` only; plus transitive assemblies already present in `Managed` such as `netstandard.dll` and `Unity.TextMeshPro.dll`)*

The `Managed` folder can be found in the following directory based on your operating system (and might vary depending on installation):
- **Windows**: `C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight\hollow_knight_Data\Managed`.
- **Mac**: `~/Library/Application Support/Steam/steamapps/common/Hollow Knight/hollow_knight.app/`, then click "open package contents" and `content -> resources -> data -> managed`
- **Linux**: `~/.local/share/Steam/steamapps/common/Hollow Knight/hollow_knight_Data/Managed`

With the complete `Managed` directory ready, you can either pass `-p:References=<path-to-managed-folder>` directly to `dotnet build` (recommended with .NET 9 SDK),
or copy `HKMP/LocalBuildProperties_example.props` to `HKMP/LocalBuildProperties.props` and set `References` to that full `Managed` path:

```bash
dotnet build HKMP/HKMP.csproj -c Release -p:References=/path/to/Managed
```

NuGet packages (including `BouncyCastle.Cryptography`) are restored automatically during `dotnet restore` / `dotnet build`.

### Standalone server
The standalone server can also be built from scratch using the same `References` directory (which provides `Newtonsoft.Json.dll` and the game assemblies needed to compile `HKMP.dll` first):

```bash
dotnet build HKMP/HKMP.csproj -c Release -p:References=/path/to/Managed
dotnet build HKMPServer/HKMPServer.csproj -c Release -p:References=/path/to/Managed
```

Make sure to build `HKMP/HKMP.csproj` first (passing `-p:References=/path/to/Managed` to both commands). `HKMPServer.csproj` references `HKMP.dll` and `Newtonsoft.Json.dll` as output-directory dependencies (they are NOT embedded into a single-file `HKMPServer.exe`), so deploy the entire `HKMPServer/bin/Release/net472/` folder together.

### Building the first installer package

Run this from the repository root with the .NET 9 SDK and Python 3.9 or newer.
Replace the quoted path with the complete Hollow Knight 1.5.12620 Managed directory
containing Modding API v78. An empty checkout does not require a prior client build.

```bash
python3 installer/package.py "/path/to/Managed"
```

The packager writes `installer/EasyHKMP.zip` for local verification.
For an integrated release, use the original name `EasyHKMP.zip`.
The separate Shade build has a different protocol and uses `EasyHKMP-shade.zip`
when published. Do not relabel an integrated package as a Shade release.

### Optional release check in GitHub Actions

Push and pull request checks run on GitHub-hosted Linux runners with mock game files.
The `.NET CI` manual input `verify_release_packages` defaults to off. Enabling it also checks
the real ZIP from a first build, then builds the standalone server. It does not publish a release.

1. Set the repository Actions variable `HK_REFS_DIR` to an absolute path on a dedicated Linux
   runner. Mount a read-only copy of the complete 1.5.12620 Managed folder with API v78 there,
   outside the checkout. Keep these assemblies off GitHub.
2. Use a disposable runner labeled `self-hosted`, `linux`, `easyhkmp-release`. Restrict its runner
   group to this trusted workflow and protected branches. Require review of the
   `easyhkmp-release` environment and restrict deployment to those branches. Keep the runner
   offline for untrusted changes. Provision Bash, Python 3.9+, Perl, unzip, GNU coreutils and
   the dependencies of the .NET 9 SDK. The runner needs no game installation or user saves.
3. Dispatch the workflow on a reviewed, protected branch with the checkbox enabled. A hosted job
   checks the branch and variable before requesting the dedicated runner. The packaging job checks
   the references, builds the client via `installer/package.py`, installs the ZIP's two DLLs in
   temporary Linux and macOS directory layouts, verifies their bytes and checks vanilla restoration.
   These tests use the offline API fixture. Native launches and in-game checks remain manual.

To repeat only the ZIP check after packaging, run this from the checkout that produced the files.

```bash
EASYHKMP_TEST_PACKAGE="$PWD/installer/EasyHKMP.zip" bash tests/test_unix_installers.sh
```

## Patreon
If you like this project and are interested in its development, consider becoming a supporter on
[Patreon](https://www.patreon.com/Extremelyd1). You will get access to development posts, sneak peeks
and early access to new features. Additionally, you'll receive a role in the Discord server with access
to exclusive channels.

## Copyright and license
HKMP is a game modification for Hollow Knight that adds multiplayer.  
Copyright (C) 2023  Extremelyd1

    This library is free software; you can redistribute it and/or
    modify it under the terms of the GNU Lesser General Public
    License as published by the Free Software Foundation; either
    version 2.1 of the License, or (at your option) any later version.

    This library is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
    Lesser General Public License for more details.

    You should have received a copy of the GNU Lesser General Public
    License along with this library; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301
    USA
