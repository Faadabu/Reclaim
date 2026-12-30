using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Reclaim;

// Launched only by the disposable virtual disk integration test.
class VolumeTest {
    static void Main(string[] args) {
        using (var source = new Source(args[1], true)) {
            var found = Scanner.Run(source, args[0], "quick", 0, (p,n) => {}, CancellationToken.None);
            var letter = found.Single(x => x.Name == args[2]);
            string root = args[1] + "\\";
            int attempts = 0, warnings = 0, confirmations = 0;
            letter.Chosen = true;
            var destination = Destination.Choose(source, drives => {
                if (drives.Contains(root) || !drives.Contains(Path.GetPathRoot(args[3])))
                    throw new Exception("Wrong destination suggestions");
                if (++attempts > 2) throw new Exception("Retry loop");
                return attempts == 1 ? root : args[3];
            }, reason => {
                if (!reason.Contains("same physical disk") || ++warnings != 1 || confirmations != 0)
                    throw new Exception("Expected same-disk rejection before confirmation. " + reason);
                return true;
            }, chosen => {
                if (chosen != args[3] || ++confirmations != 1) throw new Exception("Invalid confirmation.");
                return true;
            });
            if (attempts != 2 || warnings != 1 || confirmations != 1 || !letter.Chosen || destination != args[3])
                throw new Exception("Expected a single retry with selection intact.");
            if (Destination.Choose(source, drives => root, reason => false,
                chosen => { throw new Exception("Invalid destination reached confirmation."); }) != null)
                throw new Exception("Invalid destination accepted");
            try {
                letter.Export(source, root, CancellationToken.None);
                throw new Exception("Writer accepted the source disk.");
            } catch (SameDiskException) {}
            Console.WriteLine("Passed physical drive suggestions, pre-confirmation rejection, retry, cancel and write-time check.");
            var path = letter.Export(source, destination, CancellationToken.None);
            if (!File.ReadAllBytes(path).SequenceEqual(Encoding.ASCII.GetBytes(args[4])))
                throw new Exception("Wrong content");
            Console.WriteLine("Windows NTFS deletion, raw scan, same-disk refusal and separate-disk export passed.");
        }
    }
}
