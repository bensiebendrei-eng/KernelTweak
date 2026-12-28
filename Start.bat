@echo off
rem Starts KernelTweak. Windows asks for administrator rights, because the app changes system settings.
setlocal
title KernelTweak
set "SOURCE=%~dp0Source code"
set "APP=%~dp0KernelTweak.exe"

if exist "%APP%" goto run
if not exist "%SOURCE%\build\publish.ps1" goto incomplete

where dotnet >nul 2>&1
if errorlevel 1 goto nosdk

echo KernelTweak has not been built on this PC yet.
echo Building it now. This takes a minute or two and downloads Microsoft's .NET packages.
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%SOURCE%\build\publish.ps1"
if errorlevel 1 goto failed
if not exist "%APP%" goto failed

:run
start "" "%APP%" %*
exit /b 0

:incomplete
echo KernelTweak.exe is missing next to Start.bat.
echo Unpack the whole download first, then open Start.bat again.
goto stop

:nosdk
echo KernelTweak.exe is not here yet, and building it needs the free .NET 10 SDK.
echo.
echo Either download the finished release, or install the SDK from
echo https://dotnet.microsoft.com/download and open Start.bat again.
goto stop

:failed
echo.
echo KernelTweak could not be built. The messages above say why.
echo Building needs the .NET 10 SDK and an internet connection.

:stop
echo.
pause
exit /b 1
