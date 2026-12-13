# PinePulse verify: build + self test + perf + screenshots into shots\latest
# usage: powershell -ExecutionPolicy Bypass -File tools\verify.ps1 [-NoShots] [-NoPerf]
param([switch]$NoShots, [switch]$NoPerf)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
# test build goes to .build so a PinePulse the user is running is never touched
$exe = "$root\.build\PinePulse.exe"
& powershell -NoProfile -ExecutionPolicy Bypass -File "$root\build.ps1" -Out $exe
if ($LASTEXITCODE -ne 0) { Write-Host 'BUILD FAIL'; exit 1 }
$cfg = "$root\.testcfg"; if (Test-Path $cfg) { Remove-Item $cfg -Recurse -Force }
$out = "$root\shots\latest"; New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem $out -File | Remove-Item -Force
function Run([string[]]$a) { $p = Start-Process $exe -ArgumentList (@('/cfg', $cfg) + $a) -PassThru -Wait; return $p.ExitCode }
$code = Run @('/test', "$out\test.txt")
Get-Content "$out\test.txt" -Encoding UTF8 | Where-Object { $_ -match 'FAIL|ALL PASS' }
if ($code -ne 0) { Write-Host 'TEST FAIL'; exit 1 }
Remove-Item $cfg -Recurse -Force -ErrorAction SilentlyContinue
if (-not $NoPerf) {
  # smoothness (auto fps): p95 frame gap within 1.6x of the paced gap, hitches under 10% (busy PCs jitter), own CPU under 25% of ONE core (= ~1.2% of a 20-thread CPU, software render)
  Run @('/perf', "$out\perf.txt", '/secs', '8') | Out-Null
  $pf = Get-Content "$out\perf.txt"; $pf
  $p95 = [double](($pf | Select-String 'p95 ([0-9.]+)').Matches[0].Groups[1].Value); $hp = [double](($pf | Select-String 'hitches >1.5x \d+ \(([0-9.]+)%').Matches[0].Groups[1].Value)
  $exp = [double](($pf | Select-String 'expect ([0-9.]+)').Matches[0].Groups[1].Value)
  $cpu = [double](($pf | Select-String 'onecore ([0-9.]+)').Matches[0].Groups[1].Value)
  if ($p95 -gt $exp * 1.6 + 5 -or $hp -gt 10 -or $cpu -gt 25) { Write-Host "PERF FAIL p95=$p95 hitch=$hp% cpu=$cpu%"; exit 1 } else { Write-Host "PERF PASS p95=$p95 hitch=$hp% cpu(onecore)=$cpu%" }
}
if ($NoShots) { exit 0 }
Run @('/shot', "$out\main-default.png") | Out-Null
Run @('/shot', "$out\main-compact-1col.png", '/density', '0', '/cols', '1') | Out-Null
Run @('/shot', "$out\main-large-3col.png", '/density', '2', '/cols', '3', '/tiles', 'cpu,cores,mem,gpu0,gpu0.temp,net,disk0.io,top.cpu,top.mem') | Out-Null
Run @('/shot', "$out\main-strip.png", '/density', '0', '/cols', '9', '/tiles', 'cpu,mem,gpu0,net,gpu0.temp,disk0.temp', '/header', '0') | Out-Null
Run @('/shot', "$out\main-light.png", '/theme', '3') | Out-Null
Run @('/shot', "$out\main-neon.png", '/theme', '4', '/cols', '3') | Out-Null
Run @('/shot', "$out\main-pine.png", '/theme', '5', '/cols', '1') | Out-Null
Run @('/shot', "$out\main-mono.png", '/theme', '7') | Out-Null
foreach ($u in 'settings0', 'settings1', 'settings2', 'settings3') { Run @('/ui', $u, '/out', "$out\ui-$u.png") | Out-Null }
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize
