# Builds the Phalanx Launcher: the icon from the drawing, then one exe in dist\.
#
#   .\build.ps1                  dist\phalanx-launcher.exe; needs the .NET 10 desktop runtime to run
#   .\build.ps1 -SelfContained   the same with .NET inside it (larger; downloads the runtime packs once)
#
# Needs the .NET 10 SDK. Nothing else is downloaded for the default build.
param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# The rule of this machine: nothing is built while the game runs.
$game = Get-Process | Where-Object { $_.ProcessName -match 'victory' }
if ($game) { throw "The game is running ($($game.ProcessName -join ', ')): build once it is closed." }
if (Get-Process -Name 'phalanx-launcher' -ErrorAction SilentlyContinue) { throw 'Close the Phalanx Launcher first: its exe is about to be replaced.' }

# The icon, from assets\phalanx-mark.svg, with the launcher's own SVG reader.
dotnet build "$root\tools\MakeIcon\MakeIcon.csproj" -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The icon tool did not build.' }
& "$root\tools\MakeIcon\bin\Release\net10.0-windows\MakeIcon.exe" "$root\assets\phalanx-mark.svg" "$root\assets\phalanx.ico"
if ($LASTEXITCODE -ne 0) { throw 'The icon was not made.' }

$publish = @('publish', "$root\src\PhalanxLauncher\PhalanxLauncher.csproj", '-c', 'Release', '-r', 'win-x64',
    '-o', "$root\dist", '-nologo', '-v', 'q', '-p:PublishSingleFile=true')
if ($SelfContained) {
    $publish += @('--self-contained', 'true', '-p:EnableCompressionInSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true')
} else {
    $publish += @('--self-contained', 'false')
}
dotnet @publish
if ($LASTEXITCODE -ne 0) { throw 'The launcher did not build.' }
Get-Item "$root\dist\phalanx-launcher.exe" | Select-Object FullName, Length, LastWriteTime
