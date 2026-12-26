<#
.SYNOPSIS
    Writes the text of a GitHub release: .github/release-template.md with the CHANGELOG.md section of the version.
.EXAMPLE
    ./scripts/release-notes.ps1 -Version 2.0.0 -OutFile build/notes.md
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$OutFile, [string]$Repo = 'xKleja/somike')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$changelog = (Get-Content "$root/CHANGELOG.md" -Raw).Replace("`r`n", "`n")
# From the heading of the version to the next version or the links at the end.
$pattern = '(?ms)^## \[' + [regex]::Escape($Version) + '\] - (\S+)[^\n]*\n(.*?)(?=^## \[|^\[[^\]]+\]: |\z)'
$section = [regex]::Match($changelog, $pattern)
if (-not $section.Success) { throw "CHANGELOG.md has no dated section for $Version" }
$date = $section.Groups[1].Value
if ($date -notmatch '^\d{4}-\d\d-\d\d$') { throw "The section for $Version has no date: $date" }
$notes = (Get-Content "$root/.github/release-template.md" -Raw).Replace("`r`n", "`n")
$notes = $notes.Replace('{{CHANGES}}', $section.Groups[2].Value.Trim()).Replace('{{VERSION}}', $Version).Replace('{{REPO}}', $Repo)
# GitHub shows line breaks in release notes and resolves no relative links there.
$notes = $notes -replace '(?<=\S)\n *(?=\S)(?![-#|>]|\d+\. )', ' '
$notes = $notes -replace '\]\((?!https?:|#)', "](https://github.com/$Repo/blob/v$Version/"
Set-Content $OutFile $notes.TrimEnd() -Encoding utf8
