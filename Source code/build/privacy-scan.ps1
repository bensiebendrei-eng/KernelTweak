<#
  Looks for personal data of the person who builds KernelTweak in the source, the git history,
  the compiled files and the finished program. The search terms come from this PC and are never written down here.
  Usage:  powershell -ExecutionPolicy Bypass -File build\privacy-scan.ps1 [-Also 'My Name','me@example.com']
#>
param([string[]] $Also = @())
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot

$terms = @($env:USERNAME, $env:COMPUTERNAME, (Split-Path $env:USERPROFILE -Leaf), $env:USERPROFILE, $root) + $Also |
    Where-Object { $_ -and $_.Length -ge 3 } | Sort-Object -Unique
$patterns = @($terms | ForEach-Object { [regex]::Escape($_) })
$patterns += @($terms | Where-Object { $_.Contains('\') } | ForEach-Object { [regex]::Escape($_.Replace('\', '/')); [regex]::Escape($_.Replace('\', '\\')) })
$find = [regex]::new('(' + (($patterns | Sort-Object -Unique) -join '|') + ')', 'IgnoreCase, CultureInvariant')
# Paths and addresses that would be somebody's, whoever that is.
$general = [regex]::new('[A-Za-z]:[\\/]+Users[\\/]+(?!Public|Default|All Users)[A-Za-z0-9._-]+|S-1-5-21-\d{6,}-\d{6,}-\d{6,}|-----BEGIN [A-Z ]*PRIVATE KEY', 'CultureInvariant')

$latin = [Text.Encoding]::GetEncoding(28591)
$found = 0
function Test-Bytes([string] $name, [byte[]] $bytes, [bool] $alsoGeneral) {
    # Dropping zero bytes makes UTF-16 text readable as plain text, so one pass covers UTF-8 and UTF-16.
    $text = $latin.GetString($bytes)
    foreach ($view in @($text, $text.Replace([string][char]0, ''))) {
        $hits = @($find.Matches($view)) + @(if ($alsoGeneral) { $general.Matches($view) })
        foreach ($hit in $hits | Select-Object -First 5) {
            $script:found++
            $from = [Math]::Max(0, $hit.Index - 30)
            $around = $view.Substring($from, [Math]::Min(90, $view.Length - $from)) -replace '[^\x20-\x7E]', '.'
            Write-Output "FOUND in ${name}: $around"
        }
        if ($hits.Count) { break }
    }
}

$skip = '[\\/](bin|obj|publish|\.git|\.vs|\.claude)[\\/]'
$source = @(Get-ChildItem $root -Recurse -File -Force | Where-Object { $_.FullName.Substring($root.Length) -notmatch $skip })
foreach ($name in 'Start.bat', '.gitignore', '.gitattributes', '.github\README.md') {
    $file = Join-Path (Split-Path $root) $name
    if (Test-Path $file) { Test-Bytes $name ([IO.File]::ReadAllBytes($file)) $true }
}
foreach ($file in $source) {
    if ($file.FullName.Substring($root.Length) -match $find) { $found++; Write-Output "FOUND in a file name: $($file.Name)" }
    Test-Bytes $file.FullName.Substring($root.Length + 1) ([IO.File]::ReadAllBytes($file.FullName)) ($file.Directory.Name -ne 'KernelTweak.Tests')
}
Write-Output "Source: $($source.Count) files checked"

if ((Test-Path (Join-Path $root '.git')) -or (Test-Path (Join-Path (Split-Path $root) '.git'))) {
    $history = & git -C $root log --all -p --format='%H %an %ae %cn %ce %s' | Out-String
    Test-Bytes 'git history' ($latin.GetBytes($history)) $false
    Write-Output 'Git history: checked, names and addresses of authors included'
} else { Write-Output 'Git history: there is none' }

# The finished program can be compressed inside, so its own parts are checked before they are packed as well.
$built = @(Get-ChildItem (Join-Path $root 'src\KernelTweak\obj\Release') -Recurse -File -Filter 'KernelTweak.dll' -ErrorAction SilentlyContinue) +
         @(Get-ChildItem (Join-Path $root 'publish') -File -ErrorAction SilentlyContinue) +
         @(Get-Item (Join-Path (Split-Path $root) 'KernelTweak.exe') -ErrorAction SilentlyContinue)
foreach ($file in $built) { Test-Bytes $file.FullName.Substring((Split-Path $root).Length + 1) ([IO.File]::ReadAllBytes($file.FullName)) $false }
Write-Output "Build output: $($built.Count) files checked"

$pdb = @($built | Where-Object Extension -eq '.pdb')
if ($pdb) { $found += $pdb.Count; Write-Output 'FOUND .pdb files next to the program' }
if ($found) { Write-Output "$found places need a look."; exit 1 }
Write-Output 'Nothing personal found.'
