using System.Net;
using PackWhisper.Learning;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Learning.Tests;

public class ContentTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "content", "lessons"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("content folder not found");
    }

    private static readonly Lazy<LearningContent> Content = new(() => LearningContent.Load(Root()));

    [Fact]
    public void Everything_loads_without_problems()
    {
        Assert.Empty(Content.Value.Problems);
        Assert.True(Content.Value.Lessons.Count >= 11);
        Assert.True(Content.Value.Questions.Count >= 30);
        Assert.True(Content.Value.Glossary.Count >= 30);
    }

    [Fact]
    public void Lessons_have_both_languages_and_known_watch_kinds()
    {
        foreach (var l in Content.Value.Lessons)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Title.Tr)); Assert.False(string.IsNullOrWhiteSpace(l.Title.En));
            Assert.False(string.IsNullOrWhiteSpace(l.Summary.Tr)); Assert.False(string.IsNullOrWhiteSpace(l.Summary.En));
            Assert.Equal(l.Steps.Count, l.Steps.Select(s => s.Id).Distinct().Count());
            foreach (var s in l.Steps)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Text.Tr), $"{l.Id}/{s.Id} tr");
                Assert.False(string.IsNullOrWhiteSpace(s.Text.En), $"{l.Id}/{s.Id} en");
                foreach (var w in s.Watch ?? []) Assert.True(Enum.TryParse<NetEventKind>(w, out _), $"{l.Id}/{s.Id}: {w}");
                Assert.True(s.Go is null or "lab" or "tools", $"{l.Id}/{s.Id} go");
            }
        }
        Assert.Equal(Content.Value.Lessons.Count, Content.Value.Lessons.Select(l => l.Id).Distinct().Count());
    }

    [Fact]
    public void Questions_are_well_formed()
    {
        foreach (var q in Content.Value.Questions)
        {
            Assert.True(LearningContent.ValidQuestion(q), q.Id);
            Assert.False(string.IsNullOrWhiteSpace(q.Question.Tr)); Assert.False(string.IsNullOrWhiteSpace(q.Question.En));
            Assert.False(string.IsNullOrWhiteSpace(q.Explanation.Tr)); Assert.False(string.IsNullOrWhiteSpace(q.Explanation.En));
            Assert.Equal(q.Options.Count, q.Options.Select(o => o.En).Distinct().Count());
        }
        Assert.Equal(Content.Value.Questions.Count, Content.Value.Questions.Select(q => q.Id).Distinct().Count());
    }

    [Fact]
    public void Glossary_terms_are_complete_and_unique()
    {
        foreach (var g in Content.Value.Glossary)
        {
            Assert.False(string.IsNullOrWhiteSpace(g.Short.Tr)); Assert.False(string.IsNullOrWhiteSpace(g.Short.En));
            Assert.False(string.IsNullOrWhiteSpace(g.Long.Tr)); Assert.False(string.IsNullOrWhiteSpace(g.Long.En));
            Assert.NotEmpty(g.Aliases ?? []);
        }
        Assert.Equal(Content.Value.Glossary.Count, Content.Value.Glossary.Select(g => g.Id).Distinct().Count());
    }
}

public class QuizTests
{
    private static readonly ConnectionId Conn = new("tcp", IPAddress.Parse("10.0.0.2"), 50000, IPAddress.Parse("93.184.216.34"), 443);

    private static TcpEvent Tcp(long packet, TcpFlags flags) => new()
    {
        Kind = NetEventKind.TcpSyn, Connection = Conn, Flags = flags, PacketNumbers = [packet], Sequence = packet,
    };

    private static MessageEvent Dns(long packet, int rcode, uint ttl) => new()
    {
        Kind = NetEventKind.DnsResponse, PacketNumbers = [packet], Sequence = packet,
        Message = new DnsMessage(1, true, 0, rcode, false, false, true, true, [new DnsQuestion("example.com", 1, 1)],
            rcode == 0 ? [new DnsRecord("example.com", 1, 1, ttl, "93.184.216.34")] : [], [], []),
    };

    [Fact]
    public void Flag_text_is_readable()
    {
        Assert.Equal("SYN+ACK", QuizBuilder.FlagsText(TcpFlags.Syn | TcpFlags.Ack));
        Assert.Equal("-", QuizBuilder.FlagsText(TcpFlags.None));
    }

