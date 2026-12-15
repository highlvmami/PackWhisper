namespace PackWhisper.Core.Settings;

public enum ThemeMode { Dark, Light, System, Contrast }

/// <summary>Colours of packet rows and charts. ColorBlind uses a palette that stays distinguishable for the common kinds of colour blindness.</summary>
public enum ColorPalette { Standard, ColorBlind }

public enum UpdateChannel { Stable, Beta }

/// <summary>A packet list column (P10): a built-in column id, or <c>field</c> with a protocol field key.</summary>
public sealed record ColumnSetting(string Id, int? Width = null, string? Field = null, string? Title = null);

/// <summary>Row colouring rule (P9): rows matching <see cref="Filter"/> (display filter syntax) get <see cref="Color"/>.</summary>
/// <summary>Capture alert (stage 13): while a live capture runs, a packet matching <see cref="Filter"/> (display filter syntax) raises a notice.</summary>
public sealed record AlertRule(string Name, string Filter, bool Enabled = true);

public sealed record ColoringRule(string Name, string Filter, string Color, bool Enabled = true);

/// <summary>Window layout (P15). Widths in CSS pixels.</summary>
public sealed record LayoutSetting(int LeftWidth = 270, int RightWidth = 290, bool LeftVisible = true, bool RightVisible = true, bool TimelineVisible = true);

/// <summary>Recently opened capture file (P16). <see cref="Path"/> is null when it was uploaded from a browser.</summary>
public sealed record RecentFile(string Name, string? Path, DateTimeOffset OpenedAt);

/// <summary>
/// All persistent user settings of one profile (O4). Every property has a sensible
/// default so that adding a setting never breaks an existing database: unknown/missing
/// JSON properties simply fall back to these defaults.
/// </summary>
public sealed record AppSettings
{
    /// <summary>UI language (E5). "tr" (default), "en", "de" or "es".</summary>
    public string Language { get; init; } = "tr";

    public ThemeMode Theme { get; init; } = ThemeMode.Dark;

    public ColorPalette Palette { get; init; } = ColorPalette.Standard;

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

    /// <summary>Memory the packet ring buffer may use, in MB (A6). Oldest packets are dropped beyond it.</summary>
    public int RingBufferMegabytes { get; init; } = 500;

    /// <summary>Packets kept at most (A6). 0 = only the memory limit applies.</summary>
    public int RingBufferPackets { get; init; }

    /// <summary>Capture filter (BPF, A4) used last time; offered again on the next start.</summary>
    public string? CaptureFilter { get; init; }

    /// <summary>Packet list columns (P10); null = the default set.</summary>
    public IReadOnlyList<ColumnSetting>? PacketColumns { get; init; }

    /// <summary>Row colouring rules (P9); null = the default rules.</summary>
    public IReadOnlyList<ColoringRule>? ColoringRules { get; init; }

    /// <summary>Colour packet rows by the rules above.</summary>
    public bool ColorRows { get; init; } = true;

    /// <summary>Alert rules for live capture; null or empty = no alerts.</summary>
    public IReadOnlyList<AlertRule>? AlertRules { get; init; }

    /// <summary>H6 — "auto" (turn on when the UI struggles), "on" or "off".</summary>
    public string PerformanceMode { get; init; } = "auto";

    public LayoutSetting Layout { get; init; } = new();

    /// <summary>UI zoom (P17): 1 = 100 %.</summary>
    public double UiScale { get; init; } = 1;

    /// <summary>Item 20: filters the user saved by name. Kind is "display" or "capture".</summary>
    public IReadOnlyList<SavedFilter>? SavedFilters { get; init; }

    /// <summary>Item 23: shortcut action id to key combination ("Ctrl+Shift+X"); only actions the user changed.</summary>
    public IReadOnlyDictionary<string, string>? ShortcutOverrides { get; init; }

