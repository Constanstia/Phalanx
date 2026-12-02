# Phalanx's launcher: `victory.exe play` with the lighting settings Phalanx adds.
# `Play-Phalanx.cmd` in the folder above starts it by a double-click; by hand:
#
#   scripts\play-phalanx.ps1 -Exe '<path to your game_scarlett_master.exe>'
#       Series S profile, DLSS Quality, no frame rate cap
#   ... -Preload            make every shader and the pipelines of earlier runs first (a while)
#   ... -SeriesX            the Series X profile (2560x1440) in place of Series S
#   ... -Dlss performance   off, dlaa, quality, balanced or performance
#   ... -Fps 30             a frame rate cap (30 is the title's own; 1000: none)
#   ... -FrameGen 2         frame generation: frames shown for each one rendered, 2 to 6
#                           (0: off; an RTX 40 does 2, more needs an RTX 50)
#   ... -Set 'VICTORY_AMBIENT_FLOOR=0'    add or override a switch
#   ... -Set 'VICTORY_X=1','VICTORY_Y=2'  more than one
#
# With Rust installed, every start builds the layer first: a few minutes the first
# time and after an update, a second or two otherwise. Settings, saves, caches and
# logs go where upstream's do: `%LOCALAPPDATA%\victory`, or the folder
# `VICTORY_HOME` names.
param(
    [Parameter(Mandatory)][string]$Exe,
    [switch]$SeriesX,
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance')][string]$Dlss = 'quality',
    [ValidateRange(1, 1000)][int]$Fps = 1000,
    [ValidateSet(0, 2, 3, 4, 5, 6)][int]$FrameGen = 0,
    [switch]$Preload,
    [string[]]$Set = @()
)
$repo = Split-Path -Parent $PSScriptRoot
$victory = Join-Path $repo 'target\release\victory.exe'
if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; exit 2 }
if (Get-Command cargo -ErrorAction SilentlyContinue) {
    Push-Location $repo
    try { cargo build --release --locked -p victory } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { Write-Host "The build failed (above)."; exit 2 }
}
if (-not (Test-Path -LiteralPath $victory)) {
    Write-Host "No $victory, and no cargo to build it with: install Rust (README), then start this again."
    exit 2
}
$arguments = @('play', $Exe, '--dlss', $Dlss, '--fps', "$Fps")
if (-not $SeriesX) { $arguments += '--series-s' }
if ($Preload) { $arguments += '--preload' }
# Frame generation on from the start (the layer picks DLSS frame generation where the card
# has it, else AMD FSR 3, and says at the top of the picture which runs, or why none does).
if ($FrameGen -ge 2) { $arguments += @('--framegen', "$FrameGen") }
# Phalanx's lighting settings (a name given in -Set wins; README, "What Phalanx adds"):
# - VICTORY_AMBIENT=0.4: the share of the stand-in for ray-traced light. At upstream's 0.8 the
#   picture went white while driving and rooms had white frost on floors on an RTX 4070.
# - VICTORY_AMBIENT_FLOOR=0.02: a least level of light at night. '0' turns it off.
# - VICTORY_AMBIENT_REFLECT=1 with VICTORY_AMBIENT_REFLECT_IN: the reflections held to the
#   light around them after their two temporal resolves. '0' for the first turns it off.
# - VICTORY_LDS_WRITE_ONLY_OK=1: upstream's shader translator since 075785e refuses eight of the
#   title's compute programs on a card of 32-lane waves (NVIDIA) unless this is set ("no wave32
#   lowering for this wave64 program"); what they make was then missing: a garbled face, black
#   blocks on water, black shadowed walls (RTX 4070, 2026-11-28). With it they translate as before.
$defaults = @(
    'VICTORY_AMBIENT=0.4', 'VICTORY_AMBIENT_FLOOR=0.02', 'VICTORY_AMBIENT_REFLECT=1',
    'VICTORY_AMBIENT_REFLECT_IN=CS_TemporalResolve2_Opaque,CS_TemporalResolve1_Alpha',
    'VICTORY_LDS_WRITE_ONLY_OK=1'
)
# (`powershell -File` hands 'A=1','B=2' over as one text: taken apart again here, at the
# commas a setting's name follows.)
$Set = @($Set | ForEach-Object { $_ -split ',(?=VICTORY_[A-Z0-9_]+=)' } | Where-Object { $_ })
$given = $Set | ForEach-Object { ($_ -split '=', 2)[0] }
foreach ($s in $defaults) { if (($s -split '=', 2)[0] -notin $given) { $arguments += @('--set', $s) } }
foreach ($s in $Set) { $arguments += @('--set', $s) }
& $victory @arguments
exit $LASTEXITCODE
