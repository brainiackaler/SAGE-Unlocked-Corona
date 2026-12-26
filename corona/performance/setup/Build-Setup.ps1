param(
    [Parameter(Mandatory = $true)][string]$LoaderPath,
    [switch]$Verify,
    [switch]$LayoutOnly,
    [string]$GameFile,
    [string]$OriginalBridge
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$base = (Get-Item -LiteralPath "$PSScriptRoot\..\..").FullName
$build = Join-Path $base 'build'
$out = Join-Path $build 'performance'
[void][IO.Directory]::CreateDirectory($out)
$loader = (Resolve-Path -LiteralPath $LoaderPath).Path
if ((Get-FileHash -LiteralPath $loader).Hash -ne '646E70E3881917B4927F22840C4A8918A0BE89AD9061D85454DFD7D9EC20B502') {
    throw 'Expected the tested SAGE Unlocked 1.9.5 D3D9 loader'
}
$bridge = Join-Path $build 'SAGECorona.1.2.dll'
$core = Join-Path $build 'CnCFpsUnlocker.dll'
foreach ($file in $bridge, $core) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw 'Run corona\Build.ps1 first' }
}
$flags = @(
    '/nologo', '/platform:x86', '/codepage:65001', '/optimize+', '/r:System.Core.dll',
    '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    "/win32manifest:$PSScriptRoot\App.manifest", "/resource:$loader,d3d9.dll",
    "/resource:$bridge,CnCFpsUnlocker.dll", "/resource:$core,CnCFpsUnlocker.original.dll",
    "/resource:$PSScriptRoot\Fresh.ini,SAGEUnlocked.ini",
    "$PSScriptRoot\Update.cs", "$PSScriptRoot\Window.cs"
)
$setup = Join-Path $out 'SAGE-Performance-1.2.exe'
& $compiler /target:winexe "/out:$setup" @flags
if ($LASTEXITCODE -ne 0) { throw 'Cannot build the 1.2 installer' }
Write-Output "Built $setup"
if ($Verify -or $LayoutOnly) {
    if (-not $LayoutOnly -and (-not $GameFile -or -not $OriginalBridge)) { throw 'Supply a 1.12 game file and the original 1.2 bridge for isolated verification' }
    $test = Join-Path $out 'SetupTest.exe'
    & $compiler /target:exe /main:RenderSetup.SetupTest "/out:$test" @flags "$PSScriptRoot\SetupTest.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Cannot build setup tests' }
    if ($LayoutOnly) {
        & $test --layout $out
        if ($LASTEXITCODE -ne 0) { throw 'Setup layout test failed' }
        return
    }
    & $test (Resolve-Path -LiteralPath $GameFile).Path (Resolve-Path -LiteralPath $OriginalBridge).Path $out
    if ($LASTEXITCODE -ne 0) { throw 'Setup tests failed or game is active' }
}
