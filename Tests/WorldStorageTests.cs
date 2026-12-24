using System.IO.Compression;

namespace TerrariaWorldSwitcher.Tests;

//Everything that happens on one machine: finding worlds, archiving, disabling, restoring, installing a zip.
public class WorldStorageTests : IDisposable
{
    private readonly TestMachine _machine = new();

    public void Dispose() => _machine.Dispose();

    [Theory]
    [InlineData("World.wld", "World")]
    [InlineData("World.wld.bak", "World")]
    [InlineData("World.wld.bak2", "World")]
    [InlineData("World.twld", "World")]
    [InlineData("World.twld.bak", "World")]
    [InlineData("My.Dotted.World.wld", "My.Dotted.World")]
    [InlineData("UPPER.WLD", "UPPER")]
    public void World_files_are_recognised(string fileName, string expectedWorld)
    {
        Assert.True(WorldFiles.TryGetWorldName(fileName, out string world));
        Assert.Equal(expectedWorld, world);
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("World.zip")]
    [InlineData(".wld")]
    [InlineData("../World.wld")]
    [InlineData("sub/World.wld")]
    [InlineData("sub\\World.wld")]
    [InlineData("C:World.wld")]
    [InlineData("")]
    public void Other_files_are_not(string fileName)
    {
        Assert.False(WorldFiles.TryGetWorldName(fileName, out _));
    }

    [Fact]
    public void Scanner_groups_files_per_world_and_reads_the_in_game_name()
    {
        _machine.CreateWorld(GameEdition.TModLoader, "My_World", displayName: "My World");
        _machine.CreateWorld(GameEdition.TModLoader, "Other");

        string dir = _machine.Paths.WorldsFor(GameEdition.TModLoader);
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "not a world");
        File.WriteAllText(Path.Combine(dir, "Orphan.wld.bak"), "a backup without its world");

        var worlds = WorldScanner.GetWorlds(_machine.Paths, GameEdition.TModLoader);

