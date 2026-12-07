using System.Text;
using PackWhisper.Core.Branding;
using PackWhisper.Core.Localization;
using PackWhisper.Core.Plugins;
using PackWhisper.Core.Settings;
using PackWhisper.Dissectors;

namespace PackWhisper.Core.Tests;

public class PluginCatalogTests
{
    [Fact]
    public void Built_in_dissectors_are_discovered_as_plugins()
    {
        var catalog = PluginCatalog.Load([typeof(BuiltInDissectors).Assembly], pluginDirectory: null, new HashSet<string>());

        var ids = catalog.Entries.Select(e => e.Id).ToArray();
        Assert.Contains("builtin.ethernet", ids);
        Assert.Contains("builtin.ipv4", ids);
        Assert.Contains("builtin.ipv6", ids);
        Assert.Contains("builtin.tcp", ids);
        Assert.Contains("builtin.udp", ids);
        Assert.All(catalog.Entries, e => Assert.Equal("builtin", e.Source));
    }

    [Fact]
    public void Disabled_plugins_are_listed_but_not_used()
    {
        var catalog = PluginCatalog.Load([typeof(BuiltInDissectors).Assembly], null, new HashSet<string> { "builtin.udp" });

        Assert.False(catalog.Entries.Single(e => e.Id == "builtin.udp").Enabled);
        Assert.DoesNotContain(catalog.EnabledDissectors, d => d.Descriptor.Id == "builtin.udp");
    }

    [Fact]
    public void A_broken_plugin_file_is_reported_not_fatal()
    {
        var dir = Directory.CreateTempSubdirectory("pw-plugins");
        File.WriteAllText(Path.Combine(dir.FullName, "broken.dll"), "not an assembly");
        var errors = new List<string>();

        var catalog = PluginCatalog.Load([typeof(BuiltInDissectors).Assembly], dir.FullName, new HashSet<string>(),
            (source, _) => errors.Add(source));

        Assert.Single(errors);
        Assert.NotEmpty(catalog.EnabledDissectors);
        dir.Delete(recursive: true);
    }
}

public class LocalizationTests
{
    private static LocalizationCatalog Real() =>
        LocalizationCatalog.LoadDirectory(Path.Combine(AppContext.BaseDirectory, "i18n"));

    [Fact]
    public void Nested_json_is_flattened_and_placeholders_replaced()
    {
        var catalog = new LocalizationCatalog();
        catalog.Add("tr", new MemoryStream(Encoding.UTF8.GetBytes("""{"a":{"b":"Merhaba {name}"}}""")));

        Assert.Equal("Merhaba Ada", catalog.Get("tr", "a.b", new Dictionary<string, string> { ["name"] = "Ada" }));
        Assert.Equal("missing.key", catalog.Get("tr", "missing.key"));
    }

    [Fact]
    public void English_falls_back_to_turkish_for_missing_keys()
    {
        var catalog = new LocalizationCatalog("tr");
        catalog.Add("tr", new MemoryStream("""{"only":"yalnız"}"""u8.ToArray()));
        catalog.Add("en", new MemoryStream("{}"u8.ToArray()));

        Assert.Equal("yalnız", catalog.Get("en", "only"));
    }

    [Fact]
    public void Shipped_language_files_have_the_same_keys()
    {
        var catalog = Real();
        var tr = catalog.GetAll("tr").Keys.ToHashSet();
        var en = catalog.GetAll("en").Keys.ToHashSet();

        Assert.NotEmpty(tr);
        Assert.Empty(tr.Except(en));
        Assert.Empty(en.Except(tr));
    }
}

public class SettingsAndBrandingTests
{
    [Fact]
    public void Defaults_are_turkish_and_dark()
    {
        Assert.Equal("tr", AppSettings.Defaults.Language);
        Assert.Equal(ThemeMode.Dark, AppSettings.Defaults.Theme);
        Assert.True(AppSettings.Defaults.AutoUpdateCheck);
    }

    [Fact]
    public void Normalize_repairs_invalid_values()
    {
        var fixedUp = new AppSettings { Language = "xx", UiPacketListLimit = 5 }.Normalize();

        Assert.Equal("tr", fixedUp.Language);
        Assert.Equal(100, fixedUp.UiPacketListLimit);
    }

    [Fact]
    public void Branding_comes_from_the_build_configuration()
    {
        Assert.Equal("PackWhisper", AppInfo.ProductName);
        Assert.StartsWith(AppInfo.Version.ToString(3), AppInfo.DisplayVersion);
    }

    [Fact]
    public void Portable_marker_switches_the_data_directory()
    {
        var dir = Directory.CreateTempSubdirectory("pw-portable");
        File.WriteAllText(Path.Combine(dir.FullName, AppPaths.PortableMarkerFile), "");

        var paths = AppPaths.Detect(dir.FullName);

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(dir.FullName, "data"), paths.DataDirectory);
        dir.Delete(recursive: true);
    }
}