    [Fact]
    public void Generates_questions_from_a_capture_with_the_true_answer_first()
    {
        var events = new List<NetEvent> { Tcp(1, TcpFlags.Syn), Tcp(2, TcpFlags.Syn | TcpFlags.Ack), Dns(3, 0, 300), Dns(4, 3, 0) };
        var qs = QuizBuilder.Generate(events, GeneratedTemplates.Default, 1);
        Assert.Contains(qs, q => q.Id.StartsWith("gen-flags"));
        Assert.Contains(qs, q => q.Id.StartsWith("gen-ttl"));
        Assert.Contains(qs, q => q.Id.StartsWith("gen-rcode"));
        foreach (var q in qs)
        {
            Assert.Equal(0, q.Answer);
            Assert.Equal(4, q.Options.Count);
            Assert.Equal(4, q.Options.Select(o => o.En).Distinct().Count());
        }
        var ttl = qs.First(q => q.Id.StartsWith("gen-ttl"));
        Assert.Equal("300", ttl.Options[0].En);
        Assert.Contains("example.com", ttl.Question.En);
    }

    [Fact]
    public void Empty_capture_gives_no_generated_questions() =>
        Assert.Empty(QuizBuilder.Generate([], GeneratedTemplates.Default, 1));

    [Fact]
    public void Build_is_deterministic_and_keeps_the_right_answer()
    {
        var bank = Enumerable.Range(0, 20).Select(i => new QuizQuestion($"q{i}", i % 2 == 0 ? "a" : "b", new("s", "q"),
            [new("doğru", "right"), new("y1", "w1"), new("y2", "w2"), new("y3", "w3")], 0, new("e", "e"))).ToList();
        var a = QuizBuilder.Build(bank, [], 8, 42);
        var b = QuizBuilder.Build(bank, [], 8, 42);
        Assert.Equal(a.Select(q => q.Id), b.Select(q => q.Id));
        Assert.All(a, q => Assert.Equal("right", q.Options[q.Answer].En));
        Assert.Equal(8, a.Count);
        Assert.All(QuizBuilder.Build(bank, [], 5, 1, "a"), q => Assert.Equal("a", q.Topic));
    }

    [Fact]
    public void Build_mixes_in_capture_questions()
    {
        var bank = Enumerable.Range(0, 20).Select(i => new QuizQuestion($"q{i}", "a", new("s", "q"), [new("a", "a"), new("b", "b")], 0, new("e", "e"))).ToList();
        var gen = QuizBuilder.Generate([Tcp(1, TcpFlags.Syn), Tcp(2, TcpFlags.Ack)], GeneratedTemplates.Default, 3);
        var quiz = QuizBuilder.Build(bank, gen, 9, 5);
        Assert.Contains(quiz, q => q.Source == "capture");
        Assert.Equal(9, quiz.Count);
    }
}

public class StepCheckerTests
{
    private static TcpEvent E(NetEventKind k, long seq) => new() { Kind = k, Sequence = seq, PacketNumbers = [seq * 10] };

    [Fact]
    public void Finds_a_watched_kind_after_the_start_point()
    {
        var events = new List<NetEvent> { E(NetEventKind.DnsQuery, 1), E(NetEventKind.TcpSyn, 2), E(NetEventKind.DnsQuery, 3) };
        var r = StepChecker.Check(events, ["DnsQuery"], 1);
        Assert.True(r.Done);
        Assert.Equal(3, r.Sequence);
        Assert.Equal(30, r.Packet);
    }

    [Fact]
    public void Nothing_new_means_not_done() =>
        Assert.False(StepChecker.Check([E(NetEventKind.DnsQuery, 1)], ["DnsQuery"], 1).Done);

    [Fact]
    public void Null_start_searches_the_whole_capture() =>
        Assert.True(StepChecker.Check([E(NetEventKind.DnsQuery, 1)], ["DnsQuery"], null).Done);

    [Fact]
    public void Unknown_kinds_never_match() =>
        Assert.False(StepChecker.Check([E(NetEventKind.DnsQuery, 1)], ["Bogus"], null).Done);

    [Fact]
    public void Last_sequence_of_an_empty_list_is_zero() => Assert.Equal(0, StepChecker.LastSequence([]));
}
