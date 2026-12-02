# Phalanx Launcher

A window for starting the game with Phalanx's `victory.exe`, keeping that exe up to date, and
looking after the game's VIper mods. Written from scratch for Phalanx; it shares no code with
any other launcher.

![The Play tab](docs/play-tab.png)

| | |
|---|---|
| The program | `dist\phalanx-launcher.exe` (one file; double-click it) |
| Its source | `src\PhalanxLauncher\` (C#, Windows Forms, .NET 10) |
| The logo | `assets\phalanx-wordmark.svg`, `assets\phalanx-mark.svg`, and `assets\phalanx.ico` made from the mark |
| Its settings | `%LOCALAPPDATA%\Phalanx\launcher-settings.json` |
| Licence | GPL-3.0-or-later, as Phalanx itself (`LICENSE`) |

## Building it

```powershell
.\build.ps1
```

Needs the .NET 10 SDK and nothing else: no package is downloaded. The script refuses to build
while the game runs, makes the icon from the drawing, and writes `dist\phalanx-launcher.exe`.
That exe needs the .NET 10 desktop runtime, which comes with the SDK. `.\build.ps1 -SelfContained`
makes a larger exe with .NET inside it (it downloads the runtime packs once).

Why Windows Forms: its controls are drawn by Windows without a graphics-card context of the
launcher's own, so the launcher takes no card memory from a game that is tuned to the megabyte
on a 12 GB card; and git, cargo and the log reading need nothing outside .NET's own library.

## The tabs

**Play.** What `play-nvidia-test.ps1` does, as choices: console profile, DLSS mode, frame
generation, frame cap, a preload for this start, the title's own ray tracing, and whether to
start the modded copy. The box below always shows the exact start as PowerShell lines; "Play"
runs that and nothing else. It is greyed while the game runs or an update is under way. The
newest run and how it ended (closed normally, restarted from the F1 menu, device lost, stopped
by an error, no closing line) is read from the log folder.

**Switches.** The seven switches the script sets at every start, each with the reason from the
script's notes; untick one to leave it out, or change its value. Below it a free list of extra
`NAME=VALUE` switches. As in the script, a name in the free list wins over a default.

**Runs.** The logs under `VICTORY_HOME\logs`: when each began, how long it went, how it ended
and which switches it added to the defaults. "Use this run's switches" puts those into the free
list. Only the first 64 KB and the last 1 MB of a log are read.

**Update.** Takes the `main` branch of `https://github.com/Constanstia/Phalanx.git` into the
local repository and builds `victory.exe` again with `cargo build --release --locked -p victory`:

1. It stops if the game runs, if a merge (or rebase, cherry-pick, revert, bisect) is in progress,
   or if tracked files have uncommitted changes, and says which.
2. It fetches the branch and moves the checked-out branch forward only when that needs no merge.
   If the local branch has commits of its own that the Phalanx branch lacks, it says so and
   merges nothing: that is done by hand.
3. Before cargo runs, the exe in use is renamed in its folder to
   `victory-before-update-<commit>.exe` and made a file of its own (see below).
4. Cargo's output is shown line by line. If the build fails its errors are repeated at the end
   and the old exe gets its name back, so the game starts as before.
5. If the build made the same exe byte for byte, no second copy is kept.

"Check for updates" and "Try it" change nothing. Git is only ever run when a button on this tab
is pressed, and reads use `--no-optional-locks`.

*The hard link.* `target\release\victory.exe` and cargo's own copy (`target\release\deps\victory.exe`)
are one file under two names. Writing over either name in place changes both, so the launcher
never writes over an exe: it renames, lets cargo make a new file, and puts the old one back by
renaming. The renamed exe is also given its own copy of the bytes, so no later write to cargo's
name can reach it.

**Mods.** The DLLs in the game's `mods` folder, as [VIper](https://github.com/viper-community/viper)
reads them. Untick a mod to switch it off: its file becomes `<name>.dll.disabled`, the same
convention VIper's own launcher uses, so the two agree. "Link the mods" runs VIper's own step,
`viper.exe patch <game>`, which makes the modded copy (`game_scarlett_master.viper`) again; the
launcher has no linker of its own. With "Start the modded copy" ticked, Play starts that copy
with `VICTORY_ALLOW_MODDED=1`.

**Paths.** The game, the repository, `victory.exe`, the home folder (`VICTORY_HOME`), NVIDIA's
Streamline folder, where updates come from, and VIper's program.

## From a terminal

```
phalanx-launcher --paths            the files and folders it is set to use; runs nothing
phalanx-launcher --print-command    the start it would make; starts nothing
phalanx-launcher --runs             the newest runs and how each ended
phalanx-launcher --mods             the mods folder and the modded copy
phalanx-launcher --mod-off <name>   switch a mod off; --mod-on <name> switches it on
phalanx-launcher --link-mods        run VIper's link step
phalanx-launcher --check-update     compare with the Phalanx branch; changes nothing
phalanx-launcher --update           the update ( --no-pull: only rebuild; --dry-run: say the steps )
phalanx-launcher --settings <file>  with any of them: another settings file
phalanx-launcher --no-launch        the window, with a Play button that only shows the start
```

A settings file that is named but cannot be read stops the program; it never goes on with the
defaults, which point at the real repository.

## What was tested, and what was not

See the hand-over note of 2026-11-29 for the full account. In short: the update was run end to
end on a throwaway repository (a stand-in `victory` crate and a local stand-in for the Phalanx
branch), never on the real one; the mods list and switching on a made-up game folder with a
stand-in for `viper.exe`; the start only as the printed command. The game was never started.
