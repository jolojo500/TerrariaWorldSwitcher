using System;
using TerrariaWorldSwitcher;

namespace UI.Models;

//One world card in the lists
public class WorldDisplayInfo
{
    public required WorldInfo World { get; init; }

    public string Name { get; init; } = "";

    //the file name, only shown when it differs from the in-game name
    public string FileName { get; init; } = "";
    public bool ShowFileName => FileName.Length > 0;

    public string SizeFormatted { get; init; } = "";
    public string LastModified { get; init; } = "";

    //"Received from Bob", "With Bob since ..." (empty when there is nothing to say)
    public string Status { get; init; } = "";
    public bool ShowStatus => Status.Length > 0;
}

//An address a friend can type to reach this machine
public class AddressDisplayInfo
{
    public string Address { get; init; } = "";
    public string Adapter { get; init; } = "";
}

//One stop of the rotation
public class HostDisplayInfo
{
    public string Name { get; init; } = "";
    public string Since { get; init; } = "";
    public bool IsCurrent { get; init; }
}

//One saved version of a world
public class ArchiveDisplayInfo
{
    public required ArchiveInfo Archive { get; init; }
    public string Label { get; init; } = "";
    public string Size { get; init; } = "";
}

//Someone we already exchanged a world with
public class FriendDisplayInfo
{
    public string Name { get; init; } = "";
    public string Address { get; init; } = "";
    public string Label => $"{Name}  ·  {Address}";
}

public static class Format
{
    public static string Size(long bytes)
    {
        double mb = bytes / (1024.0 * 1024.0);
        return mb >= 0.1 ? $"{mb:F1} MB" : $"{Math.Max(1, bytes / 1024)} KB";
    }

    public static string Ago(DateTime time)
    {
        if (time == DateTime.MinValue) return "Unknown";

        var timeAgo = DateTime.Now - time;

        if (timeAgo.TotalMinutes < 1) return "just now";
        if (timeAgo.TotalHours < 1) return $"{(int)timeAgo.TotalMinutes} minutes ago";
        if (timeAgo.TotalDays < 1) return $"{(int)timeAgo.TotalHours} hours ago";

        return time.ToString("yyyy-MM-dd HH:mm");
    }

    public static string Date(DateTimeOffset time) => time.LocalDateTime.ToString("yyyy-MM-dd HH:mm");
}
