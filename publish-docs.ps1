<#
.SYNOPSIS
    Publishes the documentation folder (docs\) to the GitHub repository.

.DESCRIPTION
    Stages the PDF files in docs\, creates a commit when something changed and
    pushes the result to the remote repository.

    The script can be run repeatedly:
      - without changes it reports that everything is up to date,
      - a missing upstream branch is created on the first push,
      - an initial commit created by GitHub (for example the license) is merged
        automatically instead of blocking the push.

    Git is located automatically, including the copy that ships with Visual
    Studio, so no PATH entry is required.

.PARAMETER Message
    Commit message. Defaults to "Update documentation".

.PARAMETER Branch
    Branch to publish. Defaults to master.

.EXAMPLE
    .\publish-docs.ps1

.EXAMPLE
    .\publish-docs.ps1 -Message "Add Spanish screenshots"
#>

[CmdletBinding()]
param(
    [string]$Message = "Update documentation",
    [string]$Branch = "master"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Continue"

# ---------------------------------------------------------------------------
# Console output
# ---------------------------------------------------------------------------
function Write-Step { param([string]$Text) Write-Host ""; Write-Host "==> $Text" -ForegroundColor Cyan }
function Write-Ok   { param([string]$Text) Write-Host "    $Text" -ForegroundColor Green }
function Write-Warn { param([string]$Text) Write-Host "    $Text" -ForegroundColor Yellow }
function Write-Fail { param([string]$Text) Write-Host "    $Text" -ForegroundColor Red }

# ---------------------------------------------------------------------------
# Git lookup: PATH first, then the usual installations including Visual Studio
# ---------------------------------------------------------------------------
function Find-Git {
    $command = Get-Command git.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    $candidates = New-Object System.Collections.Generic.List[string]
    $candidates.Add((Join-Path $env:ProgramFiles "Git\cmd\git.exe"))

    if (${env:ProgramFiles(x86)}) {
        $candidates.Add((Join-Path ${env:ProgramFiles(x86)} "Git\cmd\git.exe"))
    }
    if ($env:LOCALAPPDATA) {
        $candidates.Add((Join-Path $env:LOCALAPPDATA "Programs\Git\cmd\git.exe"))
    }

    # Visual Studio ships Git below <year>\<edition>\Common7\IDE\...
    $visualStudio = Join-Path $env:ProgramFiles "Microsoft Visual Studio"
    if (Test-Path $visualStudio) {
        $pattern = Join-Path $visualStudio `
            "*\*\Common7\IDE\CommonExtensions\Microsoft\TeamFoundation\Team Explorer\Git\cmd\git.exe"
        Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | ForEach-Object {
            $candidates.Add($_.FullName)
        }
    }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    return $null
}

$script:gitPath = $null

# Runs git and forwards its output to the console, returns the exit code
function Invoke-Git {
    param([string[]]$Arguments)

    $output = & $script:gitPath @Arguments 2>&1
    $code = $LASTEXITCODE

    foreach ($entry in $output) {
        $text = "$entry".TrimEnd()
        if ($text.Length -gt 0) { Write-Host "    $text" -ForegroundColor DarkGray }
    }
    return $code
}

# ---------------------------------------------------------------------------
# 1. Prerequisites
# ---------------------------------------------------------------------------
$repoRoot = $PSScriptRoot
$docsPath = Join-Path $repoRoot "docs"

Write-Step "Checking prerequisites"

if (-not (Test-Path $docsPath)) {
    Write-Fail "Folder not found: $docsPath"
    exit 1
}

$pdfFiles = @(Get-ChildItem -Path $docsPath -Filter *.pdf -File -ErrorAction SilentlyContinue)
if ($pdfFiles.Count -eq 0) {
    Write-Fail "No PDF files found in $docsPath"
    exit 1
}

$totalMb = ($pdfFiles | Measure-Object -Property Length -Sum).Sum / 1MB
Write-Ok ("Documentation: {0} PDF file(s), {1:N2} MB" -f $pdfFiles.Count, $totalMb)

$script:gitPath = Find-Git
if (-not $script:gitPath) {
    Write-Fail "Git was not found. Install Git or Visual Studio with the Git component."
    exit 1
}
Write-Ok "Git: $($script:gitPath)"

Push-Location $repoRoot
try {

    & $script:gitPath rev-parse --is-inside-work-tree 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Fail "No Git repository in $repoRoot"
        exit 1
    }

    $remoteUrl = (& $script:gitPath remote get-url origin 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $remoteUrl) {
        Write-Fail "No remote 'origin' configured."
        exit 1
    }
    $remoteUrl = "$remoteUrl".Trim()
    $webUrl = $remoteUrl -replace '\.git$', ''
    Write-Ok "Remote: $remoteUrl"

    # -------------------------------------------------------------------
    # 2. Stage the documentation
    # -------------------------------------------------------------------
    Write-Step "Staging docs"

    $code = Invoke-Git @("add", "--", "docs")
    if ($code -ne 0) {
        Write-Fail "git add failed (exit code $code)"
        exit 1
    }

    & $script:gitPath rev-parse --verify HEAD 2>$null | Out-Null
    $hasCommit = ($LASTEXITCODE -eq 0)

    $hasChanges = $true
    if ($hasCommit) {
        & $script:gitPath diff --cached --quiet -- docs 2>$null
        $hasChanges = ($LASTEXITCODE -ne 0)
    }

    # -------------------------------------------------------------------
    # 3. Commit only when something changed
    # -------------------------------------------------------------------
    if ($hasChanges) {
        Write-Step "Creating commit"
        $code = Invoke-Git @("commit", "-m", $Message, "--", "docs")
        if ($code -ne 0) {
            Write-Fail "Commit failed (exit code $code)"
            exit 1
        }
        Write-Ok "Commit created: $Message"
    }
    else {
        Write-Step "No changes in docs"
        Write-Ok "Nothing to commit"
    }

    # -------------------------------------------------------------------
    # 4. Check the remote before pushing
    # -------------------------------------------------------------------
    Write-Step "Contacting remote"

    $env:GIT_TERMINAL_PROMPT = "0"

    $code = Invoke-Git @("ls-remote", "--heads", "origin", $Branch)
    if ($code -ne 0) {
        Write-Fail "The remote repository is not reachable."
        Write-Warn "Create the empty repository at $webUrl and run this script again."
        exit 2
    }

    $remoteHeads = & $script:gitPath ls-remote --heads origin $Branch 2>$null
    $remoteBranchExists = [bool]($remoteHeads -match "refs/heads/$Branch$")

    # GitHub may already hold an initial commit (license, .gitignore). Merge it
    # so that the push is not rejected as non-fast-forward.
    if ($remoteBranchExists -and $hasCommit) {
        $code = Invoke-Git @("fetch", "origin", $Branch)
        if ($code -eq 0) {
            & $script:gitPath merge-base --is-ancestor "origin/$Branch" HEAD 2>$null
            $remoteIsIncluded = ($LASTEXITCODE -eq 0)

            if (-not $remoteIsIncluded) {
                Write-Step "Integrating existing remote commit"
                $mergeArgs = @("merge", "--allow-unrelated-histories", "-X", "ours",
                               "--no-edit", "origin/$Branch")
                $code = Invoke-Git $mergeArgs
                if ($code -ne 0) {
                    Write-Fail "Automatic merge failed. Resolve the conflict manually."
                    exit 3
                }
                Write-Ok "Remote commit merged"
            }
        }
    }

    # -------------------------------------------------------------------
    # 5. Push
    # -------------------------------------------------------------------
    Write-Step "Pushing to origin/$Branch"

    & $script:gitPath rev-parse --abbrev-ref --symbolic-full-name "@{u}" 2>$null | Out-Null
    $hasUpstream = ($LASTEXITCODE -eq 0)

    if ($hasUpstream) {
        $code = Invoke-Git @("push", "origin", $Branch)
    }
    else {
        $code = Invoke-Git @("push", "-u", "origin", $Branch)
    }

    if ($code -ne 0) {
        Write-Fail "Push failed (exit code $code)"
        exit 4
    }

    Write-Step "Finished"
    Write-Ok "Documentation published"
    if ($webUrl -match '^https?://') {
        Write-Ok "$webUrl/tree/$Branch/docs"
    }
}
finally {
    Pop-Location
}
