// ---------------------------------------------------------------------------
//  Steam Workshop: check what is installed, subscribe to what is not, and wait.
//
//  WHY THIS TALKS TO steam_api64.dll DIRECTLY
//    Steamworks.NET would be the obvious choice, but every published version
//    targets netstandard2.1, which .NET Framework 4.8 cannot consume (it caps
//    at 2.0) - and none of them ship steam_api64.dll anyway, so it would also
//    mean redistributing Valve's binary.
//
//    DayZ already ships steam_api64.dll in its own folder, and it exports the
//    flat C API we need: SteamAPI_Init, SteamAPI_SteamUGC_v0xx,
//    SteamAPI_ISteamUGC_SubscribeItem / GetItemState / DownloadItem. So the
//    launcher loads THAT copy - already on the player's disk - and P/Invokes
//    it. Nothing is redistributed and the app stays a single net48 exe.
//
//  WHY SteamAppId IS SET TO 221100
//    Workshop content belongs to DayZ (221100), not to Experimental (1024020)
//    and certainly not to this launcher. SteamAPI_Init binds to whatever
//    SteamAppId says, so it has to claim DayZ's id for the subscription to
//    land in the right place. This is exactly why the official Experimental
//    launcher can only offer "load from library" and never "subscribe".
//
//  EVERY PATH IS OPTIONAL
//    If the DLL is missing, Steam is closed, or Valve changes the accessor
//    version, nothing here throws - TryInit just returns false and the caller
//    falls back to opening the Workshop page for the player to click.
//    Readiness is always judged from the FILESYSTEM, never from the API, so
//    the manual route reports progress just as accurately.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ABeautifulPotatoLauncher
{
    internal class Mod
    {
        /// <summary>
        /// A mod the server loaded from its own disk rather than the workshop.
        /// It has no published id, so the NAME is all there is to match on -
        /// which is how DayZ's own launcher pairs these up too.
        /// </summary>
        public bool IsLocal { get { return WorkshopId == 0; } }

        /// <summary>The name without the "@" a local mod's folder carries.</summary>
        public string BareName
        {
            get { return (Name ?? "").TrimStart('@').Trim(); }
        }

        public readonly string Name;
        public ulong WorkshopId;

        public Mod(string name, ulong workshopId)
        {
            WorkshopId = NormalizeWorkshopId(workshopId);
            Name = SanitizeName(name, WorkshopId);
        }

        public string StatusText
        {
            get
            {
                if (WorkshopId == 0) return "Unknown";

                ItemState state = SteamWorkshop.GetState(WorkshopId);
                if (state.HasFlag(ItemState.Downloading)) return "Downloading";
                if (state.HasFlag(ItemState.DownloadPending)) return "Queued by Steam";
                if (state.HasFlag(ItemState.NeedsUpdate)) return "Out of date - needs updating";
                if (state.HasFlag(ItemState.Installed)) return "Ready";
                if (state.HasFlag(ItemState.Subscribed)) return "Subscribed, not downloaded yet";
                return "Not installed";
            }
        }

        /// <summary>
        /// The id exactly as the server sent it.
        ///
        /// THIS USED TO SUBTRACT 2 and that was wrong. The theory was that DayZ
        /// emits a stray low-byte tag shifting ids by +2, so anything ending in
        /// 0x02 was "corrected" - which silently broke one workshop id in every
        /// 256.
        ///
        /// Checked against Steam's own catalogue:
        ///
        ///     3805561602  EXISTS - "Fill Direct From Pumps"
        ///     3805561600  does not exist        <- what we rewrote it to
        ///     1797720066  does not exist        <- the case that inspired the rule
        ///     1797720064  EXISTS - "WindstridesClothingPack"
        ///
        /// So the drift is real for SOME records and not others, and there is
        /// no way to tell them apart from the number alone. Guessing corrupts
        /// good ids to fix bad ones at the same rate.
        ///
        /// The id is therefore taken at face value - the wire bytes are right,
        /// verified by hand against this server's packet - and a mismatch is
        /// resolved where it can actually be checked: see VerifyExists, used
        /// when something is about to be downloaded.
        /// </summary>
        private static ulong NormalizeWorkshopId(ulong workshopId)
        {
            return workshopId;
        }

        private static string SanitizeName(string name, ulong workshopId)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "Workshop item " + workshopId;

            var sb = new StringBuilder();
            bool sawLetterOrDigit = false;
            foreach (char ch in name)
            {
                if (char.IsControl(ch) || char.IsSurrogate(ch)) continue;
                if (ch >= 0xE000 && ch <= 0xF8FF) continue;
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                    sawLetterOrDigit = true;
                    continue;
                }

                // Accept valid punctuation and spaces, but reject names that are
                // only punctuation or placeholder noise such as "???".
                if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsSymbol(ch))
                {
                    sb.Append(ch);
                    continue;
                }
            }

            string clean = sb.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(clean) && sawLetterOrDigit)
                return clean;

            return "Workshop item " + workshopId;
        }

        public string DisplayName
        {
            get
            {
                // Prefer the label the server actually advertised for the required
                // mod. That is the authoritative answer for the current session,
                // even when the Steam page metadata is stale or points at a
                // different item. Only fall back to the workshop title when the
                // canonical server name is missing or generic.
                if (!string.IsNullOrWhiteSpace(Name) &&
                    !Name.StartsWith("Workshop item ", StringComparison.OrdinalIgnoreCase))
                    return Name;

                string title = SteamWorkshop.WorkshopTitle(WorkshopId);
                if (!string.IsNullOrWhiteSpace(title)) return title;
                if (!string.IsNullOrWhiteSpace(Name)) return Name;
                return "Workshop item " + WorkshopId;
            }
        }

        public override string ToString() { return DisplayName; }
    }

    [Flags]
    internal enum ItemState : uint
    {
        None = 0,
        Subscribed = 1,
        LegacyItem = 2,
        Installed = 4,
        NeedsUpdate = 8,
        Downloading = 16,
        DownloadPending = 32
    }

    internal sealed class ServerMod : Mod
    {
        public ServerMod(string name, ulong workshopId) : base(name, workshopId) { }
    }

    internal static partial class SteamWorkshop
    {
        /// <summary>
        /// Asks Steam's public catalogue whether an id exists, and if it does
        /// not, whether id-2 does.
        ///
        /// Only called before a download, where being wrong is visible and a
        /// round trip is affordable. Returns the id to actually use.
        /// </summary>
        public static ulong ResolveDownloadId(ulong id, Action<string> log)
        {
            if (id == 0) return 0;

            lock (ResolvedIds)
            {
                ulong known;
                if (ResolvedIds.TryGetValue(id, out known)) return known;
            }

            ulong use = id;
            try
            {
                bool exists = PublishedItemExists(id);

                if (!exists && id > 2)
                {
                    // The +2 drift, confirmed rather than assumed.
                    if (PublishedItemExists(id - 2))
                    {
                        use = id - 2;
                        if (log != null)
                            log("  Workshop id " + id + " does not exist; using " + use + ".");
                    }
                    else if (log != null)
                    {
                        log("  Workshop id " + id + " is not in Steam's catalogue.");
                    }
                }
            }
            catch
            {
                // Offline, or Steam is unreachable. Use what the server said -
                // guessing is what got this wrong in the first place.
            }

            lock (ResolvedIds) ResolvedIds[id] = use;
            return use;
        }

        private static readonly Dictionary<ulong, ulong> ResolvedIds = new Dictionary<ulong, ulong>();

        /// <summary>Whether Steam's catalogue has this published file.</summary>
        private static bool PublishedItemExists(ulong id)
        {
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(
                "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/");

            req.Method = "POST";
            req.ContentType = "application/x-www-form-urlencoded";
            req.UserAgent = "ABeautifulPotatoLauncher";
            req.Timeout = 8000;

            byte[] body = Encoding.UTF8.GetBytes("itemcount=1&publishedfileids%5B0%5D=" + id);
            req.ContentLength = body.Length;
            using (var stream = req.GetRequestStream()) stream.Write(body, 0, body.Length);

            using (var response = req.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                string json = reader.ReadToEnd();

                // No JSON parser on net48 worth pulling in for one field.
                //
                // The ITEM's result, not the call's. The reply is
                //   {"response":{"result":1,...,"publishedfiledetails":[{...,"result":9}]}}
                // and the outer "result":1 only says the request succeeded. Reading
                // that one reported every id as existing, including ones Steam had
                // just said were gone.
                int list = json.IndexOf("publishedfiledetails", StringComparison.Ordinal);
                if (list < 0) return false;

                int at = json.IndexOf("\"result\"", list, StringComparison.Ordinal);
                if (at < 0) return false;

                int colon = json.IndexOf(':', at);
                if (colon < 0) return false;

                int end = colon + 1;
                while (end < json.Length && (json[end] == ' ')) end++;

                int start = end;
                while (end < json.Length && char.IsDigit(json[end])) end++;

                int result;
                return int.TryParse(json.Substring(start, end - start), out result) && result == 1;
            }
        }

        // Workshop content for DayZ. Experimental shares it - the files live
        // under the stable app's id no matter which build you run.
        public const uint DayZAppId = 221100;

        // ------------------------------------------------------ filesystem --

        /// <summary>
        /// Where Steam keeps the current game's workshop downloads - 221100 for
        /// DayZ (both builds share it), 108600 for Project Zomboid.
        /// </summary>
        public static string WorkshopRoot(string steamPath)
        {
            return Path.Combine(steamPath, "steamapps", "workshop", "content", Games.WorkshopApp.ToString());
        }

        private static IEnumerable<string> WorkshopRoots(string steamPath)
        {
            if (string.IsNullOrEmpty(steamPath)) yield break;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string std = WorkshopRoot(steamPath);
            if (seen.Add(std)) yield return std;

            // The !Workshop folders below are DayZ's own layout.
            if (Games.IsZomboid) yield break;

            string direct = Path.Combine(steamPath, "!Workshop");
            if (seen.Add(direct) && Directory.Exists(direct)) yield return direct;

            string common = Path.Combine(steamPath, "steamapps", "common");
            if (Directory.Exists(common))
            {
                foreach (var dir in Directory.EnumerateDirectories(common, "*", SearchOption.TopDirectoryOnly))
                {
                    string alt = Path.Combine(dir, "!Workshop");
                    if (seen.Add(alt) && Directory.Exists(alt)) yield return alt;
                }
            }
        }

        private static bool MatchesPublishedId(string folder, ulong id)
        {
            foreach (var file in new[] { "meta.cpp", "mod.cpp" })
            {
                string path = Path.Combine(folder, file);
                if (!File.Exists(path)) continue;

                try
                {
                    string text = File.ReadAllText(path);
                    foreach (Match match in Regex.Matches(text, @"(?:publishedid|publishedId|id)\s*[:=]\s*['""]?(\d{5,})", RegexOptions.IgnoreCase))
                    {
                        ulong found;
                        if (ulong.TryParse(match.Groups[1].Value, out found) && found == id)
                            return true;
                    }
                }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// Where a workshop item lives on disk.
        ///
        /// THE ORDER OF THESE LOOKUPS IS THE WHOLE PERFORMANCE STORY.
        ///   Steam names a workshop folder after the published id, so the answer
        ///   is almost always one Directory.Exists away. Mods installed by hand
        ///   can sit in a differently named folder - "!Workshop\@SomeMod" - and
        ///   for those the id has to be read out of the meta.cpp or mod.cpp
        ///   inside each candidate.
        ///
        ///   That search used to run FIRST, for every call. It opens and regexes
        ///   two files in every one of the folders present - 868 on the machine
        ///   this was measured on - so a single lookup cost hundreds of
        ///   milliseconds. ItemPath sits under MetaPath, IsInstalled,
        ///   IsBrokenInstall and SizeOnDisk, so showing the mod list for one
        ///   76-mod server ran it 76 times and took THIRTY-FOUR SECONDS. The
        ///   same 76 answers cost 2 ms once the direct path is tried first.
        ///
        ///   So: the cheap exact match first, the search only when that misses,
        ///   and the result of a search remembered so it can never be repeated.
        /// </summary>
        public static string ItemPath(string steamPath, ulong id)
        {
            // 1. The normal case - the folder is named after the id.
            foreach (var root in WorkshopRoots(steamPath))
            {
                string idDir = Path.Combine(root, id.ToString());
                if (Directory.Exists(idDir)) return idDir;
            }

            // 2. A hand-installed mod under some other folder name. The map of
            //    those is built ONCE; see BuildOddFolderMap.
            var map = OddFolders(steamPath);
            string found;
            if (map.TryGetValue(id, out found) && WorkshopLinks.IsLive(found)) return found;

            return Path.Combine(WorkshopRoot(steamPath), id.ToString());
        }

        private static readonly object ScanLock = new object();
        private static Dictionary<ulong, string> _oddFolders;

        /// <summary>
        /// Maps published id to folder for mods whose folder is NOT named after
        /// their id - hand-installed ones under "!Workshop\@SomeMod" and the
        /// like.
        ///
        /// WHY THIS IS BUILT ONCE, AND WHY IT SKIPS NUMERIC FOLDERS
        ///   Finding the id inside a folder means opening meta.cpp and mod.cpp
        ///   and running a regex over them. Doing that per lookup was costing
        ///   15 seconds for a single server's mod list, because every mod the
        ///   player does NOT have sent it round all 868 folders before giving
        ///   up.
        ///
        ///   A folder already named after its id needs none of that - step 1
        ///   above finds it directly - so those are skipped entirely. On a
        ///   normal Steam library that leaves nothing to read at all, and the
        ///   whole map costs one directory listing.
        /// </summary>
        private static Dictionary<ulong, string> OddFolders(string steamPath)
        {
            lock (ScanLock)
            {
                if (_oddFolders != null) return _oddFolders;

                var map = new Dictionary<ulong, string>();
                foreach (var root in WorkshopRoots(steamPath))
                {
                    if (!Directory.Exists(root)) continue;
                    try
                    {
                        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly))
                        {
                            ulong named;
                            // Named after its id already - nothing to learn here.
                            if (ulong.TryParse(Path.GetFileName(dir), out named)) continue;

                            ulong inside = ReadPublishedId(dir);
                            if (inside != 0 && !map.ContainsKey(inside)) map[inside] = dir;
                        }
                    }
                    catch { }
                }

                _oddFolders = map;
                return _oddFolders;
            }
        }

        /// <summary>The published id declared inside a mod folder, or 0.</summary>
        private static ulong ReadPublishedId(string folder)
        {
            foreach (var file in new[] { "meta.cpp", "mod.cpp" })
            {
                string path = Path.Combine(folder, file);
                if (!File.Exists(path)) continue;
                try
                {
                    string text = File.ReadAllText(path);
                    var m = Regex.Match(text,
                        @"(?:publishedid|publishedId)\s*[:=]\s*['""]?(\d{5,})",
                        RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        ulong v;
                        if (ulong.TryParse(m.Groups[1].Value, out v)) return v;
                    }
                }
                catch { }
            }
            return 0;
        }

        /// <summary>Forgets the folder map, for when mods change on disk.</summary>
        public static void ForgetItemPaths()
        {
            lock (ScanLock) _oddFolders = null;
        }

        public static string DayZWorkshopAliasPath(string steamPath, ulong id, string preferredName = null)
        {
            if (string.IsNullOrEmpty(steamPath)) return null;

            string gameRoot = Path.Combine(steamPath, "steamapps", "common", "DayZ");
            if (!Directory.Exists(gameRoot)) return ItemPath(steamPath, id);

            string aliasRoot = Path.Combine(gameRoot, "!Workshop");
            Directory.CreateDirectory(aliasRoot);

            foreach (var dir in Directory.EnumerateDirectories(aliasRoot, "@*", SearchOption.TopDirectoryOnly))
            {
                if (MatchesPublishedId(dir, id)) return dir;
            }

            string target = ItemPath(steamPath, id);
            if (!Directory.Exists(target)) return null;

            string aliasName = preferredName;
            if (string.IsNullOrWhiteSpace(aliasName) || aliasName.StartsWith("Workshop item ", StringComparison.OrdinalIgnoreCase))
                aliasName = WorkshopTitle(id);
            if (string.IsNullOrWhiteSpace(aliasName)) aliasName = id.ToString();

            string safe = string.Concat(aliasName
                .Trim()
                .Replace("@", "")
                .Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? ' ' : ch))
                .Trim();
            safe = Regex.Replace(safe, @"\s+", " ");
            if (string.IsNullOrWhiteSpace(safe)) safe = id.ToString();

            string alias = Path.Combine(aliasRoot, "@" + safe.Trim());
            if (!Directory.Exists(alias))
            {
                string existing = Directory.EnumerateDirectories(aliasRoot, "@*", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(d =>
                    {
                        string cleaned = Path.GetFileName(d).TrimStart('@');
                        string normalized = Regex.Replace(cleaned, @"\s+", " ").Trim();
                        string wanted = Regex.Replace(safe, @"\s+", " ").Trim();
                        return string.Equals(normalized, wanted, StringComparison.OrdinalIgnoreCase);
                    });
                if (!string.IsNullOrEmpty(existing)) alias = existing;
            }

            if (!Directory.Exists(alias) && !Junction.TryCreate(alias, target))
                return target;

            return alias;
        }

        public static void CorrectInstalledIds(string steamPath, IEnumerable<Mod> mods)
        {
            if (string.IsNullOrEmpty(steamPath) || mods == null) return;

            foreach (var mod in mods)
            {
                if (mod == null) continue;

                ulong corrected = ResolveInstalledWorkshopId(steamPath, mod.Name, mod.WorkshopId);
                if (corrected != 0 && corrected != mod.WorkshopId)
                    mod.WorkshopId = corrected;
                else if ((mod.WorkshopId & 0xFF) == 0x02 && mod.WorkshopId >= 100000)
                {
                    ulong driftFix = mod.WorkshopId - 2;
                    if (driftFix >= 100000 && driftFix <= 4000000000UL)
                        mod.WorkshopId = driftFix;
                }
            }
        }

        private static ulong ResolveInstalledWorkshopId(string steamPath, string modName, ulong candidateId)
        {
            if (string.IsNullOrEmpty(steamPath)) return 0;

            // Prefer the installed folder whose published ID is known from the
            // mod's own meta.cpp / mod.cpp. This keeps the launcher anchored to
            // the actual DayZ item even when the server packet arrives with a
            // shifted or stale workshop id.
            foreach (var root in WorkshopRoots(steamPath))
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        ulong published = PublishedId(dir);
                        if (published == 0) continue;

                        string cleanDir = NormalizeName(Path.GetFileName(dir));
                        string cleanMod = NormalizeName(modName);
                        bool nameMatch = cleanDir.Length > 0 && cleanMod.Length > 0 &&
                            (cleanDir == cleanMod || cleanDir.Contains(cleanMod) || cleanMod.Contains(cleanDir));
                        bool idMatch = candidateId != 0 && published == candidateId;
                        if (published != 0 && (nameMatch || idMatch))
                            return published;
                    }
                    catch { }
                }
            }

            return 0;
        }

        private static ulong PublishedId(string folder)
        {
            foreach (var file in new[] { "meta.cpp", "mod.cpp" })
            {
                string path = Path.Combine(folder, file);
                if (!File.Exists(path)) continue;
                try
                {
                    string text = File.ReadAllText(path);
                    foreach (Match match in Regex.Matches(text, @"(?:publishedid|publishedId|id)\s*[:=]\s*['""]?(\d{5,})", RegexOptions.IgnoreCase))
                    {
                        ulong id;
                        if (ulong.TryParse(match.Groups[1].Value, out id)) return id;
                    }
                }
                catch { }
            }
            return 0;
        }

        private static string NormalizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char ch in s)
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
                else if (ch == '@') continue;
            }
            return sb.ToString();
        }

        /// <summary>
        /// The authoritative readiness test: does the mod have a meta.cpp?
        ///
        /// WHY meta.cpp AND NOT "ARE THERE FILES"
        ///   meta.cpp is the manifest Steam writes when it finishes installing a
        ///   workshop item. It names the published id and the content version,
        ///   and it is the last thing to appear - so its presence means the
        ///   install completed, and its absence means it did not, however full
        ///   the folder looks.
        ///
        ///   Counting files does not work. One item on this machine holds 414
        ///   loose source files - paa, rvmat, p3d - under an Addons folder with
        ///   no pbo and no meta.cpp. An earlier version accepted "more than one
        ///   file is present", called it installed, launched the game, and the
        ///   server kicked the player. Looking for a .pbo instead was closer but
        ///   still indirect: it asks what a mod usually contains rather than
        ///   whether Steam says it finished. 834 of 867 installed items here
        ///   have a meta.cpp, and the 33 without it are the same 33 that have no
        ///   pbo - so this is no less strict, and it is strict about the right
        ///   thing.
        /// </summary>
        public static bool IsInstalled(string steamPath, ulong id)
        {
            if (Games.IsZomboid) return ZomboidInstalled(steamPath, id);
            try { return File.Exists(MetaPath(steamPath, id)); }
            catch { return false; }
        }

        /// <summary>
        /// A Project Zomboid item has no meta.cpp. What the game loads is the
        /// "mods" folder inside the item, so that folder holding a mod.info is
        /// the test - Steam only moves an item into place once it is whole.
        /// </summary>
        private static bool ZomboidInstalled(string steamPath, ulong id)
        {
            try
            {
                string mods = Path.Combine(ItemPath(steamPath, id), "mods");
                return Directory.Exists(mods)
                    && Directory.EnumerateFiles(mods, "mod.info", SearchOption.AllDirectories).Any();
            }
            catch { return false; }
        }

        /// <summary>The mod's own manifest, written by Steam on a completed install.</summary>
        public static string MetaPath(string steamPath, ulong id)
        {
            return Path.Combine(ItemPath(steamPath, id), "meta.cpp");
        }

        /// <summary>
        /// Present on disk but unusable: files are there, yet no meta.cpp, so
        /// the install never completed. Worth separating from "missing" because
        /// the cure differs - Steam already believes this one is installed, so
        /// it needs a forced re-download rather than a plain subscribe.
        /// </summary>
        public static bool IsBrokenInstall(string steamPath, ulong id)
        {
            try
            {
                string dir = ItemPath(steamPath, id);
                if (!Directory.Exists(dir)) return false;
                if (IsInstalled(steamPath, id)) return false;
                return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();
            }
            catch { return false; }
        }

        public static long SizeOnDisk(string steamPath, ulong id)
        {
            try
            {
                string dir = ItemPath(steamPath, id);
                if (!Directory.Exists(dir)) return 0;
                return new DirectoryInfo(dir)
                    .EnumerateFiles("*", SearchOption.AllDirectories)
                    .Sum(f => f.Length);
            }
            catch { return 0; }
        }

        // ------------------------------------------------------- native API --

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string path);

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr module);

        // The flat API is __cdecl.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool InitFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ShutdownFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void RunCallbacksFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr UgcAccessorFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate ulong SubscribeFn(IntPtr ugc, ulong publishedFileId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint GetItemStateFn(IntPtr ugc, ulong publishedFileId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool DownloadItemFn(IntPtr ugc, ulong publishedFileId, bool highPriority);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool DownloadInfoFn(IntPtr ugc, ulong publishedFileId,
                                             out ulong bytesDownloaded, out ulong bytesTotal);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool InstallInfoFn(IntPtr ugc, ulong publishedFileId,
                                            out ulong sizeOnDisk, System.Text.StringBuilder folder,
                                            uint folderSize, out uint timeStamp);

        // The details query: ask Steam when each workshop item was last updated.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate ulong CreateDetailsQueryFn(IntPtr ugc, [In] ulong[] ids, uint count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate ulong SendQueryFn(IntPtr ugc, ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool GetQueryResultFn(IntPtr ugc, ulong handle, uint index, IntPtr details);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool ReleaseQueryFn(IntPtr ugc, ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool IsCallDoneFn(IntPtr utils, ulong call, out bool failed);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate ulong CreateAllQueryFn(IntPtr ugc, int queryType, int matchingType,
                                                uint creatorApp, uint consumerApp, uint page);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool SetSearchTextFn(IntPtr ugc, ulong handle, byte[] text);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool SetQueryBoolFn(IntPtr ugc, ulong handle, [MarshalAs(UnmanagedType.I1)] bool value);

        private static IntPtr _lib = IntPtr.Zero;
        private static IntPtr _ugc = IntPtr.Zero;
        private static IntPtr _utils = IntPtr.Zero;
        private static bool _initialised;

        /// <summary>
        /// The app this launcher's own Steam session is claiming to be.
        ///
        /// It starts as DayZ (221100) because that is the app that owns the
        /// workshop content - there is no other way to subscribe to a mod.
        /// It moves to Experimental once an Experimental server has been
        /// joined, so that Steam is not told two different DayZ apps are
        /// running at once. See SwitchApp.
        /// </summary>
        private static uint _sessionApp;

        private static CreateDetailsQueryFn _createDetails;
        private static SendQueryFn _sendQuery;
        private static GetQueryResultFn _queryResult;
        private static ReleaseQueryFn _releaseQuery;
        private static IsCallDoneFn _callDone;
        private static CreateAllQueryFn _createAll;
        private static SetSearchTextFn _setSearchText;
        private static SetQueryBoolFn _setLongDescription;

        private static ShutdownFn _shutdown;
        private static RunCallbacksFn _runCallbacks;
        private static SubscribeFn _subscribe;
        private static SubscribeFn _unsubscribe;
        private static GetItemStateFn _getState;
        private static DownloadItemFn _download;
        private static DownloadInfoFn _downloadInfo;
        private static InstallInfoFn _installInfo;

        public static bool Available { get { return _initialised && _ugc != IntPtr.Zero; } }

        /// <summary>The app id this launcher's Steam session currently claims.</summary>
        public static uint SessionApp { get { return _sessionApp != 0 ? _sessionApp : Games.WorkshopApp; } }

        /// <summary>
        /// The steam_api64.dll this process loaded, or zero. Exactly one copy is
        /// ever loaded: DayZ's and Project Zomboid's are different SDK versions,
        /// and two of them in one process would be two Steam sessions fighting
        /// over the same client. The server browser binds through this one.
        /// </summary>
        internal static IntPtr Library { get { return _lib; } }

        /// <summary>
        /// Re-opens the Steam session as a different app.
        ///
        /// WHY: the launcher has to claim DayZ (221100) to reach the workshop,
        /// and it deliberately keeps that session open while it runs. Join an
        /// Experimental server and the game announces itself as 1024020 while
        /// the launcher is still announcing 221100 - so Steam sees both DayZ
        /// and DayZ Experimental running, and adds play time to both. Moving
        /// the launcher's session onto the app the player is actually playing
        /// leaves one game running, which is the truth.
        ///
        /// There is no way to change the id of a live session, so it is shut
        /// down and opened again. Everything bound to the old session dies
        /// with it, which is why every delegate is dropped here and the server
        /// browser is told to forget its interface pointer - using either
        /// afterwards would be reading freed memory.
        /// </summary>
        public static bool SwitchApp(uint appId, string gameDir, Action<string> log)
        {
            // Under the lock: a background lookup must never be part-way
            // through a call while the session it belongs to is shut down.
            lock (ApiLock) return SwitchAppLocked(appId, gameDir, log);
        }

        private static bool SwitchAppLocked(uint appId, string gameDir, Action<string> log)
        {
            if (_sessionApp == appId && _initialised) return Available;

            // ORDER MATTERS, AND GETTING IT WRONG KILLS THE PROCESS.
            //
            // The browser has to let go of its query and its interface BEFORE
            // the session is shut down. Doing it the other way round means
            // cancelling and releasing a query through an interface whose
            // session no longer exists - a native access violation, which
            // .NET does not turn into an exception: the launcher simply
            // vanished, mid-line, with no crash entry in the log.
            //
            // It survived every test until a REFRESH happened to be in flight,
            // because with no query active there was nothing to release.
            SteamServerList.Forget();

            if (_initialised)
            {
                try { if (_shutdown != null) _shutdown(); }
                catch { }
                log("Steam: switching from " + AppName(_sessionApp) + " to " + AppName(appId) + ".");
            }

            ForgetSession();

            _sessionApp = appId;

            bool ok = TryInit(gameDir, log);
            log(ok ? "Steam now shows " + AppName(appId) + "."
                   : "Steam could not be switched to " + AppName(appId) + " - mods may not update until the launcher is restarted.");
            return ok;
        }

        /// <summary>Everything bound to a session that has just been shut down.</summary>
        private static void ForgetSession()
        {
            _initialised = false;
            _ugc = IntPtr.Zero;
            _utils = IntPtr.Zero;
            _shutdown = null; _runCallbacks = null;
            _subscribe = null; _unsubscribe = null; _getState = null;
            _download = null; _downloadInfo = null; _installInfo = null;
            _createDetails = null; _sendQuery = null; _queryResult = null;
            _releaseQuery = null; _callDone = null;
            _createAll = null; _setSearchText = null; _setLongDescription = null;
        }

        // ------------------------------------------------------- unlinking --
        //
        // Steam deletes an unsubscribed mod only once the game has quit, and
        // while the session is open as DayZ, Steam counts DayZ as running - so
        // a mod removed here stayed on disk until the launcher closed.
        //
        // Shutting the session down does NOT help: measured 2026-11-28, Steam
        // keeps DayZ "running" after SteamAPI_Shutdown, and after unloading
        // every Steam library, until the PROCESS exits. So the session lives in
        // the Steam link's helper (see SteamLink): Release ends the helper -
        // Steam sees DayZ close and does its deleting - and the next thing
        // that needs Steam after Resume starts a new one. The launcher stays
        // open throughout. While unlinked, nothing opens a session early (see
        // TryInit, EnsureWorkshopApp): that would have Steam see DayZ again.

        private static DateTime _heldUntil = DateTime.MinValue;

        /// <summary>True while the session is unlinked on purpose (see Release).</summary>
        public static bool Held { get { return DateTime.UtcNow < _heldUntil; } }

        /// <summary>
        /// Ends the Steam session - the helper - for at most
        /// <paramref name="atMost"/>, so Steam stops counting the game as
        /// running. False when it can't: the session is in this process (the
        /// helper could not be started), or there is none.
        /// </summary>
        public static bool Release(TimeSpan atMost, Action<string> log)
        {
            lock (ApiLock)
            {
                if (!Remote || !_initialised) return false;
                _heldUntil = DateTime.UtcNow + atMost;
                log("Steam: unlinking for a moment, so Steam can finish removing mods.");
                SteamServerList.Forget();
                SteamLink.Stop();
                ForgetSession();
                return true;
            }
        }

        /// <summary>Ends a Release: the next thing that needs Steam links again.</summary>
        public static void Resume()
        {
            _heldUntil = DateTime.MinValue;
        }

        /// <summary>The game a Steam app id belongs to, for messages a player reads.</summary>
        private static string AppName(uint appId)
        {
            switch (appId)
            {
                case DayZAppId: return "DayZ";
                case 1024020: return "DayZ Experimental";
                case Zomboid.AppId: return "Project Zomboid";
                default: return "app " + appId;
            }
        }

        /// <summary>
        /// Puts the session back on DayZ (221100) if it has been moved. Every
        /// workshop operation needs this: the mods belong to 221100, whichever
        /// build is being played.
        /// </summary>
        public static bool EnsureWorkshopApp(string gameDir, Action<string> log)
        {
            uint app = Games.WorkshopApp;
            if (Held) return false;                 // parked on purpose - see Release
            return !_initialised || _sessionApp == app
                ? TryInit(gameDir, log)
                : SwitchApp(app, gameDir, log);
        }

        /// <summary>
        /// Loads DayZ's own steam_api64.dll and initialises the Steam API as
        /// DayZ. Returns false for any reason at all - callers must treat the
        /// API as a bonus, never a requirement.
        /// </summary>
        public static bool TryInit(string gameDir, Action<string> log)
        {
            if (_initialised) return Available;
            if (Held) return false;                 // unlinked on purpose - see Release
            if (_sessionApp == 0) _sessionApp = Games.WorkshopApp;

            // In the launcher the session lives in the Steam link's helper.
            if (Remote) return TryInitRemote(gameDir, log);

            try
            {
                string dll = Path.Combine(gameDir ?? "", "steam_api64.dll");
                if (_lib == IntPtr.Zero && !File.Exists(dll))
                {
                    log("Steam API: steam_api64.dll not found in the game folder.");
                    return false;
                }

                // SteamAPI_Init reads these, so they must be set BEFORE it runs.
                // 221100 is DayZ - the app that owns the workshop content - and
                // that is where a session starts, but it can be moved later.
                Environment.SetEnvironmentVariable("SteamAppId", _sessionApp.ToString());
                Environment.SetEnvironmentVariable("SteamGameId", _sessionApp.ToString());

                // Steam injects its in-game overlay into anything that starts
                // the API as a game - it was found loaded into this launcher in
                // a crash report. A launcher has nothing to overlay; ask Steam
                // not to draw it here. Games started from here inherit this
                // environment, so every launch removes it again - otherwise
                // the game loses its overlay too.
                Environment.SetEnvironmentVariable("SteamNoOverlayUIDrawing", "1");

                // Loaded once and kept: a re-opened session (SwitchApp) uses the
                // same library rather than loading a second copy - see Library.
                if (_lib == IntPtr.Zero) _lib = LoadLibrary(dll);
                if (_lib == IntPtr.Zero)
                {
                    log("Steam API: could not load steam_api64.dll.");
                    return false;
                }

                if (!InitSteam(log))
                {
                    // Name the elevation mismatch here too: this is the line
                    // that ends up in a player's log, and "is Steam running?"
                    // reads as nonsense to someone looking straight at Steam.
                    log("Steam API: SteamAPI_Init failed - is Steam running?  " + Elevation.Describe());
                    return false;
                }

                _initialised = true;
                _shutdown = Bind<ShutdownFn>("SteamAPI_Shutdown");
                _runCallbacks = Bind<RunCallbacksFn>("SteamAPI_RunCallbacks");

                // The UGC accessor is version-suffixed and moves with the SDK, so
                // it is probed rather than hard-coded. DayZ ships v017 today.
                for (int v = 30; v >= 10; v--)
                {
                    var accessor = Bind<UgcAccessorFn>("SteamAPI_SteamUGC_v" + v.ToString("000"));
                    if (accessor == null) continue;
                    _ugc = accessor();
                    if (_ugc != IntPtr.Zero)
                    {
                        log("Connected to Steam (workshop interface v" + v.ToString("000") + ").");
                        break;
                    }
                }

                if (_ugc == IntPtr.Zero)
                {
                    log("Steam API: no usable ISteamUGC accessor.");
                    return false;
                }

                _subscribe = Bind<SubscribeFn>("SteamAPI_ISteamUGC_SubscribeItem");
            _unsubscribe = Bind<SubscribeFn>("SteamAPI_ISteamUGC_UnsubscribeItem");
                _getState  = Bind<GetItemStateFn>("SteamAPI_ISteamUGC_GetItemState");
                _download  = Bind<DownloadItemFn>("SteamAPI_ISteamUGC_DownloadItem");
            _downloadInfo = Bind<DownloadInfoFn>("SteamAPI_ISteamUGC_GetItemDownloadInfo");
            _installInfo = Bind<InstallInfoFn>("SteamAPI_ISteamUGC_GetItemInstallInfo");

                _createDetails = Bind<CreateDetailsQueryFn>("SteamAPI_ISteamUGC_CreateQueryUGCDetailsRequest");
                _sendQuery     = Bind<SendQueryFn>("SteamAPI_ISteamUGC_SendQueryUGCRequest");
                _queryResult   = Bind<GetQueryResultFn>("SteamAPI_ISteamUGC_GetQueryUGCResult");
                _releaseQuery  = Bind<ReleaseQueryFn>("SteamAPI_ISteamUGC_ReleaseQueryUGCRequest");
                _callDone      = Bind<IsCallDoneFn>("SteamAPI_ISteamUtils_IsAPICallCompleted");
                _createAll     = Bind<CreateAllQueryFn>("SteamAPI_ISteamUGC_CreateQueryAllUGCRequestPage");
                _setSearchText = Bind<SetSearchTextFn>("SteamAPI_ISteamUGC_SetSearchText");
                _setLongDescription = Bind<SetQueryBoolFn>("SteamAPI_ISteamUGC_SetReturnLongDescription");

                // The utils accessor is version-suffixed too, and it carries the
                // "has this async call finished" test the details query needs.
                for (int v = 30; v >= 5; v--)
                {
                    var ua = Bind<UgcAccessorFn>("SteamAPI_SteamUtils_v" + v.ToString("000"));
                    if (ua == null) continue;
                    _utils = ua();
                    if (_utils != IntPtr.Zero) break;
                }

                return _subscribe != null && _getState != null;
            }
            catch (Exception ex)
            {
                log("Steam API unavailable: " + ex.Message);
                return false;
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate bool IsRunningFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int InitFlatFn(byte[] errorMessage);

        /// <summary>
        /// Starts the Steam API, whichever SDK the loaded dll comes from.
        ///
        /// DayZ's dll exports SteamAPI_Init. Newer SDKs - Project Zomboid's
        /// among them - do not: SteamAPI_Init became an inline wrapper in the
        /// header, and the dll exports SteamAPI_InitFlat instead, which returns
        /// 0 for success and fills in a message otherwise. Measured: binding
        /// SteamAPI_Init against Project Zomboid's dll finds no such entry
        /// point, so without this the launcher could not start Steam at all
        /// for a player who has Zomboid and not DayZ.
        /// </summary>
        private static bool InitSteam(Action<string> log)
        {
            var init = Bind<InitFn>("SteamAPI_Init");
            if (init != null) return init();

            var flat = Bind<InitFlatFn>("SteamAPI_InitFlat");
            if (flat == null) return false;

            var err = new byte[1024];
            int result = flat(err);
            if (result == 0) return true;

            string why = Encoding.UTF8.GetString(err).TrimEnd('\0').Trim();
            if (why.Length > 0) log("Steam API: SteamAPI_InitFlat said " + result + " - " + why);
            return false;
        }

        /// <summary>
        /// THE EXACT QUESTION THE GAME ASKS.
        ///
        /// DayZ_x64.exe calls SteamAPI_IsSteamRunning() on startup and, when it
        /// comes back false, shows its own box - "Unable to locate a running
        /// instance of Steam" - which the launcher cannot reword because it is
        /// not ours. So the same export is called here, through the same
        /// steam_api64.dll the game will load, BEFORE the game is started.
        /// Then the launcher gets to explain it instead, while the player is
        /// still looking at the launcher.
        ///
        /// Null when the answer cannot be had at all: no game folder, no dll,
        /// or an export that is no longer there. Null means "do not claim
        /// anything", never "broken".
        /// </summary>
        public static bool? IsSteamRunning(string gameDir)
        {
            try
            {
                if (_lib == IntPtr.Zero)
                {
                    if (string.IsNullOrEmpty(gameDir)) return null;
                    string dll = Path.Combine(gameDir, "steam_api64.dll");
                    if (!File.Exists(dll)) return null;
                    _lib = LoadLibrary(dll);
                    if (_lib == IntPtr.Zero) return null;
                }

                var running = Bind<IsRunningFn>("SteamAPI_IsSteamRunning");
                return running == null ? (bool?)null : running();
            }
            catch { return null; }
        }

        private static T Bind<T>(string export) where T : class
        {
            IntPtr p = GetProcAddress(_lib, export);
            if (p == IntPtr.Zero) return null;
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        /// <summary>
        /// Held around every call that pumps Steam's callbacks or creates,
        /// polls or releases a query.
        ///
        /// SteamAPI_RunCallbacks is NOT safe to call from two threads at once.
        /// The mod-time prefetch pumps it on a pool thread while the UI thread
        /// polls, starts and releases server-list queries - a search followed
        /// by a query released mid-dispatch was an AccessViolation inside
        /// steamclient64.dll, which no catch can stop. Reentrant, so a holder
        /// may call RunCallbacks.
        /// </summary>
        internal static readonly object ApiLock = new object();

        public static void RunCallbacks()
        {
            lock (ApiLock)
            {
                try { if (_runCallbacks != null) _runCallbacks(); } catch { }
            }
        }

        /// <summary>Subscribes and asks Steam to start downloading now.</summary>
        public static bool Subscribe(ulong id)
        {
            if (!Available) return false;
            try
            {
                _subscribe(_ugc, id);
                ModRemoval.Forget(id);                              // wanted after all
                if (_download != null) _download(_ugc, id, true);   // true = high priority
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Real download progress straight from Steam.
        ///
        /// This matters more than it looks: Steam downloads into
        /// steamapps\workshop\downloads and only MOVES the finished item into
        /// \content, so watching the content folder grow shows nothing at all
        /// and then a sudden jump. Only Steam knows how far along it is.
        ///
        /// Returns false when no download is running, which is also the answer
        /// for "queued but not started yet".
        /// </summary>
        public static bool TryGetProgress(ulong id, out long done, out long total)
        {
            done = 0; total = 0;
            if (!Available || _downloadInfo == null) return false;
            try
            {
                ulong d, t;
                if (!_downloadInfo(_ugc, id, out d, out t)) return false;
                done = (long)d;
                total = (long)t;
                return total > 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// True while Steam still has work queued for this item. Readiness has
        /// to consider this as well as the filesystem, because the content
        /// folder can hold a previous version while an update downloads.
        /// </summary>
        public static bool IsBusy(ulong id)
        {
            var st = GetState(id);
            return st.HasFlag(ItemState.Downloading) || st.HasFlag(ItemState.DownloadPending);
        }

        /// <summary>
        /// Whether Steam's OWN flag says the installed copy is out of date.
        /// One of the two signals NeedsUpdate uses; callers want that instead.
        /// </summary>
        public static bool SteamSaysOutOfDate(ulong id)
        {
            var st = GetState(id);
            return st.HasFlag(ItemState.Installed) && st.HasFlag(ItemState.NeedsUpdate);
        }

        // ------------------------------------------ workshop update times --

        private const int DetailsSize = 16384;      // SteamUGCDetails_t is ~9776
        private const int OffsetPublishedId = 0;
        private const int OffsetTimeUpdated = 8172;
        private const int DetailsPerQuery = 50;     // Steam's page size

        // Asking Steam is a network round trip, so answers are kept for the
        // session - a launch checks the same mods several times over.
        private static readonly Dictionary<ulong, DateTime> _workshopUpdated
            = new Dictionary<ulong, DateTime>();

        /// <summary>
        /// Asks Steam when each of these workshop items was last updated and
        /// remembers the answers. Call it once before checking a server's mod
        /// list; NeedsUpdate then costs nothing.
        ///
        /// WHERE m_rtimeUpdated LIVES
        ///   SteamUGCDetails_t is a large fixed struct with a 129-byte title and
        ///   an 8000-byte description buried in the middle, so its field offsets
        ///   are easy to get wrong by a few bytes and impossible to notice when
        ///   you do - a neighbouring field still reads as a plausible number.
        ///   Offset 8172 was not computed, it was found: the whole struct was
        ///   scanned for values that decode as sensible dates, across items
        ///   whose real update times were already known. 8168 turned out to be
        ///   m_rtimeCreated and 8172 m_rtimeUpdated, agreeing on every item.
        /// </summary>
        public static void PrefetchWorkshopTimes(IEnumerable<ulong> ids, Action<string> log)
        {
            if (!Available || _createDetails == null || _sendQuery == null
                || _queryResult == null || _callDone == null || _utils == IntPtr.Zero) return;

            var wanted = new List<ulong>();
            lock (_workshopUpdated)
            {
                foreach (ulong id in ids)
                    if (id != 0 && !_workshopUpdated.ContainsKey(id) && !wanted.Contains(id))
                        wanted.Add(id);
            }
            if (wanted.Count == 0) return;

            IntPtr det = Marshal.AllocHGlobal(DetailsSize);
            try
            {
                for (int start = 0; start < wanted.Count; start += DetailsPerQuery)
                {
                    int n = Math.Min(DetailsPerQuery, wanted.Count - start);
                    var batch = new ulong[n];
                    wanted.CopyTo(start, batch, 0, n);

                    ulong handle;
                    try { lock (ApiLock) handle = _createDetails(_ugc, batch, (uint)n); }
                    catch { return; }
                    if (handle == 0 || handle == ulong.MaxValue) return;

                    try
                    {
                        ulong call;
                        lock (ApiLock) call = _sendQuery(_ugc, handle);
                        if (call == 0) continue;

                        // Steam answers asynchronously, so callbacks are pumped
                        // until it does. Ten seconds is generous; it normally
                        // takes under one. The lock is taken per call, never
                        // across the sleep, so the UI thread is not held up.
                        bool failed = true, done = false;
                        for (int i = 0; i < 100 && !done; i++)
                        {
                            RunCallbacks();
                            System.Threading.Thread.Sleep(100);
                            lock (ApiLock) done = _callDone(_utils, call, out failed);
                        }
                        if (!done || failed)
                        {
                            if (log != null) log("Steam API: the update-time query did not answer.");
                            continue;
                        }

                        for (uint i = 0; i < n; i++)
                        {
                            for (int z = 0; z < DetailsSize; z++) Marshal.WriteByte(det, z, 0);
                            bool got;
                            lock (ApiLock) got = _queryResult(_ugc, handle, i, det);
                            if (!got) continue;

                            ulong pid = (ulong)Marshal.ReadInt64(det, OffsetPublishedId);
                            uint updated = (uint)Marshal.ReadInt32(det, OffsetTimeUpdated);
                            if (pid == 0 || updated == 0) continue;

                            lock (_workshopUpdated)
                                _workshopUpdated[pid] = UnixEpoch.AddSeconds(updated);
                        }
                    }
                    finally
                    {
                        try { lock (ApiLock) if (_releaseQuery != null) _releaseQuery(_ugc, handle); }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("Steam API: the update-time query failed - " + ex.Message);
            }
            finally { Marshal.FreeHGlobal(det); }
        }

        // ------------------------------------- Project Zomboid: mod id search --

        // SteamUGCDetails_t, laid out by the SDK: published id (8), result (4),
        // file type (4), creator app (4), consumer app (4), title char[129],
        // description char[8000]. OffsetTimeUpdated above sits just past these,
        // which is how the two agree.
        private const int OffsetTitle = 24;
        private const int TitleSize = 129;
        private const int OffsetDescription = 153;
        private const int DescriptionSize = 8000;

        private const int RankedByTextSearch = 11;      // EUGCQuery
        private const int MatchingItems = 0;            // EUGCMatchingUGCType: ready-to-use items
        private const int SearchesAtOnce = 8;

        /// <summary>
        /// Finds the workshop item behind each Project Zomboid mod id.
        ///
        /// A PZ server lists mod ids, never workshop ids, so this asks the
        /// Workshop itself: a text search for the id, restricted to Project
        /// Zomboid, and a result only counts if its description DECLARES that
        /// id - PZ authors write "Mod ID: Foo" on the page. Merely mentioning
        /// the id is not enough; patches and reuploads do that too, and picking
        /// one of those would subscribe the player to the wrong item.
        ///
        /// Several searches are in flight at once, because a busy server lists
        /// a couple of hundred mods and asking one at a time would take minutes.
        /// The answer for every id asked is returned, including "nothing found"
        /// (workshop id 0), so it is not asked again straight away.
        /// </summary>
        public static Dictionary<string, Zomboid.ModLookup> FindZomboidMods(IList<string> modIds,
                                                                             Func<bool> cancelled)
        {
            var results = new Dictionary<string, Zomboid.ModLookup>(StringComparer.OrdinalIgnoreCase);
            if (modIds == null || modIds.Count == 0) return results;
            if (!Available || _createAll == null || _setSearchText == null || _sendQuery == null
                || _queryResult == null || _callDone == null || _utils == IntPtr.Zero) return results;

            IntPtr det = Marshal.AllocHGlobal(DetailsSize);
            try
            {
                for (int start = 0; start < modIds.Count; start += SearchesAtOnce)
                {
                    if (cancelled != null && cancelled()) break;

                    var batch = modIds.Skip(start).Take(SearchesAtOnce).ToList();
                    var handles = new ulong[batch.Count];
                    var calls = new ulong[batch.Count];

                    lock (ApiLock)
                    {
                        for (int k = 0; k < batch.Count; k++)
                        {
                            ulong h = _createAll(_ugc, RankedByTextSearch, MatchingItems,
                                                 Zomboid.AppId, Zomboid.AppId, 1);
                            if (h == 0 || h == ulong.MaxValue) continue;
                            handles[k] = h;

                            _setSearchText(_ugc, h, Encoding.UTF8.GetBytes(batch[k] + "\0"));
                            if (_setLongDescription != null) _setLongDescription(_ugc, h, true);
                            calls[k] = _sendQuery(_ugc, h);
                        }
                    }

                    // Pump until every search in the batch has answered, or ten
                    // seconds have gone - the same allowance as the time query.
                    var done = new bool[batch.Count];
                    var failed = new bool[batch.Count];
                    for (int tick = 0; tick < 100 && done.Contains(false); tick++)
                    {
                        RunCallbacks();
                        System.Threading.Thread.Sleep(100);
                        lock (ApiLock)
                        {
                            for (int k = 0; k < batch.Count; k++)
                            {
                                if (done[k]) continue;
                                if (calls[k] == 0) { done[k] = true; failed[k] = true; continue; }
                                bool f;
                                if (_callDone(_utils, calls[k], out f)) { done[k] = true; failed[k] = f; }
                            }
                        }
                    }

                    for (int k = 0; k < batch.Count; k++)
                    {
                        // No answer at all is not "not found" - leave it unrecorded
                        // so the next look asks again.
                        if (!done[k] || failed[k])
                        {
                            Release(handles[k]);
                            continue;
                        }

                        var look = new Zomboid.ModLookup { AskedUtc = DateTime.UtcNow };
                        for (uint i = 0; i < 50; i++)
                        {
                            for (int z = 0; z < DetailsSize; z++) Marshal.WriteByte(det, z, 0);
                            bool got;
                            lock (ApiLock) got = _queryResult(_ugc, handles[k], i, det);
                            if (!got) break;

                            ulong pid = (ulong)Marshal.ReadInt64(det, OffsetPublishedId);
                            if (pid == 0) continue;

                            string description = ReadFixedString(det, OffsetDescription, DescriptionSize);
                            if (!Zomboid.DescriptionDeclares(description, batch[k])) continue;

                            look.WorkshopId = pid;
                            look.Title = ReadFixedString(det, OffsetTitle, TitleSize);

                            // The time query has nothing to add for this one now.
                            uint updated = (uint)Marshal.ReadInt32(det, OffsetTimeUpdated);
                            if (updated != 0)
                                lock (_workshopUpdated) _workshopUpdated[pid] = UnixEpoch.AddSeconds(updated);
                            break;
                        }

                        results[batch[k]] = look;
                        Release(handles[k]);
                    }
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(det); }

            return results;
        }

        private static void Release(ulong handle)
        {
            if (handle == 0 || handle == ulong.MaxValue) return;
            try { lock (ApiLock) if (_releaseQuery != null) _releaseQuery(_ugc, handle); }
            catch { }
        }

        private static string ReadFixedString(IntPtr p, int offset, int max)
        {
            var bytes = new byte[max];
            Marshal.Copy(p + offset, bytes, 0, max);
            int n = Array.IndexOf(bytes, (byte)0);
            if (n < 0) n = max;
            return Encoding.UTF8.GetString(bytes, 0, n);
        }

        private static readonly DateTime UnixEpoch =
            new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private static readonly Dictionary<ulong, string> _workshopTitles =
            new Dictionary<ulong, string>();

        /// <summary>
        /// The workshop item's public title, when Steam can resolve it.
        /// Some servers publish arbitrary folder names, so this is a safer label
        /// than the raw A2S mod name, while still falling back to the server's
        /// own text when Steam is offline or the item is unavailable.
        /// </summary>
        private static string WorkshopDetailsUrl(ulong id, bool english = true)
        {
            string url = "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id
                       + "&appid=" + Games.WorkshopApp;
            if (english) url += "&l=english";
            return url;
        }

        public static string WorkshopTitle(ulong id)
        {
            if (id == 0) return "";

            lock (_workshopTitles)
            {
                string cached;
                if (_workshopTitles.TryGetValue(id, out cached)) return cached;
            }

            string title = "";
            try
            {
                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] =
                        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                        "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36";

                    string html = client.DownloadString(WorkshopDetailsUrl(id));
                    title = ParseWorkshopTitle(html);
                }
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(title))
            {
                lock (_workshopTitles)
                {
                    if (!_workshopTitles.ContainsKey(id)) _workshopTitles[id] = title;
                }
            }

            return title;
        }

        private static string ParseWorkshopTitle(string html)
        {
            if (string.IsNullOrWhiteSpace(html)) return "";

            foreach (Match match in Regex.Matches(html,
                      "<meta\\s+(?:property|name)\\s*=\\s*\"(?:og:title|twitter:title)\"\\s+content=\"([^\"]+)\"",
                      RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                string title = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
                if (!string.IsNullOrWhiteSpace(title) &&
                    !title.Contains("Steam Community") &&
                    !title.Contains("Error"))
                    return title;
            }

            Match plainTitle = Regex.Match(html, "<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (plainTitle.Success)
            {
                string title = WebUtility.HtmlDecode(plainTitle.Groups[1].Value).Trim();
                if (!string.IsNullOrWhiteSpace(title) &&
                    !title.Contains("Steam Community") &&
                    !title.Contains("Error"))
                    return title;
            }

            return "";
        }

        /// <summary>
        /// When Steam says this item was last updated, or DateTime.MinValue when
        /// it has not been asked. PrefetchWorkshopTimes fills this in.
        /// </summary>
        public static DateTime WorkshopUpdated(ulong id)
        {
            lock (_workshopUpdated)
            {
                DateTime t;
                return _workshopUpdated.TryGetValue(id, out t) ? t : DateTime.MinValue;
            }
        }

        /// <summary>See StaleBy for why this is a day and not a second.</summary>
        /// <summary>
        /// How far out of step the timestamps may be before a mod is treated
        /// as out of date. FIVE MINUTES - it used to be a day.
        ///
        /// The day existed because the workshop's "updated" time also moves
        /// when only a description or picture is edited, and a tight tolerance
        /// flagged those every time. But a day also hid real updates: a mod
        /// republished at 04:47 and joined at 04:50 was waved through.
        ///
        /// The false positives are now dealt with differently - Steam is asked,
        /// and once it confirms a copy is current for a given publication time
        /// that is remembered (see ConfirmCurrent) - so the tolerance only has
        /// to absorb clock drift between here and Steam, not page edits.
        /// </summary>
        public static readonly TimeSpan StaleTolerance = TimeSpan.FromMinutes(5);

        // ------------------------------------------- Steam-confirmed copies --

        private static Dictionary<ulong, long> _confirmed;
        private static readonly object ConfirmedLock = new object();

        private static Dictionary<ulong, long> Confirmed
        {
            get
            {
                lock (ConfirmedLock)
                {
                    if (_confirmed == null) _confirmed = ServerStore.LoadSteamConfirmed();
                    return _confirmed;
                }
            }
        }

        /// <summary>
        /// Records that Steam, asked directly, said our copy of this mod is the
        /// latest - as of the publication time we currently know about.
        ///
        /// Without this, a mod whose workshop page was edited after we
        /// downloaded it would read as "out of date" forever: asking Steam
        /// changes nothing on disk, so the timestamps never move back into
        /// step. The record is tied to the publication time, so the moment the
        /// author publishes again it no longer applies and the mod is checked
        /// afresh.
        /// </summary>
        public static void ConfirmCurrent(ulong id)
        {
            DateTime published = WorkshopUpdated(id);
            if (published == DateTime.MinValue) return;

            lock (ConfirmedLock)
            {
                Confirmed[id] = published.ToUniversalTime().Ticks;
                ServerStore.SaveSteamConfirmed(Confirmed);
            }
        }

        /// <summary>Forgets the loaded confirmations, which belong to one game's data folder.</summary>
        public static void ForgetConfirmed()
        {
            lock (ConfirmedLock) _confirmed = null;
        }

        /// <summary>Whether the Steam session is open at all, whichever app it claims.</summary>
        public static bool Initialised { get { return _initialised; } }

        /// <summary>Steam has vouched for this copy at the current publication time.</summary>
        public static bool IsConfirmedCurrent(ulong id)
        {
            DateTime published = WorkshopUpdated(id);
            if (published == DateTime.MinValue) return false;

            lock (ConfirmedLock)
            {
                long ticks;
                return Confirmed.TryGetValue(id, out ticks)
                    && ticks == published.ToUniversalTime().Ticks;
            }
        }

        /// <summary>
        /// When Steam last WROTE this mod's meta.cpp - which is when it last
        /// installed or updated the item. Different from the timestamp inside
        /// the file; see StaleBy for why that difference matters.
        /// DateTime.MinValue when there is no meta.cpp.
        /// </summary>
        public static DateTime InstalledAt(string steamPath, ulong id)
        {
            // Project Zomboid items carry no meta.cpp. Steam's install record
            // holds the publication time of the content it installed, which is
            // the exact thing to compare with the workshop's - see StaleBy.
            if (Games.IsZomboid)
            {
                string folder; long size; DateTime updated;
                return TryGetInstallInfo(id, out folder, out size, out updated)
                    ? updated.ToUniversalTime() : DateTime.MinValue;
            }

            // When Steam last wrote this copy: the NEWEST of meta.cpp, mod.cpp
            // and the PBOs. meta.cpp alone used to stand for it, but Steam does
            // not always rewrite it - Community Online Tools, 2026-11-27: the
            // update arrived at 11:32 (PBOs, signatures, mod.cpp), meta.cpp
            // stayed as written in July, and the mod was called 135 days out
            // of date on the morning it was updated.
            try
            {
                string meta = MetaPath(steamPath, id);
                if (!File.Exists(meta)) return DateTime.MinValue;
                DateTime newest = File.GetLastWriteTimeUtc(meta);

                string folder = Path.GetDirectoryName(meta);
                string modCpp = Path.Combine(folder, "mod.cpp");
                if (File.Exists(modCpp)) newest = Max(newest, File.GetLastWriteTimeUtc(modCpp));

                foreach (string addons in new[] { "addons", "Addons" })
                {
                    string dir = Path.Combine(folder, addons);
                    if (!Directory.Exists(dir)) continue;
                    foreach (string pbo in Directory.EnumerateFiles(dir, "*.pbo"))
                        newest = Max(newest, File.GetLastWriteTimeUtc(pbo));
                    break;                      // the same folder either way on Windows
                }
                return newest;
            }
            catch { return DateTime.MinValue; }
        }

        private static DateTime Max(DateTime a, DateTime b) { return a > b ? a : b; }

        /// <summary>
        /// How far the local copy lags the published one, or TimeSpan.Zero when
        /// it does not lag or cannot be judged.
        ///
        /// TWO SIGNALS MUST AGREE, AND HERE IS WHY
        ///   The obvious test - compare the timestamp inside meta.cpp against
        ///   Steam's m_rtimeUpdated - is wrong on its own, and measurably so.
        ///   Across all 835 installed mods it agreed with Steam to within a day
        ///   for 825 of them, which looks excellent, but SEVEN of the ten
        ///   disagreements were mods that were perfectly up to date.
        ///
        ///   The reason is that the two numbers do not measure the same event.
        ///   m_rtimeUpdated moves whenever the workshop ITEM changes - including
        ///   a description or tag edit that touches no files at all - while the
        ///   timestamp inside meta.cpp records when the author built the
        ///   CONTENT. Mod 1590841260 (Trader) shows it plainly: Steam last
        ///   updated the item on 2024-10-16, the file says 2024-01-27, and the
        ///   local copy was current the whole time.
        ///
        ///   What settles it is when Steam last WROTE meta.cpp, because that is
        ///   when this machine actually received the item. For that same mod the
        ///   file was written 2024-10-18 - two days AFTER the last workshop
        ///   update - so it cannot possibly be stale.
        ///
        ///   File mtime is not used alone either: on its own it drifts, matching
        ///   Steam within a day for only 250 of the 835, because revalidating or
        ///   recopying an item rewrites the file long after the content changed.
        ///   That drift is always in the safe direction - the file looks NEWER -
        ///   so it is reliable for proving a copy is current, and unreliable for
        ///   proving one is old.
        ///
        ///   So a mod is called outdated only when BOTH say so. On this machine
        ///   that is 2 mods rather than 9, and both of the 2 are genuinely
        ///   behind - 46 and 50 days.
        ///
        /// WHY THE TOLERANCE IS A WHOLE DAY
        ///   The clocks do not agree exactly. A copy that IS current reads about
        ///   5 seconds out at the median and 42 at the 90th percentile, with a
        ///   thin tail to a few hours. A day sits well clear of that and well
        ///   clear of the real lags, which start at 46 days.
        /// </summary>
        public static TimeSpan StaleBy(string steamPath, ulong id)
        {
            DateTime published = WorkshopUpdated(id);
            if (published == DateTime.MinValue) return TimeSpan.Zero;
            if (steamPath == null) return TimeSpan.Zero;

            // Steam has already looked at this exact release and said we have
            // it. That outranks any inference from timestamps.
            if (IsConfirmedCurrent(id)) return TimeSpan.Zero;

            // Signal 1: when this machine received the item.
            DateTime installed = InstalledAt(steamPath, id);
            if (installed == DateTime.MinValue) return TimeSpan.Zero;
            TimeSpan installedLag = published - installed;
            if (installedLag <= StaleTolerance) return TimeSpan.Zero;   // copy is newer: current

            // Project Zomboid's installed time IS the publication time of the
            // installed content (Steam's own record), so it needs no second
            // opinion: it lagging the workshop means a newer release exists.
            if (Games.IsZomboid) return installedLag;

            // Signal 2: the content timestamp the author stamped into meta.cpp.
            DateTime built = LocalPublishTime(steamPath, id);
            if (built == DateTime.MinValue) return TimeSpan.Zero;
            if (published - built <= StaleTolerance) return TimeSpan.Zero;

            // Both agree. Report the lag of the INSTALL, which is the honest
            // answer to "how far behind is the copy I actually have".
            return installedLag;
        }

        /// <summary>
        /// Whether the installed copy needs updating, judged two ways: Steam's
        /// own NeedsUpdate flag, and the timestamp inside the mod's meta.cpp
        /// against the publication time Steam reports for the workshop item.
        ///
        /// Both are needed. Steam's flag is immediate but weak - it reported
        /// false for every one of the mods measured as genuinely behind, which
        /// is how a player reached the Emergence server with outdated mods and
        /// was kicked. The timestamps are ground truth about what is on disk,
        /// but only after PrefetchWorkshopTimes has run and only past the
        /// tolerance StaleBy explains, so the flag still covers the one case
        /// they cannot see: a mod published within the last day.
        /// </summary>
        public static bool NeedsUpdate(string steamPath, ulong id)
        {
            if (SteamSaysOutOfDate(id)) return true;
            return steamPath != null && StaleBy(steamPath, id) > TimeSpan.Zero;
        }

        /// <summary>Re-download an item, whether or not Steam thinks it needs it.</summary>
        public static bool ForceDownload(ulong id)
        {
            if (!Available || _download == null) return false;
            try { return _download(_ugc, id, true); }
            catch { return false; }
        }

        /// <summary>Unsubscribe, so Steam removes the item from disk.</summary>
        public static bool Unsubscribe(ulong id)
        {
            if (!Available || _unsubscribe == null) return false;
            try { _unsubscribe(_ugc, id); return true; }
            catch { return false; }
        }

        /// <summary>
        /// The raw publication timestamp recorded in the mod's own meta.cpp.
        /// Zero when unknown. See LocalPublishTime for what the number means.
        /// </summary>
        public static ulong MetaTimestamp(string steamPath, ulong id)
        {
            try
            {
                string meta = MetaPath(steamPath, id);
                if (!File.Exists(meta)) return 0;
                foreach (string line in File.ReadAllLines(meta))
                {
                    string t = line.Trim();
                    if (!t.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = t.IndexOf('=');
                    if (eq < 0) continue;
                    string v = t.Substring(eq + 1).Trim().TrimEnd(';').Trim();
                    ulong ts;
                    if (ulong.TryParse(v, out ts)) return ts;
                }
            }
            catch { }
            return 0;
        }

        // meta.cpp counts in 100-nanosecond ticks, but not from an epoch anyone
        // documents, and two different epochs are in the wild. Both constants
        // below were measured, not looked up: every installed item's meta.cpp
        // timestamp was compared against the m_rtimeUpdated Steam reports for
        // the same workshop id, across 834 mods.
        //
        //   830 of them use the large epoch. Against the constant below the
        //   median disagreement is 5 seconds and the 90th percentile is 39.
        //
        //   4 use .NET's own ticks-since-year-1, the value DateTime.Ticks gives.
        //
        // The wobble is real but tiny, and it is why StaleBy below needs a
        // tolerance rather than an exact comparison.
        private const ulong TicksLargeEpoch = 5233041986331080000UL;
        private const ulong TicksYear1AtUnixEpoch = 621355968000000000UL;
        private const ulong EpochSplit = 2000000000000000000UL;

        /// <summary>
        /// When the installed content was published, decoded from meta.cpp.
        /// DateTime.MinValue when the mod has no meta.cpp or an unreadable one.
        /// </summary>
        public static DateTime LocalPublishTime(string steamPath, ulong id)
        {
            ulong ts = MetaTimestamp(steamPath, id);
            if (ts == 0) return DateTime.MinValue;

            ulong epoch = ts < EpochSplit ? TicksYear1AtUnixEpoch : TicksLargeEpoch;
            if (ts <= epoch) return DateTime.MinValue;

            double seconds = (ts - epoch) / 1e7;
            if (seconds > 4102444800.0) return DateTime.MinValue;    // past year 2100: not a time
            try
            {
                return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);
            }
            catch { return DateTime.MinValue; }
        }

        /// <summary>
        /// Brings the timestamp in a mod's meta.cpp up to the content Steam
        /// actually installed. True when it was rewritten.
        ///
        /// WHY: DayZ judges "whose copy is newer" by this timestamp. DayZ's own
        /// launcher rewrites it after Steam installs a mod; this one never did,
        /// and some mods ship a stale meta.cpp in the upload itself - Community
        /// Online Tools' said 15 July 2026 for content published 27 November,
        /// even straight after Steam re-downloaded it. Joining a server whose
        /// copy carried the right date then failed with "the server has a more
        /// recent version of the mod", though the files were the same.
        ///
        /// The value is Steam's own record of the installed content, in the
        /// encoding DayZ's launcher writes (checked 2026-11-28 against four
        /// correct meta.cpp files: within 5 seconds of Steam's record). Only
        /// ever moved FORWARD, and only the timestamp line is touched.
        /// </summary>
        public static bool RefreshMetaTimestamp(string steamPath, ulong id, out DateTime was, out DateTime now)
        {
            was = now = DateTime.MinValue;
            if (Games.IsZomboid || steamPath == null || id == 0) return false;
            try
            {
                string meta = MetaPath(steamPath, id);
                if (!File.Exists(meta)) return false;

                string folder; long size; DateTime installed;
                if (!TryGetInstallInfo(id, out folder, out size, out installed) || installed == DateTime.MinValue) return false;
                DateTime installedUtc = installed.ToUniversalTime();

                was = LocalPublishTime(steamPath, id);
                if (was != DateTime.MinValue && installedUtc - was <= StaleTolerance) return false;   // right already (or newer)

                long unix = (long)(installedUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                ulong stamp = TicksLargeEpoch + (ulong)unix * 10000000UL;

                var lines = new List<string>(File.ReadAllLines(meta));
                bool replaced = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (!lines[i].TrimStart().StartsWith("timestamp", StringComparison.OrdinalIgnoreCase)) continue;
                    lines[i] = "timestamp = " + stamp + ";";
                    replaced = true;
                    break;
                }
                if (!replaced) lines.Add("timestamp = " + stamp + ";");

                var attrs = File.GetAttributes(meta);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(meta, attrs & ~FileAttributes.ReadOnly);
                File.WriteAllLines(meta, lines, new UTF8Encoding(false));
                now = installedUtc;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Where Steam put the item, how big it is, and when the content it
        /// installed was published (UTC seconds). False if it is not installed.
        /// </summary>
        public static bool TryGetInstallInfo(ulong id, out string folder, out long size, out DateTime updated)
        {
            folder = null; size = 0; updated = DateTime.MinValue;
            if (!Available || _installInfo == null) return false;
            try
            {
                var sb = new System.Text.StringBuilder(1024);
                ulong bytes;
                uint stamp;
                if (!_installInfo(_ugc, id, out bytes, sb, (uint)sb.Capacity, out stamp)) return false;
                folder = sb.ToString();
                size = (long)bytes;
                if (stamp > 0)
                    updated = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                              .AddSeconds(stamp).ToLocalTime();
                return true;
            }
            catch { return false; }
        }

        public static ItemState GetState(ulong id)
        {
            if (!Available) return ItemState.None;
            try { return (ItemState)_getState(_ugc, id); }
            catch { return ItemState.None; }
        }

        /// <summary>
        /// Lets go of Steam as the process exits. Called once, from Program.Main,
        /// after the last window has closed.
        ///
        /// WHY THIS MATTERS
        ///   It was never called. The launcher exited with the Steam API still
        ///   open, so Steam's own threads were still running inside the process
        ///   while Windows tore it down - and Steam's crash handler
        ///   (crashhandler64.dll) caught that and aborted the process. Windows
        ///   logged it as a crash: 54 of them between 2026-09-24 and 10-08, two
        ///   measured at the exact moment the launcher was closing.
        ///
        ///   Taken under ApiLock so no other thread is inside Steam at the time,
        ///   and the interface pointers are cleared first so nothing can start a
        ///   new call. The library is NOT unloaded: Steam may still have work
        ///   unwinding, and unloading code that is about to run is a crash of
        ///   its own. The process is ending; Windows reclaims it.
        /// </summary>
        public static void Shutdown()
        {
            // In the launcher: end the helper, which shuts its session down.
            if (Remote)
            {
                lock (ApiLock)
                {
                    try { SteamServerList.Forget(); } catch { }
                    try { SteamLink.Stop(); } catch { }
                    ForgetSession();
                }
                return;
            }

            lock (ApiLock)
            {
                bool wasUp = _initialised;
                _initialised = false;
                _ugc = IntPtr.Zero;
                var shutdown = _shutdown;
                _runCallbacks = null;          // a background pump must not call into a closed API
                try
                {
                    SteamServerList.Forget();
                    if (wasUp && shutdown != null) shutdown();
                }
                catch { }
            }
        }

        // ---------------------------------------------------------- manual --

        /// <summary>Fallback: open the Workshop page so the player can subscribe.</summary>
        public static void OpenWorkshopPage(ulong id)
        {
            try { Process.Start("steam://url/CommunityFilePage/" + id); }
            catch
            {
                try
                {
                    Process.Start(WorkshopDetailsUrl(id, english: false));
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// Creates directory junctions the way DayZ's own !Workshop folder uses
    /// them - so a mod downloaded into steamapps\workshop\content\221100\&lt;id&gt;
    /// can also be reached under a readable @Name.
    ///
    /// WHY NOT JUST SHELL OUT TO "mklink /J"
    ///   Because it is not dependable. On the machine this was developed on,
    ///   cmd.exe's mklink refused every junction with "Local volumes are
    ///   required to complete the operation" while the native call below
    ///   succeeded in the very same folder, as the very same non-admin user.
    ///   Spawning a console window on a player's screen was never appealing
    ///   either. This talks to the filesystem directly: no shell, no window,
    ///   and no administrator rights - junctions have never needed them,
    ///   only symlinks do.
    /// </summary>
    internal static class Junction
    {
        private const uint FSCTL_SET_REPARSE_POINT      = 0x000900A4;
        private const uint FSCTL_GET_REPARSE_POINT      = 0x000900A8;
        private const uint IO_REPARSE_TAG_MOUNT_POINT   = 0xA0000003;
        private const uint GENERIC_WRITE                = 0x40000000;
        private const uint OPEN_EXISTING                = 3;
        private const uint FILE_FLAG_BACKUP_SEMANTICS   = 0x02000000;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
        private static extern IntPtr CreateFile(string name, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr handle, uint code,
            byte[] inBuffer, int inSize, IntPtr outBuffer, int outSize,
            out int returned, IntPtr overlapped);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        public static bool TryCreate(string link, string target)
        {
            IntPtr handle = IntPtr.Zero;
            bool madeDir = false;
            try
            {
                if (!Directory.Exists(target)) return false;

                // The substitute name is an NT path, and it must not carry a
                // trailing separator or the reparse point resolves to nothing.
                target = Path.GetFullPath(target).TrimEnd('\\');
                string substitute = @"\??\" + target;

                // A link left by an earlier launch is reused ONLY if it still
                // points where this launch wants. It used to be reused as is,
                // so choosing a different copy of a mod changed nothing: the
                // game went through the old link to the first folder ever used.
                if (Directory.Exists(link) || IsReparsePoint(link))
                {
                    if (!IsReparsePoint(link)) return false;     // a real folder: never touched
                    string current = TargetOf(link);
                    if (current != null && string.Equals(current.TrimEnd('\\'), target,
                                                         StringComparison.OrdinalIgnoreCase))
                        return true;

                    // Removing a junction removes the link only, never what it
                    // points at - and only a reparse point gets this far.
                    Directory.Delete(link, false);
                }

                Directory.CreateDirectory(link);
                madeDir = true;

                handle = CreateFile(link, GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING,
                                    FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                                    IntPtr.Zero);
                if (handle == new IntPtr(-1))
                {
                    handle = IntPtr.Zero;
                    throw new IOException("could not open the new folder for reparse");
                }

                byte[] sub = Encoding.Unicode.GetBytes(substitute);
                byte[] print = Encoding.Unicode.GetBytes(target);
                int pathBytes = sub.Length + 2 + print.Length + 2;   // both NUL terminated

                // REPARSE_DATA_BUFFER: an 8-byte header, then the mount-point
                // block of four USHORTs, then the two names back to back.
                var buf = new byte[16 + pathBytes];
                int o = 0;
                BitConverter.GetBytes(IO_REPARSE_TAG_MOUNT_POINT).CopyTo(buf, o); o += 4;
                BitConverter.GetBytes((ushort)(8 + pathBytes)).CopyTo(buf, o);    o += 2;
                BitConverter.GetBytes((ushort)0).CopyTo(buf, o);                  o += 2;
                BitConverter.GetBytes((ushort)0).CopyTo(buf, o);                  o += 2;
                BitConverter.GetBytes((ushort)sub.Length).CopyTo(buf, o);         o += 2;
                BitConverter.GetBytes((ushort)(sub.Length + 2)).CopyTo(buf, o);   o += 2;
                BitConverter.GetBytes((ushort)print.Length).CopyTo(buf, o);       o += 2;
                sub.CopyTo(buf, o);   o += sub.Length + 2;
                print.CopyTo(buf, o);

                int returned;
                if (DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, buf, buf.Length,
                                    IntPtr.Zero, 0, out returned, IntPtr.Zero))
                    return true;

                throw new IOException("FSCTL_SET_REPARSE_POINT failed with "
                                      + Marshal.GetLastWin32Error());
            }
            catch
            {
                // Leave nothing half-made behind: an empty folder named @Mod
                // would look like an installed mod and break the next launch.
                if (madeDir) { try { Directory.Delete(link); } catch { } }
                return false;
            }
            finally
            {
                if (handle != IntPtr.Zero) CloseHandle(handle);
            }
        }

        private static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return false; }
        }

        /// <summary>The folder a junction points at, or null if it cannot be read.</summary>
        private static string TargetOf(string link)
        {
            IntPtr handle = CreateFile(link, 0, 7 /* share all */, IntPtr.Zero, OPEN_EXISTING,
                                       FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                                       IntPtr.Zero);
            if (handle == new IntPtr(-1)) return null;
            IntPtr outBuf = Marshal.AllocHGlobal(16 * 1024);
            try
            {
                int returned;
                if (!DeviceIoControl(handle, FSCTL_GET_REPARSE_POINT, null, 0,
                                     outBuf, 16 * 1024, out returned, IntPtr.Zero))
                    return null;
                if ((uint)Marshal.ReadInt32(outBuf, 0) != IO_REPARSE_TAG_MOUNT_POINT) return null;

                // Same layout as written in TryCreate: the substitute name's
                // offset and length follow the 8-byte header.
                int subOffset = Marshal.ReadInt16(outBuf, 8);
                int subLength = Marshal.ReadInt16(outBuf, 10);
                string sub = Marshal.PtrToStringUni(IntPtr.Add(outBuf, 16 + subOffset), subLength / 2);
                return sub.StartsWith(@"\??\") ? sub.Substring(4) : sub;
            }
            catch { return null; }
            finally
            {
                Marshal.FreeHGlobal(outBuf);
                CloseHandle(handle);
            }
        }
    }
}
