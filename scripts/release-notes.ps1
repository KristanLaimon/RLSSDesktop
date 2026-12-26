param(
    [Parameter(Mandatory)]
    [string]$Tag,
    [string]$Changelog = (Join-Path $PSScriptRoot '../CHANGELOG.md')
)

$ErrorActionPreference = 'Stop'
$tagPattern = '\Av(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-(?<prerelease>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z'
if ($Tag -cnotmatch $tagPattern -or ($Matches.prerelease -split '\.' -cmatch '\A0[0-9]+\z')) {
    throw "Invalid release tag '$Tag'. Use vMAJOR.MINOR.PATCH with an optional SemVer prerelease suffix."
}

$version = [regex]::Escape($Tag)
$markdown = Get-Content -LiteralPath $Changelog -Raw -Encoding UTF8
$section = [regex]::Match($markdown, "(?ms)^## \[$version\](?:[^\r\n]*)\r?\n(?<notes>.*?)(?=^## |\z)")
if (-not $section.Success -or -not $section.Groups['notes'].Value.Trim()) {
    throw "Add a nonempty '## [$Tag]' section to CHANGELOG.md before tagging this release."
}
$section.Groups['notes'].Value.Trim()
