@echo off
echo Building the VaultKeeper release (log: release-log.txt)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1"
timeout /t 20
