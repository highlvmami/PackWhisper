using PackWhisper.Learning;
using PackWhisper.Server.Hosting;
using PackWhisper.Server.Sessions;

namespace PackWhisper.Server.Api;

/// <summary>Lessons, quiz bank and glossary, loaded once from content/ (E2-E4).</summary>
public sealed class LearningService(ServerOptions options)
{
    private readonly Lazy<LearningContent> _content = new(() => LearningContent.Load(options.ContentRoot));
    public LearningContent Content => _content.Value;
}

/// <summary>Stage 12: guided lessons checked against real traffic (E2), quiz (E3), glossary (E4). No scores, badges or quests.</summary>
public static class LearnEndpoints
{
    public static void MapLearnApi(this RouteGroupBuilder api)
    {
        var learn = api.MapGroup("/learn");

        learn.MapGet("/lessons", (LearningService l) => Results.Ok(l.Content.Lessons));
        learn.MapGet("/glossary", (LearningService l) => Results.Ok(l.Content.Glossary));
        learn.MapGet("/topics", (LearningService l) => Results.Ok(l.Content.Questions.Select(q => q.Topic).Distinct().Order()));

        // Where the open capture is now, so a lesson step only counts traffic that happens after it began.
        learn.MapGet("/position", (SessionManager s) =>
        {
            var session = s.Current;
            return Results.Ok(new PositionDto(session?.Id, session == null ? 0 : StepChecker.LastSequence(session.Events.Snapshot())));
        });

        learn.MapPost("/check", (CheckRequest r, SessionManager s) =>
        {
            var session = s.Current;
            if (session == null || r.Watch is not { Count: > 0 }) return Results.Ok(new StepCheck(false, null, null, null));
            // A different capture than the one the step started in: everything in it is new.
            long? since = r.Any == true || r.Session != session.Id ? null : r.Since;
            return Results.Ok(StepChecker.Check(session.Events.Snapshot(), r.Watch, since));
        });

        // A quiz from the bank, mixed with questions made from the open capture when there is one.
        learn.MapGet("/quiz", (LearningService l, SessionManager s, int? count, int? seed, string? topic, bool? capture) =>
        {
            var n = Math.Clamp(count ?? 10, 1, 30);
            var sd = seed ?? Environment.TickCount;
            IReadOnlyList<QuizQuestion> generated = capture != false && s.Current is { } session
                ? QuizBuilder.Generate(session.Events.Snapshot(), l.Content.Templates, sd)
                : [];
            return Results.Ok(QuizBuilder.Build(l.Content.Questions, generated, n, sd, string.IsNullOrWhiteSpace(topic) ? null : topic));
        });
    }

    public sealed record PositionDto(Guid? Session, long Sequence);
    public sealed record CheckRequest(List<string>? Watch, long? Since, Guid? Session, bool? Any);
}
