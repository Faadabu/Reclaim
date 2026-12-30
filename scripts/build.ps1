# Run from a Windows x64 developer shell with Blood 0.0.28 and LLVM available.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:BLOOD_CPU = 'generic'
$bin = Join-Path $root 'build'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$engine = Join-Path $bin 'Reclaim.Engine.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
function Assert-ExitCode {
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE" }
}
Push-Location $root
try {
    Push-Location engine
    try {
        blood check
        Assert-ExitCode
        blood lint
        Assert-ExitCode
        blood test
        Assert-ExitCode
        blood build -o $engine
        Assert-ExitCode
    } finally { Pop-Location }
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:build\Reclaim.exe windows\*.cs
    Assert-ExitCode
    & $csc /nologo /platform:x64 /out:build\HostTest.exe windows\Source.cs windows\Recovery.cs tests\HostTest.cs
    Assert-ExitCode
    python tests\check.py $engine
    Assert-ExitCode
    $fixture = Join-Path $bin ("test-" + [guid]::NewGuid() + ".img")
    python tests\fixture.py $engine $fixture
    Assert-ExitCode
    try {
        & .\build\HostTest.exe $engine $fixture
        Assert-ExitCode
        $ui = Start-Process -FilePath .\build\Reclaim.exe -ArgumentList @('--test-image', ('"' + $fixture + '"')) -PassThru
        if (-not $ui.WaitForExit(45000)) {
            $ui.Kill()
            throw 'Desktop smoke test timed out'
        }
        if ($ui.ExitCode -ne 0) { throw 'Desktop scan or preview failed' }
        Write-Host 'Desktop start, image scan, selection and preview passed.'
    } finally { Remove-Item -LiteralPath $fixture }
    Write-Host "Reclaim built and engine tests passed in $bin"
} finally { Pop-Location }
