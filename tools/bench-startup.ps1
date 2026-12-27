param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [int]$Runs = 5
)
if (-not (Test-Path $ExePath)) { Write-Error "Not found: $ExePath"; exit 1 }
$dir = Split-Path -Parent $ExePath
$mb = [math]::Round(((Get-ChildItem -Recurse -File $dir | Measure-Object Length -Sum).Sum / 1MB), 2)
Write-Host "Target: $ExePath ($mb MB)"

$times = @()
for ($i = 1; $i -le $Runs; $i++) {
    Get-Process Eychi -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 700
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process -FilePath $ExePath -PassThru
    while (-not $p.HasExited -and $p.MainWindowHandle -eq 0 -and $sw.ElapsedMilliseconds -lt 15000) {
        Start-Sleep -Milliseconds 25
        $p.Refresh()
    }
    $sw.Stop()
    $ms = $sw.ElapsedMilliseconds
    $times += $ms
    Write-Host ("  Run {0}: {1} ms (handle={2})" -f $i, $ms, $p.MainWindowHandle)
    if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
}
$sorted = $times | Sort-Object
$med = $sorted[[int]([math]::Floor($Runs / 2))]
$avg = [math]::Round(($times | Measure-Object -Average).Average, 1)
Write-Host "Median: $med ms | Avg: $avg ms | Min: $($sorted[0]) ms | Max: $($sorted[-1]) ms"
