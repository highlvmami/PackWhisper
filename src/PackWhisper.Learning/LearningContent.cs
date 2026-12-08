using System.Text.Json;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Learning;

/// <summary>E2-E4: lessons, quiz bank and glossary, read from content/ (data files, never code).</summary>
public sealed class LearningContent
{
    public IReadOnlyList<Lesson> Lessons { get; }
    public IReadOnlyList<QuizQuestion> Questions { get; }
    public IReadOnlyList<GlossaryTerm> Glossary { get; }
    public GeneratedTemplates Templates { get; }
    /// <summary>Files that could not be read; shown in the log, never fatal.</summary>
    public IReadOnlyList<string> Problems { get; }

    public LearningContent(IReadOnlyList<Lesson> lessons, IReadOnlyList<QuizQuestion> questions, IReadOnlyList<GlossaryTerm> glossary, GeneratedTemplates templates, IReadOnlyList<string> problems)
    {
        Lessons = lessons; Questions = questions; Glossary = glossary; Templates = templates; Problems = problems;
    }

    public static LearningContent Load(string contentRoot)
    {
        var problems = new List<string>();
        var lessons = new List<Lesson>();
        var questions = new List<QuizQuestion>();
        var glossary = new List<GlossaryTerm>();
        var templates = GeneratedTemplates.Default;

        foreach (var file in Files(contentRoot, "lessons"))
            Read<Lesson>(file, problems, l => { if (Valid(l)) lessons.Add(l); else problems.Add($"{file}: invalid lesson"); });
        foreach (var file in Files(contentRoot, "quizzes"))
        {
            if (Path.GetFileName(file).StartsWith("generated", StringComparison.OrdinalIgnoreCase))
                Read<GeneratedTemplates>(file, problems, t => templates = t);
            else
                Read<List<QuizQuestion>>(file, problems, list => questions.AddRange(list.Where(q => ValidQuestion(q))));
        }
        foreach (var file in Files(contentRoot, "glossary"))
            Read<List<GlossaryTerm>>(file, problems, list => glossary.AddRange(list));

        return new LearningContent(
            lessons.OrderBy(l => l.Order).ThenBy(l => l.Id, StringComparer.Ordinal).ToList(),
            questions.GroupBy(q => q.Id).Select(g => g.First()).ToList(),
            glossary.OrderBy(g => g.Term.En, StringComparer.OrdinalIgnoreCase).ToList(), templates, problems);
    }

    private static IEnumerable<string> Files(string root, string folder)
    {
        var dir = Path.Combine(root, "content", folder);
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal) : [];
    }

    private static void Read<T>(string file, List<string> problems, Action<T> use)
    {
        try
        {
            var value = JsonSerializer.Deserialize<T>(File.ReadAllText(file), ContentJson.Options);
            if (value != null) use(value);
        }
        catch (Exception e) when (e is JsonException or IOException) { problems.Add($"{file}: {e.Message}"); }
    }

    public static bool ValidQuestion(QuizQuestion q) => q.Options is { Count: >= 2 } && q.Answer >= 0 && q.Answer < q.Options.Count;

    public static bool Valid(Lesson l) => l.Steps is { Count: > 0 } && l.Steps.All(s => s.Watch == null || s.Watch.All(w => Enum.TryParse<NetEventKind>(w, out _)));
}
