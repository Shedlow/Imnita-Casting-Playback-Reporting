param(
  [string]$Version,
  [uri]$Feed = 'http://127.0.0.1:18968/'
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (!$Feed.IsLoopback -or $Feed.Scheme -ne 'http') { throw 'Use a local rehearsal feed' }
$project = [xml](Get-Content src/Imnita.CastingPlaybackReporting.csproj -Raw)
if (!$Version) { $Version = $project.Project.PropertyGroup.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Expected four version components' }
dotnet build src -c Release --no-restore "-p:Version=$Version"
if ($LASTEXITCODE) { throw 'Build failed' }
$name = 'Imnita.CastingPlaybackReporting'
$file = "src/bin/Release/net10.0/$name.dll"
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $file))
if ($assembly.Name -ne $name -or $assembly.Version.ToString() -ne $Version) { throw 'Assembly mismatch' }
# Inspect the emitted reference too, including incremental builds.
$stream = [IO.File]::OpenRead((Resolve-Path $file))
try {
  $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
  $reader = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
  $refs = @(foreach ($handle in $reader.AssemblyReferences) {
    $ref = $reader.GetAssemblyReference($handle)
    if ($reader.GetString($ref.Name) -eq 'Jellyfin.Api') { $ref.Version.ToString() }
  })
  if ($refs.Count -ne 1 -or $refs[0] -ne '1.0.0.0') { throw 'Incompatible Jellyfin.Api assembly reference' }
} finally {
  if ($pe) { $pe.Dispose() }
  $stream.Dispose()
}
New-Item -Type Directory -Force dist | Out-Null
$zip = "$name-$Version.zip"
Compress-Archive $file "dist/$zip" -Force
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path "dist/$zip"))
try {
  if ($archive.Entries.Count -ne 1 -or $archive.Entries[0].FullName -ne "$name.dll") { throw 'Archive mismatch' }
} finally { $archive.Dispose() }
$release = @{
  version=$Version
  targetAbi='12.4.0.0'
  changelog='Optional dashboard labels and Moonfin Google Cast compatibility. Restore the previous package and matching XML offline to roll back.'
  sourceUrl=[uri]::new($Feed,$zip).AbsoluteUri
  checksum=(Get-FileHash "dist/$zip" -Algorithm MD5).Hash.ToLowerInvariant()
  timestamp=[datetime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
}
Copy-Item -LiteralPath 'imnita-casting.png' -Destination 'dist/imnita-casting.png'
$plugin = @{
  imageUrl=[uri]::new($Feed,'imnita-casting.png').AbsoluteUri
  guid='01a2a091-9cb7-7c55-93d4-e8a71b12e0c9'
  name='Imnita Casting Playback Reporting'
  description='Optional dashboard labels, Cast playback compatibility and private diagnostics.'
  overview='Report inferred Moonfin Google Cast playback.'
  owner='Shedlow'
  category='General'
  versions=@($release)
}
ConvertTo-Json -InputObject @($plugin) -Depth 6 | Set-Content dist/manifest.json -Encoding utf8
