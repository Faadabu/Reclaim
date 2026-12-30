# CI only. Every volume operation is scoped to one new file-backed test disk.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows') {
    throw 'This test requires a GitHub-hosted Windows runner.'
}
$test = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $test | Out-Null
$image = Join-Path $test 'reclaim.vhdx'
$create = Join-Path $test 'create.txt'
# DiskPart is used only to create a new, unattached virtual disk.
"create vdisk file=""$image"" maximum=128 type=expandable" | Set-Content $create -Encoding ascii
diskpart /s $create
if ($LASTEXITCODE -ne 0 -or !(Test-Path $image)) { throw 'Could not create test VHDX.' }
$mounted = Mount-DiskImage -ImagePath $image -NoDriveLetter -PassThru
try {
    $disk = $mounted | Get-Disk
    if (@($disk).Count -ne 1 -or $mounted.ImagePath -ne $image -or !$mounted.Attached -or
        $disk.BusType -ne 'File Backed Virtual' -or $disk.IsSystem -or $disk.IsBoot -or
        $disk.PartitionStyle -ne 'RAW' -or $disk.Size -ne 128MB) {
        throw 'Could not verify the disposable virtual disk.'
    }
    $partition = $disk | Initialize-Disk -PartitionStyle MBR -PassThru |
        New-Partition -UseMaximumSize -AssignDriveLetter
    if (!$partition.DriveLetter -or $partition.DiskNumber -ne $disk.Number) {
        throw 'The new partition does not match the test image.'
    }
    $vol = $partition | Format-Volume -FileSystem NTFS -NewFileSystemLabel 'ReclaimTest' -Confirm:$false
    $drive = "$($vol.DriveLetter):"
    if ($vol.DriveLetter -ne $partition.DriveLetter -or $vol.FileSystemLabel -ne 'ReclaimTest') {
        throw 'Unexpected volume mapping.'
    }
    $name = [guid]::NewGuid().ToString() + '.txt'
    $text = [guid]::NewGuid().ToString()
    $file = "$drive\$name"
    [IO.File]::WriteAllBytes($file, [Text.Encoding]::ASCII.GetBytes($text))
    [IO.File]::Delete($file)
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $csc /nologo /platform:x64 /out:build\VolumeTest.exe windows\Source.cs windows\Recovery.cs tests\VolumeTest.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    & .\build\VolumeTest.exe (Resolve-Path .\build\Reclaim.Engine.exe).Path $drive $name $test $text
    if ($LASTEXITCODE -ne 0) { throw 'Virtual disk recovery test failed.' }
} finally {
    Dismount-DiskImage -ImagePath $image
    Remove-Item -LiteralPath $image
}
