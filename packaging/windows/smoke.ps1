# SPDX-License-Identifier: GPL-2.0-only
# Prueba de humo: instala, comprueba el servicio y la línea de comandos, abre la interfaz,
# revisa los nombres accesibles con UI Automation y toma capturas. Pensada para CI (equipo desechable).
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..\..')
$shots = 'dist\capturas'; New-Item -ItemType Directory $shots -Force | Out-Null
$setup = Get-ChildItem dist\OpenGoBack-*-setup.exe | Select-Object -First 1
$p = Start-Process $setup.FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
if ($p.ExitCode) { throw "Instalador: $($p.ExitCode)" }
$app = "$env:ProgramFiles\OpenGoBack"; $cli = "$app\opengoback.exe"
Start-Sleep 3
if ((Get-Service OpenGoBack).Status -ne 'Running') { throw 'El servicio no está en ejecución' }
function Invoke-Ogb { & $cli --lang es @args; if ($LASTEXITCODE) { throw "opengoback $args -> $LASTEXITCODE" } }

# La captura automática inicial de C:\Users es grande: se detiene el servicio y se usa una carpeta de prueba.
Stop-Service OpenGoBack
$demo = 'C:\OGB-Prueba'; New-Item -ItemType Directory "$demo\Documentos" -Force | Out-Null
Set-Content "$demo\Documentos\informe.txt" 'versión 1'
Invoke-Ogb config language es | Out-Null; Invoke-Ogb config roots $demo; Invoke-Ogb create Antes de actualizar
Set-Content "$demo\Documentos\informe.txt" 'versión 2'; Set-Content "$demo\nuevo.txt" 'x'
Invoke-Ogb create Después de actualizar
Start-Service OpenGoBack; Start-Sleep 4
Set-Content "$demo\Documentos\informe.txt" 'versión 3'; Start-Sleep 5
Invoke-Ogb status; Invoke-Ogb changes; Invoke-Ogb log; Invoke-Ogb verify
if (-not (& $cli changes informe)) { throw 'El servicio no registró el cambio' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
function Shot($n) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $i = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($i).CopyFromScreen(0, 0, 0, 0, $b.Size); $i.Save("$PWD\$shots\$n.png")
    if ($env:SHOT_LOG) { $i.Save("$env:TEMP\s.jpg", [Drawing.Imaging.ImageFormat]::Jpeg); Write-Host "JPG $n $([Convert]::ToBase64String([IO.File]::ReadAllBytes("$env:TEMP\s.jpg")))" }
}
$ui = Start-Process "$app\OpenGoBackUI.exe" -PassThru
$win = $null
for ($n = 0; $n -lt 60 -and -not $win; $n++) {
    Start-Sleep 1
    if ($ui.HasExited) { Get-WinEvent -LogName Application -MaxEvents 5 | Format-List Message; throw "La interfaz se cerró: $($ui.ExitCode)" }
    $win = $A::RootElement.FindFirst($T::Children, (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, $ui.Id))
}
if (-not $win) { throw 'No apareció la ventana' }
Start-Sleep 3
Write-Host "Ventana: $($win.Current.Name)"
$kinds = 'button', 'edit', 'combo box', 'check box', 'list', 'list view', 'tab item', 'menu item', 'data grid'
$unnamed = 0
$tabs = $win.FindAll($T::Descendants, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::TabItem)))
if ($tabs.Count -ne 4) { Shot 'error'; throw "Pestañas: $($tabs.Count)" }
foreach ($tab in $tabs) {
    $tab.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2
    Write-Host "== $($tab.Current.Name)"; Shot "pestana-$([array]::IndexOf(@($tabs), $tab))"
    foreach ($e in $win.FindAll($T::Descendants, [Windows.Automation.Condition]::TrueCondition)) {
        $c = $e.Current
        if ($c.IsKeyboardFocusable -and $c.IsEnabled) {
            Write-Host "  $($c.LocalizedControlType): $($c.Name)"
            if (-not $c.Name -and $c.ClassName -notin 'ScrollViewer', 'ScrollBar', 'RepeatButton', 'Thumb', 'TabControl') { $unnamed++; Write-Host "  SIN NOMBRE: $($c.ClassName) $($c.AutomationId)" }
        }
    }
}
# Abre el plan de restauración del punto más antiguo.
$tabs[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
$items = $win.FindAll($T::Descendants, (New-Object Windows.Automation.PropertyCondition $A::ClassNameProperty, 'ListViewItem'))
$items[$items.Count - 1].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
[Windows.Forms.SendKeys]::SendWait('%v'); Start-Sleep 4; Shot 'restaurar'
$dlg = $win.FindFirst($T::Children, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Window)))
if (-not $dlg -or $dlg.Current.Name -notlike 'Volver al punto 1*') { throw 'No se abrió la ventana de restauración' }
Write-Host "== $($dlg.Current.Name)"
foreach ($e in $dlg.FindAll($T::Descendants, [Windows.Automation.Condition]::TrueCondition)) {
    if ($e.Current.IsKeyboardFocusable) { Write-Host "  $($e.Current.LocalizedControlType): $($e.Current.Name)" }
}
if (-not (Get-Process -Id $ui.Id -ErrorAction SilentlyContinue)) { throw 'La interfaz se cerró' }
Stop-Process -Id $ui.Id

Stop-Service OpenGoBack
Invoke-Ogb restore 1 --yes
if ((Get-Content "$demo\Documentos\informe.txt") -ne 'versión 1' -or (Test-Path "$demo\nuevo.txt")) { throw 'La restauración no dejó el estado esperado' }
if ($unnamed) { throw "$unnamed controles sin nombre accesible" }

# Entorno de arranque: solo comprueba que se cree y se quite la entrada; reiniciar no es posible en CI.
& $cli --lang es boot-install
if ($LASTEXITCODE) { Write-Warning 'La recuperación en el arranque no se pudo instalar en este equipo' }
else { bcdedit /enum all | Select-String -Context 2, 12 'OpenGoBack'; & "$app\recovery\install-recovery.ps1" -Remove
    if (bcdedit /enum all | Select-String 'OpenGoBack') { throw 'Quedó la entrada de arranque' } }

# Desinstalación: quita el servicio y conserva los puntos.
Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait; Start-Sleep 3
if (Get-Service OpenGoBack -ErrorAction SilentlyContinue) { throw 'El servicio sigue instalado' }
if (-not (Test-Path "$env:ProgramData\OpenGoBack\opengoback.db")) { throw 'Se perdieron los puntos al desinstalar' }
Write-Host 'Prueba de humo correcta'
