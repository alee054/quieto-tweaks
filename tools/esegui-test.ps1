# Copia Quieto nella VM di prova, lancia il test automatico come amministratore (utente "tester" della VM)
# e riporta fuori il rapporto. Niente cartelle condivise: solo copia dentro e copia fuori.
param([string]$Exe = '', [string]$Name = 'QuietoTest', [string]$Out = (Join-Path $PSScriptRoot '..\..\test'), [string]$Filter = '', [string]$Report = 'rapporto.md')
$ErrorActionPreference = 'Stop'
$vbm = 'C:\Program Files\Oracle\VirtualBox\VBoxManage.exe'
$pwFile = "D:\VM\$Name-pw.txt"
$pw = Get-Content $pwFile -Raw
$gc = @('guestcontrol', $Name, '--username', 'tester', '--passwordfile', $pwFile)
function G { & $vbm @gc @args; if ($LASTEXITCODE -ne 0) { throw "guestcontrol $($args -join ' ') -> $LASTEXITCODE" } }
function Cmd([string]$c, [int]$t = 120) { & $vbm @gc run --timeout ($t * 1000) --exe 'C:\Windows\System32\cmd.exe' -- cmd.exe /c $c }

$exe = if ($Exe) { $Exe } else { Join-Path $PSScriptRoot '..\..\pubblicato\Quieto.exe' }
Cmd 'if not exist C:\Quieto mkdir C:\Quieto' | Out-Null
G copyto --target-directory 'C:\Quieto\' (Resolve-Path $exe).Path
Cmd 'type C:\QuietoTestVM.txt & dir C:\Quieto'

# Il test deve girare con i pieni poteri di amministratore: guestcontrol da' un token limitato (UAC),
# quindi uso un'attivita' pianificata "con privilegi piu' elevati" per l'utente tester.
$bat = 'C:\Quieto\run.cmd'
$tmpBat = Join-Path $env:TEMP 'run.cmd'; Set-Content $tmpBat "@echo off`r`nC:\Quieto\Quieto.exe --selftest C:\Quieto\rapporto.md $Filter > C:\Quieto\out.txt 2>&1`r`necho FINE %ERRORLEVEL% >> C:\Quieto\out.txt`r`n" -Encoding ascii -NoNewline; G copyto --target-directory 'C:\Quieto\' $tmpBat
Cmd "del C:\Quieto\out.txt C:\Quieto\rapporto.md 2>nul & schtasks /create /f /tn QuietoSelfTest /sc once /st 23:59 /rl highest /ru tester /rp $pw /tr $bat && schtasks /run /tn QuietoSelfTest"

$t0 = Get-Date
do {
    Start-Sleep 30
    $o = (Cmd 'type C:\Quieto\out.txt 2>nul') -join "`n"
    "{0:mm\:ss} in corso..." -f ((Get-Date) - $t0)
} until ($o -match 'FINE' -or ((Get-Date) - $t0).TotalMinutes -gt 90)
$o
New-Item -ItemType Directory -Force $Out | Out-Null
G copyfrom 'C:\Quieto\rapporto.md' (Join-Path (Resolve-Path $Out).Path $Report)
Cmd 'schtasks /delete /f /tn QuietoSelfTest' | Out-Null
"Rapporto: " + (Resolve-Path (Join-Path $Out $Report)).Path


