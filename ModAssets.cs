// ---------------------------------------------------------------------------
//  How many 3D models a mod carries - the .p3d files listed in its PBOs.
//
//  WHY: a preset for DayZ Editor needs the mods whose OBJECTS a server has
//  placed. Those are the mods with models; a mod of scripts, sounds or
//  settings only places nothing, so CREATE PRESET offers to keep just the
//  ones with models.
//
//  Only the PBO headers are read - the list of files, not the files - and
//  the answer is kept per file until its size or date changes. An .ebo is
//  encrypted, header and all, so it can't be counted: it says "encrypted".
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ABeautifulPotatoLauncher
{
    internal static class ModAssets
    {
        /// <summary>What a mod folder was found to hold.</summary>
        internal sealed class Count
        {
            public int Models;              // .p3d files in its readable PBOs
            public int Encrypted;           // .ebo files, which can't be looked into
        }

        private sealed class Seen { public long Size; public DateTime Written; public int Models; }
        private static readonly Dictionary<string, Seen> Cache = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The models in a mod folder's addons; null when there is no such folder.</summary>
        public static Count Of(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            string addons = Path.Combine(folder, "addons");
            if (!Directory.Exists(addons)) return null;

            var c = new Count();
            try
            {
                foreach (string f in Directory.GetFiles(addons))
                {
                    string ext = Path.GetExtension(f);
                    if (ext.Equals(".ebo", StringComparison.OrdinalIgnoreCase)) c.Encrypted++;
                    else if (ext.Equals(".pbo", StringComparison.OrdinalIgnoreCase)) c.Models += ModelsIn(f);
                }
            }
            catch { }
            return c;
        }

        private static int ModelsIn(string pbo)
        {
            try
            {
                var info = new FileInfo(pbo);
                lock (Cache)
                {
                    Seen s;
                    if (Cache.TryGetValue(pbo, out s) && s.Size == info.Length && s.Written == info.LastWriteTimeUtc) return s.Models;
                }
                int n = CountModels(pbo);
                lock (Cache) Cache[pbo] = new Seen { Size = info.Length, Written = info.LastWriteTimeUtc, Models = n };
                return n;
            }
            catch { return 0; }
        }

        // PBO header: entries of a zero-terminated name and five uint32s
        // (method, original size, reserved, timestamp, data size), ending at
        // an entry with an empty name. The first entry may instead be the
        // "Vers" one - empty name, method 0x56657273 - followed by key\0value\0
        // properties up to an empty key. See DoubleAddons.
        private const uint Vers = 0x56657273;

        private static int CountModels(string pbo)
        {
            int models = 0;
            using (var fs = new FileStream(pbo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536))
            using (var r = new BinaryReader(fs))
            {
                bool first = true;
                for (int guard = 0; guard < 1000000; guard++)
                {
                    string name = ReadZ(r);
                    if (name == null) break;
                    if (fs.Position + 20 > fs.Length) break;
                    uint method = r.ReadUInt32();
                    r.ReadBytes(16);

                    if (name.Length == 0)
                    {
                        if (first && method == Vers)
                        {
                            // The properties, then on to the real entries.
                            for (int p = 0; p < 1000; p++)
                            {
                                string key = ReadZ(r);
                                if (string.IsNullOrEmpty(key)) break;
                                if (ReadZ(r) == null) break;
                            }
                            first = false;
                            continue;
                        }
                        break;                              // end of the header
                    }
                    first = false;
                    if (name.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase)) models++;
                }
            }
            return models;
        }

        /// <summary>A zero-terminated string; null at the end of the file.</summary>
        private static string ReadZ(BinaryReader r)
        {
            var bytes = new List<byte>(64);
            var s = r.BaseStream;
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                if (b == 0) break;
                bytes.Add((byte)b);
                if (bytes.Count > 4096) return null;       // not a header
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }
    }
}
