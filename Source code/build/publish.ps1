<#
  Builds KernelTweak.exe, one file that contains everything, and puts it next to Start.bat.
  The publish folder gets the same file with its SHA-256 checksum and the documents, ready to share.
  Usage:  powershell -ExecutionPolicy Bypass -File build\publish.ps1
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src\KernelTweak\KernelTweak.csproj'
$out = Join-Path $root 'publish'
# global.json in this folder picks the SDK, and dotnet looks for it from the current folder.
Set-Location $root

$target = Join-Path (Split-Path $root) 'KernelTweak.exe'
if (Test-Path $target) { try { [IO.File]::Open($target, 'Open', 'ReadWrite').Close() } catch { throw 'KernelTweak is open. Close it and build again.' } }

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --nologo -v quiet -p:PublishSingleFile=true -o $out
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

$files = @(Get-ChildItem $out -Recurse -File)
if ($files.Count -ne 1 -or $files[0].Name -ne 'KernelTweak.exe') { throw "Expected only KernelTweak.exe, found: $($files.Name -join ', ')" }

$exe = $files[0].FullName
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $out 'KernelTweak.exe.sha256'), "$hash  KernelTweak.exe`n")
foreach ($doc in 'LICENSE.txt', 'README.md', 'CHANGELOG.md', 'DISCLAIMER.md', 'UNINSTALL.md', 'THIRD-PARTY-NOTICES.md') { Copy-Item (Join-Path $root $doc) $out }
Copy-Item (Join-Path $root 'docs') $out -Recurse
Copy-Item $exe $target -Force

$version = (Get-Item $exe).VersionInfo.ProductVersion
Write-Output ("KernelTweak {0}, {1:N1} MB" -f $version, ($files[0].Length / 1MB))
Write-Output "SHA-256 $hash"
