@echo off
setlocal
title SimPedals aus Quellcode bauen und installieren
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 goto :needsdk
dotnet --list-sdks | findstr /b "8." >nul
if errorlevel 1 goto :needsdk
goto :build

:needsdk
echo Das .NET 8 SDK fehlt. Installation ueber winget ...
winget install --id Microsoft.DotNet.SDK.8 -e --accept-package-agreements --accept-source-agreements
if errorlevel 1 (
  echo Automatische Installation fehlgeschlagen. Bitte das .NET 8 SDK manuell installieren:
  echo https://dotnet.microsoft.com/download/dotnet/8.0
  pause
  exit /b 1
)
echo.
echo .NET wurde installiert. Bitte dieses Fenster schliessen und die Datei erneut starten.
pause
exit /b 0

:build
echo Baue SimPedals ...
if exist "dist" rmdir /s /q "dist"
dotnet publish src\SimPedals.App\SimPedals.App.csproj -c Release -r win-x64 --self-contained true -o dist\SimPedals
if errorlevel 1 (
  echo Build fehlgeschlagen.
  pause
  exit /b 1
)
copy /y installer\Install.bat dist\SimPedals\ >nul
copy /y installer\Uninstall.bat dist\SimPedals\ >nul
call dist\SimPedals\Install.bat
endlocal
