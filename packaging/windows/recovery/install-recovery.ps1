# SPDX-License-Identifier: GPL-2.0-only
# Agrega OpenGoBack al menú de arranque de Windows, sobre una copia del entorno de recuperación (WinRE).
# No modifica el WinRE original ni la entrada normal de Windows. EXPERIMENTAL.
[CmdletBinding()]
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$app = Split-Path $PSScriptRoot -Parent
$dir = Join-Path $env:ProgramData 'OpenGoBack\Recovery'
$idFile = Join-Path $dir 'boot-id.txt'
$ramFile = Join-Path $dir 'ramdisk-id.txt'
$bcdedit = Join-Path $env:SystemRoot 'System32\bcdedit.exe'

function Invoke-Bcd {
    $out = & $bcdedit @args 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "bcdedit $($args -join ' '): $out" }
    $out
}
function Get-Id([string]$text) {
    if ($text -notmatch '\{[0-9a-fA-F-]{36}\}') { throw "bcdedit: $text" }
    $Matches[0]
}
function Remove-Recovery {
    foreach ($f in $idFile, $ramFile) {
        if (Test-Path $f) {
            $id = (Get-Content $f -Raw).Trim()
            if ($id -match '^\{[0-9a-fA-F-]{36}\}$') { & $bcdedit /delete $id /cleanup 2>&1 | Out-Null }
        }
    }
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
}

if ($Remove) { Remove-Recovery; exit 0 }

$os = $env:SystemDrive
$bl = Get-Command Get-BitLockerVolume -ErrorAction SilentlyContinue
if ($bl -and (Get-BitLockerVolume -MountPoint $os -ErrorAction SilentlyContinue).ProtectionStatus -eq 'On') {
    throw "BitLocker protege $os. La recuperación en el arranque no es compatible con BitLocker. / BitLocker protects $os. Boot recovery does not support BitLocker."
}

# WinRE está en su partición, o en System32\Recovery si está desactivado.
$info = & (Join-Path $env:SystemRoot 'System32\reagentc.exe') /info 2>&1 | Out-String
$wim = $null
if ($info -match '(\\\\\?\\GLOBALROOT\S+)') { $wim = $Matches[1].TrimEnd('\') + '\Winre.wim' }
if (-not $wim -or -not [IO.File]::Exists($wim)) { $wim = Join-Path $env:SystemRoot 'System32\Recovery\Winre.wim' }
if (-not [IO.File]::Exists($wim)) { throw 'No se encontró el entorno de recuperación de Windows (Winre.wim). / Winre.wim was not found.' }
$sdi = Join-Path $env:SystemRoot 'Boot\DVD\EFI\boot.sdi'
if (-not (Test-Path $sdi)) { throw "No se encontró / not found: $sdi" }

Remove-Recovery
New-Item -ItemType Directory $dir | Out-Null
$mount = Join-Path $dir 'mount'
try {
    [IO.File]::Copy($wim, (Join-Path $dir 'boot.wim'))
    Copy-Item $sdi (Join-Path $dir 'boot.sdi')
    Get-ChildItem $dir -Force | ForEach-Object { $_.Attributes = 'Normal' }

    New-Item -ItemType Directory $mount | Out-Null
    Mount-WindowsImage -ImagePath (Join-Path $dir 'boot.wim') -Index 1 -Path $mount | Out-Null
    try {
        $in = Join-Path $mount 'OpenGoBack'
        New-Item -ItemType Directory $in | Out-Null
        Copy-Item (Join-Path $app 'opengoback.exe') $in
        Copy-Item (Join-Path $env:SystemRoot 'System32\winsqlite3.dll') $in
        Copy-Item (Join-Path $PSScriptRoot 'recovery.cmd') $in
        "[LaunchApps]`r`n%SYSTEMROOT%\System32\cmd.exe, /c X:\OpenGoBack\recovery.cmd`r`n" |
            Set-Content (Join-Path $mount 'Windows\System32\winpeshl.ini') -Encoding ASCII
    } catch {
        Dismount-WindowsImage -Path $mount -Discard | Out-Null
        throw
    }
    Dismount-WindowsImage -Path $mount -Save | Out-Null
    Remove-Item $mount -Force

    $rel = '\ProgramData\OpenGoBack\Recovery'
    $ram = Get-Id (Invoke-Bcd /create /d 'OpenGoBack ramdisk' /device)
    Set-Content $ramFile $ram -Encoding ASCII
    Invoke-Bcd /set $ram ramdisksdidevice "partition=$os" | Out-Null
    Invoke-Bcd /set $ram ramdisksdipath "$rel\boot.sdi" | Out-Null

    $id = Get-Id (Invoke-Bcd /create /d 'OpenGoBack: recuperar el sistema / system recovery' /application osloader)
    # Se anota de inmediato para poder deshacer si falla un paso posterior.
    Set-Content (Join-Path $dir 'partial-id.txt') $id -Encoding ASCII
    $efi = (Invoke-Bcd /enum '{current}') -match 'winload\.efi'
    $loader = if ($efi) { '\windows\system32\boot\winload.efi' } else { '\windows\system32\boot\winload.exe' }
    try {
        $disk = "ramdisk=[$os]$rel\boot.wim,$ram"
        Invoke-Bcd /set $id device $disk | Out-Null
        Invoke-Bcd /set $id osdevice $disk | Out-Null
        Invoke-Bcd /set $id path $loader | Out-Null
        Invoke-Bcd /set $id systemroot '\windows' | Out-Null
        Invoke-Bcd /set $id winpe yes | Out-Null
        Invoke-Bcd /set $id detecthal yes | Out-Null
        Invoke-Bcd /displayorder $id /addlast | Out-Null
    } catch {
        & $bcdedit /delete $id /cleanup 2>&1 | Out-Null
        throw
    }
    Set-Content $idFile $id -Encoding ASCII
    Remove-Item (Join-Path $dir 'partial-id.txt')
} catch {
    Remove-Recovery
    throw
}
