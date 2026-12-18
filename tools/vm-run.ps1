# Esegue un comando dentro la VM di prova come utente "tester" (account della VM, non del tuo PC).
# Uso: vm-run.ps1 -Exe <percorso nella VM> [-ArgList a,b,c]   oppure   vm-run.ps1 -CopyTo <file locale> -Dest <percorso VM>
#      vm-run.ps1 -CopyFrom <percorso VM> -Dest <file locale>
param([string]$Exe, [string[]]$ArgList = @(), [string]$CopyTo, [string]$CopyFrom, [string]$Dest, [string]$Name = 'QuietoTest', [int]$TimeoutSec = 3600)
$vbm = 'C:\Program Files\Oracle\VirtualBox\VBoxManage.exe'
$pwFile = "D:\VM\$Name-pw.txt"
$common = @('guestcontrol', $Name, '--username', 'tester', '--passwordfile', $pwFile)
if ($CopyTo) { & $vbm @common copyto --target-directory $Dest $CopyTo; exit $LASTEXITCODE }
if ($CopyFrom) { & $vbm @common copyfrom --target-directory $Dest $CopyFrom; exit $LASTEXITCODE }
& $vbm @common run --timeout ($TimeoutSec * 1000) --exe $Exe -- $Exe @ArgList
exit $LASTEXITCODE

