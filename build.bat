@echo off
cd /d "%~dp0"
set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
echo Installing .NET 10 SDK if needed, then building VaultKeeper... (log: build-log.txt)
(
  echo === Installing .NET 10 SDK via winget ===
  if not exist "%DOTNET%" winget install --id Microsoft.DotNet.SDK.10 -e --silent --accept-source-agreements --accept-package-agreements
  echo === SDKs now ===
  "%DOTNET%" --list-sdks
  echo === closing VaultKeeper if it is running ===
  taskkill /IM VaultKeeper.exe >nul 2>&1 && ping -n 4 127.0.0.1 >nul
  taskkill /F /IM VaultKeeper.exe >nul 2>&1
  echo === dotnet build ===
  "%DOTNET%" build VaultKeeper.csproj -p:Platform=x64 -nologo -clp:NoSummary
  call echo === EXIT CODE %^ERRORLEVEL% ===
) > build-log.txt 2>&1
type build-log.txt
timeout /t 15