        Assert.Equal(new[] { "My_World", "Other" }, worlds.Select(w => w.Name));
        Assert.Equal("My World", worlds[0].DisplayName);
        Assert.Equal(
            new[] { "My_World.twld", "My_World.twld.bak", "My_World.wld", "My_World.wld.bak" },
            worlds[0].Files);
    }

    [Fact]
    public void Vanilla_and_tModLoader_worlds_live_in_different_folders()
    {
        _machine.CreateWorld(GameEdition.Vanilla, "Plain");
        _machine.CreateWorld(GameEdition.TModLoader, "Modded");

        Assert.Equal("Plain", Assert.Single(WorldScanner.GetWorlds(_machine.Paths, GameEdition.Vanilla)).Name);
        Assert.Equal("Modded", Assert.Single(WorldScanner.GetWorlds(_machine.Paths, GameEdition.TModLoader)).Name);

        Assert.EndsWith(Path.Combine("Terraria", "Worlds"), _machine.Paths.WorldsFor(GameEdition.Vanilla));
        Assert.EndsWith(Path.Combine("Terraria", "tModLoader", "Worlds"), _machine.Paths.WorldsFor(GameEdition.TModLoader));
    }

    [Fact]
    public void A_file_that_is_not_a_real_world_falls_back_to_its_file_name()
    {
        string dir = _machine.Paths.WorldsFor(GameEdition.Vanilla);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Garbage.wld"), "definitely not a world header");

        var world = Assert.Single(WorldScanner.GetWorlds(_machine.Paths, GameEdition.Vanilla));

        Assert.Equal("Garbage", world.DisplayName);
    }

    [Fact]
    public void Disable_then_restore_gives_back_the_same_world()
    {
        var world = _machine.CreateWorld(GameEdition.TModLoader, "Base");
        var before = TestMachine.Snapshot(world);

        WorldDisabler.Disable(_machine.Paths, world);

        Assert.Empty(WorldScanner.GetWorlds(_machine.Paths, GameEdition.TModLoader));
        Assert.Equal("Base", Assert.Single(WorldRestorer.ListDisabled(_machine.Paths, GameEdition.TModLoader)).Name);

        var restored = WorldRestorer.RestoreDisabledWorld(_machine.Paths, GameEdition.TModLoader, "Base");

        Assert.Null(restored.BackupOfReplaced);
        TestMachine.AssertSameContent(before, restored.World);
        Assert.Empty(WorldRestorer.ListDisabled(_machine.Paths, GameEdition.TModLoader));
    }

    [Fact]
    public void Restoring_over_an_existing_world_archives_it_first()
    {
        var old = _machine.CreateWorld(GameEdition.Vanilla, "Base", seed: 1);
        var oldContent = TestMachine.Snapshot(old);
        WorldDisabler.Disable(_machine.Paths, old);

        var newer = _machine.CreateWorld(GameEdition.Vanilla, "Base", seed: 2);
        var newerContent = TestMachine.Snapshot(newer);

        var restored = WorldRestorer.RestoreDisabledWorld(_machine.Paths, GameEdition.Vanilla, "Base");

        //the disabled copy is back...
        TestMachine.AssertSameContent(oldContent, restored.World);

        //...and the one it replaced can be brought back from the archive
        Assert.NotNull(restored.BackupOfReplaced);
        var again = WorldRestorer.RestoreFromArchive(_machine.Paths, restored.BackupOfReplaced!, GameEdition.Vanilla);
        TestMachine.AssertSameContent(newerContent, again.World);
    }

    [Fact]
    public void Archives_are_listed_newest_first_and_capped()
    {
        var world = _machine.CreateWorld(GameEdition.Vanilla, "Base", sizeBytes: 2_000);

        for (int i = 0; i < WorldArchiver.MaxArchivesPerWorld + 3; i++)
            WorldArchiver.ArchiveWorld(_machine.Paths, world);

        var archives = WorldArchiver.ListArchives(_machine.Paths, GameEdition.Vanilla);

        Assert.Equal(WorldArchiver.MaxArchivesPerWorld, archives.Count);
        Assert.Equal(archives.OrderByDescending(a => a.Created).Select(a => a.ZipPath), archives.Select(a => a.ZipPath));
        Assert.Empty(Directory.GetFiles(_machine.Paths.Staging));
    }

    [Fact]
    public void Installing_a_zip_with_a_path_that_escapes_the_folder_is_refused()
    {
        string zipPath = MakeZip(("../../evil.wld", "x"));

        Assert.Throws<InvalidDataException>(() => WorldInstaller.Install(_machine.Paths, zipPath, GameEdition.Vanilla));
        Assert.False(File.Exists(Path.Combine(_machine.Root, "evil.wld")));
    }

    [Fact]
    public void Installing_a_zip_with_something_else_than_one_world_is_refused()
    {
        Assert.Throws<InvalidDataException>(() =>
            WorldInstaller.Install(_machine.Paths, MakeZip(("A.wld", "a"), ("virus.exe", "x")), GameEdition.Vanilla));

        Assert.Throws<InvalidDataException>(() =>
            WorldInstaller.Install(_machine.Paths, MakeZip(("A.wld", "a"), ("B.wld", "b")), GameEdition.Vanilla));

        Assert.Throws<InvalidDataException>(() =>
            WorldInstaller.Install(_machine.Paths, MakeZip(("A.wld.bak", "only a backup")), GameEdition.Vanilla));

        string notAZip = Path.Combine(_machine.Root, "fake.zip");
        File.WriteAllText(notAZip, "this is not a zip");
        Assert.Throws<InvalidDataException>(() => WorldInstaller.Install(_machine.Paths, notAZip, GameEdition.Vanilla));

        //nothing got through
        Assert.Empty(WorldScanner.GetWorlds(_machine.Paths, GameEdition.Vanilla));
    }

    [Fact]
    public void Settings_survive_a_restart_and_remember_friends()
    {
        var settings = SettingsStore.Load(_machine.Paths);
        Assert.False(string.IsNullOrWhiteSpace(settings.DisplayName)); //defaults to the OS user

        settings.DisplayName = "jolojo";
        settings.Edition = GameEdition.Vanilla;
        SettingsStore.Save(_machine.Paths, settings);

        SettingsStore.RememberFriend(_machine.Paths, "Bob", "192.168.1.20");
        SettingsStore.RememberFriend(_machine.Paths, "Alice", "10.0.0.5:8000");
        SettingsStore.RememberFriend(_machine.Paths, "bob", "192.168.1.99"); //same person, new address

        var reloaded = SettingsStore.Load(_machine.Paths);

        Assert.Equal("jolojo", reloaded.DisplayName);
        Assert.Equal(GameEdition.Vanilla, reloaded.Edition);
        Assert.Equal(new[] { "bob", "Alice" }, reloaded.Friends.Select(f => f.Name));
        Assert.Equal("192.168.1.99", reloaded.Friends[0].Address);
    }

    [Fact]
    public void A_broken_settings_file_does_not_break_the_app()
    {
        Directory.CreateDirectory(_machine.Paths.DataRoot);
        File.WriteAllText(_machine.Paths.SettingsFile, "{ this is not json");

        var settings = SettingsStore.Load(_machine.Paths);

        Assert.Equal(TransferProtocol.DefaultPort, settings.Port);
        Assert.Empty(settings.Friends);
    }

    [Theory]
    [InlineData("192.168.1.20", "192.168.1.20", 7777)]
    [InlineData(" 192.168.1.20:8000 ", "192.168.1.20", 8000)]
    [InlineData("my-pc", "my-pc", 7777)]
    [InlineData("[::1]:9000", "::1", 9000)]
    [InlineData("fe80::1", "fe80::1", 7777)]
    public void Addresses_are_parsed(string text, string host, int port)
    {
        Assert.Equal((host, port), TransferProtocol.ParseAddress(text, 7777));
    }

    [Theory]
    [InlineData("")]
    [InlineData("host:notaport")]
    [InlineData("host:70000")]
    [InlineData("two words")]
    public void Bad_addresses_give_a_readable_error(string text)
    {
        Assert.Throws<TransferException>(() => TransferProtocol.ParseAddress(text, 7777));
    }

    private string MakeZip(params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(_machine.Root);
        string zipPath = Path.Combine(_machine.Root, Guid.NewGuid().ToString("N") + ".zip");

        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }

        return zipPath;
    }
}
