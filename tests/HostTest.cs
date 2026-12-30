using System;
using System.IO;
using System.Linq;
using System.Threading;
using Reclaim;

class HostTest {
    static void Main(string[] args) {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        try {
            using (var s = new Source(args[1], false)) {
                var found = Scanner.Run(s, args[0], "quick", 0, (p,n) => {}, CancellationToken.None);
                if (found.Count != 2) throw new Exception("Wrong count");
                var letter = found.Single(x => x.Name == "Letter.txt");
                string target = Destination.Choose(s, disks => folder,
                    reason => { throw new Exception(reason); }, chosen => chosen == folder);
                if (target != folder || Destination.Choose(s, disks => folder, reason => false, chosen => false) != null)
                    throw new Exception("Image export confirmation failed.");
                string path = letter.Export(s, target, CancellationToken.None);
                if (File.ReadAllText(path) != "You recovered this letter with Reclaim.\r\n") throw new Exception("Letter");
                var numbers = found.Single(x => x.Name == "Numbers.csv");
                string csv = numbers.Export(s, folder, CancellationToken.None);
                var lines = File.ReadAllLines(csv);
                if (lines.Length != 24001) throw new Exception("CSV length");
                for (int i=0; i<24000; i++) if (lines[i+1] != i + "," + (i*i)) throw new Exception("CSV content");
                var odd = new Candidate(new []{"F","..\\..\\run.cmd","4","0","Test","2:2,0:2,"},s.Size);
                string safe = odd.Export(s,folder,CancellationToken.None);
                if (!safe.EndsWith(".recovered") || Path.GetDirectoryName(safe)!=folder) throw new Exception("Unsafe name");
                var original = new byte[4];
                s.Read(0,4,original);
                if (!File.ReadAllBytes(safe).SequenceEqual(new byte[]{original[2],original[3],original[0],original[1]}))
                    throw new Exception("Fragmented copy");
                try { numbers.Export(s,folder,new CancellationToken(true)); throw new Exception("Cancellation"); }
                catch (OperationCanceledException) {}
                if (Directory.GetFiles(folder).Length!=3) throw new Exception("Partial files");
                try { s.Read(s.Size-1,4,original); throw new Exception("Read past end"); } catch (IOException) {}
                Console.WriteLine("Passed scan, selective exports, fragmented copy, filename, cancellation and bounds tests.");
            }
        } finally { Directory.Delete(folder,true); }
    }
}
