<#
.SYNOPSIS
  Builds, packages and publishes a Skalda milestone (pre-release) on GitHub.

.DESCRIPTION
  1. Checks the tools: .NET SDK, git, GitHub CLI (gh). git and gh are installed silently with winget when missing
     (or, without winget, from their portable archives into %LOCALAPPDATA%\Skalda\tools).
  2. Makes sure GitHub is connected: an existing gh session, else a Git Credential Manager / GitHub Desktop token,
     else `gh auth login --web` (a browser opens; the script waits until you confirm there).
  3. Creates the GitHub repository (if it does not exist), initializes git, sets the remote.
  4. Builds, runs the tests, publishes the app and zips it, builds the web installer around that zip.
  5. Always refreshes BOTH ./dist/Skalda.Setup-v<version>-win-x64.exe and the fixed-name copy ./dist/latest/Skalda.Setup.exe.
  6. Commits (if needed), tags v<version>, pushes main and the tag, creates/updates the GitHub release with the notes from
     CHANGELOG.md and uploads the installer, the zip and SHA256SUMS.txt.

  Re-running is safe: every step checks what is already done.

.PARAMETER Version
  Defaults to <Version> in Directory.Build.props, for example 0.1.0-pre-alpha.1. A version with a hyphen is a pre-release.
.PARAMETER Visibility
  public (default) or private. The web installer downloads from the release page, so private repositories only work for
  people who are signed in to GitHub with access.
.PARAMETER CommitMessage  Message for the release commit (default: "Release v<version>"). Only used when the working tree has changes.
.PARAMETER SkipTests    Do not run the unit tests (not recommended).
.PARAMETER RunUiTests   Also run the UI tests (needs an unlocked desktop; leave mouse and keyboard alone).
.PARAMETER NoPublish    Build and package only: no git commit, push, tag or GitHub release.
.PARAMETER Force        Overwrite an existing tag/release of the same version.
.EXAMPLE
  .\scripts\release-milestone.ps1 -Version 0.1.0-pre-alpha.1
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$RepoName = 'skalda',
    [string]$CommitMessage,
    [ValidateSet('public', 'private')][string]$Visibility = 'public',
    [switch]$SkipTests,
    [switch]$RunUiTests,
    [switch]$NoPublish,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
Set-Location $Root
$Dist = Join-Path $Root 'dist'
$ToolsDir = Join-Path $env:LOCALAPPDATA 'Skalda\tools'

function Step($text) { Write-Host ''; Write-Host "==> $text" -ForegroundColor Cyan }
function Info($text) { Write-Host "    $text" -ForegroundColor Gray }
function Fail($text) { Write-Host "ERROR: $text" -ForegroundColor Red; exit 1 }

function Invoke-Native {
    # Runs a native command, throws on a non-zero exit code. Output goes to the console.
    param([string]$Exe, [string[]]$Arguments)
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'   # git/gh print progress on stderr
    try {
        & $Exe @Arguments 2>&1 | ForEach-Object {
            if ($_ -is [System.Management.Automation.ErrorRecord]) { Write-Host $_.ToString() } else { $_ }
        }
    } finally { $ErrorActionPreference = $prev }
    if ($LASTEXITCODE -ne 0) { throw "'$Exe $($Arguments -join ' ')' failed with exit code $LASTEXITCODE" }
}

function Update-SessionPath {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
    foreach ($extra in @((Join-Path $ToolsDir 'gh\bin'), (Join-Path $ToolsDir 'git\cmd'))) {
        if ((Test-Path $extra) -and ($env:Path -notlike "*$extra*")) { $env:Path = "$extra;$env:Path" }
    }
}

function Test-Tool($name) { return [bool](Get-Command $name -ErrorAction SilentlyContinue) }

# --------------------------------------------------------------------------- tools

