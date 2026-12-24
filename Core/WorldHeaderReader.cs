using System.Text;

namespace TerrariaWorldSwitcher;

//Reads the in-game world name out of a .wld file, so the list can show "My World" instead of "My_World".
//Best effort: any surprise in the file just means we fall back to the file name.
public static class WorldHeaderReader
{
    public static string? TryReadName(string wldPath)
    {
        try
        {
            //ReadWrite share so we never get in the way of the game
            using var file = new FileStream(wldPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new BinaryReader(file, Encoding.UTF8);

            int version = reader.ReadInt32();
            if (version < 88 || version > 100_000) return null; //older files have no section table

            if (version >= 135)
            {
                //"relogic" + 1 byte file type, then revision (4 bytes) and favourite flags (8 bytes)
                string magic = Encoding.ASCII.GetString(reader.ReadBytes(7));
                if (magic != "relogic") return null;
                reader.ReadByte();
                reader.ReadUInt32();
                reader.ReadUInt64();
            }

            //section table: the first section is the header and it starts with the world name
            short sectionCount = reader.ReadInt16();
            if (sectionCount <= 0 || sectionCount > 64) return null;

            int headerOffset = reader.ReadInt32();
            if (headerOffset <= 0 || headerOffset >= file.Length) return null;

            file.Position = headerOffset;
            string name = reader.ReadString();

            if (string.IsNullOrWhiteSpace(name) || name.Length > 200) return null;
            if (name.Any(char.IsControl)) return null;

            return name.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            return null;
        }
    }
}
