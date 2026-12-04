$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$tools = Join-Path $root '.tools'
New-Item -ItemType Directory -Path $tools -Force | Out-Null
$package = Join-Path $tools 'microsoft.net.compilers.toolset.4.12.0.nupkg'
$url = 'https://api.nuget.org/v3-flatcontainer/microsoft.net.compilers.toolset/4.12.0/microsoft.net.compilers.toolset.4.12.0.nupkg'
Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $package -TimeoutSec 180
Add-Type -AssemblyName System.IO.Compression.FileSystem
$destination = Join-Path $tools 'roslyn'
if (Test-Path -LiteralPath $destination) { throw 'Compiler directory already exists; inspect it before replacing.' }
[IO.Compression.ZipFile]::ExtractToDirectory($package, $destination)
Write-Output 'Microsoft compiler 4.12.0 prepared from the official NuGet package.'
Get-FileHash -LiteralPath $package -Algorithm SHA256
