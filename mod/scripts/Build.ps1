param(
    [string]$ReferencesDirectory = (Join-Path $PSScriptRoot '..\refs'),
    [string]$CompilerPath = (Join-Path $PSScriptRoot '..\.tools\roslyn\tasks\net472\csc.exe')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (!(Test-Path -LiteralPath $CompilerPath)) { throw 'Compiler not found. Run scripts/Prepare-Compiler.ps1 or pass -CompilerPath.' }
foreach ($name in @('mscorlib.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','MelonLoader.dll','0Harmony.dll','Tomlet.dll','UnityEngine.CoreModule.dll','UnityEngine.UI.dll','Unity.TextMeshPro.dll','AMDaemon.NET.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $ReferencesDirectory $name))) { throw "Missing reference: $name. See docs/BUILDING.md." }
}
$refs = (Resolve-Path -LiteralPath $ReferencesDirectory).Path
$output = Join-Path $root 'bin\WorldLink.dll'
New-Item -ItemType Directory -Path (Split-Path $output) -Force | Out-Null
$options = @('/nologo','/target:library','/langversion:12','/unsafe+','/nostdlib+','/optimize+','/deterministic+','/nullable:annotations',('/out:"' + $output + '"'))
$references = Get-ChildItem -LiteralPath $refs -Filter '*.dll' | ForEach-Object { '/reference:"' + $_.FullName + '"' }
# Compile the same production files as WorldLink.csproj; SDK implicit usings are
# emitted explicitly for this SDK-free validation path.
$generated = Join-Path $root 'bin\ValidationBuildInfo.cs'
@'
global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
namespace WorldLink { public static partial class BuildInfo {
 public const string Version = "2.1.0.14";
 public const string GitVersion = "2.1.0-fourplayer.14";
 public const string BuildDate = "2026-12-05";
} }
'@ | Set-Content $generated -Encoding UTF8
$files = @(Get-ChildItem $root -Filter '*.cs' | Where-Object Name -ne 'BuildInfo.g.cs') + @(Get-ChildItem (Join-Path $root 'WorldLink') -Recurse -Filter '*.cs') + @(Get-ChildItem (Join-Path $root 'Properties') -Filter '*.cs')
$sources = @($files | ForEach-Object { '"' + $_.FullName + '"' }) + @('"' + $generated + '"')
$rsp = Join-Path $root 'bin\build.rsp'
$options + $references + $sources | Set-Content -LiteralPath $rsp -Encoding UTF8
& $CompilerPath ('@' + $rsp)
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Get-FileHash -LiteralPath $output -Algorithm SHA256
