# Extract the verified host into a staging folder. No game discovery or installation.
[CmdletBinding()]
param([string]$SetupFile)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$archiveHash = 'bbc176d567b1c4f68b91f1362fb24f3f607104a494f431d99427c2d819551f5a'
$hostHash = 'df86e94e6ed75c8cc19866a33064ca6467e6122f8bcdb595f8d234241540852b'
$folder = Join-Path $PSScriptRoot 'staged'
$target = Join-Path $folder 'd3d12-ReShade64.dll'
function Get-ByteDigest([byte[]]$Data) {
    $hash = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($hash.ComputeHash($Data)).Replace('-', '') }
    finally { $hash.Dispose() }
}
if (Test-Path -LiteralPath $folder) {
    $item = Get-Item -LiteralPath $folder -Force
    if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected a regular staging directory.'
    }
}
if (Test-Path -LiteralPath $target) {
    $item = Get-Item -LiteralPath $target -Force
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hostHash) {
        throw 'Existing staging file differs. Nothing was replaced.'
    }
    Write-Output "Already verified $target"
    return
}
if ($SetupFile) {
    $package = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $SetupFile).ProviderPath)
} else {
    $url = 'https://reshade.me/downloads/ReShade_Setup_6.9.1_Addon.exe'
    Write-Output "Downloading the full add-on edition from $url"
    $client = [Net.WebClient]::new()
    try { $package = $client.DownloadData($url) }
    finally { $client.Dispose() }
}
if ((Get-ByteDigest $package) -ne $archiveHash) {
    throw 'Unexpected ReShade setup hash. No files extracted.'
}
# The verified 6.9.1 package has an embedded ZIP after the 156160-byte setup stub.
Add-Type -AssemblyName System.IO.Compression
$zipData = [IO.MemoryStream]::new($package, 156160, $package.Length - 156160, $false)
try {
    $zip = [IO.Compression.ZipArchive]::new($zipData, [IO.Compression.ZipArchiveMode]::Read)
    try {
        $entry = $zip.GetEntry('ReShade64.dll')
        if (!$entry) { throw 'Missing ReShade64.dll.' }
        $source = $entry.Open()
        $buffer = [IO.MemoryStream]::new()
        try {
            $source.CopyTo($buffer)
            $dll = $buffer.ToArray()
        } finally { $buffer.Dispose(); $source.Dispose() }
    } finally { $zip.Dispose() }
} finally { $zipData.Dispose() }
if ((Get-ByteDigest $dll) -ne $hostHash) { throw 'Unexpected ReShade DLL hash.' }
if (!(Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Path $folder | Out-Null }
$stream = [IO.File]::Open($target, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try { $stream.Write($dll,0,$dll.Length) }
finally { $stream.Dispose() }
Write-Output "Verified $target"
Write-Output 'Follow the setup guide to use this file with OptiScaler. No game files were changed.'
