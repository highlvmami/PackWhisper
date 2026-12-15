using PackWhisper.Tools.Net;

namespace PackWhisper.Tools.Tests;

public sealed class DeviceInventoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pwinv").FullName;
    private string File_ => Path.Combine(_dir, "inv.json");
    private static LanDevice Dev(string ip, string mac) => new(ip, mac, "Acme", null, "device", false, false);
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void A_device_is_new_only_the_first_time()
    {
        var inv = new DeviceInventory(File_);
        Assert.Equal(["aa:bb:cc:00:00:01"], inv.Merge([Dev("10.0.0.2", "AA-BB-CC-00-00-01")], T0));
        Assert.Empty(inv.Merge([Dev("10.0.0.9", "aa:bb:cc:00:00:01")], T0.AddDays(1)));
        var d = Assert.Single(inv.All());
        Assert.Equal("10.0.0.9", d.LastAddress);
        Assert.Equal(2, d.Scans);
        Assert.Equal(T0, d.FirstSeen);
    }

    [Fact]
    public void Names_and_notes_survive_a_restart()
    {
        new DeviceInventory(File_).Merge([Dev("10.0.0.2", "aa:bb:cc:00:00:01")], T0);
        Assert.True(new DeviceInventory(File_).Describe("aa:bb:cc:00:00:01", "  Printer ", "hall"));
        var d = Assert.Single(new DeviceInventory(File_).All());
        Assert.Equal(("Printer", "hall"), (d.Name, d.Note));
    }

    [Fact]
    public void Remove_and_clear_forget_devices()
    {
        var inv = new DeviceInventory(File_);
        inv.Merge([Dev("10.0.0.2", "aa:bb:cc:00:00:01"), Dev("10.0.0.3", "aa:bb:cc:00:00:02")], T0);
        Assert.True(inv.Remove("aa:bb:cc:00:00:01"));
        Assert.Single(inv.All());
        inv.Clear();
        Assert.Empty(inv.All());
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void A_damaged_file_starts_an_empty_inventory()
    {
        File.WriteAllText(File_, "not json");
        Assert.Empty(new DeviceInventory(File_).All());
    }
}
