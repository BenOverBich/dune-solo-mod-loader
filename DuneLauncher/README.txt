Dune Solo Mod Loader 1.0.0
==========================

Runs Dune: Awakening solo with UE4SS Lua mods, and takes them out again when the game closes. The game is
never left with a loader in it, so a normal Steam launch (with BattlEye) is untouched.

Install
-------
1. Unzip this folder anywhere. Keep the files together: DuneSoloModLoader.exe, the ue4ss folder and the Mods folder.
2. Close Dune: Awakening.
3. Start DuneSoloModLoader.exe. It finds the game in your Steam libraries; if not, press Browse and pick the
   folder that holds DuneSandbox.exe.
4. Tick the mods you want to run and press Launch.

The loader copies UE4SS 4.0.0 and the ticked mods into the game, starts it solo without BattlEye, and removes
everything again when the game has been closed for 20 seconds. Do not start the game from Steam while the
loader is running a session.

Add mods
--------
Each mod is one folder in Mods, with the script at Scripts\main.lua:

  Mods\MyMod\Scripts\main.lua

Press Refresh in the loader (or restart it) and the mod shows up in the list. A mod that is blocked shows the
reason in the Status column, for example a missing requirement or a conflict with another mod.
Mods you have never ticked before start out ticked; untick what you do not want.

Optional menu buttons: a mod can ship a menu.json next to Scripts. While the game runs, the loader shows
its buttons and sends the commands to the mod. See the ChoamTank mod for an example.

Mods made for the WPS Dune Launcher
-----------------------------------
Mods that use the WPS folder shape plus a mod.json are read as they are.
What works:
  Lua mods (type "lua"), including requires, loadBefore, loadAfter and conflicts. The ids wps-launcher
  and ue4ss in requires are treated as provided.
What does not work:
  Mods of type native, pak or hybrid. They need the native framework or pak loading of the WPS launcher.
  The loader lists them as blocked and does not run them.
  Mods that read settings or files from the WPS launcher itself.

Log doctor
----------
While the game runs the window shows which mod logs a Lua error (mod, file and line), and which ticked mod
never started. After the game closes the log of the run is saved in the logs folder as UE4SS-<date>-<time>.log.

Save backups and restore
------------------------
Before every launch the loader copies your solo save (game.db) into saves\<account>\game-<date>-<time>.db and
keeps the newest 5. If the copy fails, the game is not launched.
To go back to a backup: close the game, press Restore a save and pick a backup. Your current save is first
kept as before-restore-<date>-<time>.db in the same folder.

If the game or the loader crashed
---------------------------------
Press Clean up in the window, or run from a command prompt:

  DuneSoloModLoader.exe --clean

This removes UE4SS and the mods from the game folder. Other command line options:

  --list           print the mods found, their status and the load order, then exit
  --dry            install, check and uninstall without starting the game
  --game "<dir>"   use this game folder (the one holding DuneSandbox.exe)

If another loader (WPS?) left its own dwmapi.dll in the game folder, this loader refuses to start. Remove
that file, or run that loader's uninstall, and try again.

UE4SS is by the UE4SS team, see ue4ss\LICENSE.
