# Shows how the fixed test tasks went, from Eychi's task log.
#   powershell -ExecutionPolicy Bypass -File tools\bench\report.ps1
param([string]$Log = "$env:LOCALAPPDATA\Eychi\tasks.jsonl", [string]$Out = "bench-results.csv")

function Key([string]$s) {
    # drop every kind of apostrophe, then keep letters and digits only
    foreach ($c in 0x27, 0x60, 0x2018, 0x2019, 0x02BB, 0x02BC) { $s = $s.Replace([string][char]$c, '') }
    (($s.ToLowerInvariant() -replace '[^\p{L}\p{Nd}]+', ' ').Trim()) -replace '^(hey )?eychi ', ''
}

if (-not (Test-Path $Log)) { Write-Host "No task log yet: $Log"; exit 1 }
$tasks = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'tasks.json') | ConvertFrom-Json
$runs = @(Get-Content -Encoding UTF8 $Log | Where-Object { $_.Trim() } | ForEach-Object { try { $_ | ConvertFrom-Json } catch { } })

$rows = foreach ($t in $tasks) {
    $want = Key $t.command
    $mine = @($runs | Where-Object { (Key $_.Request) -eq $want })
    $last = if ($mine.Count) { $mine[-1] } else { $null }
    [pscustomobject]@{
        id = $t.id; runs = $mine.Count; outcome = $last.Outcome; path = $last.Path; seconds = $last.Seconds
        ai_calls = $last.AiCalls; errors = $last.Errors; usd = $(if ($last) { '{0:0.0000}' -f $last.Usd }); check = $t.check; pass = ''
    }
}
$rows | Format-Table id, runs, outcome, path, seconds, ai_calls, errors, usd -AutoSize | Out-String -Width 160 | Write-Host
$ran = @($rows | Where-Object { $_.runs -gt 0 })
if ($ran.Count) {
    $said = @($ran | Where-Object { $_.outcome -eq 'done' }).Count
    $sec = ($ran | Measure-Object seconds -Average).Average
    $usd = ($ran | Measure-Object usd -Sum).Sum
    Write-Host ("Ran {0} of {1}. Said done: {2}. Average {3:0.0}s. Cost `${4:0.0000}." -f $ran.Count, @($rows).Count, $said, $sec, $usd)
}
$rows | Export-Csv -NoTypeInformation -Encoding UTF8 $Out
Write-Host "Open $Out, look at each result on screen and write yes or no in the 'pass' column."
