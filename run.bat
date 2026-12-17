@echo off
cd /d "%~dp0"
start "" "bin\x64\Debug\net10.0-windows10.0.19041.0\VaultKeeper.exe"
timeout /t 8 /nobreak >nul
tasklist /fi "imagename eq VaultKeeper.exe" > run-log.txt 2>&1
