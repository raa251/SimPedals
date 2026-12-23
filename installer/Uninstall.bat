@echo off
setlocal
set "DEST=%LOCALAPPDATA%\Programs\SimPedals"

rem Laeuft das Skript aus dem Installationsordner, in den Temp-Ordner kopieren und von dort neu starten.
if /i "%~dp0"=="%DEST%\" (
  copy /y "%~f0" "%TEMP%\SimPedals-Uninstall.bat" >nul
  call "%TEMP%\SimPedals-Uninstall.bat"
  exit /b
)

taskkill /im SimPedals.exe /f >nul 2>&1
del "%USERPROFILE%\Desktop\SimPedals.lnk" >nul 2>&1
del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\SimPedals.lnk" >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v SimPedals /f >nul 2>&1
rmdir /s /q "%DEST%"

echo SimPedals wurde entfernt.
echo Einstellungen und Profile bleiben in %APPDATA%\SimPedals erhalten.
choice /c JN /m "Auch Einstellungen und Profile loeschen"
if not errorlevel 2 rmdir /s /q "%APPDATA%\SimPedals"
endlocal
