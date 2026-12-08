using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Learning;

/// <summary>Templates for questions made from the open capture (content/quizzes/generated.json). Placeholders: {n} packet, {conn}, {name}, {type}.</summary>
public sealed record GeneratedTemplate(LocalText Question, LocalText Explanation);

public sealed record GeneratedTemplates(GeneratedTemplate TcpFlags, GeneratedTemplate DnsTtl, GeneratedTemplate DnsRcode)
{
    public static readonly GeneratedTemplates Default = new(
        new(new("{n} numaralı paketin ({conn}) hangi bayrakları açık?", "Which flags are set on packet {n} ({conn})?"),
            new("Bayraklar TCP başlığındaki tek bitlerdir; bu paketin bayrakları: {answer}.", "Flags are single bits in the TCP header; this packet has: {answer}.")),
        new(new("{n} numaralı paketteki {name} {type} kaydının TTL değeri kaç saniye?", "What is the TTL, in seconds, of the {type} record for {name} in packet {n}?"),
            new("TTL, cevabın önbellekte en fazla kaç saniye tutulabileceğini söyler: {answer} saniye.", "The TTL says how long the answer may stay in a cache: {answer} seconds.")),
        new(new("{n} numaralı paketteki {name} sorgusunun cevap kodu nedir?", "What is the reply code of the DNS answer for {name} in packet {n}?"),
            new("Cevap kodu sorgunun sonucunu söyler: {answer}.", "The reply code tells the outcome of the query: {answer}.")));
}

/// <summary>E3: builds a quiz from the bank plus questions made from real captured packets. Deterministic for a seed.</summary>
public static class QuizBuilder
{
    public static string FlagsText(TcpFlags f)
    {
        var parts = new List<string>();
        if ((f & TcpFlags.Syn) != 0) parts.Add("SYN");
        if ((f & TcpFlags.Fin) != 0) parts.Add("FIN");
        if ((f & TcpFlags.Rst) != 0) parts.Add("RST");
        if ((f & TcpFlags.Psh) != 0) parts.Add("PSH");
        if ((f & TcpFlags.Ack) != 0) parts.Add("ACK");
        if ((f & TcpFlags.Urg) != 0) parts.Add("URG");
        return parts.Count == 0 ? "-" : string.Join("+", parts);
    }

    public static IReadOnlyList<QuizQuestion> Build(IReadOnlyList<QuizQuestion> bank, IReadOnlyList<QuizQuestion> generated, int count, int seed, string? topic = null)
    {
        var rnd = new Random(seed);
        var pool = bank.Where(q => topic == null || q.Topic == topic).OrderBy(_ => rnd.Next()).ToList();
        var fromCapture = generated.OrderBy(_ => rnd.Next()).ToList();
        var chosen = new List<QuizQuestion>();
        // Up to a third of the quiz from the capture, the rest from the bank; fill from the other source when one runs short.
        var wantGenerated = Math.Min(fromCapture.Count, Math.Max(count / 3, topic == null ? 1 : 0));
        chosen.AddRange(fromCapture.Take(wantGenerated));
        chosen.AddRange(pool.Take(count - chosen.Count));
        if (chosen.Count < count) chosen.AddRange(fromCapture.Skip(wantGenerated).Take(count - chosen.Count));
        return chosen.OrderBy(_ => rnd.Next()).Take(count).Select(q => ShuffleOptions(q, rnd)).ToList();
    }

    private static QuizQuestion ShuffleOptions(QuizQuestion q, Random rnd)
    {
        var order = Enumerable.Range(0, q.Options.Count).OrderBy(_ => rnd.Next()).ToList();
        return q with { Options = order.Select(i => q.Options[i]).ToList(), Answer = order.IndexOf(q.Answer) };
    }

    /// <summary>Questions about the packets in the open capture (E3). Needs a few distinct examples to be worth asking.</summary>
    public static IReadOnlyList<QuizQuestion> Generate(IReadOnlyList<NetEvent> events, GeneratedTemplates templates, int seed, int max = 6)
    {
        var rnd = new Random(seed);
        var result = new List<QuizQuestion>();

        var tcp = events.OfType<TcpEvent>().Where(e => e.PacketNumbers.Count > 0 && e.Flags != TcpFlags.None).ToList();
        foreach (var e in tcp.GroupBy(e => FlagsText(e.Flags)).Select(g => g.OrderBy(_ => rnd.Next()).First()).OrderBy(_ => rnd.Next()).Take(2))
        {
            var answer = FlagsText(e.Flags);
            var distractors = new[] { "SYN", "SYN+ACK", "ACK", "PSH+ACK", "FIN+ACK", "RST", "RST+ACK" }.Where(x => x != answer).OrderBy(_ => rnd.Next()).Take(3);
            result.Add(Make($"gen-flags-{e.PacketNumbers[0]}", "tcp", templates.TcpFlags, answer, distractors,
                new() { ["n"] = e.PacketNumbers[0].ToString(), ["conn"] = e.Connection?.ToString() ?? "?" }));
        }

        foreach (var e in events.OfType<MessageEvent>().Where(e => e.Message is DnsMessage { IsResponse: true, ResponseCode: 0 } m && m.Answers.Count > 0 && e.PacketNumbers.Count > 0)
                     .OrderBy(_ => rnd.Next()).Take(2))
        {
            var m = (DnsMessage)e.Message;
            var a = m.Answers[0];
            if (a.Ttl == 0) continue;
            var ttl = (int)a.Ttl;
            var options = new[] { ttl * 2, Math.Max(1, ttl / 2), 60, 300, 3600, 86400 }.Where(x => x != ttl).Distinct().OrderBy(_ => rnd.Next()).Take(3).Select(x => x.ToString());
            result.Add(Make($"gen-ttl-{e.PacketNumbers[0]}", "dns", templates.DnsTtl, ttl.ToString(), options,
                new() { ["n"] = e.PacketNumbers[0].ToString(), ["name"] = m.QueryName ?? a.Name, ["type"] = a.TypeName }));
        }

        var rcodes = events.OfType<MessageEvent>().Where(e => e.Message is DnsMessage { IsResponse: true } && e.PacketNumbers.Count > 0).GroupBy(e => ((DnsMessage)e.Message).ResponseCode).ToList();
        if (rcodes.Count > 0)
        {
            var e = rcodes.OrderBy(_ => rnd.Next()).First().First();
            var m = (DnsMessage)e.Message;
            var answer = m.ResponseCodeName;
            var options = new[] { "NOERROR", "NXDOMAIN", "SERVFAIL", "REFUSED" }.Where(x => x != answer).OrderBy(_ => rnd.Next()).Take(3);
            result.Add(Make($"gen-rcode-{e.PacketNumbers[0]}", "dns", templates.DnsRcode, answer, options,
                new() { ["n"] = e.PacketNumbers[0].ToString(), ["name"] = m.QueryName ?? "?" }));
        }

        return result.OrderBy(_ => rnd.Next()).Take(max).ToList();
    }

    private static QuizQuestion Make(string id, string topic, GeneratedTemplate t, string answer, IEnumerable<string> wrong, Dictionary<string, string> values)
    {
        string Fill(string s) { foreach (var (k, v) in values) s = s.Replace("{" + k + "}", v); return s.Replace("{answer}", answer); }
        LocalText Text(LocalText x) => new(Fill(x.Tr), Fill(x.En));
        var options = new List<LocalText> { new(answer, answer) };
        options.AddRange(wrong.Select(w => new LocalText(w, w)));
        return new QuizQuestion(id, topic, Text(t.Question), options, 0, Text(t.Explanation), Source: "capture");
    }
}
