<#
.SYNOPSIS
  Round-trip regression test for hkxPoser's animation read/write (no UI).

.DESCRIPTION
  For each sample (win32 .hkx, as produced by hct.exe):
    hkdump-bin -> a.bin -> AnimTool resave (hka.cs Load/Save) -> b.bin
    -> hkconv (same as File > Save) -> c.hkx -> hct -> hkdump-bin -> c.bin
  then compares a.bin and c.bin numerically.
  Uses the Havok tools in Debug\bin (HCT 2010.2 x64 must be installed).

.EXAMPLE
  .\tests\run-roundtrip.ps1
  .\tests\run-roundtrip.ps1 -Samples 'D:\util\hkxPoser-sse-002\win32' -Count 10
#>
param(
    [string]$Samples = 'D:\util\hkxPoser-sse-002\win32',
    [int]$Count = 5
)

$ErrorActionPreference = 'Stop'
$root  = Split-Path -Parent $PSScriptRoot
$src   = Join-Path $root 'hkxPoser'
$bin   = Join-Path $root 'Debug\bin'
$out   = Join-Path $PSScriptRoot 'out'
$work  = Join-Path $out 'work'
New-Item -ItemType Directory -Force $work | Out-Null

# --- build AnimTool with Roslyn csc ---------------------------------------
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$csc = & $vswhere -latest -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
$pkg = Join-Path $root 'packages'
$refs = @(
    "$pkg\SharpDX.4.2.0\lib\net45\SharpDX.dll",
    "$pkg\SharpDX.Mathematics.4.2.0\lib\net45\SharpDX.Mathematics.dll"
)
$tool = Join-Path $out 'AnimTool.exe'
& $csc /nologo /target:exe /out:$tool ($refs | ForEach-Object { "/r:$_" }) `
    (Join-Path $PSScriptRoot 'AnimTool\*.cs') (Join-Path $src 'hka.cs') (Join-Path $src 'extensions\*.cs')
if ($LASTEXITCODE -ne 0) { throw 'AnimTool build failed.' }
$refs | ForEach-Object { Copy-Item $_ $out -Force }

& $tool selftest
if ($LASTEXITCODE -ne 0) { throw 'Transform/Euler selftest failed.' }

function Invoke-Tool($exe, [string]$in, [string]$outFile) {
    # call operator, not Start-Process: the Havok tools crash (0xC0000417) without a real console
    # the tools print progress on stderr; don't let PowerShell 5.1 treat it as an error
    $ErrorActionPreference = 'Continue'
    # hct.exe reads win32.hko / amd64.hko from the current directory
    Push-Location (Split-Path -Parent $bin)
    try { $log = & $exe $in -o $outFile 2>&1 | ForEach-Object { "$_" } } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $outFile)) {
        throw "$([IO.Path]::GetFileName($exe)) failed ($LASTEXITCODE): $($log -join ' ')"
    }
}

# --- run samples -----------------------------------------------------------
$files = Get-ChildItem $Samples -Filter *.hkx | Sort-Object Name | Select-Object -First $Count
$fail = 0
foreach ($f in $files) {
    $n = $f.BaseName
    $a = Join-Path $work "$n.a.bin"; $b = Join-Path $work "$n.b.bin"
    $c = Join-Path $work "$n.c.hkx"; $cw = Join-Path $work "$n.c.win32.hkx"; $cb = Join-Path $work "$n.c.bin"
    try {
        Remove-Item $a, $b, $c, $cw, $cb -ErrorAction SilentlyContinue
        Invoke-Tool "$bin\hkdump-bin.exe" $f.FullName $a
        & $tool resave $a $b;  if ($LASTEXITCODE) { throw 'resave failed' }
        Invoke-Tool "$bin\hkconv.exe" $b $c
        Invoke-Tool "$bin\hct.exe" $c $cw
        Invoke-Tool "$bin\hkdump-bin.exe" $cw $cb
        $info = & $tool info $a
        $cmp = & $tool compare $a $cb
        $ok = $LASTEXITCODE -eq 0
        if (-not $ok) { $fail++ }
        '{0,-4} {1,-40} {2} | {3}' -f ($(if ($ok) { 'OK' } else { 'FAIL' })), $n, $info, ($cmp -join ' ')
    } catch {
        $fail++
        'ERR  {0,-40} {1}' -f $n, $_.Exception.Message
    }
}
"--- $($files.Count - $fail)/$($files.Count) passed"
exit $fail
