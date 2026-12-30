using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Reclaim {
    sealed class SameDiskException : IOException {
        public SameDiskException(string source, string root)
            : base("The selected folder on " + root + " is on the same physical disk as " + source +
                   " Writing there could overwrite deleted data. Choose a USB drive or another physical disk.") {}
    }

    // No write operation is exposed by a source. Raw I/O is sector aligned.
    sealed class Source : IDisposable {
        public const int Chunk = 1048576;
        public long Size { get; private set; }
        public readonly string PathName;
        public bool Raw { get { return handle != null; } }
        FileStream image;
        SafeFileHandle handle;
        IntPtr buffer;
        uint disk;
        int sector;

        public Source(string path, bool volume) {
            PathName = path;
            try {
                if (!volume) {
                    if (path.StartsWith(@"\\.\") || path.StartsWith(@"\\?\"))
                        throw new IOException("Use a regular image file.");
                    image = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    Size = image.Length;
                } else {
                    handle = OpenVolume(path, 0x80000000);
                    disk = SingleDisk(handle);
                    Size = BitConverter.ToInt64(Query(handle, 0x7405c, 8), 0);
                    uint clusters, bytes, free, total;
                    if (!GetDiskFreeSpace(path + "\\", out clusters, out bytes, out free, out total))
                        throw new Win32Exception();
                    sector = (int)bytes;
                    if ((sector != 512 && sector != 4096) || Size % sector != 0)
                        throw new IOException("Unsupported sector geometry.");
                    buffer = VirtualAlloc(IntPtr.Zero, (UIntPtr)(Chunk + 8192), 0x3000, 4);
                    if (buffer == IntPtr.Zero) throw new Win32Exception();
                }
                if (Size < 512 || Size > 9007199254740992L) throw new IOException("Unsupported source size.");
            } catch { Dispose(); throw; }
        }

        static SafeFileHandle OpenVolume(string path, uint access) {
            if (path.Length != 2 || path[0] < 'A' || path[0] > 'Z' || path[1] != ':')
                throw new IOException("Select a local drive letter.");
            var h = CreateFile(@"\\.\" + path, access, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) throw new Win32Exception();
            return h;
        }

        static byte[] Query(SafeFileHandle h, uint code, int minimum) {
            var bytes = new byte[4096];
            int n;
            if (!DeviceIoControl(h, code, IntPtr.Zero, 0, bytes, bytes.Length, out n, IntPtr.Zero))
                throw new Win32Exception();
            if (n < minimum) throw new IOException("Incomplete disk information.");
            return bytes;
        }

        static uint SingleDisk(SafeFileHandle h) {
            // VOLUME_DISK_EXTENTS on x64, DiskNumber is at byte 8.
            var b = Query(h, 0x560000, 32);
            if (BitConverter.ToUInt32(b, 0) != 1) throw new IOException("Spanned volumes are unsupported.");
            return BitConverter.ToUInt32(b, 8);
        }

        // A drive letter alone cannot tell us whether two partitions share a disk.
        // Probe again after Retry so a newly connected USB disk appears immediately.
        public List<string> OtherDrives() {
            var roots = new List<string>();
            if (!Raw) return roots;
            foreach (var drive in DriveInfo.GetDrives()) {
                try {
                    if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) continue;
                    if (!drive.IsReady) continue;
                    CheckDestination(drive.Name);
                    if (drive.DriveType == DriveType.Removable) roots.Insert(0,drive.Name);
                    else roots.Add(drive.Name);
                } catch (IOException) {
                    // Source disk, unavailable volume or unsupported layout.
                } catch (Win32Exception) {
                    // Windows could not verify the disk number.
                } catch (UnauthorizedAccessException) {}
            }
            return roots;
        }

        public void CheckDestination(string folder) {
            if (!Directory.Exists(folder)) throw new IOException("Choose an existing folder.");
            if (!Raw) return;
            var dir = new DirectoryInfo(folder);
            string root = dir.Root.FullName;
            if (root.Length != 3 || root[1] != ':') throw new IOException("Choose a local disk.");
            for (; dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Choose a folder without junctions or mount points.");
            using (var dest = OpenVolume(root.Substring(0, 2).ToUpperInvariant(), 0)) {
                if (SingleDisk(dest) == disk)
                    throw new SameDiskException(PathName, root);
            }
        }

        public void Read(long pos, int count, byte[] output) {
            if (pos < 0 || count < 1 || count > Chunk || count > output.Length || pos > Size - count)
                throw new IOException("Out-of-bounds read.");
            if (!Raw) {
                image.Position = pos;
                for (int written = 0; written < count;) {
                    int n = image.Read(output, written, count - written);
                    if (n == 0) throw new EndOfStreamException();
                    written += n;
                }
                return;
            }
            int pad = (int)(pos % sector);
            int aligned = ((count + pad + sector - 1) / sector) * sector;
            int actual;
            if (!SetFilePointerEx(handle, pos - pad, IntPtr.Zero, 0) ||
                !ReadFile(handle, buffer, aligned, out actual, IntPtr.Zero)) throw new Win32Exception();
            if (actual != aligned) throw new IOException("Incomplete volume read.");
            Marshal.Copy(IntPtr.Add(buffer, pad), output, 0, count);
        }

        public void Dispose() {
            if (image != null) image.Dispose();
            if (handle != null) handle.Dispose();
            if (buffer != IntPtr.Zero) { VirtualFree(buffer, UIntPtr.Zero, 0x8000); buffer = IntPtr.Zero; }
        }

        const string Kernel = "kernel32.dll";
        [DllImport(Kernel, CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr security, int disposition, int flags, IntPtr template);
        [DllImport(Kernel, SetLastError=true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, int ilen, byte[] bytes, int size, out int n, IntPtr asyncPtr);
        [DllImport(Kernel, SetLastError=true, CharSet=CharSet.Unicode)]
        static extern bool GetDiskFreeSpace(string root, out uint spc, out uint bytes, out uint free, out uint total);
        [DllImport(Kernel, SetLastError=true)]
        static extern IntPtr VirtualAlloc(IntPtr addr, UIntPtr count, uint flags, uint access);
        [DllImport(Kernel)]
        static extern bool VirtualFree(IntPtr addr, UIntPtr size, uint flags);
        [DllImport(Kernel, SetLastError=true)]
        static extern bool SetFilePointerEx(SafeFileHandle h, long offset, IntPtr result, int method);
        [DllImport(Kernel, SetLastError=true)]
        static extern bool ReadFile(SafeFileHandle h, IntPtr bytes, int size, out int n, IntPtr asyncPtr);
    }
}
