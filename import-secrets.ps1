#requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) {
    throw 'Install Git first.'
}
if (-not (Get-Command gh -CommandType Application -ErrorAction SilentlyContinue)) {
    throw 'Install GitHub CLI (gh), then run gh auth login.'
}

# Always use the repository containing this script, not the caller's directory.
$root = & git -C $PSScriptRoot rev-parse --show-toplevel 2>$null
if ($LASTEXITCODE -ne 0 -or -not $root) { throw 'This folder is not a Git repository.' }
if ([IO.Path]::GetFullPath($root) -ne [IO.Path]::GetFullPath($PSScriptRoot)) {
    throw 'Place this script in the root of its own Git repository.'
}
$origin = & git -C $PSScriptRoot remote get-url origin 2>$null
if ($LASTEXITCODE -ne 0 -or -not $origin) { throw 'Configure the Git remote origin first.' }
if ($origin -notmatch '^(?:https://(?:[^/@\s]+@)?github\.com/|git@github\.com:|ssh://git@github\.com(?::22)?/)(?<owner>[A-Za-z0-9-]+)/(?<repo>[A-Za-z0-9_.-]+?)(?:\.git)?/?$') {
    throw 'The origin remote must be a github.com repository (HTTPS or SSH).'
}
$repo = 'github.com/{0}/{1}' -f $Matches['owner'], $Matches['repo']
$envFile = Join-Path $PSScriptRoot '.env'
if (-not (Test-Path -LiteralPath $envFile -PathType Leaf)) {
    throw 'Copy .env.example to .env and fill in the values.'
}

& gh auth status --hostname github.com
if ($LASTEXITCODE -ne 0) { throw 'Run gh auth login --hostname github.com first.' }

Write-Host "Importing Actions secrets into $repo"
& gh secret set --repo $repo --app actions --env-file $envFile
if ($LASTEXITCODE -ne 0) { throw 'Secret import failed. Some secrets may already have been updated.' }
Write-Host 'Secret import completed.'