function Install-PortableGh {
    Info 'Downloading the portable GitHub CLI...'
    $release = Invoke-RestMethod 'https://api.github.com/repos/cli/cli/releases/latest' -Headers @{ 'User-Agent' = 'skalda-release' }
    $asset = $release.assets | Where-Object { $_.name -like 'gh_*_windows_amd64.zip' } | Select-Object -First 1
    if (-not $asset) { throw 'Could not find the gh portable archive.' }
    $zip = Join-Path $env:TEMP $asset.name
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -UseBasicParsing
    $target = Join-Path $ToolsDir 'gh'
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    Expand-Archive $zip -DestinationPath $target -Force
    Remove-Item $zip -Force
}

function Install-PortableGit {
    Info 'Downloading portable Git for Windows...'
    $release = Invoke-RestMethod 'https://api.github.com/repos/git-for-windows/git/releases/latest' -Headers @{ 'User-Agent' = 'skalda-release' }
    $asset = $release.assets | Where-Object { $_.name -like 'PortableGit-*-64-bit.7z.exe' } | Select-Object -First 1
    if (-not $asset) { throw 'Could not find the PortableGit archive.' }
    $sfx = Join-Path $env:TEMP $asset.name
    Invoke-WebRequest $asset.browser_download_url -OutFile $sfx -UseBasicParsing
    $target = Join-Path $ToolsDir 'git'
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    & $sfx -o"$target" -y | Out-Null
    $sfxExit = $LASTEXITCODE
    Remove-Item $sfx -Force
    if ($sfxExit -ne 0) { throw "PortableGit SFX extraction failed with exit code $sfxExit" }
}

function Confirm-Tool($command, $wingetId, [scriptblock]$portable) {
    if (Test-Tool $command) { Info "$command found: $((Get-Command $command).Source)"; return }
    Info "$command is not installed; installing it."
    if (Test-Tool 'winget') {
        & winget install --id $wingetId -e --silent --accept-package-agreements --accept-source-agreements
        Update-SessionPath
    }
    if (-not (Test-Tool $command)) {
        Info "winget did not provide $command; trying the portable archive."
        & $portable
        Update-SessionPath
    }
    if (-not (Test-Tool $command)) { Fail "Could not install $command. Install it manually and run the script again." }
    Info "$command installed."
}

# --------------------------------------------------------------------------- github

function Test-GhSession {
    & gh auth status *> $null
    return ($LASTEXITCODE -eq 0)
}

function Use-StoredGitHubCredential {
    # Git Credential Manager / GitHub Desktop keep a token for github.com; reuse it for gh in this session only.
    try {
        $env:GIT_TERMINAL_PROMPT = '0'
        $answer = "protocol=https`nhost=github.com`n`n" | & git -c credential.interactive=never credential fill 2>$null
        $password = ($answer | Where-Object { $_ -like 'password=*' } | Select-Object -First 1)
        if (-not $password) { return $false }
        $env:GH_TOKEN = $password.Substring('password='.Length)
        & gh api user --jq .login *> $null
        if ($LASTEXITCODE -eq 0) { return $true }
        Remove-Item Env:GH_TOKEN -ErrorAction SilentlyContinue
    } catch { Remove-Item Env:GH_TOKEN -ErrorAction SilentlyContinue }
    return $false
}

function Confirm-GitHubLogin {
    if (Test-GhSession) { Info 'GitHub is connected (existing gh session).'; return }
    if (Use-StoredGitHubCredential) { Info 'GitHub is connected (stored Git Credential Manager / GitHub Desktop sign-in).'; return }
    Write-Host ''
    Write-Host 'GitHub is not connected yet. A browser window opens: sign in and confirm the one-time code there.' -ForegroundColor Yellow
    Write-Host 'The script continues by itself when you are done.' -ForegroundColor Yellow
    & gh auth login --web --hostname github.com --git-protocol https --scopes 'repo,workflow'
    if (-not (Test-GhSession)) { Fail 'GitHub sign-in was not completed.' }
    Info 'GitHub is connected.'
}

