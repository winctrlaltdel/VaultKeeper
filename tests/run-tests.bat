@echo off
rem Builds and runs the VaultKeeper self-tests. Output: tests\test-log.txt
cd /d "%~dp0VaultKeeper.Tests"
"%ProgramFiles%\dotnet\dotnet.exe" run -c Release -p:Platform=x64 > "%~dp0test-log.txt" 2>&1
echo EXIT CODE %ERRORLEVEL%>> "%~dp0test-log.txt"
