using PackWhisper.Deployment;

namespace PackWhisper.Deployment.Tests;

public class PackageInstallerTests
{
    [Fact]
    public void Installs_components_and_records_their_files()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var core = TestData.Zip(work, "core.zip", ("PackWhisper.exe", "v1"), ("wwwroot/index.html", "<html>"));
        var state = new PackageInstaller(root).Apply(null, [new StagedComponent("core", "1.0.0", core)], "1.0.0", InstallKind.Installer, false);

        Assert.Equal("v1", File.ReadAllText(Path.Combine(root, "PackWhisper.exe")));
        Assert.Equal(["PackWhisper.exe", "wwwroot/index.html"], state.Component("core")!.Files.Order());
        Assert.NotNull(InstallState.TryLoad(root));
    }

    [Fact]
    public void Update_replaces_files_and_removes_obsolete_ones()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var installer = new PackageInstaller(root);
        var v1 = installer.Apply(null, [new StagedComponent("core", "1.0.0", TestData.Zip(work, "v1.zip", ("a.txt", "1"), ("old.txt", "x")))],
            "1.0.0", InstallKind.Installer, false);
        var v2 = installer.Apply(v1, [new StagedComponent("core", "2.0.0", TestData.Zip(work, "v2.zip", ("a.txt", "2")))],
            "2.0.0", InstallKind.Installer, false);

        Assert.Equal("2", File.ReadAllText(Path.Combine(root, "a.txt")));
        Assert.False(File.Exists(Path.Combine(root, "old.txt")));
        Assert.Equal("2.0.0", v2.AppVersion);
    }

    [Fact]
    public void Failure_rolls_back_to_the_previous_files()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var installer = new PackageInstaller(root);
        var v1 = installer.Apply(null, [new StagedComponent("core", "1.0.0", TestData.Zip(work, "v1.zip", ("a.txt", "1")))],
            "1.0.0", InstallKind.Installer, false);
        var broken = Path.Combine(work, "broken.zip");
        File.WriteAllText(broken, "not a zip");

        Assert.ThrowsAny<Exception>(() => installer.Apply(v1,
            [new StagedComponent("core", "2.0.0", TestData.Zip(work, "v2.zip", ("a.txt", "2"))), new StagedComponent("lessons", "2.0.0", broken)],
            "2.0.0", InstallKind.Installer, false));

        Assert.Equal("1", File.ReadAllText(Path.Combine(root, "a.txt")));
        Assert.Equal("1.0.0", InstallState.TryLoad(root)!.AppVersion);
    }

    [Fact]
    public void Cancellation_rolls_back()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => new PackageInstaller(root).Apply(null,
            [new StagedComponent("core", "1.0.0", TestData.Zip(work, "v1.zip", ("a.txt", "1")))], "1.0.0", InstallKind.Installer, false, ct: cts.Token));
        Assert.False(File.Exists(Path.Combine(root, "a.txt")));
    }

    [Fact]
    public void Zip_slip_entries_are_rejected()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var evil = TestData.Zip(work, "evil.zip", ("../escaped.txt", "x"));
        Assert.ThrowsAny<Exception>(() => new PackageInstaller(root).Apply(null, [new StagedComponent("core", "1.0.0", evil)], "1.0.0", InstallKind.Installer, false));
        Assert.False(File.Exists(Path.Combine(work, "escaped.txt")));
    }

    [Fact]
    public void Modify_removes_unselected_components()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var installer = new PackageInstaller(root);
        var state = installer.Apply(null,
            [new StagedComponent("core", "1.0.0", TestData.Zip(work, "c.zip", ("a.txt", "1"))),
             new StagedComponent("ctf", "1.0.0", TestData.Zip(work, "t.zip", ("content/ctf/1.json", "{}")))],
            "1.0.0", InstallKind.Installer, false);
        state = installer.Apply(state, [], "1.0.0", InstallKind.Installer, false, removeComponents: ["ctf"]);

        Assert.Null(state.Component("ctf"));
        Assert.False(File.Exists(Path.Combine(root, "content", "ctf", "1.json")));
        Assert.True(File.Exists(Path.Combine(root, "a.txt")));
    }

    [Fact]
    public void Remove_all_deletes_only_listed_files()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var installer = new PackageInstaller(root);
        var state = installer.Apply(null, [new StagedComponent("core", "1.0.0", TestData.Zip(work, "c.zip", ("bin/a.dll", "1")))],
            "1.0.0", InstallKind.Installer, false);
        File.WriteAllText(Path.Combine(root, "user-note.txt"), "keep me");
        installer.RemoveAll(state);

        Assert.False(Directory.Exists(Path.Combine(root, "bin")));
        Assert.True(File.Exists(Path.Combine(root, "user-note.txt")));
    }

    [Fact]
    public async Task Offline_package_copies_with_checksum_verification()
    {
        var dir = TestData.TempDir();
        var zip = TestData.Zip(dir, "packwhisper-core-1.0.0.zip", ("a.txt", "1"));
        var manifest = TestData.Manifest("1.0.0", null, TestData.Component("core", required: true, sha: TestData.Sha(zip)));
        File.WriteAllText(Path.Combine(dir, ManifestClient.ManifestAssetName), manifest.ToJson());

        var package = OfflinePackage.TryOpen(dir);
        Assert.NotNull(package);
        var target = Path.Combine(TestData.TempDir(), "core.zip");
        await package.CopyAsync(manifest.Components[0], target, null, CancellationToken.None);
        Assert.Equal(TestData.Sha(zip), TestData.Sha(target));

        var tampered = manifest.Components[0] with { Sha256 = TestData.Hash };
        await Assert.ThrowsAsync<ChecksumMismatchException>(() => package.CopyAsync(tampered, target, null, CancellationToken.None));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Offline_package_needs_every_component_file()
    {
        var dir = TestData.TempDir();
        File.WriteAllText(Path.Combine(dir, ManifestClient.ManifestAssetName), TestData.Manifest().ToJson());
        Assert.Null(OfflinePackage.TryOpen(dir));
    }

    [Fact]
    public void Pending_update_is_taken_once()
    {
        var dir = TestData.TempDir();
        new PendingUpdate { FromVersion = "1.0.0", ToVersion = "1.1.0", Succeeded = true }.Save(dir);
        Assert.Equal("1.1.0", PendingUpdate.TryPeek(dir)!.ToVersion);
        Assert.True(PendingUpdate.TryTake(dir)!.Succeeded);
        Assert.Null(PendingUpdate.TryTake(dir));
    }

    private const string SelfContained = "{\"runtimeOptions\":{\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"8.0.0\"}]}}";

    [Fact]
    public void An_update_that_loses_the_runtime_files_is_rolled_back()
    {
        var work = TestData.TempDir();
        var root = Path.Combine(work, "app");
        var installer = new PackageInstaller(root);
        var v1 = installer.Apply(null, [new StagedComponent("core", "1.0.0", TestData.Zip(work, "v1.zip",
            ("PackWhisper.exe", "1"), ("PackWhisper.runtimeconfig.json", SelfContained), ("hostpolicy.dll", "h"), ("coreclr.dll", "c"), ("System.Private.CoreLib.dll", "l")))],
            "1.0.0", InstallKind.Installer, false);

        // The next core no longer carries the runtime files and no runtime component comes along.
        var broken = TestData.Zip(work, "v2.zip", ("PackWhisper.exe", "2"), ("PackWhisper.runtimeconfig.json", SelfContained));
        Assert.Throws<InvalidDataException>(() => installer.Apply(v1, [new StagedComponent("core", "2.0.0", broken)], "2.0.0", InstallKind.Installer, false));

        Assert.Equal("1", File.ReadAllText(Path.Combine(root, "PackWhisper.exe")));
        Assert.True(File.Exists(Path.Combine(root, "coreclr.dll")));
    }
}