# --------------------------------------------------------------------------- start

if (-not $Version) {
    $props = Get-Content (Join-Path $Root 'Directory.Build.props') -Raw
    if ($props -match '<Version>([^<]+)</Version>') { $Version = $Matches[1] } else { Fail 'No -Version given and none found in Directory.Build.props.' }
}
$Version = $Version.TrimStart('v')
$Tag = "v$Version"
$IsPrerelease = $Version.Contains('-')
$ZipName = "Skalda-$Tag-win-x64.zip"
$SetupName = "Skalda.Setup-$Tag-win-x64.exe"
Write-Host "Skalda release $Tag ($(if ($IsPrerelease) { 'pre-release' } else { 'release' }))" -ForegroundColor Green

Step 'Checking the tools'
Update-SessionPath
if (-not (Test-Tool 'dotnet')) { Fail '.NET SDK 10 is required (https://dotnet.microsoft.com/download).' }
Info ".NET SDK $(& dotnet --version)"

$Owner = $null
if (-not $NoPublish) {
    Confirm-Tool 'git' 'Git.Git' { Install-PortableGit }
    Confirm-Tool 'gh' 'GitHub.cli' { Install-PortableGh }
    Step 'Connecting to GitHub'
    Confirm-GitHubLogin
    $Owner = (& gh api user --jq .login).Trim()
    Info "Signed in as $Owner"
}

# --------------------------------------------------------------------------- build and test

Step 'Building (Release)'
Invoke-Native 'dotnet' @('build', 'Skalda.sln', '-c', 'Release', "--nologo", '-v', 'q', "-p:Version=$Version")

if (-not $SkipTests) {
    Step 'Running the unit tests'
    foreach ($project in @('tests/Skalda.Core.Tests', 'tests/Skalda.ViewModels.Tests', 'tests/Skalda.Setup.Tests')) {
        Invoke-Native 'dotnet' @('test', $project, '-c', 'Release', '--nologo', '-v', 'q')
    }
    if ($RunUiTests) {
        Step 'Running the UI tests (do not touch the mouse or keyboard)'
        Invoke-Native 'dotnet' @('test', 'tests/Skalda.UI.Tests', '-c', 'Release', '--nologo', '-v', 'q')
    }
}

# --------------------------------------------------------------------------- package

Step 'Publishing the app (self-contained, ReadyToRun)'
New-Item -ItemType Directory -Path $Dist -Force | Out-Null
$AppDir = Join-Path $Dist 'Skalda'
if (Test-Path $AppDir) { Remove-Item $AppDir -Recurse -Force }
Invoke-Native 'dotnet' @('publish', 'src/Skalda.UI.WinUI', '-c', 'Release', '-o', $AppDir, '--nologo', '-v', 'q', "-p:Version=$Version")
if (-not (Test-Path (Join-Path $AppDir 'Skalda.exe'))) { Fail 'Publishing did not produce Skalda.exe.' }

