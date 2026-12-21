# Builds a VaultKeeper release into .\dist: the Windows installer, the Linux download and the Firefox, Chrome and Edge
# add-on packages.
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$log = Join-Path $PSScriptRoot "release-log.txt"
"VaultKeeper release build $(Get-Date)" | Set-Content $log
function Log($text) { $text | Tee-Object -FilePath $log -Append }

try {
    Log "=== closing VaultKeeper if it is running ==="
    Get-Process VaultKeeper -ErrorAction SilentlyContinue | ForEach-Object { $null = $_.CloseMainWindow() }
    Start-Sleep -Seconds 3
    Get-Process VaultKeeper -ErrorAction SilentlyContinue | Stop-Process -Force

    Log "=== Inno Setup ==="
    $candidates = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
    $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) {
        Log "Installing Inno Setup with winget..."
        winget install --id JRSoftware.InnoSetup -e --silent --accept-source-agreements --accept-package-agreements 2>&1 | ForEach-Object { Log "$_" }
        $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $iscc) { throw "Inno Setup (ISCC.exe) wasn't found after installing it." }
    }
    Log "Using $iscc"

    Log "=== dotnet publish (self-contained, win-x64) ==="
    $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe"
    if (Test-Path publish\win-x64) { Remove-Item publish\win-x64 -Recurse -Force }
    & $dotnet publish VaultKeeper.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -o publish\win-x64 -nologo 2>&1 | ForEach-Object { Log "$_" }
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
    if (-not (Test-Path publish\win-x64\VaultKeeper.pri)) { throw "publish\win-x64\VaultKeeper.pri is missing; the app wouldn't start." }
    if (-not (Test-Path publish\win-x64\Assets\icon-128.png)) { throw "publish\win-x64\Assets\icon-128.png is missing." }

    Log "=== launch test ==="
    $test = Start-Process -FilePath publish\win-x64\VaultKeeper.exe -PassThru
    Start-Sleep -Seconds 8
    if ($test.HasExited) { throw "The published VaultKeeper.exe closed right after starting (exit code $($test.ExitCode))." }
    $null = $test.CloseMainWindow()
    Start-Sleep -Seconds 2
    if (-not $test.HasExited) { $test | Stop-Process -Force }
    Log "VaultKeeper.exe started and stayed open."

    Log "=== installer ==="
    New-Item dist -ItemType Directory -Force | Out-Null
    & $iscc /Q installer\VaultKeeper.iss 2>&1 | ForEach-Object { Log "$_" }
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }

    Log "=== Firefox add-on package ==="
    $version = (Get-Content FirefoxExtension\manifest.json -Raw | ConvertFrom-Json).version
    $zip = "dist\VaultKeeper-Firefox-$version.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path FirefoxExtension\* -DestinationPath $zip

    Log "=== Chrome and Edge add-on package ==="
    $czip = "dist\VaultKeeper-ChromeEdge-$version.zip"
    if (Test-Path $czip) { Remove-Item $czip }
    if (-not (Test-Path publish\win-x64\ChromeExtension\background.js)) { throw "publish\win-x64\ChromeExtension is incomplete." }
    Compress-Archive -Path publish\win-x64\ChromeExtension\* -DestinationPath $czip

    Log "=== Chrome Web Store package (no key) ==="
    $szip = "dist\VaultKeeper-ChromeWebStore-$version.zip"
    if (Test-Path $szip) { Remove-Item $szip }
    $stage = Join-Path $env:TEMP "VaultKeeper-ChromeWebStore"
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    Copy-Item publish\win-x64\ChromeExtension $stage -Recurse
    $m = Get-Content (Join-Path $stage "manifest.json") -Raw | ConvertFrom-Json
    $m.PSObject.Properties.Remove("key")
    [IO.File]::WriteAllText((Join-Path $stage "manifest.json"), ($m | ConvertTo-Json -Depth 10), (New-Object System.Text.UTF8Encoding $false))
    Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $szip
    Remove-Item $stage -Recurse -Force

    Log "=== Linux build (self-contained, linux-x64) ==="
    $label = (Select-String -Path VaultKeeper.csproj -Pattern '<InformationalVersion>(.+)</InformationalVersion>').Matches[0].Groups[1].Value
    $name = "VaultKeeper-$label-linux-x64"
    if (Test-Path publish\linux-x64) { Remove-Item publish\linux-x64 -Recurse -Force }
    & $dotnet publish Linux\VaultKeeper.Linux.csproj -c Release -r linux-x64 --self-contained true -p:DebugType=none -o publish\linux-x64 -nologo 2>&1 | ForEach-Object { Log "$_" }
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish for Linux failed ($LASTEXITCODE)" }
    if (-not (Test-Path publish\linux-x64\vaultkeeper)) { throw "publish\linux-x64\vaultkeeper is missing." }
    if (-not (Test-Path publish\linux-x64\ChromeExtension\background.js)) { throw "publish\linux-x64\ChromeExtension is incomplete." }
    $lstage = Join-Path $env:TEMP $name
    if (Test-Path $lstage) { Remove-Item $lstage -Recurse -Force }
    New-Item $lstage -ItemType Directory | Out-Null
    Copy-Item publish\linux-x64 (Join-Path $lstage "app") -Recurse
    # install.sh must keep Unix line endings to run.
    $script = (Get-Content packaging\linux\install.sh -Raw) -replace "`r`n", "`n"
    [IO.File]::WriteAllText((Join-Path $lstage "install.sh"), $script, (New-Object System.Text.UTF8Encoding $false))
    Copy-Item packaging\linux\vaultkeeper.desktop, Assets\icon-128.png, Assets\icon-512.png, docs\LINUX.md, LICENSE $lstage
    $tgz = "dist\$name.tar.gz"
    if (Test-Path $tgz) { Remove-Item $tgz }
    & "$env:SystemRoot\System32\tar.exe" -czf $tgz -C $env:TEMP $name 2>&1 | ForEach-Object { Log "$_" }
    if ($LASTEXITCODE -ne 0) { throw "tar failed ($LASTEXITCODE)" }
    Remove-Item $lstage -Recurse -Force

    Log "=== RELEASE OK ==="
    Get-ChildItem dist | ForEach-Object { Log ("{0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
}
catch {
    Log "=== RELEASE FAILED: $_ ==="
}
