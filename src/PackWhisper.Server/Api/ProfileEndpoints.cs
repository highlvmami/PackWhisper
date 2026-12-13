using System.Text.Json;
using PackWhisper.Core.Settings;
using PackWhisper.Server.Sessions;
using PackWhisper.Server.Storage;

namespace PackWhisper.Server.Api;

public sealed record CreateProfileRequest(string Name, string? From);

public sealed record ProfileFile(string Format, int Version, string Name, AppSettings Settings);

public sealed record ImportProfileRequest(string? Name, ProfileFile? File);

/// <summary>Profile management (O4): switch, create (empty, copy or built-in), delete, export and import.</summary>
public static class ProfileEndpoints
{
    public const string FileFormat = "packwhisper-profile";
    public static readonly string[] BuiltIn = ["analysis", "presentation", "light"];

    /// <summary>Settings of a built-in profile, starting from the defaults.</summary>
    public static AppSettings BuiltInSettings(string id) => id switch
    {
        // Large buffer for long investigations.
        "analysis" => AppSettings.Defaults with { RingBufferMegabytes = 2000, UiPacketListLimit = 20_000 },
        // Light theme and bigger text for a projector or a screen share.
        "presentation" => AppSettings.Defaults with { Theme = ThemeMode.Light, UiScale = 1.25, PerformanceMode = "off" },
        // Small memory footprint for old computers.
        "light" => AppSettings.Defaults with { RingBufferMegabytes = 150, UiPacketListLimit = 1000, PerformanceMode = "on" },
        _ => AppSettings.Defaults,
    };

    /// <summary>Removes values that belong to this computer or this session, so a shared profile stays portable.</summary>
    public static AppSettings Portable(AppSettings s) => s with
    {
        RecentFiles = Array.Empty<RecentFile>(),
        LastInterfaceId = null,
        SkippedVersion = null,
        LastUpdateCheck = null,
    };

    public static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name!.Trim().Length <= 40 && name.Trim().All(c => !char.IsControl(c) && c != '/' && c != '\\');

    public static void MapProfilesApi(this RouteGroupBuilder api)
    {
        api.MapGet("/settings/profiles/builtin", () => Results.Ok(BuiltIn));

        api.MapPost("/settings/profiles/activate", async (CreateProfileRequest request, ISettingsStore store, SessionManager sessions) =>
        {
            if (!ValidName(request.Name)) return Results.BadRequest(new ApiError("errors.profile.name"));
            var name = request.Name.Trim();
            if (!(await store.ListProfilesAsync()).Contains(name)) return Results.NotFound(new ApiError("errors.profile.notFound"));
            await store.SetActiveProfileAsync(name);
            var settings = await store.LoadAsync();
            sessions.Current?.Packets.SetLimits(ApiEndpoints.Limits(settings));
            return Results.Ok(settings);
        });

        api.MapPost("/settings/profiles", async (CreateProfileRequest request, ISettingsStore store) =>
        {
            if (!ValidName(request.Name)) return Results.BadRequest(new ApiError("errors.profile.name"));
            var name = request.Name.Trim();
            if ((await store.ListProfilesAsync()).Contains(name)) return Results.Conflict(new ApiError("errors.profile.exists"));
            var source = request.From is { Length: > 0 } from && BuiltIn.Contains(from)
                ? BuiltInSettings(from)
                : request.From == "empty" ? AppSettings.Defaults : Portable(await store.LoadAsync());
            var previous = await store.GetActiveProfileAsync();
            await store.SetActiveProfileAsync(name);
            await store.SaveAsync(source);
            await store.SetActiveProfileAsync(previous);
            return Results.Ok(new { name, profiles = await store.ListProfilesAsync() });
        });

        api.MapDelete("/settings/profiles/{name}", async (string name, ISettingsStore store) =>
        {
            if (name == ISettingsStore.DefaultProfile) return Results.BadRequest(new ApiError("errors.profile.default"));
            return await store.DeleteProfileAsync(name)
                ? Results.Ok(new { active = await store.GetActiveProfileAsync(), profiles = await store.ListProfilesAsync() })
                : Results.NotFound(new ApiError("errors.profile.notFound"));
        });

        api.MapGet("/settings/profiles/export", async (ISettingsStore store) =>
            Results.Ok(new ProfileFile(FileFormat, 1, await store.GetActiveProfileAsync(), Portable(await store.LoadAsync()))));

        api.MapPost("/settings/profiles/import", async (ImportProfileRequest request, ISettingsStore store) =>
        {
            if (request.File is not { Settings: not null } file || file.Format != FileFormat || file.Version != 1)
                return Results.BadRequest(new ApiError("errors.profile.file"));
            var name = (request.Name ?? file.Name)?.Trim();
            if (!ValidName(name)) return Results.BadRequest(new ApiError("errors.profile.name"));
            // Never overwrite an existing profile: pick a free name.
            var existing = await store.ListProfilesAsync();
            var final = name!;
            for (var i = 2; existing.Contains(final); i++) final = $"{name} ({i})";
            var previous = await store.GetActiveProfileAsync();
            await store.SetActiveProfileAsync(final);
            await store.SaveAsync(Portable(file.Settings.Normalize()));
            await store.SetActiveProfileAsync(previous);
            return Results.Ok(new { name = final, profiles = await store.ListProfilesAsync() });
        });
    }
}
