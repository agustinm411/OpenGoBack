# SPDX-License-Identifier: GPL-2.0-only
# Compila OpenGoBack para Windows en dist\windows y, si está Inno Setup, crea el instalador.
param([string]$Rid = 'win-x64')
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..\..')
$out = 'dist\windows'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
function Publish($project, $extra) {
    dotnet publish $project -c Release -r $Rid -o $out -nologo @extra
    if ($LASTEXITCODE) { throw "dotnet publish $project" }
}
Publish 'src/OpenGoBack.Windows' @('--self-contained', 'true')
Publish 'src/OpenGoBack.Cli' @()
Get-ChildItem $out -Filter *.pdb | Remove-Item
Copy-Item 'packaging\windows\recovery' $out -Recurse
Copy-Item 'LICENSE' "$out\LICENSE.txt"
if (Test-Path 'dist\docs') { Copy-Item 'dist\docs' $out -Recurse }
$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { Write-Warning 'Inno Setup 6 no está instalado: no se creó el instalador.'; exit 0 }
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
& $iscc "/DAppVersion=$version" 'packaging\windows\opengoback.iss'
if ($LASTEXITCODE) { throw 'Inno Setup' }
