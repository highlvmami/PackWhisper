namespace PackWhisper.Core.Settings;

public enum ThemeMode { Dark, Light, System }

public enum UpdateChannel { Stable, Beta }

/// <summary>
/// All persistent user settings of one profile (O4). Every property has a sensible
/// default so that adding a setting never breaks an existing database: unknown/missing
/// JSON properties simply fall back to these defaults.
/// </summary>
public sealed record AppSettings
{
    /// <summary>UI language (E5). "tr" (default) or "en".</summary>
    public string Language { get; init; } = "tr";

    public ThemeMode Theme { get; init; } = ThemeMode.Dark;

    /// <summary>Open the UI in the default browser instead of the app window.</summary>
    public bool OpenInBrowser { get; init; }

    /// <summary>Interface used last time; pre-selected on next start (A1).</summary>
    public string? LastInterfaceId { get; init; }

    /// <summary>Plugin ids the user turned off (O1).</summary>
    public IReadOnlyList<string> DisabledPlugins { get; init; } = Array.Empty<string>();

    /// <summary>Check for a new version on start-up (O3, stage 2).</summary>
    public bool AutoUpdateCheck { get; init; } = true;

    public UpdateChannel UpdateChannel { get; init; } = UpdateChannel.Stable;

    /// <summary>Version the user chose to skip ("Bu sürümü atla"). Ignored for mandatory updates.</summary>
    public string? SkippedVersion { get; init; }

    /// <summary>Time of the last successful update check (shown in settings).</summary>
    public DateTimeOffset? LastUpdateCheck { get; init; }

    /// <summary>Packets sent to the UI packet list at most (older rows scroll out of the DOM, not out of memory).</summary>
    public int UiPacketListLimit { get; init; } = 5000;

    public static AppSettings Defaults { get; } = new();

    public static IReadOnlyList<string> SupportedLanguages { get; } = ["tr", "en"];

    /// <summary>Repairs values that a hand-edited/imported profile could break.</summary>
    public AppSettings Normalize() => this with
    {
        Language = SupportedLanguages.Contains(Language) ? Language : Defaults.Language,
        UiPacketListLimit = PackWhisper.Core.Compat.NetCompat.Clamp(UiPacketListLimit, 100, 100_000),
        DisabledPlugins = DisabledPlugins ?? Array.Empty<string>(),
    };
}
