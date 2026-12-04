param([string]$CompilerPath = (Join-Path $PSScriptRoot '..\.tools\roslyn\tasks\net472\csc.exe'))
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$refs = Join-Path $root 'refs'
$tests = [IO.Path]::GetFullPath((Join-Path $root '..\tests\mod'))
$bin = Join-Path $root 'bin'
if (!(Test-Path (Join-Path $bin 'WorldLink.dll'))) { throw 'Run Build.ps1 first.' }
function Compile([string]$name, [string[]]$sources, [string]$target='exe', [string[]]$extra=@()) {
    $out = Join-Path $bin ($name + '.' + $(if($target -eq 'library'){'dll'}else{'exe'}))
    $opts = @('/nologo',('/target:'+$target),'/langversion:12','/nostdlib+','/unsafe+',('/out:"'+$out+'"'))
    $references = @(Get-ChildItem $refs -Filter '*.dll' | ForEach-Object { '/reference:"'+$_.FullName+'"' })
    $references += @($extra | ForEach-Object { '/reference:"'+$_+'"' })
    $rsp = Join-Path $bin ($name+'.rsp')
    $opts + $references + @($sources | ForEach-Object { '"'+$_+'"' }) | Set-Content $rsp -Encoding UTF8
    & $CompilerPath ('@'+$rsp)
    if($LASTEXITCODE -ne 0){throw "Compilation failed: $name"}
}
# The fixture is a separate test-only copy. The supplied game assembly is never edited.
Compile 'NormalizeFixture' @((Join-Path $tests 'Support\NormalizeFixture.cs'))
Copy-Item (Join-Path $refs 'Mono.Cecil.dll') $bin -Force
New-Item -ItemType Directory (Join-Path $root 'testrefs') -Force | Out-Null
& (Join-Path $bin 'NormalizeFixture.exe') (Join-Path $refs 'Assembly-CSharp.dll') (Join-Path $root 'testrefs\Assembly-CSharp.dll')
if($LASTEXITCODE -ne 0){throw 'Test fixture preparation failed'}
$plugin = Join-Path $bin 'WorldLink.dll'
$web = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'System.Web.Extensions.dll'
Compile 'TestWireCodec' @((Join-Path $tests 'Support\PartyWireCodec.cs')) 'library' @($plugin,$web)
foreach($name in @('RecruitSongChecks','LobbyRecruitChecks','LiveScoreChecks','ProtocolChecks','TransportChecks','HookInstallationChecks','ReadyInfoChecks')) {
    Compile $name @((Join-Path $tests ($name+'.cs'))) 'exe' @($plugin,(Join-Path $bin 'TestWireCodec.dll'),$web)
    & (Join-Path $bin ($name+'.exe')) | Tee-Object (Join-Path $bin ($name+'.log'))
    if($LASTEXITCODE -ne 0){throw "Test failed: $name"}
}
Write-Output 'All seven managed regression suites passed. Native game verification is still required.'
