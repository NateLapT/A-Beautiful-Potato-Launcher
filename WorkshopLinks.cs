// ---------------------------------------------------------------------------
//  DayZ's own "!Workshop" folder, where every subscribed mod appears under a
//  readable name.
//
//  WHY THIS MATTERS
//    Steam stores a mod in a folder named after its published id -
//    ...\workshop\content\221100\3800710051 - which tells a person nothing.
//    DayZ then creates a JUNCTION beside the game pointing at it:
//
//        steamapps\common\DayZ\!Workshop\@MotoX
//            -> steamapps\workshop\content\221100\3800710051
//
//    That is the path a player recognises, so it is the one to open in
//    Explorer, and the folder name is a usable mod name for the handful of
//    mods whose meta.cpp does not carry one.
//
//    Measured on a real install: 906 junctions, 843 of which resolve, mapped
//    in 84ms. The rest are left over from mods that have since been removed.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ABeautifulPotatoLauncher
{
    internal static class WorkshopLinks
    {
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_SHARE_ALL = 7;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        private static extern IntPtr CreateFile(string name, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(IntPtr handle, StringBuilder path,
            uint length, uint flags);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private static readonly object Lock = new object();
        private static Dictionary<ulong, string> _byId;

        /// <summary>
        /// Maps a published id to its "@Name" folder under !Workshop. Built
        /// once; call Forget after mods are added or removed.
        /// </summary>
        public static Dictionary<ulong, string> ByWorkshopId(string steamPath)
        {
            lock (Lock)
            {
                if (_byId != null) return _byId;

                var map = new Dictionary<ulong, string>();
                foreach (string root in LinkRoots(steamPath))
                {
                    string[] dirs;
                    try { dirs = Directory.GetDirectories(root); }
                    catch { continue; }

                    foreach (string dir in dirs)
                    {
                        string name = Path.GetFileName(dir);
                        if (string.IsNullOrEmpty(name) || name[0] != '@') continue;

                        string target = ResolveLink(dir);
                        if (target == null) continue;       // a link left behind by a removed mod

                        ulong id;
                        string leaf = Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar));
                        if (ulong.TryParse(leaf, out id) && !map.ContainsKey(id)) map[id] = dir;
                    }
                }

                _byId = map;
                return _byId;
            }
        }

        public static void Forget()
        {
            lock (Lock) _byId = null;
        }

        // ------------------------------------------------- making links --
        //
        // DayZ's own launcher makes the "@Name" link when it installs a mod; a
        // mod installed through this launcher had none, so it never showed up
        // in !Workshop under a name. Ensure makes the same link.

        private static readonly object EnsureLock = new object();

        /// <summary>
        /// Gives each workshop mod (id, folder on disk) an "@Name" junction in
        /// every given DayZ install's !Workshop folder, unless one already points
        /// at it. The name is the mod's own (meta.cpp, else mod.cpp), else its id.
        /// Nothing that exists is changed, except a link left by a mod that has
        /// since gone, which points at nothing. Returns the links made.
        /// </summary>
        public static List<string> Ensure(IEnumerable<string> gameDirs, IEnumerable<KeyValuePair<ulong, string>> mods)
        {
            var made = new List<string>();
            var want = new List<KeyValuePair<ulong, string>>();
            foreach (var kv in mods)
            {
                try
                {
                    if (kv.Key != 0 && !string.IsNullOrEmpty(kv.Value) && Directory.Exists(kv.Value))
                        want.Add(new KeyValuePair<ulong, string>(kv.Key, Path.GetFullPath(kv.Value).TrimEnd('\\')));
                }
                catch { }
            }
            if (want.Count == 0) return made;

            lock (EnsureLock)
            {
                foreach (string game in gameDirs)
                {
                    string root = Path.Combine(game, "!Workshop");
                    string[] dirs;
                    try
                    {
                        Directory.CreateDirectory(root);
                        dirs = Directory.GetDirectories(root, "@*");
                    }
                    catch { continue; }

                    // What the links already there point at.
                    var linkedIds = new HashSet<ulong>();
                    var linkedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string d in dirs)
                    {
                        string t = ResolveLink(d);
                        if (t == null) continue;
                        t = t.TrimEnd('\\');
                        linkedPaths.Add(t);
                        ulong id;
                        if (ulong.TryParse(Path.GetFileName(t), out id)) linkedIds.Add(id);
                    }

                    foreach (var kv in want)
                    {
                        if (linkedIds.Contains(kv.Key) || linkedPaths.Contains(kv.Value)) continue;

                        string name = LinkNameFor(kv.Value, kv.Key);
                        string link = Path.Combine(root, "@" + name);
                        // Another mod already has the name: tell them apart by id.
                        if (Taken(link)) link = Path.Combine(root, "@" + name + " (" + kv.Key + ")");
                        if (Taken(link)) continue;

                        if (Junction.TryCreate(link, kv.Value))
                        {
                            made.Add(link);
                            linkedIds.Add(kv.Key);
                            linkedPaths.Add(kv.Value);
                        }
                    }
                }
                if (made.Count > 0) Forget();
            }
            return made;
        }

        /// <summary>
        /// Something live is at this path: a real folder or file, or a link to
        /// another mod. A link whose mod has gone points at nothing and is not
        /// in the way - Junction.TryCreate replaces it (the link only).
        /// </summary>
        private static bool Taken(string path)
        {
            FileAttributes a;
            try { a = File.GetAttributes(path); }
            catch { return false; }                          // nothing there
            if ((a & FileAttributes.ReparsePoint) == 0) return true;
            return ResolveLink(path) != null;
        }

        private static readonly System.Text.RegularExpressions.Regex NameLine =
            new System.Text.RegularExpressions.Regex(@"^\s*name\s*=\s*""([^""]+)""",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

        /// <summary>The mod's name as a folder name: from meta.cpp or mod.cpp, else its id.</summary>
        private static string LinkNameFor(string folder, ulong id)
        {
            string name = null;
            foreach (string file in new[] { "meta.cpp", "mod.cpp" })
            {
                try
                {
                    string p = Path.Combine(folder, file);
                    if (!File.Exists(p)) continue;
                    var m = NameLine.Match(File.ReadAllText(p));
                    if (m.Success) { name = m.Groups[1].Value; break; }
                }
                catch { }
            }

            var sb = new StringBuilder();
            var bad = Path.GetInvalidFileNameChars();
            foreach (char c in name ?? "")
                sb.Append(c == '@' ? ' ' : Array.IndexOf(bad, c) >= 0 ? ' ' : c);
            string safe = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.').Trim();
            return safe.Length > 0 ? safe : id.ToString();
        }

        /// <summary>The "@Name" folder for a mod, or null if it has no link.</summary>
        /// <summary>
        /// The !Workshop folder DayZ loads mods from - the one whose entries are
        /// named after the mods rather than numbered. Null when it does not
        /// exist, in which case the caller falls back to the raw workshop path.
        /// </summary>
        public static string Root(string steamPath)
        {
            if (string.IsNullOrEmpty(steamPath)) return null;

            foreach (string game in new[] { "DayZ", "DayZ Exp" })
            {
                try
                {
                    string p = Path.Combine(steamPath, "steamapps", "common", game, "!Workshop");
                    if (Directory.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        public static string LinkFolder(string steamPath, ulong id)
        {
            string dir;
            return ByWorkshopId(steamPath).TryGetValue(id, out dir) && Directory.Exists(dir) ? dir : null;
        }

        /// <summary>The readable name a link gives a mod - "@MotoX" becomes "MotoX".</summary>
        public static string LinkName(string steamPath, ulong id)
        {
            string dir = LinkFolder(steamPath, id);
            if (dir == null) return null;
            string name = Path.GetFileName(dir);
            return string.IsNullOrEmpty(name) ? null : name.TrimStart('@').Trim();
        }

        /// <summary>
        /// Whether a folder is really there, with something in it.
        ///
        /// Not Directory.Exists: when Steam removes a mod, DayZ's "@Name"
        /// junction stays behind pointing at nothing, and Directory.Exists
        /// says yes to it. Explorer then complains that the folder is gone.
        /// </summary>
        public static bool IsLive(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return false;
            try { using (var e = Directory.EnumerateFileSystemEntries(folder).GetEnumerator()) return e.MoveNext(); }
            catch { return false; }
        }

        private static IEnumerable<string> LinkRoots(string steamPath)
        {
            if (string.IsNullOrEmpty(steamPath)) yield break;

            string common = Path.Combine(steamPath, "steamapps", "common");
            if (!Directory.Exists(common)) yield break;

            string[] games;
            try { games = Directory.GetDirectories(common); }
            catch { yield break; }

            foreach (string game in games)
            {
                string ws = Path.Combine(game, "!Workshop");
                if (Directory.Exists(ws)) yield return ws;
            }
        }

        /// <summary>
        /// Where a junction actually points.
        ///
        /// Opened with FILE_FLAG_BACKUP_SEMANTICS because that is the only way
        /// to get a handle to a DIRECTORY; without it CreateFile refuses. The
        /// answer comes back in "\\?\" form, which Explorer and the rest of the
        /// framework do not want, so the prefix is trimmed.
        /// </summary>
        private static string ResolveLink(string link)
        {
            IntPtr handle = CreateFile(link, 0, FILE_SHARE_ALL, IntPtr.Zero,
                                       OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
            if (handle == new IntPtr(-1)) return null;
            try
            {
                var sb = new StringBuilder(1024);
                uint n = GetFinalPathNameByHandle(handle, sb, (uint)sb.Capacity, 0);
                if (n == 0 || n > sb.Capacity) return null;

                string path = sb.ToString();
                if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
                    return @"\\" + path.Substring(8);
                if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
                    return path.Substring(4);
                return path;
            }
            catch { return null; }
            finally { CloseHandle(handle); }
        }
    }
}