    /// <summary>Most recent first, at most <see cref="MaxRecentFiles"/>.</summary>
    public IReadOnlyList<RecentFile> RecentFiles { get; init; } = Array.Empty<RecentFile>();

    public const int MaxRecentFiles = 10;

    public static AppSettings Defaults { get; } = new();

    /// <summary>Puts a file at the top of the recent list (P16).</summary>
    public AppSettings WithRecentFile(string name, string? path, DateTimeOffset now)
    {
        var list = new List<RecentFile> { new(name, path, now) };
        list.AddRange((RecentFiles ?? Array.Empty<RecentFile>()).Where(r =>
            path is null ? !(r.Path is null && r.Name == name) : !string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)));
        return this with { RecentFiles = list.Take(MaxRecentFiles).ToArray() };
    }

    public static IReadOnlyList<string> SupportedLanguages { get; } = ["tr", "en", "de", "es"];

    /// <summary>Repairs values that a hand-edited/imported profile could break.</summary>
    public AppSettings Normalize() => this with
    {
        Language = SupportedLanguages.Contains(Language) ? Language : Defaults.Language,
        UiPacketListLimit = PackWhisper.Core.Compat.NetCompat.Clamp(UiPacketListLimit, 100, 100_000),
        DisabledPlugins = DisabledPlugins ?? Array.Empty<string>(),
        RingBufferMegabytes = PackWhisper.Core.Compat.NetCompat.Clamp(RingBufferMegabytes, 50, 32_000),
        RingBufferPackets = PackWhisper.Core.Compat.NetCompat.Clamp(RingBufferPackets, 0, 100_000_000),
        PerformanceMode = PerformanceMode is "on" or "off" ? PerformanceMode : "auto",
        CaptureFilter = string.IsNullOrWhiteSpace(CaptureFilter) ? null : CaptureFilter!.Trim(),
        PacketColumns = PacketColumns is { Count: > 0 } columns
            ? columns.Where(c => !string.IsNullOrWhiteSpace(c.Id)).Take(40)
                .Select(c => c with { Width = c.Width is { } w ? PackWhisper.Core.Compat.NetCompat.Clamp(w, 30, 2000) : null }).ToArray()
            : null,
        AlertRules = AlertRules?.Where(r => !string.IsNullOrWhiteSpace(r.Filter)).Take(50).ToArray(),
        ColoringRules = ColoringRules?.Where(r => !string.IsNullOrWhiteSpace(r.Filter)).Take(100).ToArray(),
        Layout = (Layout ?? new LayoutSetting()) is var l
            ? l with { LeftWidth = PackWhisper.Core.Compat.NetCompat.Clamp(l.LeftWidth, 160, 800), RightWidth = PackWhisper.Core.Compat.NetCompat.Clamp(l.RightWidth, 180, 900) }
            : new LayoutSetting(),
        UiScale = UiScale is >= 0.7 and <= 2 ? UiScale : 1,
        SavedFilters = SavedFilters?.Where(f => !string.IsNullOrWhiteSpace(f.Name) && !string.IsNullOrWhiteSpace(f.Expression) && f.Kind is "display" or "capture").Take(100)
            .Select(f => f with { Name = f.Name.Trim().Length > 60 ? f.Name.Trim().Substring(0, 60) : f.Name.Trim(), Expression = f.Expression.Trim().Length > 500 ? f.Expression.Trim().Substring(0, 500) : f.Expression.Trim() }).ToArray(),
        ShortcutOverrides = ShortcutOverrides?.Where(kv => kv.Key.Length is > 0 and <= 30 && kv.Value.Length is > 0 and <= 30).Take(80).ToDictionary(kv => kv.Key, kv => kv.Value),
        RecentFiles = (RecentFiles ?? Array.Empty<RecentFile>()).Take(MaxRecentFiles).ToArray(),
    };
}

/// <summary>A filter saved under a name (item 20).</summary>
public sealed record SavedFilter(string Name, string Expression, string Kind);
