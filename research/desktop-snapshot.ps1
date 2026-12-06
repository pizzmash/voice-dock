# One-shot diagnostic. Emits aggregate process/session counts, never audio or user names.
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'RenderSessions.cs')
$processes = @(Get-Process -Name Discord -ErrorAction SilentlyContinue)
$loaded = 0
$unreadable = 0
foreach ($process in $processes) {
    try {
        if ($process.Modules.ModuleName -contains 'discord_voice.node') { $loaded++ }
    } catch { $unreadable++ }
}
$audio = [VoiceDock.Research.RenderSessions]::Inspect([uint32[]]@($processes | ForEach-Object Id))
[ordered]@{
    discordProcesses = $processes.Count
    processesWithVoiceModule = $loaded
    unreadableModuleLists = $unreadable
    render = $audio
} | ConvertTo-Json -Depth 3
