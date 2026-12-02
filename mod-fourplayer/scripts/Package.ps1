param([string]$Version = '2.1.0-fourplayer.13')
$ErrorActionPreference = 'Stop'
if($Version -notmatch '^[A-Za-z0-9._-]+$'){throw 'Invalid package version'}
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory $dist -Force | Out-Null
$zip = Join-Path $dist ('Nyanlink-next-'+$Version+'.zip')
if(Test-Path -LiteralPath $zip){throw 'Package already exists; preserve or rename it before retrying.'}
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$items = @{'Mods/WorldLink.dll'='bin\WorldLink.dll';'WorldLink.toml'='config\WorldLink.toml';'LICENSE'='LICENSE'}
foreach($path in $items.Values){if(!(Test-Path (Join-Path $root $path))){throw "Missing package input: $path"}}
$archive = [IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
try { foreach($name in $items.Keys){[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $root $items[$name]),$name,[IO.Compression.CompressionLevel]::Optimal)|Out-Null} }
finally {$archive.Dispose()}
Get-FileHash $zip -Algorithm SHA256
