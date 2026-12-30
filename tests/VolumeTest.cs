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
            bool refused = false;
            try { source.CheckDestination(args[1] + "\\"); }
            catch (IOException ex) {
                if (ex.Message != "Save to a different physical disk.") throw;
                refused = true;
            }
            if (!refused) throw new Exception("Source disk allowed as destination.");
            var path = letter.Export(source, args[3], CancellationToken.None);
            if (!File.ReadAllBytes(path).SequenceEqual(Encoding.ASCII.GetBytes(args[4])))
                throw new Exception("Wrong content");
            Console.WriteLine("Windows NTFS deletion, raw scan, same-disk refusal and separate-disk export passed.");
        }
    }
}
