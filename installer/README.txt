EASY HKMP - Hollow Knight multiplayer over Steam, no VPN needed

INSTALL ON WINDOWS
1. Right-click the zip and choose "Extract All".
2. In the extracted folder, double-click Install.
   If Windows shows a blue warning, click "More info", then "Run anyway".
3. Follow the window. It backs up your saves and installs everything.
   You don't need Lumafly.
If it can't find the game, it asks for the folder. In Steam, right-click Hollow Knight and choose
Manage > Browse local files to see where it is.

INSTALL ON STEAM DECK AND LINUX
1. On a Steam Deck, hold the power button and choose "Switch to Desktop".
2. Download EasyHKMP-shade-Installer.sh from GitHub Releases and run:
   chmod +x EasyHKMP-shade-Installer.sh && ./EasyHKMP-shade-Installer.sh
   (Or extract EasyHKMP-shade.zip, open a terminal in that folder and run: bash install-linux.sh)
3. When it's done, start the game. You don't need a password or launch options.
Run it again if you change the Compatibility setting of the game in Steam.
People on Windows, Linux and Steam Deck can play together.

INSTALL ON MAC (NEW)
This part is new. The installer is tested on a Mac, but the game with the mod is not yet.
1. Download EasyHKMP-shade-Installer.command from GitHub Releases and run (right-click > Open,
   or run in Terminal: bash EasyHKMP-shade-Installer.command).
   (Or extract EasyHKMP-shade.zip, open Terminal in that folder and run: bash install-mac.sh)
2. If macOS refuses to change Hollow Knight, allow Terminal under
   System Settings > Privacy & Security > App Management, reopen Terminal and run it again.
3. When it's done, start Hollow Knight from Steam. You don't need sudo or launch options.

GAME FROM THE MICROSOFT STORE OR XBOX APP (PC)
Install it like on Windows above. This version has no Steam, so you use a code:
Host: Multiplayer (or Start Multiplayer) > Host a game > Anyone with my code. Pause, copy the join
      code and send it. If Windows asks about the firewall, press Allow.
      Friends with the Steam version choose "People without Steam too" to host.
Join: Multiplayer (or Start Multiplayer) > Join with a code.
If your router doesn't let friends in, let one of them host. Your IP address is
in the code, so only give it to friends.

To update later, use the Update button under Multiplayer when it appears.

Everyone who plays together needs this same version of the mod, and the same
version of Hollow Knight. After switching to another version of the game, or if
Steam updates it and the mod is gone, install it again.
If you use Lumafly: the installer tells Lumafly that your HKMP is a custom version, so "Update all"
and installing HKMP add-ons leave it alone (the game does the same when Lumafly is closed). In
Lumafly, don't click Update, Reset or Reinstall on HKMP itself: that puts the regular HKMP back.
Other copies of HKMP in the Mods folder are moved to Mods/Disabled, because with two copies
neither of them starts.

PLAY
Host: Multiplayer (or Start Multiplayer on Shade-only builds) > Host a game >
      HybridCoop with Steam friends, pick a co-op save profile, wait for your partner
      to pick a profile, then choose Start co-op.
      Pause to see the join code, invite friends, kick someone or allow them
      to change settings.
Join: Multiplayer > Join a Steam friend, or Join with a code, then pick a co-op save profile.
Emotes: hold G, point at one and let go. Controller: hold the left stick in and
        point with the right stick.
Controller: works in all menus. In the pause menu, press right to get to the list
        of players. You can choose a button for the chat in Your Settings.
Skins:  choose one when you enter a world with friends. Friends see it too.
Options > Mods > HKMP > Your Settings changes or turns off all of this.

GET AN OLD SAVE BACK
Close the game first. The mod keeps up to 10 copies of each save slot from before you played it, and the installer
makes a copy too.
1. Open the folder with your saves.
   Windows: press Win+R, paste %USERPROFILE%\AppData\LocalLow\Team Cherry\Hollow Knight and press Enter.
   Linux version of the game: ~/.config/unity3d/Team Cherry/Hollow Knight
   Steam Deck and Linux with Proton: ~/.local/share/Steam/steamapps/compatdata/367520/pfx/drive_c/users/steamuser/AppData/LocalLow/Team Cherry/Hollow Knight
   (if the game is on an SD card, steamapps is on that card)
   Mac: ~/Library/Application Support/unity.Team Cherry.Hollow Knight
2. For solo saves: open "EasyHKMP Backups", then your slot, then the date you want, and copy the
   files into the "Hollow Knight" folder from step 1.
   For dedicated HybridCoop co-op slots: open "HybridCoop/EasyHKMP Backups" (NOT the root folder),
   pick your slot and date, and copy all files (userN.dat, userN.modded.json, hybrid_coop_slotN.json)
   into "Hollow Knight/HybridCoop" so you never overwrite a solo save slot of the same number.
The copies of the installer are in Documents, in the folders called "Hollow Knight Backup".
These steps are for the Steam version. The game from the Microsoft Store keeps its saves somewhere else, so they don't
work there. Keep the copies and ask on github.com/ThunderConch/EasyHKMP/issues, and don't delete the save slot.

REMOVE / RESTORE VANILLA
Run the 1-Click installer (EasyHKMP-shade-Installer.exe / .command / .sh) and choose option [2] Uninstall & Restore Vanilla
(or pass --uninstall from the terminal). It verifies SHA-256 hashes against Managed/EasyHKMP-install-manifest.tsv,
restores the backed-up vanilla Assembly-CSharp.dll from Managed/EasyHKMP-backups/, removes only EasyHKMP-owned files
in Managed/Mods/HKMP, and cleans Lumafly's custom entry without touching your save files, backup folders, user configs
(such as whitelist.json), or third-party mods/backups.
To disable the mod manually without losing user settings (whitelist.json, Skins/, auth files), delete or move only
HKMP.dll and BouncyCastle.Cryptography.dll inside Managed/Mods/HKMP rather than deleting the entire folder.
With Lumafly, click Update on HKMP there instead to go back to the regular HKMP.

More help, source code and licences: https://github.com/ThunderConch/EasyHKMP
This is a modified version of HKMP by Extremelyd1 and contributors (LGPL-2.1), not an official release.
