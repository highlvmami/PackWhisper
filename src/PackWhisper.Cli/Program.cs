using PackWhisper.Capture.Files;
using PackWhisper.Capture.Npcap;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Dissection;
using PackWhisper.Dissectors;

// Stage 1 CLI: version, Npcap check, and printing a capture file as a packet list.
// The full O2 command set (capture, --report ...) is built in stage 14.
var english = args.Contains("--en") || Environment.GetEnvironmentVariable("PWHISPER_LANG") == "en";
var arguments = args.Where(a => a != "--en").ToArray();

switch (arguments.FirstOrDefault())
{
    case "version" or "--version":
        Console.WriteLine($"{AppInfo.ProductName} {AppInfo.DisplayVersion}");
        return 0;
    case "npcap":
        var status = NpcapDetector.Detect();
        Console.WriteLine($"Npcap: {status.State} {status.InstalledVersion} (min {status.MinimumVersion}) {status.LibraryVersion}");
        return status.CanCapture ? 0 : 2;
    case "read" when arguments.Length >= 2:
        return await ReadAsync(arguments[1]);
    default:
        Console.WriteLine(english
            ? $"""
              {AppInfo.ProductName} {AppInfo.DisplayVersion} — command line

              Usage:
                pwhisper version            Show the version
                pwhisper npcap              Check the Npcap installation
                pwhisper read <file.pcap>   Print the packets of a pcap/pcapng file

              More commands (capture, reports) arrive in a later stage.
              """
            : $"""
              {AppInfo.ProductName} {AppInfo.DisplayVersion} — komut satırı

              Kullanım:
                pwhisper version            Sürümü göster
                pwhisper npcap              Npcap kurulumunu kontrol et
                pwhisper read <dosya.pcap>  pcap/pcapng dosyasındaki paketleri listele

              Diğer komutlar (yakalama, rapor) sonraki aşamada gelecek. İngilizce için: --en
              """);
        return arguments.Length == 0 || arguments[0] is "--help" or "-h" or "help" ? 0 : 1;
}

static async Task<int> ReadAsync(string path)
{
    var pipeline = new DissectionPipeline(BuiltInDissectors.Create());
    try
    {
        await using var source = FilePacketSource.Open(path);
        long n = 0;
        DateTimeOffset? first = null;
        await foreach (var raw in source.ReadAsync(CancellationToken.None))
        {
            var p = pipeline.Decode(raw, ++n);
            first ??= p.Timestamp;
            Console.WriteLine($"{p.Number,6} {(p.Timestamp - first.Value).TotalSeconds,12:F6} {p.Source,-39} {p.Destination,-39} {p.Protocol,-6} {p.Raw.OriginalLength,6} {p.Info}");
        }

        return 0;
    }
    catch (CaptureFileException ex)
    {
        Console.Error.WriteLine($"{ex.Code}: {ex.Message}");
        return 3;
    }
}
