@echo off
rem Builds dist\LycorisXILauncher.exe. Needs the .NET SDK (the exe itself does not).
cd /d "%~dp0"
dotnet build LycorisXILauncher.csproj -c Release -nologo || exit /b 1
if not exist dist mkdir dist
copy /y bin\Release\net472\LycorisXILauncher.exe dist\ || exit /b 1