Step "Zipping the app: $ZipName"
$ZipPath = Join-Path $Dist $ZipName
if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($AppDir, $ZipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$ZipHash = (Get-FileHash $ZipPath -Algorithm SHA256).Hash
Info ("{0:N1} MB  sha256 {1}" -f ((Get-Item $ZipPath).Length / 1MB), $ZipHash)

Step "Building the web installer: $SetupName"
if (-not $Owner) { $Owner = if ($env:SKALDA_GITHUB_OWNER) { $env:SKALDA_GITHUB_OWNER } else { 'OWNER' } }
$PayloadUrl = "https://github.com/$Owner/$RepoName/releases/download/$Tag/$ZipName"
$SetupOut = Join-Path $Dist 'setup-build'
if (Test-Path $SetupOut) { Remove-Item $SetupOut -Recurse -Force }
Invoke-Native 'dotnet' @('publish', 'src/Skalda.Setup', '-c', 'Release', '-o', $SetupOut, '--nologo', '-v', 'q',
    "-p:Version=$Version", "-p:PayloadUrl=$PayloadUrl", "-p:PayloadSha256=$ZipHash")
$SetupPath = Join-Path $Dist $SetupName
$LatestDir = Join-Path $Dist 'latest'
Copy-Item (Join-Path $SetupOut 'Skalda.Setup.exe') $SetupPath -Force
if (-not $NoPublish) {
    New-Item -ItemType Directory -Path $LatestDir -Force | Out-Null
    Copy-Item $SetupPath (Join-Path $LatestDir 'Skalda.Setup.exe') -Force   # always refreshed on publish: the fixed-name copy
}
Remove-Item $SetupOut -Recurse -Force
Info ("{0}  {1:N1} MB" -f $SetupPath, ((Get-Item $SetupPath).Length / 1MB))
if (-not $NoPublish) { Info ("{0}  (fixed-name copy)" -f (Join-Path $LatestDir 'Skalda.Setup.exe')) }

$SumsPath = Join-Path $Dist 'SHA256SUMS.txt'
@(
    "$ZipHash  $ZipName",
    "$((Get-FileHash $SetupPath -Algorithm SHA256).Hash)  $SetupName"
) | Set-Content $SumsPath -Encoding ASCII

if ($NoPublish) {
    Step 'Done (no publish requested)'
    Info "Artifacts are in $Dist"
    exit 0
}

# --------------------------------------------------------------------------- release notes

Step 'Reading the release notes from CHANGELOG.md'
$Changelog = Join-Path $Root 'CHANGELOG.md'
if (-not (Test-Path $Changelog)) { Fail 'CHANGELOG.md is missing.' }
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$lines = [System.IO.File]::ReadAllLines($Changelog, $utf8NoBom)
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match '^##\s*\[' + [regex]::Escape($Version) + '\]') { $start = $i; break } }
if ($start -lt 0) { Fail "CHANGELOG.md has no section '## [$Version]'." }
$end = $lines.Count
for ($i = $start + 1; $i -lt $lines.Count; $i++) { if ($lines[$i] -match '^##\s') { $end = $i; break } }
$notes = ($lines[($start + 1)..($end - 1)] -join "`n").Trim()
$footer = @"


---
**About this build.** Skalda is developed with AI assistance. It is public beta software: keep regular
backups of your notes. The installer downloads ``$ZipName`` from this release and checks its SHA-256 before installing
(per user, no administrator rights). Checksums: see ``SHA256SUMS.txt``.
"@
$NotesPath = Join-Path $Dist 'release-notes.md'
[System.IO.File]::WriteAllText($NotesPath, ($notes + $footer), $utf8NoBom)

# --------------------------------------------------------------------------- repository

Step 'Preparing the GitHub repository'
$Description = 'Skalda: a local-first, offline notes and databases workspace for Windows (WinUI 3, .NET 10). Public Beta. Developed with AI assistance; keep regular backups.'
$ErrorActionPreference = 'Continue'   # native tools write progress to stderr; PS 5.1 would turn that into errors
& gh repo view "$Owner/$RepoName" --json name *> $null
if ($LASTEXITCODE -ne 0) {
    Info "Creating $Owner/$RepoName ($Visibility)"
    Invoke-Native 'gh' @('repo', 'create', "$Owner/$RepoName", "--$Visibility", '--description', $Description)
} else {
    Info "$Owner/$RepoName already exists."
}
& gh auth setup-git *> $null

if (-not (Test-Path (Join-Path $Root '.git'))) {
    Info 'Initializing git'
    Invoke-Native 'git' @('init', '-b', 'main')
}
$remotes = & git remote
if ($remotes -notcontains 'origin') { Invoke-Native 'git' @('remote', 'add', 'origin', "https://github.com/$Owner/$RepoName.git") }

