using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Reclaim {
    sealed class Candidate {
        public string Name, Evidence, Modified;
        public long Size, Volume = -1;
        public bool Chosen = false;
        readonly List<Tuple<long,long>> spans = new List<Tuple<long,long>>();
        byte[] resident;

        public Candidate(string[] row, long limit) {
            if (row[0] == "V" && row.Length == 3) {
                Volume = long.Parse(row[1]);
                Size = long.Parse(row[2]);
                if (Volume < 0 || Size <= 0 || Volume > limit - Size) throw new InvalidDataException();
                Name = "NTFS at byte " + Volume;
                Modified = "";
                Evidence = "Double-click to scan";
                return;
            }
            if (row[0] != "F" || row.Length != 6) throw new InvalidDataException();
            Name = row[1];
            Size = long.Parse(row[2]);
            Evidence = row[4];
            Modified = "";
            long time;
            if (long.TryParse(row[3], out time) && time > 0 && time <= 2650467743999999999L)
                Modified = DateTime.FromFileTimeUtc(time).ToString("yyyy-MM-dd HH:mm");
            if (Size < 1 || Size > limit) throw new InvalidDataException();
            if (row[5].StartsWith("@")) {
                if (Size > 65536 || row[5].Length != Size * 2 + 1) throw new InvalidDataException();
                resident = new byte[Size];
                for (int i = 0; i < Size; ++i)
                    resident[i] = byte.Parse(row[5].Substring(i * 2 + 1, 2), NumberStyles.HexNumber);
            } else {
                long remaining = Size;
                foreach (string pair in row[5].TrimEnd(',').Split(',')) {
                    var parts = pair.Split(':');
                    if (parts.Length != 2) throw new InvalidDataException();
                    long at = long.Parse(parts[0]), length = long.Parse(parts[1]);
                    if (at < 0 || length <= 0 || length > remaining || at > limit - length)
                        throw new InvalidDataException();
                    spans.Add(Tuple.Create(at, length));
                    remaining -= length;
                }
                if (remaining != 0) throw new InvalidDataException();
            }
        }

        public void Copy(Source source, Stream target, long maximum, CancellationToken token) {
            if (Volume >= 0) throw new InvalidOperationException();
            long remaining = Math.Min(maximum, Size);
            token.ThrowIfCancellationRequested();
            if (resident != null) { target.Write(resident, 0, (int)remaining); return; }
            var b = new byte[Math.Min(remaining, Source.Chunk)];
            foreach (var span in spans) {
                for (long i = 0; i < span.Item2 && remaining > 0;) {
                    token.ThrowIfCancellationRequested();
                    int n = (int)Math.Min(b.Length, Math.Min(span.Item2 - i, remaining));
                    source.Read(span.Item1 + i, n, b);
                    target.Write(b, 0, n);
                    remaining -= n;
                    i += n;
                }
                if (remaining == 0) return;
            }
        }

        public string Export(Source source, string folder, CancellationToken token) {
            source.CheckDestination(folder);
            // Generated prefix, restricted characters, no executable or shell extensions.
            var plain = new StringBuilder();
            foreach (char c in Name) {
                if (plain.Length >= 88) break;
                plain.Append(char.IsLetterOrDigit(c) || ".-_ ".IndexOf(c) >= 0 ? c : '_');
            }
            string suffix = plain.ToString().Trim(' ', '.');
            string ext = Path.GetExtension(suffix).ToLowerInvariant();
            const string allowed = "|.jpg|.jpeg|.png|.pdf|.zip|.txt|.mp4|.mp3|.wav|.gif|.bmp|.docx|.xlsx|.pptx|.csv|.webp|";
            if (ext.Length == 0 || !allowed.Contains("|" + ext + "|")) suffix += ".recovered";
            string stem = "Recovered-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            string temp = Path.Combine(folder, stem + ".partial");
            string final = Path.Combine(folder, stem + "-" + suffix);
            bool owned = false;
            try {
                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    owned = true;
                    Copy(source, f, Size, token);
                    if (f.Length != Size) throw new IOException("Incomplete export.");
                    f.Flush(true);
                }
                File.Move(temp, final);
                owned = false;
                return final;
            } finally {
                if (owned) File.Delete(temp);
            }
        }
    }

    static class Destination {
        // Keep the current results and checked rows alive throughout a retry.
        // Candidate.Export also checks the destination immediately before each write.
        public static string Choose(Source source, Func<List<string>,string> browse,
                                    Func<string,bool> retry, Func<string,bool> confirm) {
            while (true) {
                var disks = source.OtherDrives();
                if (source.Raw && disks.Count == 0) {
                    if (!retry("No separate local disk is available for " + source.PathName +
                               "\r\n\r\nConnect a USB drive or external disk with a drive letter, then click Retry. " +
                               "Another partition on the same disk cannot be used.")) return null;
                    continue;
                }
                string folder = browse(disks);
                if (String.IsNullOrEmpty(folder)) return null;
                try {
                    source.CheckDestination(folder);
                } catch (Exception e) {
                    if (!(e is IOException || e is System.ComponentModel.Win32Exception ||
                          e is UnauthorizedAccessException || e is ArgumentException)) throw;
                    if (!retry(folder + "\r\n\r\n" + e.Message + "\r\n\r\nClick Retry to choose another folder.")) return null;
                    continue;
                }
                return confirm(folder) ? folder : null;
            }
        }
    }

    static class Scanner {
        public static List<Candidate> Run(Source source, string engine, string mode, long offset,
                                          Action<int,int> progress, CancellationToken token) {
            var rows = new List<Candidate>();
            var buf = new byte[Source.Chunk];
            var info = new ProcessStartInfo(engine, mode + " " + source.Size + " " + offset) {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true,
                CreateNoWindow = true, StandardOutputEncoding = new UTF8Encoding(false, true)
            };
            using (var p = Process.Start(info))
            using (token.Register(delegate { try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) {} })) {
                try {
                    int last = -1;
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null) {
                        token.ThrowIfCancellationRequested();
                        var row = line.Split('\t');
                        if (row[0] == "H") {
                            byte[] hello = Encoding.ASCII.GetBytes("RECLAIM");
                            p.StandardInput.BaseStream.Write(hello, 0, hello.Length);
                            p.StandardInput.BaseStream.Flush();
                        } else if (row[0] == "R") {
                            long pos = long.Parse(row[1]);
                            int n = int.Parse(row[2]);
                            source.Read(pos, n, buf);
                            p.StandardInput.BaseStream.Write(buf, 0, n);
                            p.StandardInput.BaseStream.Flush();
                        } else if (row[0] == "P") {
                            int pct = (int)(100 * long.Parse(row[1]) / long.Parse(row[2]));
                            if (pct != last) { progress(pct, rows.Count); last = pct; }
                        } else {
                            if (rows.Count >= 50000) throw new IOException("50,000 result limit exceeded. Try a smaller image.");
                            rows.Add(new Candidate(row, source.Size));
                        }
                    }
                    p.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    switch (p.ExitCode) {
                        case 0: return rows;
                        case 3: throw new IOException("NTFS boot sector not found. Try Find volumes or Deep scan.");
                        case 5: throw new IOException("Unsupported or damaged NTFS file table. Try Deep scan.");
                        default: throw new IOException("Scanner stopped with code " + p.ExitCode + ".");
                    }
                } finally { if (!p.HasExited) p.Kill(); }
            }
        }
    }
}
