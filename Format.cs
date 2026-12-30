namespace WinBao;

public static class Format
{
    public static string Size(long bytes)
    {
        if (bytes < 1024) return bytes == 1 ? "1 byte" : $"{bytes:N0} bytes";
        string[] units = { "KB", "MB", "GB", "TB", "PB" };
        double v = bytes;
        int u = -1;
        do { v /= 1024; u++; } while (v >= 1024 && u < units.Length - 1);
        return $"{v:0.0} {units[u]}";
    }

    public static string Items(int n) => n == 1 ? "1 item" : $"{n:N0} items";

    /// <summary>Baobab-style age: Today, N days, N months, N years.</summary>
    public static string Age(long fileTime)
    {
        if (fileTime <= 0) return "";
        DateTime t;
        try { t = DateTime.FromFileTimeUtc(fileTime); } catch { return ""; }
        double days = (DateTime.UtcNow - t).TotalDays;
        if (days < 1) return "Today";
        if (days < 31) { int d = (int)days; return d == 1 ? "1 day" : $"{d} days"; }
        if (days < 365) { int m = (int)(days / 30.4); if (m < 1) m = 1; return m == 1 ? "1 month" : $"{m} months"; }
        int y = (int)(days / 365);
        return y == 1 ? "1 year" : $"{y} years";
    }

    public static string Date(long fileTime)
    {
        if (fileTime <= 0) return "";
        try { return DateTime.FromFileTimeUtc(fileTime).ToLocalTime().ToString("g"); } catch { return ""; }
    }
}
