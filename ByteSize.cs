// ---------------------------------------------------------------------------
//  ByteSize - one way to write a file size everywhere in the launcher.
//
//  Steam counts a megabyte as 1,000,000 bytes; Windows (Explorer, Properties)
//  as 1,048,576 and still calls it "MB". The same mod is "81.978 MB" on its
//  Workshop page and 78.2 MB in Explorer (2026-12-18: @CF, id 1828439124).
//  The launcher shows Steam's number, so it matches the Workshop page, and
//  where there is room adds the real one as "Actual size" (2026-12-18, user:
//  "Steam size" "Actual size").
// ---------------------------------------------------------------------------

namespace ABeautifulPotatoLauncher
{
    internal static class ByteSize
    {
        /// <summary>Steam's way, 1 MB = 1,000,000 bytes: "82.0 MB". "" for nothing.</summary>
        public static string Steam(long bytes)
        {
            if (bytes <= 0) return "";
            if (bytes >= 1000000000L) return (bytes / 1e9).ToString("N2") + " GB";
            if (bytes >= 1000000L) return (bytes / 1e6).ToString("N1") + " MB";
            if (bytes >= 1000L) return (bytes / 1e3).ToString("N0") + " KB";
            return bytes + " B";
        }

        /// <summary>Windows' way, 1 MB = 1,048,576 bytes: "78.2 MB". "" for nothing.</summary>
        public static string Windows(long bytes)
        {
            if (bytes <= 0) return "";
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("N2") + " GB";
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("N1") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("N0") + " KB";
            return bytes + " B";
        }

        /// <summary>A download speed, Steam's way: "12.5 MB/s", "" below 1 KB/s.</summary>
        public static string Rate(double bytesPerSecond)
        {
            if (bytesPerSecond < 1000) return "";
            if (bytesPerSecond >= 1e6) return (bytesPerSecond / 1e6).ToString("N1") + " MB/s";
            return (bytesPerSecond / 1e3).ToString("N0") + " KB/s";
        }
    }
}
