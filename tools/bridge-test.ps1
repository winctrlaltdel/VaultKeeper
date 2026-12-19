# Simulates Firefox talking to VaultKeeper's native messaging host. Start VaultKeeper first.
$exe = Join-Path $PSScriptRoot "..\bin\x64\Debug\net10.0-windows10.0.19041.0\VaultKeeper.exe"
$psi = New-Object System.Diagnostics.ProcessStartInfo $exe
$psi.Arguments = 'firefox-native-host.json vaultkeeper@winctrlaltdel'
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.UseShellExecute = $false
$p = [System.Diagnostics.Process]::Start($psi)

function Send($obj) {
  $json = $obj | ConvertTo-Json -Compress
  $bytes = [Text.Encoding]::UTF8.GetBytes($json)
  $in = $p.StandardInput.BaseStream
  $in.Write([BitConverter]::GetBytes($bytes.Length), 0, 4)
  $in.Write($bytes, 0, $bytes.Length)
  $in.Flush()
  $outStream = $p.StandardOutput.BaseStream
  $header = New-Object byte[] 4
  $null = $outStream.Read($header, 0, 4)
  $n = [BitConverter]::ToInt32($header, 0)
  $buf = New-Object byte[] $n
  $read = 0
  while ($read -lt $n) { $read += $outStream.Read($buf, $read, $n - $read) }
  return [Text.Encoding]::UTF8.GetString($buf)
}

$key = "ab" * 32
$log = @()
$log += "status: " + (Send @{ action = "status"; clientKey = $key })
$log += "find:   " + (Send @{ action = "find"; clientKey = $key; url = "https://example.com/login" })
$p.StandardInput.Close()
$null = $p.WaitForExit(5000)
$log += "exit:   " + $p.ExitCode
$log | Set-Content -Encoding UTF8 (Join-Path $PSScriptRoot "bridge-test.log")
