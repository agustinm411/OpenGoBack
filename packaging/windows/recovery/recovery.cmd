@echo off
rem SPDX-License-Identifier: GPL-2.0-only
rem Se ejecuta en WinRE. Busca la unidad que tiene Windows y los puntos de OpenGoBack.
wpeinit
chcp 65001 >nul
set PATH=%PATH%;X:\OpenGoBack
for %%D in (C D E F G H I J K L M N O P Q R S T U V W Y Z) do (
  if exist %%D:\ProgramData\OpenGoBack\opengoback.db if exist %%D:\Windows\System32\config\SYSTEM (
    X:\OpenGoBack\opengoback.exe recovery --root %%D:\
    goto fin
  )
)
echo OpenGoBack: no se encontraron puntos de restauracion / no restore points were found
:fin
echo OpenGoBack: reinicio en 15 segundos / restarting in 15 seconds
ping -n 16 127.0.0.1 >nul
wpeutil reboot
