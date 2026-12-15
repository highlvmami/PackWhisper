using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using PackWhisper.Capture.Files;
using PackWhisper.Capture.Live;
using PackWhisper.Capture.Npcap;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sessions;
using PackWhisper.Core.Tracking;
using PackWhisper.Dissectors;
using PackWhisper.Insights.Analysis;
using PackWhisper.Tools.Net;

namespace PackWhisper.Cli;

/// <summary>The `pwhisper` commands (O2). Everything writes to the given streams so it can be tested.</summary>
public sealed class CliApp(TextWriter output, TextWriter error, bool english, Func<Stream>? standardInput = null)
{
    /// <summary>A capture file, or "-" for a capture stream on standard input (for example from ssh and tcpdump on another machine).</summary>
    private FilePacketSource OpenCapture(string path) =>
        path == "-" ? new FilePacketSource((standardInput ?? Console.OpenStandardInput)(), "stdin") : FilePacketSource.Open(path);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static readonly DissectionPipeline Pipeline = new(BuiltInDissectors.Create());

    public const int Ok = 0, Usage = 1, NoNpcap = 2, BadFile = 3, Failed = 4;

    public async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        var flags = args.Where(a => a.StartsWith("--", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var rest = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        string? Option(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var command = rest.FirstOrDefault();
        try
        {
            switch (command)
            {
                case null or "help" when !flags.Contains("--version"): return Help(args.Length == 0 || command == "help" ? Ok : Usage);
                case "version": output.WriteLine($"{AppInfo.ProductName} {AppInfo.DisplayVersion}"); return Ok;
                case "npcap": return Npcap();
                case "interfaces": return Interfaces(flags.Contains("--json"));
                case "read" when rest.Length >= 2: return await ReadAsync(rest[1], Option("--filter"), flags.Contains("--json") ? "json" : flags.Contains("--csv") ? "csv" : "text", Option("--fields"), ct);
                case "summary" when rest.Length >= 2: return await SummaryAsync(rest[1], flags.Contains("--json"), ct);
                case "stats" when rest.Length >= 3: return await StatsAsync(rest[1], rest[2], flags.Contains("--json"), flags.Contains("--csv"), ct);
                case "anonymize" when rest.Length >= 3: return await AnonymizeAsync(rest[1], rest[2], flags.Contains("--keep-payload"), ct);
                case "merge" when rest.Length >= 3: return await MergeAsync(rest[1], rest.Skip(2).ToArray(), flags.Contains("--append"), ct);
                case "split" when rest.Length >= 3: return await SplitAsync(rest[1], rest[2], Option("--packets"), Option("--seconds"), ct);
                case "shift" when rest.Length >= 3: return await ShiftAsync(rest[1], rest[2], Option("--by"), ct);
                case "convert" when rest.Length >= 3: return await ConvertAsync(rest[1], rest[2], ct);
                case "capture" when rest.Length >= 2: return await CaptureAsync(rest[1], Option("--out"), Option("--filter"), Option("--seconds"), Option("--count"), Option("--ring-files"), Option("--ring-packets"), Option("--ring-seconds"), ct);
                case "completion" when rest.Length >= 2: return Completion(rest[1]);
                case "subnet" when rest.Length >= 2: return Subnet(rest[1], flags.Contains("--json"));
                default:
                    if (flags.Contains("--version")) { output.WriteLine($"{AppInfo.ProductName} {AppInfo.DisplayVersion}"); return Ok; }
                    error.WriteLine(english ? $"Unknown or incomplete command: {command}. Try: pwhisper help" : $"Bilinmeyen veya eksik komut: {command}. Deneyin: pwhisper help");
                    return Usage;
            }
        }
        catch (CaptureFileException ex)
        {
            error.WriteLine($"{ex.Code}: {ex.Message}");
            return BadFile;
        }
        catch (FileNotFoundException ex)
        {
            error.WriteLine(english ? $"File not found: {ex.FileName}" : $"Dosya bulunamadı: {ex.FileName}");
            return BadFile;
        }
        catch (NpcapUnavailableException ex)
        {
            error.WriteLine($"Npcap: {ex.Status.State} {ex.Status.Detail}");
            return NoNpcap;
        }
    }

    private int Help(int code)
    {
        output.WriteLine(english
            ? $"""
              {AppInfo.ProductName} {AppInfo.DisplayVersion} - command line

              Usage: pwhisper <command> [options]      (add --en for English help)

                version                              Show the version
                npcap                                Check the Npcap installation
                interfaces [--json]                  List capture interfaces
                read <file | -> [--filter text] [--json | --csv] [--fields key,key]          Print the packets of a pcap/pcapng file
                summary <file> [--json]              Totals, speed and quality of a capture
                stats <kind> <file> [--json|--csv]   kind: hierarchy, conversations, endpoints, lengths, dns, http
                anonymize <in> <out> [--keep-payload]  Write a shareable copy with pseudonymised addresses
                merge <out> <in...> [--append]       Merge captures by time (--append keeps file order)
                split <in> <prefix> --packets <n> | --seconds <n>  Cut a capture into several files
                shift <in> <out> --by <seconds>      Move all timestamps (negative = earlier)
                convert <in> <out>                   Convert between pcap and pcapng (by the output extension)
                capture <interface[,interface...]> --out <file> [--filter bpf] [--seconds n] [--count n]
                        [--ring-files n] [--ring-packets n] [--ring-seconds n]   keep only the newest n files
                                                     Capture packets to a pcapng file (stops with Ctrl+C)
                subnet <address/prefix> [--json]     Subnet calculator
                completion <powershell|bash|zsh>     Print a tab completion script (see docs/CLI.en.md)
                  A file name of - reads a pcap stream from standard input, for remote capture: ssh host "tcpdump -U -w - -i eth0" | pwhisper read -

              Exit codes: 0 ok, 1 usage, 2 Npcap missing, 3 file problem, 4 other failure.
              """
            : $"""
              {AppInfo.ProductName} {AppInfo.DisplayVersion} - komut satırı

              Kullanım: pwhisper <komut> [seçenekler]      (İngilizce yardım için --en)

                version                              Sürümü göster
                npcap                                Npcap kurulumunu kontrol et
                interfaces [--json]                  Yakalama arayüzlerini listele
                read <dosya> [--filter metin] [--json | --csv] [--fields anahtar,anahtar]   pcap/pcapng dosyasındaki paketleri listele
                summary <dosya> [--json]             Yakalamanın toplamları, hızı ve kalitesi
                stats <tür> <dosya> [--json|--csv]   tür: hierarchy, conversations, endpoints, lengths, dns, http
                anonymize <giriş> <çıkış> [--keep-payload]  Adresleri takma adlarla değiştirilmiş paylaşılabilir kopya yaz
                merge <çıkış> <giriş...> [--append]  Kayıtları zamana göre birleştir (--append dosya sırasını korur)
                split <giriş> <önek> --packets <n> | --seconds <n>  Kaydı birkaç dosyaya böl
                shift <giriş> <çıkış> --by <saniye>  Tüm zaman damgalarını kaydır (eksi = geriye)
                convert <giriş> <çıkış>              pcap ve pcapng arasında dönüştür (çıkış uzantısına göre)
                capture <arayüz[,arayüz...]> --out <dosya> [--filter bpf] [--seconds n] [--count n]
                        [--ring-files n] [--ring-packets n] [--ring-seconds n]   yalnızca en yeni n dosyayı tut
                                                     Paketleri pcapng dosyasına yakala (Ctrl+C ile durur)
                subnet <adres/önek> [--json]         Alt ağ hesaplayıcı
                completion <powershell|bash|zsh>     Sekme tamamlama betiğini yazdır (docs/CLI.md)

              Çıkış kodları: 0 tamam, 1 kullanım, 2 Npcap yok, 3 dosya sorunu, 4 başka hata.
              """);
        return code;
    }

    private int Completion(string shell)
    {
        var script = CliCompletion.Generate(shell);
        if (script is null)
        {
            error.WriteLine(english ? "Shells: powershell, bash, zsh" : "Kabuklar: powershell, bash, zsh");
            return Usage;
        }

        output.Write(script);
        return Ok;
    }

    private int Npcap()
    {
        var status = NpcapDetector.Detect();
        output.WriteLine($"Npcap: {status.State} {status.InstalledVersion} (min {status.MinimumVersion}) {status.LibraryVersion}");
        return status.CanCapture ? Ok : NoNpcap;
    }

    private int Interfaces(bool json)
    {
        var list = new LiveCaptureService().ListInterfaces();
        if (json) output.WriteLine(JsonSerializer.Serialize(list, Json));
        else foreach (var i in list) output.WriteLine($"{(i.IsDefault ? "*" : " ")} {i.FriendlyName,-24} {i.Kind,-9} {string.Join(", ", i.Addresses),-40} {i.Id}");
        return Ok;
    }

    private async Task<int> ReadAsync(string path, string? filter, string format, string? fields, CancellationToken ct)
    {
        await using var source = OpenCapture(path);
        long n = 0;
        DateTimeOffset? first = null;
        var wanted = fields?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        var columns = new[] { "number", "time", "source", "destination", "protocol", "length", "info" }.Concat(wanted).ToArray();
        var rows = new List<string[]>();
        await foreach (var raw in source.ReadAsync(ct))
        {
            var p = Pipeline.Decode(raw, ++n);
            first ??= p.Timestamp;
            if (!string.IsNullOrWhiteSpace(filter) && !Matches(p, filter!)) continue;
            if (format == "text")
            {
                output.WriteLine($"{p.Number,6} {(p.Timestamp - first.Value).TotalSeconds,12:F6} {p.Source,-39} {p.Destination,-39} {p.Protocol,-6} {p.Raw.OriginalLength,6} {p.Info}");
                continue;
            }

            var values = p.Layers.SelectMany(l => l.Fields).GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Value);
            rows.Add([
                p.Number.ToString(CultureInfo.InvariantCulture),
                (p.Timestamp - first.Value).TotalSeconds.ToString("F6", CultureInfo.InvariantCulture),
                p.Source, p.Destination, p.Protocol, p.Raw.OriginalLength.ToString(CultureInfo.InvariantCulture), p.Info,
                .. wanted.Select(w => values.TryGetValue(w, out var v) ? v : ""),
            ]);
        }

        if (format == "json")
        {
            var objects = rows.Select(r => columns.Zip(r).ToDictionary(x => x.First, x => x.Second));
            output.WriteLine(JsonSerializer.Serialize(objects, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        else if (format == "csv")
        {
            string Cell(string t)
            {
                if (t.Length > 0 && "=+-@".Contains(t[0])) t = "'" + t;
                return t.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{t.Replace("\"", "\"\"")}\"" : t;
            }
            output.WriteLine(string.Join(',', columns));
            foreach (var r in rows) output.WriteLine(string.Join(',', r.Select(Cell)));
        }

        return Ok;
    }

    /// <summary>Plain text filter for the command line: protocol name, address, port number or words of the info text.</summary>
    internal static bool Matches(PacketInfo p, string filter)
    {
        foreach (var term in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = term.ToLowerInvariant();
            var hit = p.Protocol.ToLowerInvariant() == t || p.Source.Contains(t, StringComparison.OrdinalIgnoreCase) || p.Destination.Contains(t, StringComparison.OrdinalIgnoreCase)
                      || p.Facts.SourcePort?.ToString(CultureInfo.InvariantCulture) == t || p.Facts.DestinationPort?.ToString(CultureInfo.InvariantCulture) == t
                      || p.Info.Contains(t, StringComparison.OrdinalIgnoreCase);
            if (!hit) return false;
        }

        return true;
    }

    private async Task<AnalysisInput> AnalyzeAsync(string path, CancellationToken ct)
    {
        await using var session = new CaptureSession(OpenCapture(path), Pipeline, id => new NetEventEngine(id, new LocalAddressPolicy(), []), RingBufferLimits.Unlimited);
        session.Start();
        await session.Completion.WaitAsync(ct);
        return new AnalysisInput
        {
            Connections = session.Tracker?.Connections ?? [],
            Events = session.Events.Snapshot(),
            Packets = session.Packets.Snapshot(),
            NameOf = ip => session.Tracker?.Names.Lookup(ip),
        };
    }

    private async Task<int> SummaryAsync(string path, bool json, CancellationToken ct)
    {
        var s = CaptureSummary.From(await AnalyzeAsync(path, ct), Path.GetFileName(path));
        if (json) { output.WriteLine(JsonSerializer.Serialize(s, Json)); return Ok; }
        output.WriteLine($"{(english ? "File" : "Dosya")}: {s.Label}");
        output.WriteLine($"{(english ? "Duration" : "Süre")}: {s.DurationSeconds:F1} s");
        output.WriteLine($"{(english ? "Packets" : "Paket")}: {s.Packets}   {(english ? "Connections" : "Bağlantı")}: {s.Connections}   {(english ? "Bytes" : "Veri")}: {s.Bytes}");
        output.WriteLine($"{(english ? "Average round trip" : "Ortalama gidiş-dönüş")}: {(s.AvgRttMs is { } r ? $"{r:F1} ms" : "-")}");
        output.WriteLine($"{(english ? "Retransmissions" : "Yeniden gönderim")}: {(s.RetransmissionPercent is { } p ? $"{p:F2} %" : "-")}");
        output.WriteLine($"{(english ? "Quality" : "Kalite")}: {(s.Quality is { } q ? $"{q}/100" : "-")}");
        foreach (var (name, count) in s.Protocols.OrderByDescending(x => x.Value).Take(8)) output.WriteLine($"  {name,-10} {count}");
        return Ok;
    }

    private async Task<int> StatsAsync(string kind, string path, bool json, bool csv, CancellationToken ct)
    {
        var input = await AnalyzeAsync(path, ct);
        object? result = kind switch
        {
            "hierarchy" => Statistics.ProtocolHierarchy(input),
            "conversations" => Statistics.Conversations(input),
            "endpoints" => Statistics.Endpoints(input),
            "lengths" => Statistics.PacketLengths(input),
            "dns" => Statistics.Dns(input),
            "http" => Statistics.Http(input),
            _ => null,
        };
        if (result is null)
        {
            error.WriteLine(english ? "Kinds: hierarchy, conversations, endpoints, lengths, dns, http" : "Türler: hierarchy, conversations, endpoints, lengths, dns, http");
            return Usage;
        }

        if (csv) output.Write(ToCsv(result));
        else output.WriteLine(JsonSerializer.Serialize(result, Json)); // the table text form is JSON too: one format to learn
        _ = json;
        return Ok;
    }

    /// <summary>CSV for list results; other shapes (dns, http) are objects and fall back to JSON.</summary>
    internal static string ToCsv(object result)
    {
        var element = JsonSerializer.SerializeToElement(result, Json);
        if (element.ValueKind != JsonValueKind.Array) return JsonSerializer.Serialize(result, Json) + Environment.NewLine;
        var rows = element.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object).ToList();
        if (rows.Count == 0) return string.Empty;
        var columns = rows[0].EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Array && p.Value.ValueKind != JsonValueKind.Object).Select(p => p.Name).ToList();
        string Cell(JsonElement row, string name)
        {
            var text = row.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.Null ? "" : v.ToString()) : "";
            if (text.Length > 0 && "=+-@".Contains(text[0]) && v.ValueKind == JsonValueKind.String) text = "'" + text;
            return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
        }

        return string.Join(Environment.NewLine, new[] { string.Join(',', columns) }.Concat(rows.Select(r => string.Join(',', columns.Select(c => Cell(r, c)))))) + Environment.NewLine;
    }

    private async Task<int> AnonymizeAsync(string input, string outPath, bool keepPayload, CancellationToken ct)
    {
        await using var source = OpenCapture(input);
        var packets = new List<RawPacket>();
        await foreach (var raw in source.ReadAsync(ct)) packets.Add(raw);
        var (items, report, _) = PacketAnonymizer.Run(packets, new AnonymizeOptions(RemovePayload: !keepPayload));
        await using (var file = File.Create(outPath)) CaptureExporter.Write(file, items.ToArray(), ExportFormat.PcapNg);
        output.WriteLine(english
            ? $"{report.Packets} packets written to {outPath}: {report.IpAddresses} IP and {report.MacAddresses} MAC addresses replaced, {report.Skipped} packets left out."
            : $"{report.Packets} paket {outPath} dosyasına yazıldı: {report.IpAddresses} IP ve {report.MacAddresses} MAC adresi değiştirildi, {report.Skipped} paket dışarıda bırakıldı.");
        if (keepPayload) output.WriteLine(english ? "Application data was kept: the file may still hold names and other private content." : "Uygulama verisi bırakıldı: dosyada hâlâ adlar ve başka özel içerik olabilir.");
        return Ok;
    }

    private async Task<List<RawPacket>> LoadAsync(string path, CancellationToken ct)
    {
        await using var source = OpenCapture(path);
        var list = new List<RawPacket>();
        await foreach (var raw in source.ReadAsync(ct)) list.Add(raw);
        return list;
    }

    private static void Save(string path, IReadOnlyList<RawPacket> packets)
    {
        using var file = File.Create(path);
        CaptureExporter.Write(file, packets.Select(p => new ExportItem(p, p.Comment)).ToArray(), CaptureEditor.FormatFor(path, packets));
    }

    private async Task<int> MergeAsync(string outPath, string[] inputs, bool append, CancellationToken ct)
    {
        var lists = new List<IReadOnlyList<RawPacket>>();
        foreach (var input in inputs) lists.Add(await LoadAsync(input, ct));
        var merged = append ? CaptureEditor.Concatenate(lists) : CaptureEditor.Merge(lists);
        Save(outPath, merged);
        output.WriteLine(english ? $"{merged.Count} packets from {inputs.Length} files written to {outPath}" : $"{inputs.Length} dosyadan {merged.Count} paket {outPath} dosyasına yazıldı");
        return Ok;
    }

    private async Task<int> SplitAsync(string input, string prefix, string? packets, string? seconds, CancellationToken ct)
    {
        var all = await LoadAsync(input, ct);
        List<List<RawPacket>> parts;
        if (int.TryParse(packets, out var n) && n > 0) parts = CaptureEditor.SplitByCount(all, n);
        else if (double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0) parts = CaptureEditor.SplitByDuration(all, s);
        else { error.WriteLine(english ? "Give --packets <n> or --seconds <n>." : "--packets <n> ya da --seconds <n> ver."); return Usage; }
        var extension = input.EndsWith(".pcap", StringComparison.OrdinalIgnoreCase) ? ".pcap" : ".pcapng";
        for (var i = 0; i < parts.Count; i++) Save($"{prefix}-{i + 1:D3}{extension}", parts[i]);
        output.WriteLine(english ? $"{all.Count} packets split into {parts.Count} files ({prefix}-001{extension} ...)" : $"{all.Count} paket {parts.Count} dosyaya bölündü ({prefix}-001{extension} ...)");
        return Ok;
    }

    private async Task<int> ShiftAsync(string input, string outPath, string? by, CancellationToken ct)
    {
        if (!double.TryParse(by, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            error.WriteLine(english ? "Give the shift in seconds with --by <seconds> (negative moves back)." : "Kaydırmayı --by <saniye> ile ver (eksi değer geriye alır).");
            return Usage;
        }
        var shifted = CaptureEditor.Shift(await LoadAsync(input, ct), TimeSpan.FromSeconds(seconds));
        Save(outPath, shifted);
        output.WriteLine(english ? $"{shifted.Count} packets shifted by {seconds} s and written to {outPath}" : $"{shifted.Count} paket {seconds} sn kaydırıldı ve {outPath} dosyasına yazıldı");
        return Ok;
    }

    private async Task<int> ConvertAsync(string input, string outPath, CancellationToken ct)
    {
        var all = await LoadAsync(input, ct);
        Save(outPath, all);
        output.WriteLine(english ? $"{all.Count} packets written to {outPath}" : $"{all.Count} paket {outPath} dosyasına yazıldı");
        return Ok;
    }

    private async Task<int> CaptureAsync(string interfaceIds, string? outPath, string? filter, string? seconds, string? count,
        string? ringFiles, string? ringPackets, string? ringSeconds, CancellationToken ct)
    {
        if (outPath is null) { error.WriteLine(english ? "Give a file with --out <file>." : "--out <dosya> ile bir dosya ver."); return Usage; }
        var limit = long.TryParse(count, out var c) ? c : long.MaxValue;
        var duration = double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? TimeSpan.FromSeconds(s) : Timeout.InfiniteTimeSpan;
        var ring = int.TryParse(ringFiles, out var rf) && rf > 0 ? rf : 0;
        var perFilePackets = int.TryParse(ringPackets, out var rp) && rp > 0 ? rp : 100_000;
        var perFileSeconds = double.TryParse(ringSeconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var rs) && rs > 0 ? rs : double.PositiveInfinity;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(duration);
        var ids = interfaceIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var live = new LiveCaptureService();
        var sources = ids.Select(id => live.CreateSource(id, new LiveCaptureOptions { Filter = filter })).ToList();
        var channel = System.Threading.Channels.Channel.CreateUnbounded<RawPacket>();
        var readers = sources.Select(src => Task.Run(async () =>
        {
            try { await foreach (var raw in src.ReadAsync(cts.Token)) await channel.Writer.WriteAsync(raw with { InterfaceId = raw.InterfaceId ?? src.DisplayName }); }
            catch (OperationCanceledException) { /* time is up or Ctrl+C */ }
        })).ToArray();
        _ = Task.WhenAll(readers).ContinueWith(_ => channel.Writer.TryComplete());

        var extension = Path.GetExtension(outPath);
        var ringWriter = ring > 0 ? new RingFileWriter(outPath[..^extension.Length], extension, ring, perFilePackets, perFileSeconds, string.Join(", ", sources.Select(x => x.DisplayName))) : null;
        var segment = new List<ExportItem>();
        long total = 0;

        try
        {
            await foreach (var raw in channel.Reader.ReadAllAsync(CancellationToken.None))
            {
                if (ringWriter is not null) ringWriter.Add(raw); else segment.Add(new ExportItem(raw));
                total++;
                if (total >= limit) { cts.Cancel(); break; }
            }
        }
        finally
        {
            cts.Cancel();
            await Task.WhenAll(readers);
            foreach (var src in sources) await src.DisposeAsync();
        }

        if (ringWriter is not null)
        {
            ringWriter.Flush();
            output.WriteLine(english ? $"{total} packets saved, the newest {ringWriter.Files.Count} files are kept ({outPath[..^extension.Length]}-NNN{extension})" : $"{total} paket kaydedildi, en yeni {ringWriter.Files.Count} dosya tutuldu ({outPath[..^extension.Length]}-NNN{extension})");
            return Ok;
        }

        await using (var file = File.Create(outPath)) CaptureExporter.Write(file, segment.ToArray(), ExportFormat.PcapNg, string.Join(", ", sources.Select(x => x.DisplayName)));
        output.WriteLine(english ? $"{total} packets saved to {outPath}" : $"{total} paket {outPath} dosyasına kaydedildi");
        return Ok;
    }

    private int Subnet(string text, bool json)
    {
        var info = SubnetCalculator.Parse(text);
        if (info is null) { error.WriteLine(english ? "Use an address with a prefix, such as 192.168.1.0/24" : "Önekli bir adres ver, örneğin 192.168.1.0/24"); return Usage; }
        if (json) { output.WriteLine(JsonSerializer.Serialize(info, Json)); return Ok; }
        output.WriteLine($"{(english ? "Network" : "Ağ")}: {info.Network}/{info.Prefix}");
        if (info.Version == "4") output.WriteLine($"{(english ? "Mask" : "Maske")}: {info.Netmask}   {(english ? "Broadcast" : "Yayın")}: {info.Broadcast}");
        output.WriteLine($"{(english ? "Usable range" : "Kullanılabilir aralık")}: {info.FirstUsable} - {info.LastUsable}");
        output.WriteLine($"{(english ? "Addresses" : "Adres sayısı")}: {info.TotalAddresses}   {(english ? "Usable hosts" : "Kullanılabilir konak")}: {info.UsableHosts}");
        return Ok;
    }
}
