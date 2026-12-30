# Reclaim

Portable file recovery for Windows 10 and 11 x64. **Experimental preview, version 0.1.1.**

Reclaim uses a Blood engine to look for deleted NTFS records and recognizable file signatures. A Windows Forms desktop app supplies read-only blocks, previews candidates and exports selected copies. Everything runs locally. The app has no network dependency.

## Before you start

If files were just deleted, stop using the affected disk as much as possible. Download and extract Reclaim elsewhere. Prefer a sector-by-sector image and work on a copy. For a failing drive or irreplaceable data, seek professional recovery advice before a full scan. Windows can continue writing to a mounted volume during a scan.

## Try the portable app

1. Extract the ZIP on a separate disk. Keep both executables together. Run **Reclaim.exe** with .NET Framework 4.8 installed.
2. In the demo package, click **Try demo**, then **Start scan**. Alternatively, choose **Open image** and select a raw, uncompressed image. No administrator privileges are needed for images.
3. With the bundled demo, Quick scan should list **Letter.txt** and **Numbers.csv**. Select a row to preview it. Tick the boxes for the files you want.
4. Click **Recover selected** and choose an existing folder. The demo letter starts with “You recovered this letter with Reclaim.” The CSV contains 24,000 numbers and their squares.
5. For a live local drive, run the app as administrator, choose a drive letter and click **Use drive**. Check the selected source before scanning. Save to another physical disk. The app rejects destinations on the same disk for live volume scans.

**If the preview shows bytes but nothing was saved**, check the destination. For example, the Desktop on C is on the source disk when scanning C. Connect a USB drive with its own drive letter, then click **Retry** and pick an existing folder on it. Your selection stays checked. A second partition on the same disk cannot be used. On success, the app displays the saved path. Binary previews show the bytes available to read and cannot establish file integrity.

The portable executables are unsigned. Build from the source below if you prefer. The Actions build contains both programs. The separate demo download also includes the NTFS image. If Demo.img is missing, use Open image.

## Scan methods

| Method | What to expect |
| --- | --- |
| Quick scan | Reads the NTFS Master File Table. Reports nonempty, deleted, regular files with accessible unnamed data. Supports resident bytes and multiple nonresident runs, including backward offsets. |
| Deep scan | Searches the whole source for JPEG, PNG, PDF and ZIP headers and trailers. Office Open XML files may appear as ZIP. Active files, duplicates and partial files can appear. |
| Find NTFS volumes | Searches for plausible boot sectors at 512-byte intervals. Double-click a candidate to scan from that offset. Useful for whole-disk images. No partition table changes are made. |

## Reading results

- **Resident data** means the file bytes were found inside the surviving NTFS record.
- **Unverified clusters** means the record points to disk locations whose contents could have changed. Reclaim does not check cluster reallocation or establish file integrity.
- **Signature only** means a recognizable start and end were found. There is no proof the file was deleted, complete or safe to open.
- The filter accepts a name, extension or UTC modification date. The date comes from the NTFS filename attribute, which can be stale. Hidden selections remain checked.
- Preview shows up to 4 KiB of text or the first 512 bytes in hexadecimal. It does not run recovered content.
- Copies receive a unique prefix and a sanitized name. Unrecognized or executable extensions receive a .recovered suffix. Existing files are never replaced. Scan recovered files before opening them.

## Limits

- Overwritten or discarded bytes cannot be reconstructed by the scanner. SSD TRIM can make deleted data unavailable quickly.
- Quick scan skips unsupported records, compressed, encrypted, sparse and empty streams. It does not follow extension records, reconstruct folders, decode locked BitLocker images or recover alternate streams. Invalid file-table records can be skipped without a count.
- Deep scan assumes contiguous data and a maximum candidate size of 512 MiB. It can truncate multi-revision PDFs, mistake embedded thumbnails for JPEG endings and miss archives. It does not repair files.
- Live access is limited to supported local drive letters with a single disk extent and 512- or 4096-byte sectors. Use raw images for unassigned partitions. Do not use a mounted virtual drive as the recovery destination if its backing file is on the source.
- An unreadable block stops the scan. The app limits scans to 50,000 results. Memory use depends on the result count and record sizes. There is no fixed RAM guarantee.

## Build and test

The engine is in [engine](engine), the Windows host is in [windows](windows), and the regression suite is in [tests](tests). The [Windows workflow](.github/workflows/windows.yml) builds against Blood 0.0.28 and tests disposable images.

On Windows x64, install [Blood 0.0.28](https://github.com/anomalyco/blood/releases/tag/v0.0.28), LLVM with Clang and lld-link, Visual Studio C++ Build Tools with a Windows SDK, Python 3 and .NET Framework 4.8. Run from an x64 developer shell at the repository root.

```powershell
pwsh -File scripts/build.ps1
```

On Linux, use Blood 0.0.28 and Clang 19. The final command below additionally requires ntfs-3g with libntfs-3g.so.89. It formats only a newly created temporary image and deletes two test files inside it.

```sh
mkdir -p build
(cd engine && blood check && blood lint && blood test && blood build -o ../build/scanner)
python3 tests/check.py build/scanner
python3 tests/fixture.py build/scanner
python3 tests/real_ntfs.py build/scanner build/Demo.img
```

For a cross-build on Linux use scripts/cross.sh with Clang 19, LLD 19 and Zig 0.14.1. Compile the desktop host with Mono 6.12.

```sh
scripts/cross.sh
mcs -platform:x64 -target:winexe -r:System.Windows.Forms -r:System.Drawing -out:build/Reclaim.exe windows/*.cs
```

## Package a demo

Use a clean build directory. Generate Demo.img using the Linux integration test above. Only include that disposable image in a package. Download the Windows workflow artifact from the same commit and verify its SHA-256 digest against the one shown by GitHub Actions.

```sh
python3 scripts/package.py --artifact build/Reclaim-Windows-x64.zip Reclaim-0.1.1-Windows-x64.zip
```

For a local build with both executables already in build, omit the artifact option. Packaging creates a new ZIP and verifies every archived file.

## Licence

[MIT](LICENSE)
