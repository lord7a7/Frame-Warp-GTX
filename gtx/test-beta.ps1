# Run the offline GTX suite from this checkout, without starting the game.
[CmdletBinding()]
param(
    [string]$Python = 'python',
    [switch]$Quick
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$logs = Join-Path $root 'build\beta-tests'
if (!(Test-Path -LiteralPath (Join-Path $root 'deps\reshade\include\reshade.hpp'))) {
    throw 'Run build.bat --gtx from the source root first.'
}
New-Item -ItemType Directory -Force -Path $logs | Out-Null

function Invoke-GtxCheck([string]$Name, [string[]]$Arguments = @()) {
    $path = Join-Path $PSScriptRoot "test-$Name.cmd"
    $log = Join-Path $logs "$Name.log"
    & $path @Arguments *> $log
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $log -Tail 20
        throw "$Name failed. See $log"
    }
    Write-Output "PASS $Name"
}

Push-Location -LiteralPath $root
try {
    Invoke-GtxCheck 'motion' @($Python, '--gpu-motion')
    foreach ($test in 'gpu','native','turn','foreground','visual','layers','sequence','passes','history') {
        Invoke-GtxCheck $test
    }
    $options = @('--label','Beta1','--csv',(Join-Path $logs 'stress.csv'))
    if ($Quick) { $options += '--smoke' }
    else { $options += @('--warmup','8','--samples','21','--dispatches','1') }
    Invoke-GtxCheck 'stress' $options
    Write-Output "Logs and stress measurements are in $logs"
} finally {
    Pop-Location
}
