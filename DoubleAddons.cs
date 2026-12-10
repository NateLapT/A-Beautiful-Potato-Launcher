// ---------------------------------------------------------------------------
//  The same add-on loaded twice: two mods on one server carrying a copy of
//  the same PBO.
//
//  WHY: DayZ cannot tell which copy is the real one, and when the two differ
//  it says "the server has a more recent version" - though every mod is up
//  to date. Found 2026-11-28: A Beautiful Nightmare carried its own copy of
//  BeautifulEarplugs.pbo while the server also loaded A Beautiful Earplug.
//
//  BY THE ADD-ON'S OWN NAME, not the file's. Every PBO records a "prefix" in
//  its header - the path its files load under - and that is what DayZ goes
//  by. File names alone mislead both ways: Community Online Tools and CF both
//  ship a gui.pbo and a scripts.pbo that have nothing to do with each other,
//  and a copy renamed in someone's pack is still the same add-on.
//
//  Only the header is read (a few hundred bytes), and the answer is kept per
//  file until its size or date changes.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ABeautifulPotatoLauncher
{
    internal static class DoubleAddons
    {
        /// <summary>An add-on found in more than one mod.</summary>
        internal sealed class Double
        {
            public string Addon;              // the prefix, as the header gives it
            public string File;               // a file name it was found under, for people
            public List<string> Mods = new List<string>();
        }

        private sealed class Seen { public long Size; public DateTime Written; public string Prefix; }
        private static readonly Dictionary<string, Seen> Cache = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Add-ons that more than one of these mods (name, folder in use)
        /// carries. Folders that don't exist are skipped.
        /// </summary>
        public static List<Double> Find(IEnumerable<KeyValuePair<string, string>> mods)
        {
            var byAddon = new Dictionary<string, Double>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in mods)
            {
                if (string.IsNullOrEmpty(mod.Value)) continue;
                foreach (string pbo in PbosOf(mod.Value))
                {
                    string prefix = PrefixOf(pbo);
                    if (string.IsNullOrEmpty(prefix)) continue;
                    Double d;
                    if (!byAddon.TryGetValue(prefix, out d))
                        byAddon[prefix] = d = new Double { Addon = prefix, File = Path.GetFileName(pbo) };
                    if (!d.Mods.Contains(mod.Key, StringComparer.OrdinalIgnoreCase)) d.Mods.Add(mod.Key);
                }
            }
            return byAddon.Values.Where(d => d.Mods.Count > 1).OrderBy(d => d.File, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The PBOs DayZ loads from a mod folder: those in its addons folder.</summary>
        private static IEnumerable<string> PbosOf(string folder)
        {
            string addons = Path.Combine(folder, "addons");        // any case on Windows
            try { return Directory.Exists(addons) ? Directory.GetFiles(addons, "*.pbo") : new string[0]; }
            catch { return new string[0]; }
        }

        /// <summary>
        /// The add-on's name from the PBO header's "prefix" property,
        /// lower-cased and without surrounding backslashes. When a PBO has no
        /// prefix, its file name stands in. Null when it can't be read.
        /// </summary>
        public static string PrefixOf(string pbo)
        {
            try
            {
                var info = new FileInfo(pbo);
                lock (Cache)
                {
                    Seen s;
                    if (Cache.TryGetValue(pbo, out s) && s.Size == info.Length && s.Written == info.LastWriteTimeUtc) return s.Prefix;
                }

                string prefix = ReadPrefix(pbo);
                if (string.IsNullOrEmpty(prefix)) prefix = "file:" + Path.GetFileNameWithoutExtension(pbo);
                prefix = prefix.Trim().Trim('\\', '/').Replace('/', '\\').ToLowerInvariant();

                lock (Cache) Cache[pbo] = new Seen { Size = info.Length, Written = info.LastWriteTimeUtc, Prefix = prefix };
                return prefix;
            }
            catch { return null; }
        }

        // PBO layout: header entries, each a zero-terminated file name and five
        // uint32s (packing method, original size, reserved, timestamp, data
        // size). The first entry, with an empty name and method "Vers"
        // (0x56657273), is followed by "key\0value\0" properties ending in an
        // empty key - "prefix" among them.
        private const uint Vers = 0x56657273;

        private static string ReadPrefix(string pbo)
        {
            byte[] head = new byte[8192];
            int n;
            using (var f = new FileStream(pbo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                n = f.Read(head, 0, head.Length);

            int i = 0;
            string first = ReadString(head, n, ref i);
            if (first == null || first.Length != 0 || i + 20 > n) return null;
            uint method = BitConverter.ToUInt32(head, i);
            i += 20;
            if (method != Vers) return null;

            while (i < n)
            {
                string key = ReadString(head, n, ref i);
                if (string.IsNullOrEmpty(key)) break;
                string value = ReadString(head, n, ref i);
                if (value == null) break;
                if (key.Equals("prefix", StringComparison.OrdinalIgnoreCase)) return value;
            }
            return null;
        }

        private static string ReadString(byte[] b, int n, ref int i)
        {
            int start = i;
            while (i < n && b[i] != 0) i++;
            if (i >= n) return null;
            string s = Encoding.UTF8.GetString(b, start, i - start);
            i++;                                            // the zero
            return s;
        }
    }
}
