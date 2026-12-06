param(
    [string]$Compiler = 'makensis.exe',
    [string]$SevenZip = "$env:ProgramFiles\7-Zip\7z.exe"
)
$ErrorActionPreference = 'Stop'
$dist = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../dist'))
$payload = Join-Path $dist 'VoiceDock.exe'
$setup = Join-Path $dist 'VoiceDock-Setup.exe'
if (!(Test-Path -PathType Leaf -LiteralPath $payload)) {
    throw 'Build VoiceDock.exe with build.ps1 first.'
}
& $Compiler (Join-Path $PSScriptRoot 'VoiceDock.nsi')
if ($LASTEXITCODE -ne 0) { throw 'NSIS compilation failed.' }

if (Test-Path -PathType Leaf -LiteralPath $SevenZip) {
    $stage = Join-Path ([IO.Path]::GetTempPath()) ('voicedock-payload-' + [guid]::NewGuid())
    $stagedPayload = Join-Path $stage 'VoiceDock.exe.pending'
    New-Item -ItemType Directory -Path $stage -ErrorAction Stop | Out-Null
    try {
        & $SevenZip e -y ('-o' + $stage) $setup VoiceDock.exe.pending | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Installer extraction failed.' }
        if ((Get-FileHash -LiteralPath $payload).Hash -ne (Get-FileHash -LiteralPath $stagedPayload).Hash) {
            throw 'Packaged executable differs from the Windows build.'
        }
        Write-Output 'Verified SHA-256 of embedded VoiceDock.exe.'
    } finally {
        if (Test-Path -LiteralPath $stagedPayload) { Remove-Item -LiteralPath $stagedPayload }
        [IO.Directory]::Delete($stage, $false)
    }
}
Get-Item -LiteralPath $setup | Select-Object FullName,Length
