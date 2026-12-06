# Run from the Windows account that installed Discord. Requires GNU objdump in WSL Ubuntu.
# Reads Authenticode and the standard PE metadata only. Does not load the target module.
$ErrorActionPreference = 'Stop'
$files = @(Get-ChildItem -Path "$env:LOCALAPPDATA\Discord\app-*\modules\discord_voice-*\discord_voice\discord_voice.node" -File)
if (!$files.Count) { throw 'No installed Discord desktop voice module found.' }
$previous = $null
$interest = @('GetUserPlayoutVolume','SetUserPlayoutVolume','IsRemoteUserSpeaking','SetAudioMixerOptions',
    'SetClipRecordUser','StartRecordingRawSamples','StartLocalAudioRecording','SetVideoOutputSink',
    'SetLocalVoiceLevelChangedCallback','GetSpatialAudioStats')
foreach ($file in $files | Sort-Object { [version]$_.Directory.Parent.Parent.Parent.Name.Substring(4) }) {
    $path = wsl -d Ubuntu --exec wslpath -u $file.FullName
    if ($LASTEXITCODE -ne 0 -or !$path) { throw 'Failed to resolve module path in WSL.' }
    $lines = @(wsl -d Ubuntu -- objdump -p -- $path.Trim())
    if ($LASTEXITCODE -ne 0) { throw 'Failed to read PE metadata.' }
    $names = @($lines | ForEach-Object {
        if ($_ -match '^\s*\[\s*\d+\]\s+([^\s]+)$') { $matches[1] }
    })
    if (!$names.Count) { throw 'Unrecognized objdump export list format.' }
    $members = @($names | ForEach-Object {
        if ($_ -match '^\?([^?][^@]+)@') { $matches[1] }
    })
    $added = @()
    $removed = @()
    if ($null -ne $previous) {
        $added = @($names | Where-Object { $previous -cnotcontains $_ })
        $removed = @($previous | Where-Object { $names -cnotcontains $_ })
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
    [pscustomobject]@{
        Build = $file.Directory.Parent.Parent.Parent.Name
        SHA256 = (Get-FileHash -LiteralPath $file.FullName).Hash
        Bytes = $file.Length
        Signature = [string]$signature.Status
        Signer = if ($signature.SignerCertificate) { $signature.SignerCertificate.GetNameInfo('SimpleName',$false) }
        NamedExports = $names.Count
        NodeApiRegistration = $names -ccontains 'napi_register_module_v1'
        Candidates = @($interest | Where-Object { $members -ccontains $_ })
        NewNames = $added.Count
        RemovedNames = $removed.Count
    } | ConvertTo-Json -Compress
    $previous = $names
}
