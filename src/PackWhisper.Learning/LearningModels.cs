using System.Text.Json;

namespace PackWhisper.Learning;

/// <summary>Text in both languages (E5). Content files hold {"tr": "...", "en": "..."}; the UI picks the current language.</summary>
public sealed record LocalText(string Tr, string En)
{
    public string For(string lang) => lang == "en" ? (string.IsNullOrEmpty(En) ? Tr : En) : (string.IsNullOrEmpty(Tr) ? En : Tr);
}

/// <summary>One step of a lesson. A step with <see cref="Watch"/> is finished by real traffic: the first event of one of these kinds.</summary>
public sealed record LessonStep(string Id, LocalText Text, LocalText? Hint, List<string>? Watch, string? Go);

public sealed record Lesson(string Id, int Order, LocalText Title, LocalText Summary, string? Kurose, List<LessonStep> Steps);

public sealed record QuizQuestion(string Id, string Topic, LocalText Question, List<LocalText> Options, int Answer, LocalText Explanation, string? Source = null, string? Kurose = null);

public sealed record GlossaryTerm(string Id, LocalText Term, LocalText Short, LocalText Long, string? Kurose, List<string>? Aliases);

public static class ContentJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
