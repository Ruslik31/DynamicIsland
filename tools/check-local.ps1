param([switch]$Headless)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    function Invoke-IslandCheck([string]$Tool, [string[]]$Arguments) {
        & $Tool @Arguments
        if ($LASTEXITCODE -ne 0) { throw "$Tool $Arguments returned $LASTEXITCODE" }
    }
    Invoke-IslandCheck dotnet @('build', 'DiscordIsland.csproj', '-c', 'Release', '-warnaserror')
    Invoke-IslandCheck dotnet @('build', 'tools/BridgeProbe', '-c', 'Release', '-warnaserror')
    foreach ($project in 'UpdaterProbe', 'VoiceProbe') {
        Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--project', "tools/$project")
    }
    $core = @('run', '-c', 'Release', '--project', 'tools/CoreProbe')
    if ($Headless) { $core += @('--', '--headless') }
    Invoke-IslandCheck dotnet $core
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--lyrics-offline')
    Invoke-IslandCheck node @('--check', 'plugin/DiscordIslandBridge.plugin.js')
    Invoke-IslandCheck node @('tools/plugin-probe.cjs')
    if ($Headless) { return }
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--upstream')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--player-policies')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--outside')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--display')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--seek-idle')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--reliability')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--lazy-pages')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--background-activities')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--visual-port')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--pointer-lyric')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--mixer-modes')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--karaoke')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--companion-reopen')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--playback-parity')
    Invoke-IslandCheck dotnet @('run', '-c', 'Release', '--no-build', '--project', 'tools/CoreProbe', '--', '--preview', '--weather-parity', '--bass-preview')
} finally {
    Pop-Location
}
