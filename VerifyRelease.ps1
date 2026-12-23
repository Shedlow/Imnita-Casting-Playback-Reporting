# Compare the exact public asset with the locally rehearsed ZIP before catalog publication.
param([string]$Tag)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$project = [xml](Get-Content src/Imnita.CastingPlaybackReporting.csproj -Raw)
$version = $project.Project.PropertyGroup.Version
if (!$Tag) { $Tag = "v$version" }
if ($Tag -cne "v$version" -or $version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Unexpected release tag' }
$name = 'Imnita.CastingPlaybackReporting'
$zip = "$name-$version.zip"
$base = 'https://github.com/Shedlow/Imnita-Casting-Playback-Reporting/releases/download'
$url = "$base/$Tag/$zip"
$local = (Get-Content dist/manifest.json -Raw | ConvertFrom-Json)[0]
if ($local.guid -ne '01a2a091-9cb7-7c55-93d4-e8a71b12e0c9' -or
    $local.name -cne 'Imnita Casting Playback Reporting' -or
    $local.versions[0].version -ne $version -or $local.versions[0].targetAbi -ne '12.4.0.0') {
    throw 'Unexpected package identity or ABI'
}
$stage = New-Item -Type Directory -Path "dist/verify-$(New-Guid)"
$download = Join-Path $stage $zip
Invoke-WebRequest $url -OutFile $download
if ((Get-FileHash $download).Hash -ne (Get-FileHash "dist/$zip").Hash -or
    (Get-FileHash $download -Algorithm MD5).Hash -ne $local.versions[0].checksum) { throw 'Release hash mismatch' }
$archive = [IO.Compression.ZipFile]::OpenRead($download)
try {
    if ($archive.Entries.Count -ne 1 -or $archive.Entries[0].FullName -cne "$name.dll") { throw 'Unexpected release contents' }
} finally { $archive.Dispose() }
Expand-Archive $download -DestinationPath "$stage/package"
$dll = Join-Path $stage "package/$name.dll"
$assembly = [Reflection.AssemblyName]::GetAssemblyName($dll)
if ($assembly.Name -cne $name -or $assembly.Version.ToString() -ne $version -or
    (Get-FileHash $dll).Hash -ne (Get-FileHash "src/bin/Release/net10.0/$name.dll").Hash) { throw 'Assembly mismatch' }
[pscustomobject]@{Version=$version; SourceUrl=$url; SHA256=(Get-FileHash $download).Hash; Checksum=$local.versions[0].checksum}
