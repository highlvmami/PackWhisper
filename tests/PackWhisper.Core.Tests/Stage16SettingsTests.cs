using PackWhisper.Core.Settings;

namespace PackWhisper.Core.Tests;

/// <summary>Stage 16 settings: saved filters (item 20) and shortcut overrides (item 23).</summary>
public class Stage16SettingsTests
{
    [Fact]
    public void Saved_filters_drop_blank_entries_and_unknown_kinds()
    {
        var s = (AppSettings.Defaults with
        {
            SavedFilters =
            [
                new SavedFilter("  dns only ", " port 53 ", "capture"),
                new SavedFilter("", "tcp", "display"),
                new SavedFilter("x", "tcp", "other"),
            ],
        }).Normalize();
        var kept = Assert.Single(s.SavedFilters!);
        Assert.Equal("dns only", kept.Name);
        Assert.Equal("port 53", kept.Expression);
    }

    [Fact]
    public void Shortcut_overrides_are_limited_in_size()
    {
        var s = (AppSettings.Defaults with
        {
            ShortcutOverrides = new Dictionary<string, string> { ["save"] = "Ctrl+G", [new string('a', 50)] = "Ctrl+H", ["empty"] = "" },
        }).Normalize();
        Assert.Equal("Ctrl+G", Assert.Single(s.ShortcutOverrides!).Value);
    }
}
