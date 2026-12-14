namespace PackWhisper.Deployment.Tests;

public class NpcapDownloadTests
{
    [Fact]
    public void Picks_the_highest_plain_installer_and_ignores_sdk_and_oem_files()
    {
        var html = """
            <a href="/dist/npcap-1.79.exe">old</a>
            <a href="https://npcap.com/dist/npcap-1.85.exe">new</a>
            <a href="/dist/npcap-sdk-1.15.zip">sdk</a>
            <a href="/dist/npcap-1.90-oem.exe">oem</a>
            """;
        var latest = NpcapDownload.FindLatest(html)!.Value;
        Assert.Equal(new Version(1, 85), latest.Version);
        Assert.Equal("https://npcap.com/dist/npcap-1.85.exe", latest.Url);
        Assert.True(NpcapDownload.IsAllowedUrl(latest.Url));
    }

    [Theory]
    [InlineData("<a href=\"dist/npcap-1.85.exe\">x</a>")]
    [InlineData("<a href='../dist/npcap-1.85.exe'>x</a>")]
    [InlineData("<a href=\"http://www.npcap.com/dist/npcap-1.85.exe\">x</a>")]
    [InlineData("<a href=\"npcap-1.85.exe\">listing</a> dist/npcap-1.85.exe")]
    public void Accepts_relative_and_other_link_forms(string html)
    {
        var latest = NpcapDownload.FindLatest(html)!.Value;
        Assert.Equal("https://npcap.com/dist/npcap-1.85.exe", latest.Url);
    }

    [Fact]
    public void Finds_nothing_when_the_page_has_no_installer()
    {
        Assert.Null(NpcapDownload.FindLatest("<html>nothing here</html>"));
        Assert.Null(NpcapDownload.FindLatest(null!));
    }

    [Theory]
    [InlineData("http://npcap.com/dist/npcap-1.85.exe", false)]
    [InlineData("https://evil.example/dist/npcap-1.85.exe", false)]
    [InlineData("https://npcap.com.evil.example/dist/npcap-1.85.exe", false)]
    [InlineData("https://npcap.com/dist/../x/npcap-1.85.exe", false)]
    [InlineData("https://npcap.com/dist/setup.exe", false)]
    [InlineData("https://npcap.com/dist/npcap-1.85.exe", true)]
    public void Only_the_official_installer_url_is_allowed(string url, bool allowed) => Assert.Equal(allowed, NpcapDownload.IsAllowedUrl(url));
}