if (-not (& git config user.name)) {
    $me = & gh api user | ConvertFrom-Json
    $name = if ($me.name) { $me.name } else { $me.login }
    Invoke-Native 'git' @('config', 'user.name', $name)
    Invoke-Native 'git' @('config', 'user.email', "$($me.id)+$($me.login)@users.noreply.github.com")
}

# If the repository already has history (an earlier release), build on it instead of fighting it.
& git fetch origin main *> $null
$hasHead = $true
& git rev-parse --verify HEAD *> $null
if ($LASTEXITCODE -ne 0) { $hasHead = $false }
& git rev-parse --verify origin/main *> $null
$remoteHasMain = ($LASTEXITCODE -eq 0)
if (-not $hasHead -and $remoteHasMain) {
    Info 'Continuing from origin/main (the working tree is kept as it is).'
    Invoke-Native 'git' @('reset', 'origin/main')
}

$dirty = & git status --porcelain
if ($dirty) {
    Info 'Committing the working tree'
    Invoke-Native 'git' @('add', '-A')
    if (-not $CommitMessage) { $CommitMessage = "Release $Tag" }
    Invoke-Native 'git' @('commit', '-m', $CommitMessage)
} else {
    Info 'Nothing to commit.'
}
& git branch -M main
$ErrorActionPreference = 'Stop'

# --------------------------------------------------------------------------- tag, push, release

Step "Tagging $Tag and pushing"
$tagExists = [bool](& git tag --list $Tag)
if ($tagExists -and -not $Force) {
    $tagCommit = (& git rev-list -n 1 $Tag).Trim()
    $headCommit = (& git rev-parse HEAD).Trim()
    if ($tagCommit -ne $headCommit) { Fail "Tag $Tag already points to another commit. Use -Force to move it." }
} else {
    if ($tagExists) { Invoke-Native 'git' @('tag', '-d', $Tag) }
    Invoke-Native 'git' @('tag', '-a', $Tag, '-m', "Skalda $Version")
}
Invoke-Native 'git' @('push', '-u', 'origin', 'main')
if ($Force) { Invoke-Native 'git' @('push', 'origin', $Tag, '--force') } else { Invoke-Native 'git' @('push', 'origin', $Tag) }

Step "Publishing the GitHub release $Tag"
$assets = @($SetupPath, $ZipPath, $SumsPath)
$fixedCopy = Join-Path $Dist 'Skalda.Setup.exe'
Copy-Item (Join-Path $LatestDir 'Skalda.Setup.exe') $fixedCopy -Force
$assets += $fixedCopy
$ErrorActionPreference = 'Continue'
& gh release view $Tag --repo "$Owner/$RepoName" *> $null
$ErrorActionPreference = 'Stop'
$ReleaseTitle = if ($Version -like '*-beta*') { "Skalda v$Version $([char]0x2014) Public Beta" } else { "Skalda v$Version" }
if ($LASTEXITCODE -eq 0) {
    Info 'The release exists: updating notes and assets.'
    Invoke-Native 'gh' (@('release', 'upload', $Tag, '--repo', "$Owner/$RepoName", '--clobber') + $assets)
    Invoke-Native 'gh' @('release', 'edit', $Tag, '--repo', "$Owner/$RepoName", '--notes-file', $NotesPath, '--title', $ReleaseTitle)
} else {
    $args2 = @('release', 'create', $Tag, '--repo', "$Owner/$RepoName", '--title', $ReleaseTitle, '--notes-file', $NotesPath, '--verify-tag')
    if ($IsPrerelease) { $args2 += '--prerelease' }
    Invoke-Native 'gh' ($args2 + $assets)
}
Remove-Item $fixedCopy -Force

$url = (& gh release view $Tag --repo "$Owner/$RepoName" --json url --jq .url).Trim()
Step 'Done'
Write-Host "Release:   $url" -ForegroundColor Green
Write-Host "Installer: $SetupPath" -ForegroundColor Green
Write-Host "Fixed copy: $(Join-Path $LatestDir 'Skalda.Setup.exe')" -ForegroundColor Green
