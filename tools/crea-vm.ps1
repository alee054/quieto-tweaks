# Crea la macchina virtuale di prova "QuietoTest" in VirtualBox e installa Windows 11 da sola.
# Uso: powershell -NoProfile -ExecutionPolicy Bypass -File crea-vm.ps1 -Iso <percorso.iso> [-VmDir D:\VM]
param(
    [Parameter(Mandatory)][string]$Iso,
    [string]$VmDir = 'D:\VM',
    [string]$Name = 'QuietoTest'
)
$ErrorActionPreference = 'Stop'
$vbm = 'C:\Program Files\Oracle\VirtualBox\VBoxManage.exe'
function V { & $vbm @args; if ($LASTEXITCODE -ne 0) { throw "VBoxManage $($args -join ' ') -> errore $LASTEXITCODE" } }

if (-not (Test-Path $Iso)) { throw "ISO non trovata: $Iso" }
if ((& $vbm list vms) -match "`"$Name`"") { throw "Esiste gia' una VM chiamata $Name." }
New-Item -ItemType Directory -Force $VmDir | Out-Null

# Password casuale per l'account di prova DENTRO la VM (salvata solo in locale, accanto allo script).
$cred = Join-Path $PSScriptRoot 'vm-credenziali.txt'
$pwFile = Join-Path $VmDir "$Name-pw.txt"
$pw = -join ((48..57) + (65..90) + (97..122) | Get-Random -Count 16 | ForEach-Object { [char]$_ })
Set-Content -Path $pwFile -Value $pw -NoNewline -Encoding ascii
Set-Content -Path $cred -Value "VM: $Name`r`nUtente: tester`r`nPassword: $pw`r`n(Account locale della macchina virtuale di prova, non del tuo PC.)" -Encoding utf8

# Quale edizione c'e' nell'ISO? Scegliamo Windows 11 Pro.
$detect = & $vbm unattended detect --iso="$Iso" --machine-readable
$names = $detect | Select-String '^ImageName(\d+)="(.*)"$'
$pro = $names | Where-Object { $_.Matches[0].Groups[2].Value -match 'Pro$' } | Select-Object -First 1
$img = if ($pro) { $detect | Select-String ('^ImageIndex' + $pro.Matches[0].Groups[1].Value + '="?(\d+)"?') | ForEach-Object { $_.Matches[0].Groups[1].Value } } else { 1 }
"Edizione scelta: indice $img"

V createvm --name $Name --ostype Windows11_64 --basefolder $VmDir --register
V modifyvm $Name --memory 8192 --cpus 8 --firmware efi --tpm-type 2.0 --graphicscontroller vboxsvga --vram 128 `
    --nic1 nat --audio-enabled off --usb-xhci on --mouse usbtablet
V modifynvram $Name inituefivarstore
V modifynvram $Name enrollmssignatures
V modifynvram $Name enrollorclpk
V modifynvram $Name secureboot --enable

$disk = Join-Path $VmDir "$Name\$Name.vdi"
V createmedium disk --filename $disk --size 65536 --format VDI
V storagectl $Name --name SATA --add sata --controller IntelAhci --portcount 2
V storageattach $Name --storagectl SATA --port 0 --device 0 --type hdd --medium $disk

# Installazione automatica. Il file C:\QuietoTestVM.txt segna questa macchina come "di prova":
# solo li' il test automatico di Quieto accetta di partire.
V unattended install $Name --iso="$Iso" --user=tester --password-file="$pwFile" --full-user-name=Tester `
    --image-index=$img --locale=en_US --country=IT --time-zone="W. Europe Standard Time" `
    --hostname="quietotest.local" --install-additions `
    --post-install-command='cmd /c echo macchina di prova Quieto> C:\QuietoTestVM.txt' --start-vm=gui

"VM avviata. L'installazione di Windows dura 20-40 minuti e si riavvia da sola."



