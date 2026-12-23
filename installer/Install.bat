@echo off
setlocal
title SimPedals Installation
set "SRC=%~dp0"
set "DEST=%LOCALAPPDATA%\Programs\SimPedals"

if not exist "%SRC%SimPedals.exe" (
  echo SimPedals.exe wurde neben dieser Datei nicht gefunden.
  echo Bitte das ZIP zuerst komplett entpacken und Install.bat daraus starten.
  pause
  exit /b 1
)

echo Installiere SimPedals nach:
echo   %DEST%
echo.

taskkill /im SimPedals.exe /f >nul 2>&1
robocopy "%SRC%." "%DEST%" /E /NFL /NDL /NJH /NJS /NP >nul
if %errorlevel% GEQ 8 (
  echo Kopieren fehlgeschlagen ^(Fehlercode %errorlevel%^).
  pause
  exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "$s=New-Object -ComObject WScript.Shell; foreach($p in @([Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('Programs'))){ $l=$s.CreateShortcut((Join-Path $p 'SimPedals.lnk')); $l.TargetPath='%DEST%\SimPedals.exe'; $l.WorkingDirectory='%DEST%'; $l.Description='SimPedals Control Center'; $l.Save() }"
if errorlevel 1 echo Hinweis: Verknuepfungen konnten nicht angelegt werden. Start ueber %DEST%\SimPedals.exe

echo Installation abgeschlossen. Verknuepfung auf dem Desktop und im Startmenue angelegt.
echo.

if not exist "%ProgramFiles%\vJoy\x64\vJoyInterface.dll" (
  echo vJoy wurde nicht gefunden. Es wird fuer den virtuellen Gamecontroller benoetigt.
  echo Nach der vJoy-Installation: vJoyConf starten, Geraet 1 aktivieren, Achsen X/Y/Z einschalten.
  choice /c JN /m "Download-Seite von vJoy jetzt oeffnen"
  if not errorlevel 2 start "" "https://github.com/BrunnerInnovation/vJoy/releases"
)

start "" "%DEST%\SimPedals.exe"
endlocal
