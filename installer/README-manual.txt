EASY HKMP, MANUAL INSTALL

This is for when the installer doesn't work for you, or if you'd rather copy the files yourself.
Everybody else: the 1-Click installer (EasyHKMP-shade-Installer.exe / .command / .sh) or EasyHKMP.zip is easier, it does all of this for you.
https://github.com/ThunderConch/EasyHKMP

BEFORE YOU START
Close the game, copy your saves somewhere safe, AND make a separate backup copy of your original vanilla
Managed/Assembly-CSharp.dll (for example, copy it to your Desktop or Documents). Manual installation does NOT create
the automatic install manifest (EasyHKMP-install-manifest.tsv) used by the 1-Click uninstaller.
This is where your saves are:
  Windows: %USERPROFILE%\AppData\LocalLow\Team Cherry\Hollow Knight
           (press Win+R, paste that and press Enter)
  Linux:   ~/.config/unity3d/Team Cherry/Hollow Knight
  Steam Deck and Linux with Proton:
           ~/.local/share/Steam/steamapps/compatdata/367520/pfx/drive_c/users/steamuser/AppData/LocalLow/Team Cherry/Hollow Knight
  Mac:     ~/Library/Application Support/unity.Team Cherry.Hollow Knight

1. FIND THE MANAGED FOLDER
In Steam, right-click Hollow Knight and choose Manage > Browse local files. From there, open:
  Windows, Linux and Steam Deck: hollow_knight_Data, then Managed
  Mac: right-click hollow_knight.app > Show Package Contents, then Contents/Resources/Data/Managed
Leave that folder open, everything goes in there.

2. CHECK YOUR VERSION OF THE GAME
The main menu shows it in a corner. If Steam keeps your game up to date ('None' beta), it's 1.5.12620. This package supports
1.5.12620 (and 1.5.78.11833 only if its folder is included in this archive). If you have another version, switch to 'None'
(1.5.12620) in Steam: right-click Hollow Knight > Properties > Game Versions & Betas.

3. GET THE MODDING API
The mod needs it. I didn't put it in here, so please get it from its own page:
  for 1.5.12620:    https://github.com/hk-modding/api/releases/tag/1.5.12620-78
  for 1.5.78.11833: https://github.com/hk-modding/api/releases/tag/1.5.78.11833-77
Download the zip with windows, linux or macos in its name. On a Steam Deck or Linux, take windows if the game runs through
Proton (then there is a hollow_knight.exe in the game folder).
Extract it and copy all the files into the Managed folder. Say yes when it asks to replace files.

4. COPY THE MOD
In this download, open the folder with your version of the game, then Mods. Copy the HKMP folder from there into the
Mods folder in Managed. No Mods folder there yet? Then make one.
It should look like this: Managed/Mods/HKMP/HKMP.dll
If you have the regular HKMP in another folder in Mods, take that one out. With two of them, neither starts.

5. START THE GAME
It worked if the main menu says "Modding API" in the top left, with HKMP in the list below it, and there is a
Multiplayer (or Start Multiplayer on Shade-only builds) button. Only the Modding API and no HKMP? Then look at step 4 again. Nothing at all? Step 3.

UPDATES
You don't have to do this again for a new version of the mod. Press Update under Multiplayer when it shows up.
Only when Steam updates the game itself, the Modding API is gone. Then do steps 2 to 4 again.

REMOVE IT
Because manual installation does not write Managed/EasyHKMP-install-manifest.tsv or Managed/EasyHKMP-backups/, the
1-Click installer's automatic vanilla restore will intentionally leave manually copied files untouched.
To remove a manual install cleanly without losing user configs (whitelist.json, Skins/, auth files):
1. Delete only the mod files you manually copied into Managed/Mods/HKMP (HKMP.dll, BouncyCastle.Cryptography.dll,
   and README/LICENSE files) — keep whitelist.json and any personal folders intact.
2. To remove the Modding API as well, restore your backed-up vanilla Assembly-CSharp.dll or right-click Hollow Knight
   in Steam > Properties > Installed Files > Verify integrity of game files. (If you use other mods, leave the Modding
   API installed.)

If you get stuck, tell me where: https://github.com/ThunderConch/EasyHKMP/issues
This is a modified version of HKMP by Extremelyd1 and contributors (LGPL-2.1), not an official release. The licences are in
the HKMP folder.
