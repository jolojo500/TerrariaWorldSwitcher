using System.Text;

namespace TerrariaWorldSwitcher.Tests;

//One pretend computer: its own Terraria save folder and its own app data folder, both in the temp folder.
//Two of them in one test = two players.
public sealed class TestMachine : IDisposable
{
    public string Root { get; }
    public AppPaths Paths { get; }

    public TestMachine()
    {
        Root = Path.Combine(Path.GetTempPath(), "tws-tests", Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(Path.Combine(Root, "Terraria"), Path.Combine(Root, "data"));
    }

    //Writes files that look like a world to the scanner: a .wld with a real header (so the name can be read),
    //its .bak, and the .twld pair for tModLoader. The rest of the content is random.
    public WorldInfo CreateWorld(GameEdition edition, string fileName, string? displayName = null, int sizeBytes = 200_000, int seed = 1)
    {
        string dir = Paths.WorldsFor(edition);
        Directory.CreateDirectory(dir);

        var random = new Random(seed);

        File.WriteAllBytes(Path.Combine(dir, fileName + ".wld"), FakeWld(displayName ?? fileName, sizeBytes, random));
        File.WriteAllBytes(Path.Combine(dir, fileName + ".wld.bak"), FakeWld(displayName ?? fileName, sizeBytes / 2, random));

        if (edition == GameEdition.TModLoader)
        {
            File.WriteAllBytes(Path.Combine(dir, fileName + ".twld"), RandomBytes(random, 5_000));
            File.WriteAllBytes(Path.Combine(dir, fileName + ".twld.bak"), RandomBytes(random, 4_000));
        }

        return WorldScanner.Find(Paths, edition, fileName)
            ?? throw new InvalidOperationException("The fake world was not detected");
    }

    //Same layout as a 1.4 world file up to the world name
    public static byte[] FakeWld(string worldName, int sizeBytes, Random random)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory, Encoding.UTF8);

        const short sectionCount = 11;

        writer.Write(279);                                  //version
        writer.Write(Encoding.ASCII.GetBytes("relogic"));
        writer.Write((byte)2);                              //file type: world
        writer.Write((uint)1);                              //revision
        writer.Write((ulong)0);                             //favourite flags
        writer.Write(sectionCount);

        long tablePosition = memory.Position;
        for (int i = 0; i < sectionCount; i++) writer.Write(0);

        writer.Write((short)16);                            //tile frame flags
        writer.Write((byte)0);
        writer.Write((byte)0);

        int headerOffset = (int)memory.Position;
        writer.Write(worldName);

        int padding = Math.Max(0, sizeBytes - (int)memory.Position);
        writer.Write(RandomBytes(random, padding));

        memory.Position = tablePosition;
        writer.Write(headerOffset);

        writer.Flush();
        return memory.ToArray();
    }

    public static byte[] RandomBytes(Random random, int count)
    {
        var bytes = new byte[count];
        random.NextBytes(bytes);
        return bytes;
    }

    //file name -> content, to compare a world before and after a trip
    public static Dictionary<string, byte[]> Snapshot(WorldInfo world) =>
        world.Files.ToDictionary(f => f, f => File.ReadAllBytes(Path.Combine(world.Directory, f)));

    public static void AssertSameContent(Dictionary<string, byte[]> expected, WorldInfo actual)
    {
        Assert.Equal(expected.Keys.Order(), actual.Files.Order());

        foreach (var (file, content) in expected)
            Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(actual.Directory, file))), $"{file} differs");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            //temp folder, not worth failing a test over
        }
    }
}
