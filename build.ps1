$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Join-Path $PSScriptRoot "UUAutoPaste.cs"
$manifest = Join-Path $PSScriptRoot "UUAutoPaste.manifest"
$out = Join-Path $PSScriptRoot "UUAutoPaste.exe"

& $csc /nologo /optimize+ /codepage:65001 /platform:x64 /target:winexe /win32manifest:$manifest /out:$out `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll $src

if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
Write-Output "Built: $out"
