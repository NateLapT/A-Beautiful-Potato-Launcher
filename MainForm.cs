// ---------------------------------------------------------------------------
//  A Beautiful Potato Launcher
//
//  A replacement for DayZ's Experimental launcher, built around the two things
//  the official one cannot do.
//
//  1. SUBSCRIBE TO MODS
//     DayZ Experimental is Steam app 1024020; the workshop content lives under
//     DayZ, app 221100. A launcher running as Experimental can therefore only
//     offer "Load 'X' from library" and show "MANUAL SETUP MAY BE REQUIRED".
//     This one initialises the Steam API as 221100, so subscribing works, and
//     reads each server's required mods - with workshop ids - straight off the
//     server over A2S_RULES.
//
//  2. BROWSE THE WHOLE SERVER LIST
//     The master list comes from ISteamMatchmakingServers - the old UDP master
//     protocol is dead, every hostname now NXDOMAINs. Fetching it takes tens of
//     seconds, so it is fetched once per REFRESH and cached; searching and
//     filtering then run over that cache and are instant. REFRESH does send the
//     current filters to Steam, which is how a narrowed refresh can reach past
//     the 10,000-result cap that app 221100 hits.
//
//     Live player counts and pings are fetched per row, and only for the rows
//     actually on screen - pinging thousands of servers to show twenty would be
//     absurd. The arrow in the first column re-checks a single server.
//
//  THE LAUNCH ITSELF
//     Through DayZ_BE.exe, always. There is no "-BattlEye" parameter; start the
//     game any other way and the server kicks you with
//       Warning (0x000400F0) - BattlEye (Game restart required).
//     The build is chosen from the server's own AppID, so a stable server gets
//     the stable exe and an Experimental server gets the Experimental one.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ABeautifulPotatoLauncher
{
    internal static class Program
    {
        // Beside the exe when that is writable, otherwise LocalAppData. See
        // AppPaths: an exe in Program Files cannot write next to itself, and
        // that is what makes people think the launcher needs administrator.
        internal static readonly string LogDirectory = AppPaths.Writable("logs");
        internal static readonly string LogFile = Path.Combine(LogDirectory, "launcher.log");

        /// <summary>The release number, eg. "1.0.0".</summary>
        internal static string Version
        {
            get
            {
                string v = Informational;
                int plus = v.IndexOf('+');
                return plus > 0 ? v.Substring(0, plus) : v;
            }
        }

        /// <summary>
        /// When this executable was built, from the stamp the project file
        /// appends to the informational version. MinValue if it is missing.
        /// </summary>
        internal static DateTime BuiltUtc
        {
            get
            {
                string v = Informational;
                int plus = v.IndexOf('+');
                if (plus < 0) return DateTime.MinValue;

                DateTime t;
                return DateTime.TryParseExact(v.Substring(plus + 1), "yyyyMMdd.HHmm",
                           System.Globalization.CultureInfo.InvariantCulture,
                           System.Globalization.DateTimeStyles.AssumeUniversal
                           | System.Globalization.DateTimeStyles.AdjustToUniversal, out t)
                    ? t : DateTime.MinValue;
            }
        }

        /// <summary>
        /// An unpublished test build - see Beta in the project file. Shown in
        /// the version label only; Version stays the plain number.
        /// </summary>
        internal static bool IsBeta
        {
            get
            {
                try
                {
                    foreach (System.Reflection.AssemblyMetadataAttribute a in
                             System.Reflection.Assembly.GetExecutingAssembly()
                                   .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
                        if (a.Key == "Beta") return string.Equals(a.Value, "true", StringComparison.OrdinalIgnoreCase);
                }
                catch { }
                return false;
            }
        }

        /// <summary>
        /// The version the update check compares against: the release a beta
        /// follows (VersionBase - 0.9.9 for Beta 0.9.91), else Version. See
        /// BetaBuild in the project file.
        /// </summary>
        internal static string UpdateBaseVersion
        {
            get
            {
                if (!IsBeta) return Version;
                try
                {
                    foreach (System.Reflection.AssemblyMetadataAttribute a in
                             System.Reflection.Assembly.GetExecutingAssembly()
                                   .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
                        if (a.Key == "VersionBase" && !string.IsNullOrEmpty(a.Value)) return a.Value;
                }
                catch { }
                return Version;
            }
        }

        /// <summary>"v1.0.0" or "Beta v1.0.0" - the footer, which links the website where the build time was.</summary>
        internal static string FooterVersion { get { return (IsBeta ? "Beta v" : "v") + Version; } }

        /// <summary>"v1.0.0 · 2026-09-21 05:10", local time - for the log and the relay. "Beta v1.0.0 · ..." on a test build.</summary>
        internal static string VersionLabel
        {
            get
            {
                DateTime built = BuiltUtc;
                return (IsBeta ? "Beta v" : "v") + Version + (built == DateTime.MinValue
                    ? ""
                    : "  ·  " + built.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            }
        }

        private static string Informational
        {
            get
            {
                try
                {
                    var attr = (System.Reflection.AssemblyInformationalVersionAttribute)
                        Attribute.GetCustomAttribute(
                            System.Reflection.Assembly.GetExecutingAssembly(),
                            typeof(System.Reflection.AssemblyInformationalVersionAttribute));
                    if (attr != null && !string.IsNullOrEmpty(attr.InformationalVersion))
                        return attr.InformationalVersion;
                }
                catch { }
                return "0.0.0";
            }
        }

        [STAThread]
        private static void Main()
        {
            // The Steam link's helper: no window, no log, no install checks -
            // it only holds the Steam session for the launcher. See SteamLink.
            var startArgs = Environment.GetCommandLineArgs();
            if (SteamLink.IsHost(startArgs))
            {
                try { SteamLink.RunHost(startArgs); }
                catch (Exception ex)
                {
                    try { File.AppendAllText(Path.Combine(LogDirectory, "steam-link.log"),
                                             "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + Environment.NewLine); }
                    catch { }
                }
                return;
            }

            try { Directory.CreateDirectory(LogDirectory); }
            catch { }

            // Started by an update: tell the old copy this one is running
            // before anything else, then clear away what the update left.
            Updater.SignalStarted(Environment.GetCommandLineArgs());
            Updater.CleanUpAfterUpdate();

            // Which game this run is for. Everything per-game - the data
            // folder, the Steam app, the list - follows from it, so it is
            // settled before any of that is touched. See Games.
            try { Games.Load(ServerStore.BaseDir); }
            catch { }

            try
            {
                File.AppendAllText(LogFile,
                    "[" + DateTime.Now.ToString("HH:mm:ss") + "] Launcher started - " + VersionLabel
                    + "  (" + Games.Name + ")"
                    + Environment.NewLine
                    + "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + Elevation.Describe()
                    + Environment.NewLine);
            }
            catch { }

            // A CRASH SHOULD LEAVE EVIDENCE.
            //
            // An unhandled exception on a BACKGROUND thread terminates the
            // process outright - no dialog, no log line, the window simply
            // disappears. That is what a thread-safety bug in the mod sweep did,
            // and it was invisible: nothing in the log, nothing on screen.
            //
            // These handlers cannot make such a bug safe - the process is still
            // going down for a background failure - but they write down what
            // happened first, which is the difference between a fixable report
            // and "it just closed".
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                LogCrash("background thread", e.ExceptionObject as Exception);

            // ONE popup, however many times it fails. A fault in something
            // that runs per row - a list's event, a paint - throws once per row,
            // and a popup each was dozens of OKs to click (2026-12-01). Every
            // one is still logged; the popup shows while none is open, and the
            // same message not again for a minute.
            bool showing = false;
            string lastShown = null;
            DateTime lastAt = DateTime.MinValue;
            Application.ThreadException += (s, e) =>
            {
                LogCrash("UI thread", e.Exception);
                string msg = e.Exception.Message;
                if (showing || (msg == lastShown && DateTime.UtcNow - lastAt < TimeSpan.FromMinutes(1))) return;
                showing = true;
                try
                {
                    MessageBox.Show(
                        "Something went wrong:\r\n\r\n" + msg
                        + "\r\n\r\nThe details are in logs\\launcher.log.",
                        "A Beautiful Potato Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    showing = false;
                    lastShown = msg;
                    lastAt = DateTime.UtcNow;
                }
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Install / uninstall / hand over to the installed copy. See
            // Installer - the exe is its own installer.
            try
            {
                if (Installer.BeforeStart(Environment.GetCommandLineArgs().Skip(1).ToArray())) return;
            }
            catch (Exception ex) { LogCrash("installer", ex); }

            // Already open (and most likely forgotten, minimized): bring that
            // one to the front instead of opening a second. See SingleInstance.
            if (SingleInstance.AnotherIsOpen(Environment.GetCommandLineArgs())) return;

            // Streamer mode and capture hiding are in force from the first window.
            StreamerMode.Load();
            StreamerMode.Hook();

            // One window for the whole run. Choosing the other game swaps the
            // launcher inside it - see LauncherWindow.
            Trace("Main: before LauncherWindow");
            Application.Run(new LauncherWindow());

            // Every window is closed and every launcher has saved and stopped
            // (LauncherWindow -> MainForm.Shutdown). Only now let go of Steam -
            // see SteamWorkshop.Shutdown for the crash this ends.
            SteamWorkshop.Shutdown();
            LogLine("Launcher closed.");
        }

        private static readonly bool Tracing = Environment.GetEnvironmentVariable("ABPL_TRACE") == "1";
        private static readonly Stopwatch TraceClock = Stopwatch.StartNew();

        /// <summary>Start-up timing mark, only with ABPL_TRACE=1 set.</summary>
        internal static void Trace(string what)
        {
            if (Tracing) LogLine("TRACE " + TraceClock.ElapsedMilliseconds + " ms  " + what);
        }

        /// <summary>A line in the log file, for the moments no window is open to show it.</summary>
        internal static void LogLine(string msg)
        {
            try
            {
                File.AppendAllText(LogFile, "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + Secrets.Mask(msg) + Environment.NewLine);
            }
            catch { }
        }

        private static void LogCrash(string where, Exception ex)
        {
            try
            {
                File.AppendAllText(LogFile,
                    "[" + DateTime.Now.ToString("HH:mm:ss") + "] UNHANDLED on the " + where + ": "
                    + (ex == null ? "(no exception object)" : ex.ToString())
                    + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }

    /// <summary>
    /// The numbers are persisted, so a new tab is appended rather than slotted
    /// in where it appears on screen - Official sits FIRST in the bar but last
    /// here, and the two orders are deliberately independent.
    /// </summary>
    internal enum Tab { Community = 0, Recent = 1, Friends = 2, Lan = 3, Favourites = 4, Official = 5 }

    /// <summary>A server the fake-detection rules rejected, kept so Settings can show it.</summary>
    internal sealed class FlaggedServer
    {
        public string Name = "";
        public string Host = "";
        public int Port;
        public string Reason = "";
        public string Endpoint { get { return Host + ":" + Port; } }
    }

    /// <summary>One display row, from either the saved list or the master list.</summary>
    internal sealed class Row
    {
        public string Name = "";
        public string Map = "";
        public string Host = "";
        public int Port;

        /// <summary>
        /// The port to send queries to, as reported by Steam. Zero means it was
        /// never reported, in which case game port + 1 is the best guess - but
        /// many hosts do not follow that, which is why this is carried at all.
        /// </summary>
        public int QueryPort;
        public int EffectiveQueryPort { get { return A2S.Effective(Port, QueryPort); } }
        public int Players, MaxPlayers, Ping = -1;

        /// <summary>The server asks for a password before it will let you in.</summary>
        public bool Password;

        /// <summary>
        /// Players waiting to join. Read from this row's OWN tags rather than
        /// stored, so it stays right when a live query refreshes them.
        /// See BrowserServer.Queue for where DayZ hides it.
        /// </summary>
        public int Queue
        {
            get
            {
                if (string.IsNullOrEmpty(Tags)) return 0;
                foreach (var part in Tags.Split(','))
                {
                    string t = part.Trim();
                    if (t.Length <= 3) continue;
                    if (!t.StartsWith("lqs", StringComparison.OrdinalIgnoreCase)) continue;
                    int v;
                    if (int.TryParse(t.Substring(3), out v) && v >= 0) return BrowserServer.Believable(v, Players, MaxPlayers);
                }
                return 0;
            }
        }
        // ulong to match ServerInfo/A2S; BrowserServer's uint widens into it.
        public ulong AppId;
        public string Tags = "";

        /// <summary>
        /// The game version the server reported when asked, e.g. "1.30.164446";
        /// "" until it has been. Steam's list and the relay's do not carry it.
        /// </summary>
        public string Version = "";

        /// <summary>
        /// Saved by the player, and therefore pinned above everything else in
        /// the browsable lists. Stamped once when the rows are built rather
        /// than looked up inside the sort: a comparison runs O(n log n) times,
        /// and on a five thousand server list that is a hundred thousand
        /// needless hash lookups.
        /// </summary>
        public bool Favourite;

        /// <summary>The name holds the search exactly as typed - sorted first and highlighted. See BrowserFilters.NameIsExact.</summary>
        public bool Exact;

        /// <summary>
        /// Tri-state on purpose: a server in the master list has not been asked
        /// anything yet, which is not the same as being offline.
        /// </summary>
        public bool? Online;
        public bool Offline { get { return Online.HasValue && !Online.Value; } }

        /// <summary>
        /// Two-letter country code for the server's address, worked out from
        /// the registry table rather than asked of anyone. Cached per row
        /// because a list of twelve thousand asks for this on every repaint.
        /// </summary>
        private string _country;

        public string Country
        {
            get
            {
                if (_country != null) return _country;

                // One shared rule - name first, then address. See
                // IpRegion.CountryOf.
                _country = IpRegion.CountryOf(Name, Host);

                // "??" rather than a blank when the address is in no registry
                // allocation - a hostname, a private range, or a block nobody
                // has claimed. An empty cell reads like "nobody looked"; two
                // question marks say we looked and could not tell.
                if (_country.Length == 0) _country = "??";

                return _country;
            }
        }

        public WorldRegion Region { get { return IpRegion.RegionOf(Country); } }

        // (Country already applied the name-before-address rule, so this does
        // not need to repeat it.)

        /// <summary>
        /// Set when this row is a heading rather than a server - the notice
        /// that separates the configured servers from the ones still carrying
        /// their host's stock name. Headings are never queried, never selected
        /// and never counted.
        /// </summary>
        public string Heading;

        public bool IsHeading { get { return Heading != null; } }
        public string Error = "";

        public string StatusText
        {
            get { return !Online.HasValue ? "" : Online.Value ? "Online" : "Offline"; }
        }

        public string Endpoint { get { return Host + ":" + Port; } }
        public string GameLabel
        {
            get
            {
                // Project Zomboid's column is the server's game version.
                if (Games.IsZomboid) return Zomboid.VersionOf(Tags);
                if (AppId == A2S.ExperimentalAppId) return "Experimental";
                if (AppId == A2S.StableAppId) return "Stable";
                return "";
            }
        }
    }

    internal sealed class Segmented : Panel
    {
        private readonly Button[] _buttons;
        public event Action Changed;

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { SetSelected(value); }
        }

        private int _selectedIndex;

        public Segmented(IEnumerable<string> labels, Point location)
        {
            Location = location;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BorderStyle = BorderStyle.None;
            BackColor = Color.Transparent;

            var items = labels.ToArray();
            _buttons = new Button[items.Length];
            int x = 0;
            for (int i = 0; i < items.Length; i++)
            {
                var btn = new Button
                {
                    Text = items[i],
                    Tag = i,
                    FlatStyle = FlatStyle.Flat,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Margin = new Padding(0),
                    Padding = new Padding(8, 2, 8, 2),
                    Location = new Point(x, 0),
                    TabStop = false,
                    BackColor = Color.FromArgb(40, 40, 46),
                    ForeColor = Color.FromArgb(220, 220, 220),
                    Font = new Font("Segoe UI", 9F)
                };
                btn.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 88);
                btn.FlatAppearance.BorderSize = 1;
                btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(60, 60, 66);
                btn.FlatAppearance.CheckedBackColor = Color.FromArgb(80, 80, 92);
                btn.Click += (s, e) => SetSelected((int)((Button)s).Tag);
                Controls.Add(btn);
                _buttons[i] = btn;
                x += btn.Width + 3;
            }

            SetSelected(0);
        }

        public void AddTo(Control parent)
        {
            parent.Controls.Add(this);
        }

        private void SetSelected(int index)
        {
            if (_buttons.Length == 0) return;
            if (index < 0) index = 0;
            if (index >= _buttons.Length) index = _buttons.Length - 1;

            bool changed = _selectedIndex != index;
            _selectedIndex = index;
            for (int i = 0; i < _buttons.Length; i++)
            {
                bool active = i == index;
                _buttons[i].BackColor = active ? Color.FromArgb(90, 120, 160) : Color.FromArgb(40, 40, 46);
                _buttons[i].ForeColor = active ? Color.White : Color.FromArgb(220, 220, 220);
                _buttons[i].FlatAppearance.BorderColor = active ? Color.FromArgb(120, 150, 190) : Color.FromArgb(80, 80, 88);
            }

            if (changed) Changed?.Invoke();
        }
    }

    internal sealed class DarkMenu : ProfessionalColorTable
    {
        private static readonly Color Back = Color.FromArgb(38, 38, 42);
        private static readonly Color Hot = Color.FromArgb(62, 62, 70);
        private static readonly Color Line = Color.FromArgb(78, 78, 86);

        public override Color ToolStripDropDownBackground { get { return Back; } }
        public override Color MenuItemSelected { get { return Hot; } }
        public override Color MenuItemSelectedGradientBegin { get { return Hot; } }
        public override Color MenuItemSelectedGradientEnd { get { return Hot; } }
        public override Color MenuItemPressedGradientBegin { get { return Hot; } }
        public override Color MenuItemPressedGradientEnd { get { return Hot; } }
        public override Color MenuItemBorder { get { return Line; } }
        public override Color MenuBorder { get { return Line; } }
        public override Color ImageMarginGradientBegin { get { return Back; } }
        public override Color ImageMarginGradientMiddle { get { return Back; } }
        public override Color ImageMarginGradientEnd { get { return Back; } }
        public override Color SeparatorDark { get { return Line; } }
        public override Color SeparatorLight { get { return Back; } }
    }

    internal sealed class MainForm : Form
    {
        // Column indices. The first two are clickable glyphs - refresh and
        // favourite - and so is the last, the report flag. A ListView cannot
        // host real buttons, so the cells are hit-tested instead.
        private const int ColRefresh = 0, ColStar = 1, ColName = 2, ColGame = 3, ColBuild = 4,
                          ColStatus = 5, ColMap = 6, ColCountry = 7, ColPlayers = 8,
                          ColTime = 9, ColPing = 10, ColMods = 11, ColView = 12,
                          ColPassword = 13, ColAddress = 14, ColReport = 15;

        // Row colours, kept in one place so the list reads consistently:
        //   normal   - listed, and either answered or not yet asked
        //   offline  - did not answer its A2S query, so you cannot join it
        // Favourites are shown by the star, NOT by tinting the row, because
        // tinting made "favourite" and "offline" compete for the same signal.
        private static readonly Color RowNormal  = Color.Gainsboro;

        // Alternating row backgrounds - see RowBands, which every list shares.
        internal static readonly Color RowBandA = RowBands.A;
        internal static readonly Color RowBandB = RowBands.B;
        private static readonly Color RowOffline = Color.FromArgb(150, 96, 96);
        private static readonly Color StatusOn   = Color.FromArgb(120, 200, 120);
        private static readonly Color StatusOff  = Color.FromArgb(205, 105, 105);
        private const string ReportGlyph = "\u2691";   // a flag - report this server
        private const string RefreshGlyph = "\u21BB";
        private const string StarOn = "\u2605";     // filled - a favourite
        private const string StarOff = "\u2606";    // hollow - click to save

        // Mod panel columns; the last three are clickable actions.
        private const int MColName = 0, MColId = 1, MColStatus = 2,
                          MColRepair = 3, MColSub = 4, MColRemove = 5, MColInfo = 6;

        // The launcher's page, through the short Launcher.BeautifulPotato.com
        // forward (a Cloudflare redirect rule). The page has moved on the
        // website before, which broke every copy that linked it directly;
        // when it moves again, only the forward needs changing.
        private const string HomeUrl = "https://launcher.beautifulpotato.com";
        private const string DonateUrl = "https://ko-fi.com/nate_lapt";

        private const string GameExe = "DayZ_x64.exe";
        private const string BeExe   = "DayZ_BE.exe";
        private const string BeArgs  = "2 1 0";

        private static readonly string[] ExpFolders =
        {
            "DayZ Exp", "DayZ Exp129", "DayZExp", "DayZ Experimental"
        };
        private static readonly string[] StableFolders = { "DayZ" };

        private static readonly Color Ink    = Color.FromArgb(18, 18, 20);
        private static readonly Color Panel  = Color.FromArgb(28, 28, 30);
        private static readonly Color Panel2 = Color.FromArgb(38, 38, 42);
        private static readonly Color Accent = Color.FromArgb(178, 34, 34);
        private static readonly Color Dim    = Color.FromArgb(150, 150, 155);
        private static readonly Color Good   = Color.FromArgb(140, 200, 140);

        // Max player threshold; DayZ rarely exceeds 120 slots without severe degradation.
        /// <summary>
        /// Above this, a claimed slot count is not believable.
        ///
        /// MEASURED 2026-09-20 across 12,357 cached servers. The old value of
        /// 120 was hiding 6,304 of them - HALF THE LIST - and 5,604 of those
        /// were reporting exactly 127. That is not a claim, it is 0x7F, the
        /// largest signed byte, which is what the field reads when a server
        /// does not report a real figure. Spot-checking those names turns up
        /// ordinary community servers - "Lois Pizza", "FlatLine PVP",
        /// "ANDROMEDA : Fresh Wipe - PvP" - not a farm.
        /// </summary>
        private const int MaxRealisticSlots = 127;

        /// <summary>
        /// Slot counts that are byte limits rather than real numbers: 127 is
        /// 0x7F and 255 is 0xFF.
        ///
        /// A server reporting one of these has told us nothing about its
        /// capacity - but "nothing" is itself worth something here, because
        /// fake servers overwhelmingly report 127 while real ones state a real
        /// figure. So this is a SIGNAL, weighed together with how crowded the
        /// address is, never a verdict on its own. See SentinelOnAFarm.
        /// </summary>
        private static bool SlotsUnreported(int slots)
        {
            return slots == 127 || slots == 255;
        }

        /// <summary>
        /// A sentinel slot count on an address that is running a crowd.
        ///
        /// WHY BOTH, AND NOT EITHER
        ///   MEASURED 2026-09-20 over 12,357 cached servers. Of the 5,604
        ///   reporting exactly 127, **94% sit on an address hosting 50 or more
        ///   servers**, against 17% of everything else. The worst offenders are
        ///   unanimous: 31.77.188.20 runs 860 servers and all 860 report 127;
        ///   31.77.188.21 runs 844 and so do all of those.
        ///
        ///   But only 75 of the 5,604 are alone on their address, and those
        ///   read as ordinary servers - "Lois Pizza", "FlatLine PVP",
        ///   "Project Civilization | Frontier". Hiding every 127 threw those
        ///   away; hiding none of them let 5,373 farm entries back in. Neither
        ///   signal decides alone, so both are required.
        ///
        /// THE THRESHOLD
        ///   A legitimate host really does run many servers on one address -
        ///   this player's own host runs 18, every one of them stating a true
        ///   capacity between 10 and 120 and never a sentinel. 20 clears that
        ///   with room to spare while still catching 5,613 farm entries.
        /// </summary>
        /// <summary>
        /// The slot count is evidence this server is not real - either an
        /// outright impossible figure, or a sentinel backed up by a crowded
        /// address.
        /// </summary>
        private bool ImpossibleCapacity(BrowserServer s)
        {
            if (s == null) return false;

            // 255 IS ALWAYS A FAKE. No corroboration, no exceptions.
            //
            // 0xFF is what a fabricated entry puts in the byte. Of the 272
            // servers reporting it, 242 also claim zero players - a server that
            // is simultaneously enormous and deserted. No real DayZ server runs
            // 255 slots; the engine cannot usefully host them.
            if (s.MaxPlayers == 255) return true;

            // Checked by a person and approved - see SlotsApproved.
            if (SlotsApproved(s)) return false;

            if (SlotsUnreported(s.MaxPlayers)) return SentinelIsFake(s);

            return s.MaxPlayers > MaxRealisticSlots;
        }

        /// <summary>
        /// Whether a 127-slot server is one of the fakes.
        ///
        /// 127 alone is not proof - a handful of real servers report it - so
        /// each test below needs a second thing to be true as well. Together
        /// they caught every address in a reported imposter network while
        /// leaving that network's REAL servers untouched.
        /// </summary>
        private bool SentinelIsFake(BrowserServer s)
        {
            // 1. CLAIMS TO BE EXACTLY FULL AT THE SENTINEL.
            //
            //    "127/127" is a fabricated entry advertising itself as busy: it
            //    copied the capacity into the player count. Real servers do sit
            //    exactly full - but at a real capacity, 55/55 or 90/90 - and
            //    those are untouched because the capacity is not a sentinel.
            if (s.Players == s.MaxPlayers) return true;

            int onThisAddress;
            if (!_serversPerIp.TryGetValue(s.Host ?? "", out onThisAddress)) return false;

            // 2. EVERY SERVER ON THE ADDRESS REPORTS A SENTINEL.
            //
            //    This is the one that catches the small farms. A genuine host
            //    running eighteen servers states eighteen real capacities; an
            //    address whose entire population reports 127 is not a host, it
            //    is a generator - and it works whether it made two entries or
            //    eight hundred.
            if (onThisAddress >= 2 && _sentinelOnlyIps.Contains(s.Host)) return true;

            // 3. A CROWD, whatever the individual entries say.
            return onThisAddress >= SentinelFarmSize;
        }

        /// <summary>
        /// Addresses hosting two or more servers of which every single one
        /// reports a sentinel capacity. Rebuilt with the farm scan.
        /// </summary>
        private readonly HashSet<string> _sentinelOnlyIps =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>How many distinct addresses each exact server name appears on.</summary>
        private readonly Dictionary<string, int> _addressesPerName =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A name on this many addresses is being impersonated by someone.</summary>
        private const int ImpersonationAddresses = 3;

        /// <summary>
        /// Addresses where the other rules already condemned most of what is
        /// running there. Filled at the END of the farm scan, so it is one pass
        /// behind and can never feed itself.
        /// </summary>
        private readonly HashSet<string> _mostlyFakeIps =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private const int MostlyFakeMinServers = 5;
        private const int MostlyFakePercent = 60;

        /// <summary>
        /// A copy of somebody else's server name, rather than the original.
        ///
        /// WHY A TIEBREAKER IS NEEDED
        ///   When "KarmaKrew Chernarus #1 EU" turns up on thirty addresses, one
        ///   of them IS that server. Hiding all thirty would hide the very
        ///   server the player was looking for - so a duplicated name only
        ///   condemns a copy that ALSO looks fabricated.
        ///
        /// WHAT THE REAL ONE LOOKS LIKE
        ///   Measured across the nine genuine addresses of one impersonated
        ///   network: every one states a true capacity (55, 70, 90, 115 - never
        ///   a sentinel) and hosts one or two servers. Every surviving imposter
        ///   either reported 127, or sat on an address running ten or more.
        ///   Those two tests separated 40 imposters from 11 real servers
        ///   without a single mistake in either direction.
        /// </summary>
        private bool ImpersonatedCopy(BrowserServer s)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.Name)) return false;

            int addresses;
            if (!_addressesPerName.TryGetValue(s.Name.Trim(), out addresses)) return false;
            if (addresses < ImpersonationAddresses) return false;

            // Fabricated entries do not know the real capacity.
            if (SlotsUnreported(s.MaxPlayers)) return true;

            // The genuine server is not one of a crowd. A real group runs a
            // couple of machines per address; a generator runs dozens.
            int onThisAddress;
            if (_serversPerIp.TryGetValue(s.Host ?? "", out onThisAddress)
                && onThisAddress >= ImpersonationCrowd) return true;

            return false;
        }

        /// <summary>
        /// Servers on one address before a duplicated name counts against it.
        /// Ten, because the genuine addresses measured ran one or two and the
        /// imposters ran eleven or more.
        /// </summary>
        private const int ImpersonationCrowd = 10;

        /// <summary>Servers on one address before a sentinel slot count condemns it.</summary>
        private const int SentinelFarmSize = 20;

        /// <summary>How many servers each address is running, rebuilt with the farm scan.</summary>
        private readonly Dictionary<string, int> _serversPerIp =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // ---- state ----
        private Tab _tab = Tab.Community;
        private readonly FavouriteList _favourites;
        private readonly HashSet<string> _allowed;
        private List<BrowserServer> _browser = new List<BrowserServer>();
        private readonly BrowserFilters _filters = new BrowserFilters();

        private readonly Dictionary<string, List<BrowserServer>> _caches =
            new Dictionary<string, List<BrowserServer>>();
        private readonly Dictionary<string, DateTime> _cacheTimes =
            new Dictionary<string, DateTime>();

        private string CacheKey
        {
            get
            {
                return _tab + "/" + EffectiveBrowseMode;
            }
        }

        private readonly Dictionary<string, long> _lastSeen = new Dictionary<string, long>();

        private List<BrowserServer> _cache
        {
            get { return SavedList(_tab); }
        }

        private readonly System.Windows.Forms.Timer _visTimer = new System.Windows.Forms.Timer();

        /// <summary>Re-asks the servers on screen for ping and players - see OnLiveTick.</summary>
        private readonly System.Windows.Forms.Timer _liveTimer = new System.Windows.Forms.Timer();
        private int _lastTopIndex = -1;
        private int _lastRawCount = -1;
        private int _stableTicks;
        private int _lastShownCount;
        private string _lastSteamFilterKey = "";

        private List<Row> _rows = new List<Row>();
        private string _selectedEndpoint;
        private readonly Dictionary<string, int> _rowIndex =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _farmIps =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _farmSubnets =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _hiddenFakes;

        /// <summary>Zomboid servers left on the game's default name, hidden this render.</summary>
        private int _hiddenDefaultNames;

        // Favorites has a sort of its own: a column chosen for the big lists
        // must not undo the order the player dragged their servers into.
        private int _listSortColumn = -1, _favSortColumn = -1;
        private bool _listSortAscending = true, _favSortAscending = true;

        private int _sortColumn
        {
            get { return _tab == Tab.Favourites ? _favSortColumn : _listSortColumn; }
            set { if (_tab == Tab.Favourites) _favSortColumn = value; else _listSortColumn = value; }
        }

        private bool _sortAscending
        {
            get { return _tab == Tab.Favourites ? _favSortAscending : _listSortAscending; }
            set { if (_tab == Tab.Favourites) _favSortAscending = value; else _listSortAscending = value; }
        }

        internal readonly List<FlaggedServer> Flagged = new List<FlaggedServer>();

        private readonly HashSet<string> _asked = new HashSet<string>();

        /// <summary>When each server was last sent a query (under _pingLock) - see AskedWithin.</summary>
        private readonly Dictionary<string, DateTime> _askedAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly object _modLock = new object();
        /// <summary>
        /// Which server the mod panel is currently displaying, and when that
        /// data was gathered.
        ///
        /// These exist to stop the panel rebuilding itself over and over. The
        /// server list re-renders constantly - every ping that comes back
        /// updates a row - and each render re-applies the selection, which
        /// raises SelectedIndexChanged, which used to rebuild the mod list from
        /// scratch. The rules were cached so nothing was re-queried, but the
        /// ListView was still cleared and refilled each time, which is exactly
        /// what the flicker was.
        /// </summary>
        /// <summary>
        /// True while SetRows is swapping the list contents.
        ///
        /// Rebuilding a virtual ListView means clearing the selection and
        /// re-applying it, which raises SelectedIndexChanged TWICE - once with
        /// nothing selected. Acting on that first event tore the mod panel down
        /// (and forgot which server it was showing), and the second rebuilt it,
        /// so the panel visibly cleared and refilled every time a ping came
        /// back. The selection did not actually change; only the list object
        /// underneath it did.
        /// </summary>
        private bool _rebuildingList;

        /// <summary>
        /// While a fetch is running the list APPENDS rather than re-sorts.
        ///
        /// Sorting on every batch is what made the list impossible to read
        /// while it filled: a row the player was reaching for kept moving as
        /// servers arrived and the order was recomputed underneath them. New
        /// arrivals now go on the end, so everything already on screen keeps
        /// its position, and the player re-sorts when they are ready with
        /// RESORT LIST or a column header.
        /// </summary>
        private bool _appendWhileLoading;

        private string _modsShownFor;
        private DateTime _modsShownAt;

        private readonly Dictionary<string, ServerRules> _modCache =
            new Dictionary<string, ServerRules>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _modLoading =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>When each server last failed to answer a mod query. See ShowMods.</summary>
        private readonly Dictionary<string, DateTime> _modFailedAt =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan ModRetryAfter = TimeSpan.FromSeconds(30);
        private readonly Dictionary<string, ServerInfo> _live =
            new Dictionary<string, ServerInfo>(StringComparer.OrdinalIgnoreCase);

        private const int PingWorkers = 16;
        private readonly object _pingLock = new object();
        private readonly List<Row> _pingWanted = new List<Row>();

        /// <summary>
        /// Rows the player asked to re-check (Refresh). Asked before anything
        /// else, and kept apart from _pingWanted, which every scroll and redraw
        /// replaces - a refresh request put there was often wiped before a
        /// worker reached it, so the server was only re-asked a while later.
        /// </summary>
        private readonly List<Row> _pingFirst = new List<Row>();
        private List<Row> _pingAll = new List<Row>();
        private int _sweep;
        private int _checked;
        private readonly HashSet<string> _pingBusy =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Thread[] _pingPool;
        private volatile bool _closing = false;

        private readonly System.Windows.Forms.Timer _pollTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _typeTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _modRecheck = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _saveTimer = new System.Windows.Forms.Timer();

        /// <summary>Sorts the list once the sweep stops turning up dead servers.</summary>
        private readonly System.Windows.Forms.Timer _idleSort = new System.Windows.Forms.Timer();

        /// <summary>Refreshes the view while mod lists are being collected.</summary>
        private readonly System.Windows.Forms.Timer _modSweepTimer = new System.Windows.Forms.Timer();

        /// <summary>Holds the mod sweep back until the window has settled.</summary>
        private readonly System.Windows.Forms.Timer _modIndexStart = new System.Windows.Forms.Timer();

        /// <summary>True while servers are still waiting to be queried.</summary>
        private bool PingsOutstanding
        {
            get { lock (_pingLock) return _pingBusy.Count > 0 || _sweep < _pingAll.Count; }
        }
        private string _browseMode = ServerStore.LoadBrowseMode();

        private uint[] AppsForQuery
        {
            get
            {
                if (Games.IsZomboid) return new[] { Zomboid.AppId };

                string mode = EffectiveBrowseMode;
                if (mode == "all")
                    return new[] { (uint)A2S.StableAppId, (uint)A2S.ExperimentalAppId };
                return new[] { mode == "exp"
                             ? (uint)A2S.ExperimentalAppId : (uint)A2S.StableAppId };
            }
        }

        private static bool TabForcesAllBuilds(Tab t)
        {
            return t == Tab.Recent || t == Tab.Friends || t == Tab.Lan;
        }

        private static bool TabPicksBuild(Tab t)
        {
            return t == Tab.Community || t == Tab.Official;
        }

        private string EffectiveBrowseMode
        {
            // Project Zomboid has one build to browse; its dropdown picks a
            // VERSION instead, which filters locally - see VersionFilter.
            get { return Games.IsZomboid || TabForcesAllBuilds(_tab) ? "all" : _browseMode; }
        }
        private bool _steamReady;

        // ---- controls ----
        private FastListView _list;
        private ListView _mods;

        /// <summary>Narrows the mod panel to the mods being looked for.</summary>
        private ChipInput _modFind;
        private RichTextBox _desc;
        private Label _descHeader;
        private TextBox _name, _log, _search;
        private Label _status, _modsHeader, _searchHint, _searchClear;

        // Streamer mode: the mod list stays covered until SHOW is clicked, and
        // a server's player count and ping until their cell is clicked. All
        // are hidden again whenever streamer mode is switched on.
        private Panel _modsCover;
        private Button _modsShowHide;
        private bool _modsRevealed;
        private readonly HashSet<string> _playersShown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pingShown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private Button _connect, _refresh, _filterToggle, _favBtn;

        /// <summary>
        /// BUILD INDEX and REFRESH NETWORK share a place on the rail: the index
        /// is the internet list's, the network scan the LAN tab's, so each tab
        /// shows the one that means something there. See HighlightTab.
        /// </summary>
        private Button _buildIndex, _scanNetwork;
        private Panel _filterPanel;
        private readonly Dictionary<Tab, Button> _tabs = new Dictionary<Tab, Button>();
        private ComboBox _cbBuild;

        /// <summary>The in-game clock range, in six hour steps.</summary>
        private RangeSlider _timeRange;

        /// <summary>Holds the game mode toggles, on the search row.</summary>
        private Panel _modesBar;

        /// <summary>Keeps the filter dropdowns stocked while the panel is open.</summary>
        private readonly System.Windows.Forms.Timer _choicesTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _prebuildTimer = new System.Windows.Forms.Timer();
        private Queue<Control> _prebuildQueue;

        /// <summary>The player-count range, with a grip at each end.</summary>
        private RangeSlider _playerRange;
        private TextBox _fName, _fAddr, _fPing;

        /// <summary>
        /// Map filter. A ComboBox rather than a text box so the player can see
        /// what maps actually exist - there are dozens and nobody remembers how
        /// "deerisle" is spelt - while still being able to type to narrow it.
        /// </summary>
        private ComboBox _fMap;

        /// <summary>Country codes to include, or exclude with a leading minus.</summary>
        private ComboBox _fCountry;

        /// <summary>Mod picker. _fMod is its typing box, kept for the dropdown fill.</summary>
        private ChipInput _modFilter;
        private ComboBox _fMod;
        private CheckBox _chkNoPass, _chkHideFull, _chkHideEmpty, _chkHideFakes;
        private Segmented _segThird, _segMods;

        private Row SelectedRow
        {
            get
            {
                if (_list.SelectedIndices.Count == 0) return null;
                int idx = _list.SelectedIndices[0];
                if (idx < 0 || idx >= _rows.Count) return null;

                // Clicking the notice selects nothing. It is a label that
                // happens to live in the list, not a server, and letting it
                // through would have the mod panel query an empty address.
                return _rows[idx].IsHeading ? null : _rows[idx];
            }
        }

        // ------------------------------------------------------- updates --

        private static readonly Color UpdateGold = Color.FromArgb(240, 200, 80);
        private Label _versionLabel;
        private Button _updateButton;
        private List<ReleaseInfo> _updates = new List<ReleaseInfo>();
        private readonly System.Windows.Forms.Timer _updateTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _modsChangedDelay = new System.Windows.Forms.Timer { Interval = 1000 };

        /// <summary>From a watcher thread: restart the one-second wait before the mod panel redraws.</summary>
        private void OnModIndexChanged()
        {
            if (_closing || IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)(() => { _modsChangedDelay.Stop(); _modsChangedDelay.Start(); })); }
            catch (InvalidOperationException) { }
        }

        /// <summary>
        /// Asks GitHub for newer releases. When there is one, the footer's
        /// version turns yellow and [UPDATE] appears beside it - nothing pops
        /// up by itself. See Updater.
        /// </summary>
        private async void CheckForUpdates()
        {
            List<ReleaseInfo> found;
            try { found = await Updater.CheckAsync(); }
            catch { return; }
            if (IsDisposed || found.Count == 0) return;

            _updates = found;
            _versionLabel.ForeColor = UpdateGold;
            _versionLabel.Text = Program.FooterVersion + "  →  v" + found[0].Version;
            _versionLabel.Width = TextRenderer.MeasureText(_versionLabel.Text, _versionLabel.Font).Width + 16;
            _updateButton.Visible = true;
            Log("Update available: v" + found[0].Version + " (you have v" + Program.Version + ").");
        }

        public MainForm()
        {
            // Elevation belongs in the title bar: it changes who owns every
            // file the launcher and the game write from here on, and it is not
            // otherwise visible at a glance.
            // LauncherWindow shows this as the window's title.
            // RefreshInstalledBuilds adds the installed DayZ build after the name.
            Text = "A Beautiful Potato Launcher  -  " + Games.Name
                 + (Elevation.Self ? "   (elevated User: Administrator)" : "");

            // A starting size to lay the panels out against; the window docks
            // this to fill it straight after. The window's own size, place and
            // minimum belong to LauncherWindow.
            ClientSize = new Size(1180, 800);
            BackColor = Ink;
            ForeColor = Color.Gainsboro;
            Font = new Font("Segoe UI", 9f);
            Active = this;

            _favourites = ServerStore.LoadFavourites();
            _allowed = ServerStore.LoadAllowed();
            int savedTab = ServerStore.LoadTab();
            _tab = Enum.IsDefined(typeof(Tab), savedTab) ? (Tab)savedTab : Tab.Community;
            if (Games.IsZomboid && _tab == Tab.Official) _tab = Tab.Community;

            // The PZ mod scan reads the workshop folders of every library.
            Zomboid.SteamPathForScan = FindSteam();

            Program.Trace("MainForm: settings read");
            BuildUi();
            Program.Trace("MainForm: BuildUi done");
            HandleCreated += (s, e) => Program.Trace("MainForm: handle created");
            // The installed DayZ build: in the title, and behind the Build
            // column's mismatch color. Read again whenever the window is
            // activated - see RefreshInstalledBuilds.
            RefreshInstalledBuilds();
            HandleCreated += (s, e) =>
            {
                RefreshInstalledBuilds();
                var top = TopLevelControl as Form;
                if (top != null && !ReferenceEquals(top, this))
                    top.Activated += (s2, e2) =>
                    {
                        if (_closing) return;
                        RefreshInstalledBuilds();
                        // Back in the launcher: the servers on screen not asked
                        // in the last few seconds are asked now (nothing was
                        // sent while it was away - see PingLoop).
                        AskVisibleNotRecent();
                    };
            };
            // Server answers that arrived before there was a window to show
            // them in - see PostLiveDrain.
            HandleCreated += (s, e) => { if (!_liveResults.IsEmpty) PostLiveDrain(); };
            Load += (s, e) => Program.Trace("MainForm: Load");

            // Once the window is up, never before: a slow or absent network
            // must not hold up the launcher opening. Then every 30 minutes, so
            // a launcher left open all day hears of a release the same hour.
            Load += (s, e) => CheckForUpdates();     // hosted forms get Load, not Shown
            // Opening the Steam session takes about a second on the UI thread,
            // and in Load that second came before the window could draw. A timer
            // only fires once the window has painted, so the window shows first.
            Load += (s, e) =>
            {
                var later = new System.Windows.Forms.Timer { Interval = 250 };
                later.Tick += (s2, e2) => { later.Stop(); later.Dispose(); EnsureSteamSession(); };
                later.Start();
            };
            Load += (s, e) => ShowSavedPlayersOnline();
            Load += (s, e) => FetchSteamPlayers();
            _steamPlayersTimer.Interval = (int)SteamPlayersEvery.TotalMilliseconds;
            _steamPlayersTimer.Tick += (s, e) => FetchSteamPlayers();
            _steamPlayersTimer.Start();
            _updateTimer.Interval = (int)TimeSpan.FromMinutes(30).TotalMilliseconds;
            _updateTimer.Tick += (s, e) => CheckForUpdates();
            _updateTimer.Start();

            // A mod folder appearing or changing (a new test build, say) redraws
            // the mod panel by itself - a second after the last change, since a
            // build makes several. See ModIndex's watching.
            _modsChangedDelay.Tick += (s, e) => { _modsChangedDelay.Stop(); RepopulateModsFromCache(); };
            ModIndex.Changed += OnModIndexChanged;

            // Every clickable thing gets the hand cursor; see UiCursors.
            ListViewTweaks.Smooth(_list);
            _filters.KnownMods = KnownModsFor;
            _filters.RelayHasMods = srv => { var m = _relayModMatches; return m != null && m.Contains(srv.Endpoint); };
            _filters.RelayClaimsModes = srv => { var m = _relayModeMatches; return m != null && m.Contains(srv.Endpoint); };
            _filters.KnownDescription = KnownDescriptionFor;
            RestoreFilterUi();          // the filters last used - see SaveFilterUi
            PaintFilterToggle();
            UiCursors.ApplyTo(this);

            _pollTimer.Interval = InternetPollMs;
            _pollTimer.Tick += OnPoll;

            _visTimer.Interval = 500;
            _visTimer.Tick += OnVisTick;

            _liveTimer.Interval = LiveEveryMs;
            _liveTimer.Tick += OnLiveTick;
            _liveTimer.Start();

            _hoverTimer.Tick += OnHoverTick;
            _hoverTimer.Start();

            _typeTimer.Interval = 220;
            _typeTimer.Tick += (s, e) => { _typeTimer.Stop(); SaveSearches(); ApplyFilters(); };

            _autoSearchTimer.Interval = AutoSearchAfterMs;
            _autoSearchTimer.Tick += (s, e) => { _autoSearchTimer.Stop(); RunSteamSearch(false); };

            // Selecting a row asks the SERVER for its mod list, which is a
            // network round trip. While a player is typing the selection moves
            // with every redraw, so firing that immediately meant a query per
            // keystroke and an input box that lagged behind the keyboard. The
            // mod panel now waits until typing has stopped.
            _modsDelay.Interval = ModsAfterTypingMs;
            _modsDelay.Tick += (s, e) => { _modsDelay.Stop(); _typing = false; ShowMods(); };

            _modRecheck.Interval = 2500;
            // After Repair / Sub / Remove the STATUS of each mod has changed on
            // disk, but the server's list has not - so the rows are rebuilt from
            // what was already fetched rather than querying the server again.
            _modRecheck.Tick += (s, e) => { _modRecheck.Stop(); RepopulateModsFromCache(); };

            // Whether a server is up is only learnt when its reply arrives -
            // long after the list was sorted. Without this, a server found dead
            // sat wherever it happened to be and never sank. The delay lets a
            // burst of replies settle so the list is not reshuffled per packet.
            // The index is written back to disk while a long build runs, not
            // only when it finishes. A build takes minutes and closing the
            // launcher half way through used to throw away everything found
            // since the last completed sweep.
            _saveTimer.Interval = 30000;
            _saveTimer.Tick += (s, e) => { SaveIndex(); SaveServerMods(); };
            _saveTimer.Start();

            // Restarted by each dead server found, so it fires only once they
            // stop coming - the quiet moment to let the list settle.
            _idleSort.Interval = 4000;
            _idleSort.Tick += (s, e) =>
            {
                _idleSort.Stop();
                if (PingsOutstanding || _dragging != null) { _idleSort.Start(); return; }
                ResortNow(true);
            };

            // While mod lists are being read the set of matching servers grows,
            // so re-render on a slow tick and let the player watch it fill.
            // Gives the list, the first render and the visible-row pings a
            // clear run before any of this starts.
            _modIndexStart.Interval = 6000;
            _modIndexStart.Tick += (s, e) =>
            {
                _modIndexStart.Stop();
                BeginBackgroundModIndex();

                // Reads local mods' PBO headers now, so the first drop-down
                // under a mod's name opens at once. See ModCopies.
                if (!Games.IsZomboid) ModCopies.WarmUp(FindSteam());
            };
            _modIndexStart.Start();

            // Polls for downloads started from the mod panel. Two seconds is
            // frequent enough to feel immediate and rare enough to cost
            // nothing; it stops as soon as everything has landed.
            _downloadWatch.Interval = 2000;
            _downloadWatch.Tick += (s, e) =>
            {
                _downloadWatchTicks++;

                string steam = FindSteam();
                if (steam == null) { _downloadWatch.Stop(); _awaitingDownload.Clear(); return; }

                var landed = new List<ulong>();
                foreach (ulong id in _awaitingDownload)
                {
                    try
                    {
                        // Not while Steam still has it downloading or queued:
                        // the old copy on disk can look current before the new
                        // one has arrived.
                        if (SteamWorkshop.IsInstalled(steam, id)
                            && !SteamWorkshop.IsBusy(id)
                            && !SteamWorkshop.NeedsUpdate(steam, id)) landed.Add(id);
                    }
                    catch { }
                }

                foreach (ulong id in landed) _awaitingDownload.Remove(id);

                if (landed.Count > 0)
                {
                    Log("  " + landed.Count + " mod(s) finished downloading.");
                    LinkWorkshopMods(steam, landed);
                    RefreshInstalledState();
                }

                // Give up after ten minutes rather than polling forever: a
                // download that has not finished by then has stalled, and the
                // player can press REFRESH.
                if (_awaitingDownload.Count == 0 || _downloadWatchTicks > 300)
                {
                    _downloadWatch.Stop();
                    _awaitingDownload.Clear();
                }
            };

            // The choices go stale as servers arrive, so they are topped up on
            // a slow tick - open or closed, so opening the panel finds them
            // ready. Doing it here rather than on DropDown is the whole point:
            // the work never coincides with the list being opened.
            _choicesTimer.Interval = 4000;
            _choicesTimer.Tick += (s, e) => RefreshFilterChoices();
            _choicesTimer.Start();

            // The filter panel is built in the background shortly after
            // start, so the first click on FILTERS only has to show it.
            // See PrebuildFilterPanelStep.
            _prebuildTimer.Interval = 3000;
            _prebuildTimer.Tick += (s, e) => PrebuildFilterPanelStep();
            _prebuildTimer.Start();

            _modSweepTimer.Interval = 3000;
            _modSweepTimer.Tick += (s, e) =>
            {
                SaveServerMods();

                // RE-RENDER ONLY WHEN THE ANSWER CHANGED.
                //
                // A render costs about 165 ms of RecomputeFarms plus the row
                // building, on the UI thread. Doing that every three seconds
                // whether or not a single new server matched is what made the
                // whole window feel sticky. Counting the matches first is cheap
                // by comparison, and most ticks now do nothing at all.
                if (_filters.RequiredMods.Count > 0)
                {
                    // Re-render only when a newly-read server actually matched.
                    //
                    // Counting the matches to find out cost 94 ms a tick, which
                    // is the same problem in a different place. The worker that
                    // reads a mod list already has that one list in its hands,
                    // so it tests it there - one server, not seventeen thousand
                    // - and sets this. Most ticks now do nothing.
                    bool changed;
                    lock (_modListLock)
                    {
                        changed = _newModMatches;
                        _newModMatches = false;
                    }

                    if (changed)
                    {
                        if (IsSteamTab(_tab)) RenderFromCache(); else RefreshMine();
                    }
                    else UpdateStatus(null);
                }

                if (!PingsOutstanding) _modSweepTimer.Stop();
            };

            RefreshCurrent();
            Program.Trace("MainForm: RefreshCurrent done");
        }

        // ------------------------------------------------------------- ui --
        private void BuildUi()
        {
            var rail = new Panel { Dock = DockStyle.Left, Width = 210, BackColor = Panel };
            Controls.Add(rail);
            BuildRail(rail);

            var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = Panel };
            Controls.Add(bottomBar);

            // Players on every listed server, at the far left before the status,
            // in light grey bold. Hidden until there is a figure; see ShowPlayersOnline.
            _playersChip = new Panel { Dock = DockStyle.Left, Width = 160, Visible = false, BackColor = Panel,
                                       Padding = new Padding(8, 0, 0, 0) };
            _playersLabel = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Panel,
                ForeColor = Color.FromArgb(200, 200, 206),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            _playersChip.Controls.Add(_playersLabel);
            bottomBar.Controls.Add(_playersChip);

            // The version, just left of Settings: [status][version][Settings]
            // [Donate]. Right-docked controls are placed in reverse order of
            // adding, so the one added FIRST sits innermost - which is why this
            // goes in before Settings rather than after it.
            // Build time included, because a test build and the one before it
            // carry the same version number and a bug report needs to say
            // which one it came from.
            // Incognito: shown while the launcher is hidden from screen capture,
            // so the player knows OBS isn't seeing it. Added before the version
            // so it sits just left of it (see the note below).
            _incognito = new Label
            {
                Text = "\U0001F576",                // dark sunglasses
                Dock = DockStyle.Right,
                AutoSize = false,
                Width = 30,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Panel,
                ForeColor = Color.FromArgb(225, 175, 90),
                Font = new Font("Segoe UI Emoji", 11f),
                Visible = StreamerMode.HideFromCapture
            };
            new ToolTip().SetToolTip(_incognito,
                "Hidden from screen capture: OBS, Discord and screenshots don't see the launcher.\r\n"
                + "Turn it off in Settings, Streamer mode.");
            bottomBar.Controls.Add(_incognito);

            var version = new Label
            {
                // The build time is in the tooltip; its place went to the website link.
                Text = Program.FooterVersion,
                Dock = DockStyle.Right,
                AutoSize = false,
                Width = Program.IsBeta ? 92 : 60,
                TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(0, 0, 8, 0),
                BackColor = Panel,
                // Amber on an unpublished build, so it is plain at a glance.
                ForeColor = Program.IsBeta ? Color.FromArgb(225, 175, 90) : Color.FromArgb(150, 150, 158),
                Font = new Font("Segoe UI", 8f)
            };
            new ToolTip().SetToolTip(version,
                "A Beautiful Potato Launcher " + Program.Version
                + (Program.IsBeta ? " (beta - not yet published)" : "")
                + (Program.BuiltUtc == DateTime.MinValue ? ""
                   : "\r\nBuilt " + Program.BuiltUtc.ToString("yyyy-MM-dd HH:mm") + " UTC")
                + "\r\nChanges are listed in CHANGELOG.md.");
            version.Width = TextRenderer.MeasureText(version.Text, version.Font).Width + 16;
            bottomBar.Controls.Add(version);
            _versionLabel = version;

            // The website, a button like Feedback and Settings, just right of
            // the version (added after it - see the UPDATE button below).
            var site = new Button
            {
                Text = "Website",
                Dock = DockStyle.Right,
                Width = 80,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(52, 52, 58),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                TabStop = false
            };
            site.FlatAppearance.BorderColor = Color.FromArgb(78, 78, 86);
            site.Click += (s, e) => OpenLink(HomeUrl);
            new ToolTip().SetToolTip(site, "The launcher's page on BeautifulPotato.com");
            bottomBar.Controls.Add(site);

            // Hidden until a newer release is found - see CheckForUpdates.
            // Added straight after the version and the website link, so it sits just right of them.
            _updateButton = new Button
            {
                Text = "UPDATE",
                Dock = DockStyle.Right,
                Width = 74,
                Visible = false,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(70, 60, 20),
                ForeColor = UpdateGold,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                TabStop = false
            };
            _updateButton.FlatAppearance.BorderColor = UpdateGold;
            _updateButton.Click += (s, e) => UpdateDialog.Show(Host, _updates);
            bottomBar.Controls.Add(_updateButton);

            // Left of Settings: added before it, for the reason given above.
            var feedback = new Button
            {
                Text = "Feedback",
                Dock = DockStyle.Right,
                Width = 88,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(52, 52, 58),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            feedback.FlatAppearance.BorderColor = Color.FromArgb(78, 78, 86);
            feedback.Click += (s, e) => OpenFeedback();
            new ToolTip().SetToolTip(feedback, "Report a problem or suggest something");
            bottomBar.Controls.Add(feedback);

            var settings = new Button
            {
                Text = "Settings",
                Dock = DockStyle.Right,
                Width = 88,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(52, 52, 58),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            settings.FlatAppearance.BorderColor = Color.FromArgb(78, 78, 86);
            settings.Click += OnSettings;
            bottomBar.Controls.Add(settings);



            var donate = new Button
            {
                Text = "♥ Donate",
                Dock = DockStyle.Right,
                Width = 110,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(86, 48, 62),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            donate.FlatAppearance.BorderColor = Color.FromArgb(120, 70, 88);
            donate.Click += (s, e) => OpenLink(DonateUrl);
            new ToolTip().SetToolTip(donate, DonateUrl);
            bottomBar.Controls.Add(donate);

            _status = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 0, 0),
                BackColor = Panel,
                ForeColor = Good,
                Text = "Starting up..."
            };
            bottomBar.Controls.Add(_status);
            bottomBar.Controls.SetChildIndex(_status, 0);

            // Streamer mode: whatever the status says, addresses and searched-for
            // text never reach the screen. Done here, once, rather than at each
            // of the many places that set it.
            bool scrubbing = false;
            _status.TextChanged += (s, e) =>
            {
                if (scrubbing || !StreamerMode.On) return;
                string clean = StreamerMode.Scrub(_status.Text);
                if (clean == _status.Text) return;
                scrubbing = true;
                try { _status.Text = clean; }
                finally { scrubbing = false; }
            };

            var main = new Panel { Dock = DockStyle.Fill, BackColor = Ink, Padding = new Padding(12) };
            Controls.Add(main);
            main.BringToFront();

            // 34 for the tabs, then a search row tall enough for two rows of
            // game mode buttons beside the search box.
            // 54 for the tabs and the game modes beside them, then the search
            // row underneath.
            var top = new Panel { Dock = DockStyle.Top, Height = 90, BackColor = Ink };
            main.Controls.Add(top);

            var searchRow = new Panel { Dock = DockStyle.Fill, BackColor = Ink };
            top.Controls.Add(searchRow);

            var tabBar = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Ink };
            top.Controls.Add(tabBar);

            top.Controls.SetChildIndex(searchRow, 0);
            top.Controls.SetChildIndex(tabBar, 1);

            var topRight = new Panel { Dock = DockStyle.Right, Width = 0, BackColor = Ink };
            searchRow.Controls.Add(topRight);

            var searchArea = new Panel { Dock = DockStyle.Fill, BackColor = Ink };
            searchRow.Controls.Add(searchArea);
            searchRow.Controls.SetChildIndex(searchArea, 0);
            searchRow.Controls.SetChildIndex(topRight, 1);

            int x = 0;
            // OFFICIAL means Bohemia's own servers; Project Zomboid has none.
            var tabOrder = Games.IsZomboid
                ? new[] { Tab.Community, Tab.Recent, Tab.Friends, Tab.Lan, Tab.Favourites }
                : new[] { Tab.Official, Tab.Community, Tab.Recent, Tab.Friends, Tab.Lan, Tab.Favourites };
            foreach (var t in tabOrder)
            {
                var b = new Button
                {
                    Text = TabName(t),
                    Bounds = new Rectangle(x, 0, 96, 30),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Panel2,
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    Tag = t
                };
                b.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 76);
                b.Click += OnTabClick;
                tabBar.Controls.Add(b);
                _tabs[t] = b;
                x += 99;
            }

            // The game modes sit level with the tabs, to their right. They are
            // used constantly and belong with the other things that change what
            // the list shows, not buried under the search box.
            _modesBar = new Panel { BackColor = Ink, Bounds = new Rectangle(x + 16, 1, 600, 50) };
            tabBar.Controls.Add(_modesBar);
            BuildGameModeButtons(_modesBar, 0, 0);

            tabBar.Resize += (s2, e2) =>
            {
                int room = Math.Max(0, tabBar.ClientSize.Width - _modesBar.Left - 8);
                _modesBar.Width = room;
            };

            _search = new TextBox
            {
                Bounds = new Rectangle(10, 4, 200, 23),
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                BorderStyle = BorderStyle.FixedSingle
            };
            _search.KeyDown += OnSearchKey;
            _search.PasswordChar = StreamerMode.On ? '*' : '\0';

            // The launcher opens with the search each tab was left with. Filled
            // in before TextChanged is hooked up, so it doesn't start a search of
            // its own: the first RefreshCurrent reads it like any other filter.
            foreach (var kv in ServerStore.LoadSearches())
                if (Enum.IsDefined(typeof(Tab), kv.Key)) _searchByTab[(Tab)kv.Key] = kv.Value;
            string lastSearch;
            if (_searchByTab.TryGetValue(_tab, out lastSearch)) _search.Text = lastSearch;
            searchArea.Controls.Add(_search);

            _searchClear = new Label
            {
                Text = "✕",
                Bounds = new Rectangle(0, 6, 18, 19),
                ForeColor = Color.FromArgb(150, 150, 158),
                BackColor = Panel2,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                Tag = "clickable",
                Visible = _search.Text.Length > 0
            };
            _searchClear.Click += (s, e) =>
            {
                // Everything in the box, filter terms too: the box shows what is
                // filtered, so emptying it clears those filters as well.
                _search.Text = "";
                _search.Focus();
                ApplyFilters();
            };
            _searchClear.MouseEnter += (s, e) => _searchClear.ForeColor = Color.White;
            _searchClear.MouseLeave += (s, e) => _searchClear.ForeColor = Color.FromArgb(150, 150, 158);
            searchArea.Controls.Add(_searchClear);
            _searchClear.BringToFront();

            _searchHint = new Label
            {
                Text = "  Search servers  (Ctrl+F)",
                Bounds = new Rectangle(11, 5, 198, 21),
                ForeColor = Color.FromArgb(105, 105, 112),
                BackColor = Panel2,
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = _search.Text.Length == 0
            };
            _searchHint.Click += (s, e) => _search.Focus();
            _search.GotFocus += (s, e) => _searchHint.Visible = false;
            _search.LostFocus += (s, e) => _searchHint.Visible = _search.Text.Length == 0;
            _search.TextChanged += (s, e) =>
            {
                bool empty = _search.Text.Length == 0;
                _searchHint.Visible = empty;
                _searchClear.Visible = !empty;

                // map:krasna and friends set the filters panel - see SearchQuery.
                ApplySearchTermsToPanel();
                UpdateMapHint();

                _typeTimer.Stop();
                _typeTimer.Start();
            };
            searchArea.Controls.Add(_searchHint);
            _searchHint.BringToFront();

            // Quotes and filter terms are easy to miss without being told -
            // see SearchTerms and SearchQuery.
            var searchTip = new ToolTip { AutoPopDelay = 30000 };
            const string searchHelp = "Words match anywhere in a server's name, in any order."
                + "\r\nPut a name in \"quotes\" to match it as a whole word:"
                + "\r\n\"dayone\" finds DayOne servers, not DayOneZ."
                + "\r\n\r\nFilters can be typed here too, and the filters you set show up here:"
                + "\r\n  map:krasna   map:\"chernarusplus\" (in quotes: the whole map name)"
                + "\r\n  country:US   country:-RU (hides one)   region:EU,NA"
                + "\r\n  mod:CF   mod:\"Community Online Tools\"   mode:PVE"
                + "\r\n  ping:100   players:20-60   players:20+   ip:1.2.3.4";
            searchTip.SetToolTip(_search, searchHelp);
            searchTip.SetToolTip(_searchHint, searchHelp);

            // "krasna" is also a map: one click makes it map:krasna. Inside the
            // box at its right end, beside the X - see UpdateMapHint.
            _mapHint = new Label
            {
                AutoSize = false,
                ForeColor = Color.FromArgb(255, 200, 90),
                BackColor = Panel2,
                TextAlign = ContentAlignment.MiddleRight,
                Cursor = Cursors.Hand,
                Tag = "clickable",
                Visible = false,
                UseMnemonic = false
            };
            _mapHint.Click += (s, e) => TakeMapHint();
            _mapHintTip = new ToolTip();
            searchArea.Controls.Add(_mapHint);
            _mapHint.BringToFront();

            _filterToggle = MakeBtn("FILTERS", new Rectangle(4, 4, 92, 25), Panel2);
            _filterToggle.Click += (s, e) => SetFiltersOpen(!_filterPanel.Visible);
            searchArea.Controls.Add(_filterToggle);

            var apply = MakeBtn("SEARCH", new Rectangle(102, 4, 92, 25), Color.FromArgb(60, 95, 60));
            apply.Click += (s, e) => RunSteamSearch(true);
            searchArea.Controls.Add(apply);
            _searchButton = apply;
            _searchClock.Interval = 400;
            _searchClock.Tick += (s, e) => TickSearchClock();

            // The disclaimer, to the right of SEARCH. Small and dim - it has to
            // be present, not loud. On a narrow window it ends in "..." and the
            // full text is in the tooltip.
            var disclaimer = new Label
            {
                Text = Disclaimer,
                AutoSize = false,
                AutoEllipsis = true,
                ForeColor = Color.FromArgb(125, 125, 133),
                BackColor = Ink,
                Font = new Font("Segoe UI", 7.25f),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            new ToolTip { AutoPopDelay = 20000 }.SetToolTip(disclaimer, Disclaimer);
            searchArea.Controls.Add(disclaimer);



            EventHandler layoutSearch = (s, e) =>
            {
                const int MaxSearchWidth = 470;
                const int ButtonGroupWidth = 200;
                const int Gap = 10;
                int textWidth = Math.Min(Math.Max(240, searchArea.ClientSize.Width - ButtonGroupWidth - Gap - 20), MaxSearchWidth);
                int startX = 10;
                int buttonX = startX + textWidth + Gap;

                _search.Bounds = new Rectangle(startX, 4, textWidth, 23);
                _searchHint.Bounds = new Rectangle(startX + 1, 5, textWidth - 2, 21);
                _searchClear.Bounds = new Rectangle(startX + textWidth - 22, 6, 18, 19);
                _filterToggle.Bounds = new Rectangle(buttonX, 4, 92, 25);
                apply.Bounds = new Rectangle(buttonX + 92 + 8, 4, 92, 25);

                int noteX = apply.Right + 14;
                disclaimer.Bounds = new Rectangle(noteX, 1,
                    Math.Max(0, searchArea.ClientSize.Width - noteX - 8), 31);


                _searchClear.BringToFront();
                _searchHint.BringToFront();
                _filterToggle.BringToFront();
                apply.BringToFront();
                UpdateMapHint();            // placed against the box's right end
            };
            searchArea.Resize += layoutSearch;
            searchArea.HandleCreated += layoutSearch;

            _filterPanel = BuildFilterPanel();
            main.Controls.Add(_filterPanel);

            _list = new FastListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                VirtualMode = true,
                BackColor = Panel,
                ForeColor = Color.Gainsboro,
                BorderStyle = BorderStyle.FixedSingle
            };
            _list.RetrieveVirtualItem += OnRetrieveItem;
            _list.ColumnClick += OnColumnClick;
            _list.SelectedIndexChanged += (s, e) =>
            {
                // Selection churn from rebuilding the list is not the player
                // choosing a different server; SetRows settles it afterwards.
                if (_rebuildingList) return;

                var r = SelectedRow;
                _selectedEndpoint = r != null ? r.Endpoint : null;

                // Filtering rebuilds the list, which moves the selection, which
                // lands here - so while the player is typing this fires on every
                // keystroke, and each call queries a server over the network.
                // That is what made the search box lag behind the keyboard. Hold
                // the mod panel until typing has stopped.
                if (_typing) { _modsDelay.Stop(); _modsDelay.Start(); return; }

                // The player picked this server: ask it what it runs NOW and
                // re-read the local mod folders before the list is drawn. A
                // list kept from an earlier click went stale the moment a
                // (LAN test) server restarted with other builds, and the
                // installed / missing marks with it.
                ShowMods(true);
            };
            _list.Columns.Add("", 26, HorizontalAlignment.Center);
            _list.Columns.Add("", 26, HorizontalAlignment.Center);
            _list.Columns.Add("Name", 244);
            _list.Columns.Add(Games.IsZomboid ? "Version" : "Game", 84);
            // The DayZ build the server runs, known once it has been asked (like
            // Ping). Zomboid's Game column already is its version.
            _list.Columns.Add(Games.IsZomboid ? "" : "Build", Games.IsZomboid ? 0 : 84);
            _list.Columns.Add("Status", 62);
            _list.Columns.Add("Map", 106);
            _list.Columns.Add("Country", 58, HorizontalAlignment.Center);
            _list.Columns.Add("Players", 70, HorizontalAlignment.Center);
            // DayZ publishes its in-game clock; Project Zomboid does not.
            _list.Columns.Add(Games.IsZomboid ? "" : "Time", Games.IsZomboid ? 0 : 54, HorizontalAlignment.Center);
            _list.Columns.Add("Ping", 56, HorizontalAlignment.Center);
            _list.Columns.Add("Mods", 48, HorizontalAlignment.Center);
            // 1PP / 3PP / V3PP - DayZ only; see ViewModes.
            _list.Columns.Add(Games.IsZomboid ? "" : "View", Games.IsZomboid ? 0 : 52, HorizontalAlignment.Center);
            _list.Columns.Add("Password", 66, HorizontalAlignment.Center);
            _list.Columns.Add("Address", 132);
            _list.Columns.Add("", 24, HorizontalAlignment.Center);
            _list.DoubleClick += OnConnect;
            _list.MouseClick += OnListClick;
            _list.MouseDown += OnListMouseDown;
            _list.MouseMove += OnListMouseMove;
            _list.ItemDrag += OnFavouriteDrag;
            _list.MouseUp += (s, e) => { if (_dragging != null) EndFavouriteDrag(e.Button == MouseButtons.Left); };
            _list.KeyDown += (s, e) =>
            {
                if (_dragging == null || e.KeyCode != Keys.Escape) return;
                e.Handled = e.SuppressKeyPress = true;
                EndFavouriteDrag(false);
            };
            _dragScroll.Interval = 80;
            _dragScroll.Tick += (s, e) => ScrollWhileDragging();
            _list.MouseLeave += (s, e) => { _flagTipShown = null; _flagTip.Hide(_list); };
            _list.ContextMenuStrip = BuildServerMenu();

            var outerSplit = MakeSplit(Orientation.Horizontal, 300, "list");
            var innerSplit = MakeSplit(Orientation.Horizontal, 190, "details");
            main.Controls.Add(outerSplit);

            outerSplit.Panel1.Controls.Add(_list);
            outerSplit.Panel2.Controls.Add(innerSplit);

            var detailArea = new Panel { Dock = DockStyle.Fill, BackColor = Ink };
            innerSplit.Panel1.Controls.Add(detailArea);

            _modsHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                UseMnemonic = false,
                Text = "Content required by server",
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                BackColor = Panel2,
                ForeColor = Color.White
            };
            detailArea.Controls.Add(_modsHeader);

            var detailSplit = MakeSplit(Orientation.Vertical, 600, "mods");
            detailArea.Controls.Add(detailSplit);

            // Streamer mode: a server's mod list tells a viewer which server
            // this is, so the list is covered until the streamer clicks SHOW on
            // the header. The cover lies over the list rather than hiding it,
            // so the list stays loaded and is there the moment it is shown.
            _modsShowHide = new Button
            {
                Dock = DockStyle.Right,
                Width = 64,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(60, 60, 66),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                TabStop = false
            };
            _modsShowHide.FlatAppearance.BorderColor = Color.FromArgb(78, 78, 86);
            _modsShowHide.Click += (s, e) => { _modsRevealed = !_modsRevealed; UpdateModsCover(); };
            new ToolTip().SetToolTip(_modsShowHide, "Streamer mode: show or hide this server's mods and description.");
            _modsHeader.Controls.Add(_modsShowHide);

            detailArea.Controls.SetChildIndex(detailSplit, 0);
            detailArea.Controls.SetChildIndex(_modsHeader, 1);

            var descBox = new Panel { Dock = DockStyle.Fill, BackColor = Ink };
            detailSplit.Panel2.Controls.Add(descBox);

            _descHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                UseMnemonic = false,
                Text = "  Description",
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Panel2,
                ForeColor = Color.White
            };
            descBox.Controls.Add(_descHeader);

            _desc = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                DetectUrls = true,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                BackColor = Panel,
                ForeColor = Color.Gainsboro,
                BorderStyle = BorderStyle.FixedSingle
            };
            _desc.LinkClicked += (s, e) => OpenLink(e.LinkText);
            descBox.Controls.Add(_desc);
            descBox.Controls.SetChildIndex(_desc, 0);
            descBox.Controls.SetChildIndex(_descHeader, 1);

            _mods = new FastListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                ShowItemToolTips = true,          // a doubled add-on says where else it is
                BackColor = Panel,
                ForeColor = Color.Gainsboro,
                BorderStyle = BorderStyle.FixedSingle
            };
            _mods.Columns.Add("Mod", 180);
            _mods.Columns.Add("Workshop ID", 90);
            // Wider for Zomboid, whose states say what happens next.
            _mods.Columns.Add("Status", Games.IsZomboid ? 230 : 120);
            _mods.Columns.Add("", 58, HorizontalAlignment.Center);
            _mods.Columns.Add("", 42, HorizontalAlignment.Center);
            _mods.Columns.Add("", 60, HorizontalAlignment.Center);
            _mods.Columns.Add("", 44, HorizontalAlignment.Center);
            _mods.MouseClick += OnModClick;
            _mods.ContextMenuStrip = BuildModMenu();
            ListViewTweaks.Smooth(_mods);

            // Info, Repair, Sub and Remove are all cells that do something when
            // clicked, so the pointer says so. A local mod's Steam actions are
            // drawn blank and HandOverColumns leaves those alone.
            // The name is clickable too (it drops down the copies on this PC) -
            // DayZ only; see OnModClick.
            if (Games.IsZomboid)
                UiCursors.HandOverColumns(_mods, null, MColInfo, MColRepair, MColSub, MColRemove);
            else
                UiCursors.HandOverColumns(_mods, null, MColName, MColInfo, MColRepair, MColSub, MColRemove);
            detailSplit.Panel1.Controls.Add(_mods);        // Fill, so it docks innermost

            // Search within THIS server's mod list. A busy server asks for
            // eighty mods and the question is usually "has it got X", which is
            // tedious to answer by scrolling. Several terms at once, because
            // "has it got X and Y" is the next question.
            var modSearchBar = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Ink };
            detailSplit.Panel1.Controls.Add(modSearchBar);

            // The streamer-mode cover (see _modsShowHide): it fills the same
            // space as the mod list, on top of it. Index 0 docks last, after
            // the search bar has taken its strip.
            // A click anywhere on it shows the mods, as SHOW does.
            _modsCover = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Panel,
                BorderStyle = BorderStyle.FixedSingle,
                Cursor = Cursors.Hand
            };
            var coverText = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Mods hidden (streamer mode).\r\nClick to show them.",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Dim,
                Cursor = Cursors.Hand
            };
            EventHandler reveal = (s, e) => { _modsRevealed = true; UpdateModsCover(); };
            _modsCover.Click += reveal;
            coverText.Click += reveal;
            _modsCover.Controls.Add(coverText);
            detailSplit.Panel1.Controls.Add(_modsCover);
            detailSplit.Panel1.Controls.SetChildIndex(_modsCover, 0);
            detailSplit.Panel1.Controls.SetChildIndex(_mods, 1);
            detailSplit.Panel1.Controls.SetChildIndex(modSearchBar, 2);
            UpdateModsCover();

            modSearchBar.Controls.Add(new Label
            {
                Text = "Find mod",
                Bounds = new Rectangle(4, 5, 62, 18),
                ForeColor = Dim,
                TextAlign = ContentAlignment.MiddleRight
            });

            // Anchored across the bar so the chips have the full width of the
            // Mods panel to lay themselves out in, however it is resized.
            // Two rows of chips: mod names run long, and three of them fill a
            // line on their own.
            _modFind = new ChipInput(400, 2)
            {
                Location = new Point(70, 1),
                BackColor = Ink,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _modFind.EntriesChanged += (s2, e2) => RepopulateModsFromCache();
            modSearchBar.Controls.Add(_modFind);

            modSearchBar.Resize += (s2, e2) =>
                _modFind.Width = Math.Max(240, modSearchBar.ClientSize.Width - 78);

            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(_modFind.Box,
                "Shows only the mods matching what you add here. Click the X on "
                + "a row to drop it, or clear them all to see the whole list.");

            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Ink,
                ForeColor = Good,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 8.5f)
            };
            innerSplit.Panel2.Controls.Add(_log);

            // SECRETS STAY HIDDEN unless asked for - see Secrets. The box below
            // the log shows them for as long as it is ticked; it starts unticked
            // every time the launcher opens.
            var logBar = new Panel { Dock = DockStyle.Bottom, Height = 22, BackColor = Ink };
            _showSecrets = new CheckBox
            {
                Text = "Show secrets",
                Dock = DockStyle.Left,
                Width = 120,
                ForeColor = Dim,
                FlatStyle = FlatStyle.Flat,
                Padding = new Padding(6, 0, 0, 0)
            };
            new ToolTip().SetToolTip(_showSecrets, "Show server passwords in the log. The log file never keeps them.");
            _showSecrets.CheckedChanged += (s, e) => RedrawLog();
            logBar.Controls.Add(_showSecrets);
            innerSplit.Panel2.Controls.Add(logBar);
            innerSplit.Panel2.Controls.SetChildIndex(_log, 0);      // the log fills what the bar leaves

            main.Controls.SetChildIndex(outerSplit, 0);
            main.Controls.SetChildIndex(_filterPanel, 1);
            main.Controls.SetChildIndex(top, 2);

            HighlightTab();
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.F) { _search.Focus(); _search.SelectAll(); e.Handled = true; }

                // F5 is REFRESH, as everywhere else - and exactly the button, so
                // it does nothing the button would not (e.g. while disabled).
                if (e.KeyCode == Keys.F5 && !e.Control && !e.Alt && !e.Shift)
                {
                    if (_refresh != null && _refresh.Enabled && _refresh.Visible) _refresh.PerformClick();
                    e.Handled = true;
                }

                // Ctrl+Shift+S switches streamer mode - see ToggleStreamerMode.
                if (e.Control && e.Shift && !e.Alt && e.KeyCode == StreamerKey)
                {
                    e.Handled = e.SuppressKeyPress = true;
                    ToggleStreamerMode();
                }
            };
        }

        internal const Keys StreamerKey = Keys.S;
        internal const string StreamerKeyText = "Ctrl+Shift+S";

        /// <summary>
        /// The streamer mode shortcut. Switching it ON is immediate. Switching
        /// it OFF asks first, defaulting to No: one stray key combination
        /// would otherwise put every server name and address on stream.
        /// </summary>
        private void ToggleStreamerMode()
        {
            if (StreamerMode.On)
            {
                var answer = MessageBox.Show(Host,
                    "Turn streamer mode off?\r\n\r\nServer names, addresses, your searches and the log "
                    + "will show in full again - on stream too, if the launcher is being captured.",
                    "Streamer mode", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) return;
            }
            StreamerMode.Save(!StreamerMode.On, StreamerMode.HideFromCapture);
            ApplyStreamerMode();
            Log(StreamerMode.On ? "Streamer mode on (" + StreamerKeyText + ")." : "Streamer mode off.");
        }

        /// <summary>
        /// The launcher is unofficial, and says so wherever the DayZ name or
        /// logo appears: beside the search bar, and on the DayZ logo itself.
        /// One copy of the wording so the two can never drift apart.
        /// </summary>
        internal static string Disclaimer
        {
            get { return Games.IsZomboid ? ZomboidDisclaimer : DayZDisclaimer; }
        }

        private const string DayZDisclaimer =
            "A Beautiful Potato Launcher is an unofficial third-party launcher made by "
            + "community members for the DayZ community.\r\n"
            + "It is not endorsed by, affiliated with, or sponsored by Bohemia Interactive a.s. "
            + "All trademarks are the property of their respective owners.";

        private const string ZomboidDisclaimer =
            "A Beautiful Potato Launcher is an unofficial third-party launcher made by "
            + "community members for the Project Zomboid community.\r\n"
            + "It is not endorsed by, affiliated with, or sponsored by The Indie Stone. "
            + "All trademarks are the property of their respective owners.";

        private void BuildRail(Panel rail)
        {
            // WHICH GAME. At the very top, because it changes everything below
            // it. Choosing the other one restarts the launcher - see Games.
            var gamePick = new ComboBox
            {
                Bounds = new Rectangle(20, 10, 170, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            gamePick.Items.AddRange(new object[] { Games.NameOf(Game.DayZ), Games.NameOf(Game.Zomboid) });
            gamePick.SelectedIndex = (int)Games.Current;
            gamePick.SelectedIndexChanged += (s, e) => SwitchGame((Game)gamePick.SelectedIndex);
            rail.Controls.Add(gamePick);
            new ToolTip().SetToolTip(gamePick,
                "Which game's servers to browse. Steam switches to that game too.");

            // The game's logo, with the disclaimer on it. Zomboid's is its own
            // black wordmark recoloured light so it reads on the dark rail.
            var gameMark = new PictureBox
            {
                Image = LoadImage(Games.IsZomboid ? "zomboid_logo.png" : "dayz_logo.png"),
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(18, 40, 174, 68),
                BackColor = Color.Transparent,
                AccessibleName = Games.Name,
                AccessibleDescription = Disclaimer      // what a screen reader announces
            };
            rail.Controls.Add(gameMark);

            // Hover text. AutoPopDelay raised because the default five seconds
            // is not long enough to read two sentences.
            new ToolTip { AutoPopDelay = 20000, InitialDelay = 300 }.SetToolTip(gameMark, Disclaimer);

            var potato = new PictureBox
            {
                Image = LoadImage("logo_potato.png"),
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(26, 114, 58, 58),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            var wordmark = new PictureBox
            {
                Image = LoadImage("logo_title.png"),
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(90, 120, 104, 48),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };

            var tip = new ToolTip();
            foreach (var logo in new[] { potato, wordmark })
            {
                tip.SetToolTip(logo, HomeUrl);
                logo.Click += (s, e) => OpenLink(HomeUrl);
                rail.Controls.Add(logo);
            }

            int ry = 184;
            rail.Controls.Add(new Label { Text = Games.IsZomboid ? "Version" : "Browse",
                                          Bounds = new Rectangle(20, ry, 170, 18), ForeColor = Dim });
            ry += 20;
            _cbBuild = new ComboBox
            {
                Bounds = new Rectangle(20, ry, 170, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            // Owner-drawn so each build can carry the colour it has in the
            // Game column of the server list - green for stable, orange for
            // Experimental. A ComboBox has no per-item colour otherwise.
            _cbBuild.DrawMode = DrawMode.OwnerDrawFixed;
            _cbBuild.ItemHeight = 17;
            _cbBuild.DrawItem += DrawBuildItem;

            if (Games.IsZomboid)
            {
                // The same box, picking a game VERSION rather than a build.
                // Filled from the servers actually in the list - see
                // FillVersionChoices - and applied locally, instantly.
                FillVersionChoices();
                _cbBuild.SelectedIndexChanged += (s, e) =>
                {
                    if (_syncingBuild) return;
                    int i = _cbBuild.SelectedIndex;
                    _browseMode = i > 0 && i < _versionValues.Count ? "v:" + _versionValues[i] : "all";
                    ServerStore.SaveBrowseMode(_browseMode);
                    ApplyFilters();
                };
                new ToolTip { AutoPopDelay = 15000 }.SetToolTip(_cbBuild,
                    "Show servers on one game version. A server on a different version "
                    + "from yours will not let you in - yours is shown in green.");
            }
            else
            {
            _cbBuild.Items.AddRange(new object[] { "All servers", "Experimental servers", "Stable servers" });
            _cbBuild.SelectedIndex = IndexForMode(_browseMode);
            }
            _cbBuild.SelectedIndexChanged += (s, e) =>
            {
                if (_syncingBuild || Games.IsZomboid) return;

                _browseMode = ModeForIndex(_cbBuild.SelectedIndex);
                ServerStore.SaveBrowseMode(_browseMode);
                if (TabPicksBuild(_tab)) RefreshCurrent();
            };
            rail.Controls.Add(_cbBuild);
            ry += 34;

            // DayZ takes the player's name on the command line. Project Zomboid
            // asks for an account name per server, in its own connect window,
            // so there is nothing to fill in here.
            _name = new TextBox
            {
                Bounds = new Rectangle(20, ry + 20, 170, 24),
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                BorderStyle = BorderStyle.FixedSingle,
                Text = ServerStore.LoadName()
            };
            if (!Games.IsZomboid)
            {
                rail.Controls.Add(new Label { Text = "In-game name", Bounds = new Rectangle(20, ry, 170, 18), ForeColor = Dim });
                rail.Controls.Add(_name);
                ry += 54;
            }

            _refresh = MakeBtn("REFRESH", new Rectangle(20, ry, 170, 30), Panel2);
            _refresh.Click += (s, e) =>
            {
                FetchFlags(true);
                var picked = SelectedRow;
                // With a name in the search box, REFRESH is a search too: the
                // player is looking for that server, so Steam is asked for it
                // when the list download doesn't have it. See FinishSearch.
                string typed = SearchFree.Trim();      // the name, not map: and the like
                if (typed.Length > 0 && IsSteamTab(_tab)) RunSteamSearch(true);
                else RefreshCurrent(true);
                // The list download never re-asked the selected server, so its
                // mods stayed as first read until a background ping came by.
                RefreshOneRow(SelectedRow ?? picked, true);
            };
            new ToolTip().SetToolTip(_refresh, "Refresh the server list (F5)");
            rail.Controls.Add(_refresh);
            ry += 34;

            var resort = MakeBtn("RESORT LIST", new Rectangle(20, ry, 170, 26), Panel2);
            resort.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            resort.Click += (s, e) => ResortNow();
            rail.Controls.Add(resort);
            ry += 30;

            // Steam will not hand over more than 10,000 servers in one request,
            // so the full list has to be collected map by map. That takes a few
            // minutes, which is why it is a button and not something that
            // happens behind every refresh.
            var buildIndex = MakeBtn("BUILD INDEX", new Rectangle(20, ry, 170, 26), Panel2);
            buildIndex.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            buildIndex.Click += (s, e) => BuildIndexNow();
            rail.Controls.Add(buildIndex);
            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(buildIndex,
                (Games.IsZomboid
                    ? "Asks Steam for the list one starting letter at a time, which reaches past "
                    : "Asks Steam for every map the launcher knows about, which reaches past ")
                + "its 10,000-server limit. Takes a few minutes; the list fills as it goes.");
            _buildIndex = buildIndex;

            _scanNetwork = MakeBtn("REFRESH NETWORK", new Rectangle(20, ry, 170, 26), Panel2);
            _scanNetwork.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            _scanNetwork.Click += (s, e) => RefreshNetwork();
            _scanNetwork.Visible = false;
            rail.Controls.Add(_scanNetwork);
            new ToolTip { AutoPopDelay = 20000 }.SetToolTip(_scanNetwork,
                "Looks for servers on every PC on your home network, not just the ones Steam's "
                + "LAN search hears from. Asks each address on the query ports "
                + (Games.IsZomboid ? Zomboid.DefaultPort.ToString() : LocalServers.CommonPortsText)
                + ". Takes a few seconds.");
            ry += 30;

            _favBtn = MakeBtn("ADD TO FAVORITES", new Rectangle(20, ry, 170, 26), Panel2);
            _favBtn.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            _favBtn.Click += OnToggleFavourite;
            rail.Controls.Add(_favBtn);
            ry += 30;

            // The mod library window is built around DayZ's mod folders.
            if (!Games.IsZomboid)
            {
                var modMgr = MakeBtn("MOD MANAGER", new Rectangle(20, ry, 170, 26), Panel2);
                modMgr.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
                modMgr.Click += OnModManager;
                rail.Controls.Add(modMgr);
                ry += 30;
            }

            var stats = MakeBtn("STATS", new Rectangle(20, ry, 170, 26), Panel2);
            stats.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            stats.Click += (s, e) => ShowStats();
            rail.Controls.Add(stats);
            new ToolTip().SetToolTip(stats, "Players, queues and servers across " + Games.Name + " right now");

            // DIRECT CONNECT sits just above CONNECT: both join a server.
            var direct = MakeBtn("DIRECT CONNECT", new Rectangle(20, 0, 170, 28),
                                 Color.FromArgb(58, 78, 104));
            direct.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            direct.Click += OnDirectConnect;
            rail.Controls.Add(direct);

            _connect = MakeBtn("CONNECT", new Rectangle(20, 0, 170, 54), Accent);
            _connect.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            _connect.Click += OnConnect;
            rail.Controls.Add(_connect);
            Action placeBottom = () =>
            {
                _connect.Top = rail.ClientSize.Height - 72;
                direct.Top = _connect.Top - direct.Height - 6;
            };
            rail.Resize += (s, e) => placeBottom();
            placeBottom();
        }

        /// <summary>
        /// The STATS window: what the last server list says about players,
        /// queues and servers, Steam's count of everyone with the game open,
        /// and what the service left out of the list. See StatsDialog.
        /// </summary>
        private void ShowStats()
        {
            StatsDialog.Show(this, _stats, _steamPlayers, _steamPlayersParts, _steamPlayersAt,
                             IsSteamTab(_tab) ? _hiddenFakes : -1, TabName(_tab), ShowServerInList);
        }

        /// <summary>A server to select once it is in the list - see ShowServerInList and SetRows.</summary>
        private string _revealEndpoint;
        private DateTime _revealAsked;

        /// <summary>
        /// Selects a server in the list and scrolls to it, from a link (the
        /// STATS window's longest queue). Moves to its tab - OFFICIAL or
        /// COMMUNITY - and, if the search or filters hide it there, searches
        /// for its address. When the tab's list is still on its way, SetRows
        /// selects it on arrival.
        /// </summary>
        private void ShowServerInList(string endpoint, bool official)
        {
            if (string.IsNullOrEmpty(endpoint)) return;
            var tab = official ? Tab.Official : Tab.Community;
            Button tabButton;
            if (_tab != tab && _tabs.TryGetValue(tab, out tabButton)) OnTabClick(tabButton, EventArgs.Empty);

            if (!RevealRow(endpoint))
            {
                _search.Text = SearchQuery.Compose(endpoint, PanelTerms());    // the filters stay
                _searchHint.Visible = false;
                ApplyFilters();
                if (!RevealRow(endpoint)) { _revealEndpoint = endpoint; _revealAsked = DateTime.UtcNow; }
            }
            _list.Focus();
        }

        /// <summary>Selects and scrolls to the server, if it is in the list; false if it isn't.</summary>
        private bool RevealRow(string endpoint)
        {
            int i;
            if (endpoint == null || _rows == null || !_rowIndex.TryGetValue(endpoint, out i)) return false;
            if (i < 0 || i >= _list.VirtualListSize) return false;
            try
            {
                _list.SelectedIndices.Clear();
                _list.SelectedIndices.Add(i);       // SelectedIndexChanged shows its mods
                _list.EnsureVisible(i);
            }
            catch { return false; }
            _revealEndpoint = null;
            return true;
        }

        private Panel BuildFilterPanel()
        {
            var p = new Panel
            {
                Dock = DockStyle.Top,
                Height = 214,          // replaced at the end by the measured height
                BackColor = Panel,
                Visible = false

                // NO AutoScroll HERE.
                //
                // It was added so a short window could still reach the bottom
                // row, but an AutoScroll panel swallows the first click on any
                // child it decides to scroll into view - so every dropdown
                // needed clicking twice, once to focus and once to open. The
                // panel measures itself to fit its contents now, so there was
                // nothing left for the scrolling to solve.
            };

            // THE CAPTIONS ARE DRAWN ON THE PANEL, NOT LABELS.
            //
            // Every control is a window of its own, and showing the panel
            // costs Windows a round of messages per window. A dozen captions
            // that never change or take a click were a third of them.
            var captions = new List<Caption>();
            Action<string, int, int> lab = (t, lx, ly) =>
            {
                captions.Add(new Caption(t, new Rectangle(lx, ly + 3, 108, 20), null, Dim,
                                         TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak));
            };
            p.Paint += (s, e) =>
            {
                // Clipped to each caption's box, as a label is to its window.
                foreach (var c in captions)
                {
                    e.Graphics.SetClip(c.Bounds);
                    TextRenderer.DrawText(e.Graphics, c.Text, c.Font ?? p.Font, c.Bounds, c.Colour,
                                          c.Flags | TextFormatFlags.TextBoxControl | TextFormatFlags.PreserveGraphicsClipping);
                    e.Graphics.ResetClip();
                }
            };

            Func<int, int, TextBox> box = (bx, by) =>
            {
                var b = new TextBox
                {
                    Bounds = new Rectangle(bx, by, 250, 23),
                    BackColor = Panel2,
                    ForeColor = Color.Gainsboro,
                    BorderStyle = BorderStyle.FixedSingle
                };
                p.Controls.Add(b);

                var clear = new Label
                {
                    Text = "\u2715",
                    Bounds = new Rectangle(bx + 250 - 20, by + 2, 18, 19),
                    BackColor = Panel2,
                    ForeColor = Color.FromArgb(150, 150, 158),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Cursor = Cursors.Hand,
                Tag = "clickable",
                    Visible = false
                };
                clear.Click += (s2, e2) => { b.Text = ""; b.Focus(); QueueFilter(); };
                clear.MouseEnter += (s2, e2) => clear.ForeColor = Color.White;
                clear.MouseLeave += (s2, e2) => clear.ForeColor = Color.FromArgb(150, 150, 158);
                p.Controls.Add(clear);
                clear.BringToFront();

                b.TextChanged += (s2, e2) =>
                {
                    clear.Visible = b.Text.Length > 0;
                    QueueFilter();
                };
                return b;
            };

            int y = 10;
            lab("Server Name", 4, y); _fName = box(118, y); ClearBox.AddTo(_fName); y += 28;
            lab("IP Address", 4, y);  _fAddr = box(118, y); ClearBox.AddTo(_fAddr); y += 28;
            lab("Map Name", 4, y);
            _fMap = new ComboBox
            {
                Bounds = new Rectangle(118, y, 250, 23),
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat,
                // Editable, so typing narrows the list rather than only picking.
                DropDownStyle = ComboBoxStyle.DropDown
            };
            TypeAhead.Attach(_fMap);
            _fMap.TextChanged += (s2, e2) => QueueFilter();
            // Opening the list is when the choices need to be right, so they are
            // gathered from whatever is currently loaded rather than kept in
            // step with every arriving server.
            // NOT filled from DropDown. See RefreshFilterChoices.
            p.Controls.Add(_fMap);
            ClearBox.AddTo(_fMap);      // after Add: the X goes in the same parent
            y += 28;

            // Region: a button per part of the world, each cycling through
            // show-everything / only-this / not-this. A row of small buttons
            // rather than a dropdown because players want two or three regions
            // at once - "US and EU" is the common ask, and a single-select
            // control cannot say it.
            lab("Region", 4, y);
            BuildRegionButtons(p, 118, y);
            y += 30;

            lab("Country", 4, y);
            _fCountry = new ComboBox
            {
                Bounds = new Rectangle(118, y, 250, 23),
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat,
                DropDownStyle = ComboBoxStyle.DropDown
            };
            TypeAhead.Attach(_fCountry);
            _fCountry.TextChanged += (s2, e2) => QueueFilter();
            // NOT filled from DropDown. See RefreshFilterChoices.
            p.Controls.Add(_fCountry);
            ClearBox.AddTo(_fCountry);  // after Add, for the same reason

            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(_fCountry,
                "Two-letter codes, comma separated - US, DE, CA. Put a minus in "
                + "front to hide one instead: -RU shows everything except Russia.");
            y += 28;

            // Mods: pick from what the launcher has seen, and each pick is
            // added to the list underneath. Several at once, because "has both
            // of these" is the question people actually ask.
            lab("Has Mods", 4, y);
            // 250 wide to match every other control in this column. It used to
            // be 660, which ran clean across the panel and covered the 3rd
            // Person, Mods and checkbox controls on the right-hand side.
            //
            // Three rows deep, and the area scrolls - mod names are long, so a
            // narrow column fills quickly and the rest has to stay reachable
            // rather than being silently dropped.
            _modFilter = new ChipInput(250, 3) { Location = new Point(118, y), BackColor = Panel };
            _modFilter.EntriesChanged += (s2, e2) => ModFilterChanged();
            _fMod = _modFilter.Box;
            p.Controls.Add(_modFilter);

            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(_fMod,
                "Servers must run ALL of these. Click the X on a row to drop it."
                + "\r\n\r\nOnly servers whose mod list has been read can match, so "
                + "the results grow as the launcher works through the list.");

            y += _modFilter.Height + 6;

            // Game Modes used to live here. It is on the search row now,
            // directly above the list - it is the filter people reach for
            // constantly, and it should not need the panel open.
            lab("Max Ping", 4, y);    _fPing = box(118, y); ClearBox.AddTo(_fPing); y += 28;

            // Players: a range with two grips, because "about sixty" is a band
            // and a single value cannot say it. Dragging either end moves that
            // end only; leaving both at the extremes means no filter at all.
            lab("Players", 4, y);
            _playerRange = new RangeSlider
            {
                Bounds = new Rectangle(118, y - 4, 300, 38),
                BackColor = Panel,
                Minimum = 0,
                Maximum = BrowserFilters.PlayerCeiling
            };
            _playerRange.SetRange(0, BrowserFilters.PlayerCeiling);
            _playerRange.RangeChanged += (s2, e2) => QueueFilter();
            p.Controls.Add(_playerRange);

            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(_playerRange,
                "Drag either end. At the far right the top of the range means "
                + "\"and above\", so a busy server is never hidden by it.");
            y += 40;

            // In-game clock, in quarter-day steps. A range rather than a
            // day/night switch because "dusk" and "early morning" are real
            // requests that two options cannot express.
            if (!Games.IsZomboid) lab("Game Time", 4, y);
            _timeRange = new RangeSlider
            {
                Bounds = new Rectangle(118, y - 4, 300, 38),
                BackColor = Panel,
                Minimum = 0,
                Maximum = 24,
                Step = 6,
                ShowTicks = true,
                FormatRange = (lo, hi) => lo <= 0 && hi >= 24
                    ? "any time of day"
                    : string.Format("{0:00}:00 to {1:00}:00", lo, hi == 24 ? 24 : hi)
            };
            _timeRange.SetRange(0, 24);
            _timeRange.RangeChanged += (s2, e2) => QueueFilter();

            // DayZ publishes an in-game clock; Project Zomboid does not, so
            // the slider would only ever hide everything.
            if (!Games.IsZomboid) p.Controls.Add(_timeRange);

            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(_timeRange,
                "The server's in-game clock, in six hour steps. Servers that do "
                + "not publish a clock are not shown while this is narrowed.");
            if (!Games.IsZomboid) y += 40;
            const int rx = 500;

            // Zomboid has no camera setting to filter on, but it does publish
            // whether PvP is on - the question its players ask first.
            lab(Games.IsZomboid ? "PvP" : "3rd Person View", rx - 114, 10);
            _segThird = new Segmented(new[] { "Any", "Enabled", "Disabled" }, new Point(rx, 10));
            _segThird.Changed += QueueFilter;
            _segThird.AddTo(p);

            lab("Mods", rx - 114, 42);
            _segMods = new Segmented(new[] { "Any", "Enabled", "Disabled" }, new Point(rx, 42));
            _segMods.Changed += QueueFilter;
            _segMods.AddTo(p);

            _chkNoPass    = MakeCheck("No password required", new Point(rx, 74));
            _chkHideFull  = MakeCheck("Hide full servers",    new Point(rx, 98));
            _chkHideEmpty = MakeCheck("Hide empty servers",   new Point(rx, 122));
            _chkHideFakes = MakeCheck("Hide fake servers",    new Point(rx, 146));
            _chkHideFakes.Checked = true;
            _chkHideFakes.ForeColor = Color.FromArgb(220, 190, 120);

            // No fake screening for Project Zomboid - see FakeReason.
            _chkHideFakes.Visible = !Games.IsZomboid;

            var tipFake = new ToolTip();
            tipFake.SetToolTip(_chkHideFakes,
                "Hides servers claiming more than " + MaxRealisticSlots +
                " slots (DayZ limits effective capacity to ~120); servers reporting no real " +
                "slot count that share an address with " + SentinelFarmSize + "+ others; and " +
                "addresses running " + BrowserFilters.FarmServersPerIp + "+ servers under " +
                BrowserFilters.FarmNamesPerIp + "+ different names or identical mod arrays - redirect farms.");

            _chkNoPass.CheckedChanged    += (s2, e2) => QueueFilter();
            _chkHideFull.CheckedChanged  += (s2, e2) => QueueFilter();
            _chkHideEmpty.CheckedChanged += (s2, e2) => QueueFilter();
            _chkHideFakes.CheckedChanged += (s2, e2) =>
            {
                QueueFilter();
                // Unticked: fetch what the service left out, to show it too.
                // Not while start-up restores it: no window yet, and the first
                // fetch (once the list is up) reads the box anyway.
                if (!_chkHideFakes.Checked && !_restoringFilters) FetchFlags(true);
            };
            p.Controls.Add(_chkNoPass);
            p.Controls.Add(_chkHideFull);
            p.Controls.Add(_chkHideEmpty);
            p.Controls.Add(_chkHideFakes);

            var applyBtn = MakeBtn("APPLY NOW", new Rectangle(rx + 240, 100, 140, 27),
                                   Color.FromArgb(60, 95, 60));
            // Applies, then closes the panel: pressing it means the choosing
            // is done, and the list it filtered is what the player wants to see.
            applyBtn.Click += (s, e) => { ApplyFilters(); SetFiltersOpen(false); };
            p.Controls.Add(applyBtn);

            var clear = MakeBtn("CLEAR", new Rectangle(rx + 240, 133, 140, 25), Panel2);
            clear.Click += (s, e) => { ClearFilterUi(); ApplyFilters(); };
            p.Controls.Add(clear);

            // Not a filter, but this is the panel of "how I want to play"
            // settings, and it keeps the main window free of another button.
            // DayZ only: Project Zomboid starts through its own path.
            var launchOpts = MakeBtn("LAUNCH OPTIONS", new Rectangle(rx + 240, 164, 140, 25), Panel2);
            launchOpts.Visible = !Games.IsZomboid;
            launchOpts.Click += (s, e) =>
            {
                if (!LaunchOptions.Show(this)) return;
                var extra = LaunchOptions.Arguments();
                Log(extra.Count == 0 ? "Launch options cleared."
                                     : "Launch options saved: " + string.Join(" ", extra));
            };
            new ToolTip { AutoPopDelay = 15000 }.SetToolTip(launchOpts,
                "Extra arguments added every time the game starts - CPU cores, threads, memory and more.");
            p.Controls.Add(launchOpts);

            // The footnote goes below everything else, wherever that turns out
            // to be, rather than at a measured-once position.
            int footY = 0;
            foreach (Control c in p.Controls) footY = Math.Max(footY, c.Bottom);
            foreach (var c in captions) footY = Math.Max(footY, c.Bounds.Bottom);

            const string footnote = "Filters apply as you change them, against the list already downloaded.  "
                     + "Name, map, players and password are also sent to Steam on the next REFRESH, "
                     + "which is how a narrowed refresh reaches past the 10,000 servers it returns at once.";
            captions.Add(new Caption(footnote, new Rectangle(8, footY + 8, 920, 18), new Font("Segoe UI", 7.5f),
                                     Color.FromArgb(110, 110, 118), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak));

            // THE PANEL IS SIZED TO ITS CONTENTS, NOT TO A NUMBER.
            //
            // It was a fixed 214px, which was right until two more rows were
            // added and Game Time disappeared behind the server list. Measuring
            // means the next thing added cannot silently fall off the bottom.
            int bottom = 0;
            foreach (Control c in p.Controls) bottom = Math.Max(bottom, c.Bottom);
            foreach (var c in captions) bottom = Math.Max(bottom, c.Bounds.Bottom);
            p.Height = bottom + 10;

            return p;
        }

        /// <summary>A line of text drawn straight onto a panel - see BuildFilterPanel.</summary>
        private sealed class Caption
        {
            public readonly string Text;
            public readonly Rectangle Bounds;
            public readonly Font Font;
            public readonly Color Colour;
            public readonly TextFormatFlags Flags;

            public Caption(string text, Rectangle bounds, Font font, Color colour, TextFormatFlags flags)
            {
                Text = text; Bounds = bounds; Font = font; Colour = colour; Flags = flags;
            }
        }

        private ComboBox MakeCombo(Rectangle bounds, object[] items)
        {
            var c = new ComboBox
            {
                Bounds = bounds,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
            c.Items.AddRange(items);
            c.SelectedIndex = 0;
            return c;
        }

        private CheckBox MakeCheck(string text, Point at)
        {
            return new CheckBox
            {
                Text = text,
                Location = at,
                Size = new Size(220, 22),
                ForeColor = Color.Gainsboro,
                FlatStyle = FlatStyle.Flat
            };
        }

        private SplitContainer MakeSplit(Orientation orientation, int distance, string key)
        {
            var sc = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = orientation,
                BackColor = Color.FromArgb(58, 58, 64),
                SplitterWidth = 6,
                Panel1MinSize = 80,
                Panel2MinSize = 80
            };
            sc.Panel1.BackColor = Ink;
            sc.Panel2.BackColor = Ink;

            _splitters[key] = sc;
            sc.HandleCreated += (s, e) => ApplySplit(sc, key, distance);

            bool dragging = false;
            sc.SplitterMoving += (s, e) => dragging = true;
            sc.SplitterMoved += (s, e) =>
            {
                if (!dragging) return;
                dragging = false;
                RememberSplit(sc, key);
            };

            return sc;
        }

        private readonly Dictionary<string, SplitContainer> _splitters =
            new Dictionary<string, SplitContainer>();
        private readonly Dictionary<string, double> _panelFractions = ServerStore.LoadPanels();

        private static int SplitSpan(SplitContainer sc)
        {
            return (sc.Orientation == Orientation.Vertical ? sc.Width : sc.Height)
                 - sc.SplitterWidth;
        }

        private void ApplySplit(SplitContainer sc, string key, int fallback)
        {
            int span = SplitSpan(sc);
            int want = fallback;

            double fraction;
            if (span > 0 && _panelFractions.TryGetValue(key, out fraction))
                want = (int)Math.Round(fraction * span);

            int lo = sc.Panel1MinSize;
            int hi = span - sc.Panel2MinSize;
            if (hi < lo) return;
            want = Math.Max(lo, Math.Min(hi, want));

            try { sc.SplitterDistance = want; } catch { }
        }

        private void RememberSplit(SplitContainer sc, string key)
        {
            int span = SplitSpan(sc);
            if (span <= 0) return;
            double fraction = sc.SplitterDistance / (double)span;
            if (fraction <= 0.0 || fraction >= 1.0) return;
            _panelFractions[key] = fraction;
            ServerStore.SavePanels(_panelFractions);
        }

        private void RememberAllSplits()
        {
            try
            {
                foreach (var kv in _splitters) RememberSplit(kv.Value, kv.Key);
            }
            catch { }
        }

        private Button MakeBtn(string text, Rectangle bounds, Color back)
        {
            var b = new Button
            {
                Text = text,
                Bounds = bounds,
                FlatStyle = FlatStyle.Flat,
                BackColor = back,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 76);
            return b;
        }

        // ---------------------------------------------------------- tabs ----
        private void OnTabClick(object sender, EventArgs e)
        {
            var next = (Tab)((Button)sender).Tag;
            _revealEndpoint = null;             // a server asked for on another tab

            // Each tab keeps its own search. One shared box meant a name typed
            // on COMMUNITY followed the player to OFFICIAL and LAN, where it
            // usually matched nothing and the tab looked empty.
            if (next != _tab)
            {
                // Only the NAME part is per tab. Filters are shared by every
                // tab, so their terms (map:krasna ...) stay in the box.
                _searchByTab[_tab] = SearchFree;
                string text;
                _searchByTab.TryGetValue(next, out text);
                SetSearchTextQuietly(SearchQuery.Compose(text ?? "", PanelTerms()));
                _searchHint.Visible = _search.Text.Length == 0 && !_search.Focused;
                _typeTimer.Stop();              // RefreshCurrent below draws it
                _lastSteamSearch = "\u0000";    // each tab has its own server list
            }

            if (_dragging != null) EndFavouriteDrag(false);
            _tab = next;
            ServerStore.SaveTab((int)_tab);
            SaveSearches();
            HighlightTab();
            MarkSortedColumn();                 // Favorites has its own
            RenderPlayersOnline();              // the queue is per tab
            ReadFilterUi();
            PaintFilterToggle();
            RefreshCurrent();
        }

        /// <summary>What was in the search box on each tab when it was left.</summary>
        private readonly Dictionary<Tab, string> _searchByTab = new Dictionary<Tab, string>();

        /// <summary>Keeps each tab's search (the current one as it is now) for the next start.</summary>
        private void SaveSearches()
        {
            if (_search == null) return;
            _searchByTab[_tab] = SearchFree;       // the filter terms are saved with the filters
            var d = new Dictionary<int, string>();
            foreach (var kv in _searchByTab) d[(int)kv.Key] = kv.Value;
            ServerStore.SaveSearches(d);
        }

        private static string TabName(Tab t)
        {
            switch (t)
            {
                case Tab.Recent: return "RECENT";
                case Tab.Friends: return "FRIENDS";
                case Tab.Lan: return "LAN";
                case Tab.Favourites: return "FAVORITES";
                case Tab.Official: return "OFFICIAL";
                default: return "COMMUNITY";
            }
        }

        private static bool IsSteamTab(Tab t) { return t != Tab.Favourites; }

        private static ListKind KindFor(Tab t)
        {
            switch (t)
            {
                case Tab.Official: return ListKind.Internet;
                case Tab.Recent: return ListKind.Recent;
                case Tab.Friends: return ListKind.Friends;
                case Tab.Lan: return ListKind.Lan;
                default: return ListKind.Internet;
            }
        }

        private bool _syncingBuild;

        /// <summary>
        /// Paints one row of the build dropdown in the same colour the server
        /// list uses for that build, so the two agree at a glance.
        /// </summary>
        private void DrawBuildItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;

            string text = Convert.ToString(_cbBuild.Items[e.Index]);

            bool highlighted = (e.State & DrawItemState.Selected) != 0;
            Color back = highlighted ? Color.FromArgb(60, 60, 68) : Panel2;

            using (var brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);

            // Same values as the Game column in the list - see MakeItem.
            Color ink = Games.IsZomboid
                      ? (e.Index > 0 && e.Index < _versionValues.Count
                            ? ZomboidVersionColour(_versionValues[e.Index], Color.Gainsboro)
                            : Color.Gainsboro)
                      : text.StartsWith("Experimental", StringComparison.OrdinalIgnoreCase)
                            ? Color.FromArgb(255, 170, 80)
                      : text.StartsWith("Stable", StringComparison.OrdinalIgnoreCase)
                            ? Color.FromArgb(110, 220, 140)
                      : Color.Gainsboro;          // "All servers" stays plain

            TextRenderer.DrawText(e.Graphics, text, _cbBuild.Font,
                new Rectangle(e.Bounds.X + 2, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height),
                ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        /// <summary>
        /// The version behind each entry of Zomboid's version box, parallel to
        /// its items; entry 0 is "All versions" and holds "".
        /// </summary>
        private readonly List<string> _versionValues = new List<string>();

        /// <summary>The version the player picked, or "" for every version.</summary>
        private string VersionFilter
        {
            get
            {
                return Games.IsZomboid && _browseMode != null && _browseMode.StartsWith("v:")
                    ? _browseMode.Substring(2) : "";
            }
        }

        /// <summary>
        /// Stocks Zomboid's version box from the servers in the list, newest
        /// version first, with how many servers run each. The player's own
        /// version is always offered, even before any server running it has
        /// arrived, and so is a saved choice that is not in the list yet.
        ///
        /// Rebuilt only when the set of versions changes, and never while the
        /// box is open - replacing a dropdown's items under the pointer is the
        /// crash RefreshFilterChoices describes.
        /// </summary>
        private void FillVersionChoices()
        {
            if (!Games.IsZomboid || _cbBuild == null || _cbBuild.DroppedDown) return;

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<BrowserServer> cache = null;
            try { cache = IsSteamTab(_tab) ? _cache : null; } catch { }
            if (cache != null)
                foreach (var srv in cache)
                {
                    if (!Zomboid.IsZomboidServer(srv)) continue;
                    string v = srv.Version;
                    if (v.Length == 0) continue;
                    int n;
                    counts[v] = counts.TryGetValue(v, out n) ? n + 1 : 1;
                }

            string mine = Zomboid.LocalVersion;
            string mineKey = counts.Keys.FirstOrDefault(v => Zomboid.SameVersion(v, mine));
            if (mine.Length > 0 && mineKey == null)
            {
                var parts = mine.Split('.');
                mineKey = parts.Length >= 2 ? parts[0] + "." + parts[1] : mine;
                counts[mineKey] = 0;
            }

            string chosen = VersionFilter;
            if (chosen.Length > 0 && !counts.Keys.Any(v => Zomboid.SameVersion(v, chosen))) counts[chosen] = 0;

            var versions = counts.Keys.ToList();
            versions.Sort(Zomboid.CompareVersionsDescending);

            var values = new List<string> { "" };
            values.AddRange(versions);
            if (values.SequenceEqual(_versionValues) && _cbBuild.Items.Count == values.Count
                && counts.Values.Sum() == _versionCountTotal) return;

            var labels = new List<object> { "All versions" };
            foreach (string v in versions)
            {
                int n = counts[v];
                bool yours = mine.Length > 0 && Zomboid.SameVersion(v, mine);
                labels.Add(v + (yours ? "  (yours)" : "") + (n > 0 ? "  -  " + n.ToString("N0") : ""));
            }

            _syncingBuild = true;
            try
            {
                _versionValues.Clear();
                _versionValues.AddRange(values);
                _versionCountTotal = counts.Values.Sum();

                _cbBuild.BeginUpdate();
                _cbBuild.Items.Clear();
                _cbBuild.Items.AddRange(labels.ToArray());
                int at = chosen.Length == 0 ? 0
                       : Math.Max(0, _versionValues.FindIndex(v => v.Length > 0 && Zomboid.SameVersion(v, chosen)));
                _cbBuild.SelectedIndex = at;
                _cbBuild.EndUpdate();
            }
            finally { _syncingBuild = false; }
        }

        private int _versionCountTotal = -1;

        /// <summary>
        /// Raised when the player picks the other game. LauncherWindow swaps in
        /// that game's launcher in the same window; nothing is carried over -
        /// each game has its own lists, filters and Steam session.
        /// </summary>
        internal event Action<Game> SwitchRequested;

        /// <summary>The launcher currently in the window, for the windows it opens.</summary>
        internal static MainForm Active { get; private set; }

        private void SwitchGame(Game to)
        {
            if (to == Games.Current) return;

            Log("Switching to " + Games.NameOf(to) + ".");
            Games.Save(ServerStore.BaseDir, to);
            var handler = SwitchRequested;
            if (handler != null) handler(to);
        }

        /// <summary>
        /// The window this launcher sits in - the owner for every dialog it
        /// opens, so they centre on and stay above the real window rather than
        /// the panel hosted inside it.
        /// </summary>
        private IWin32Window Host
        {
            get { return (IWin32Window)TopLevelControl ?? this; }
        }

        /// <summary>
        /// Makes another game current between windows.
        ///
        /// THE STEAM SESSION MOVES WITHOUT A RESTART. It is shut down and
        /// opened again as the other game's app - SwitchApp, the same move that
        /// takes DayZ between stable and Experimental - using the steam_api64.dll
        /// already loaded, so Steam shows the new game at once. Then the caches
        /// that live outside the window, each of which belongs to one game's
        /// folders, are dropped so the new window reads its own.
        /// </summary>
        internal static void BeginGame(Game g)
        {
            Games.SetCurrent(g);
            Program.LogLine("Switched to " + Games.Name + ".");

            if (SteamWorkshop.Initialised && SteamWorkshop.SessionApp != Games.WorkshopApp)
                SteamWorkshop.SwitchApp(Games.WorkshopApp, null, Program.LogLine);

            _steamAnswer = null;               // the library holding the OTHER game
            ServerStore.ForgetCaches();
            SteamWorkshop.ForgetItemPaths();
            SteamWorkshop.ForgetConfirmed();
            ModIndex.Invalidate();
            ModOverrides.Forget();
            WorkshopLinks.Forget();
            Zomboid.Invalidate();
            Zomboid.SteamPathForScan = null;
        }

        private static int IndexForMode(string mode)
        {
            return mode == "all" ? 0 : mode == "exp" ? 1 : 2;
        }

        private static string ModeForIndex(int index)
        {
            return index == 0 ? "all" : index == 1 ? "exp" : "stable";
        }

        private void HighlightTab()
        {
            foreach (var kv in _tabs)
                kv.Value.BackColor = kv.Key == _tab ? Accent : Panel2;

            if (_scanNetwork != null)
            {
                _scanNetwork.Visible = _tab == Tab.Lan;
                _buildIndex.Visible = _tab != Tab.Lan;
            }

            // Zomboid's version box filters whatever is on screen, on any tab.
            if (Games.IsZomboid) return;

            bool picks = TabPicksBuild(_tab);
            _cbBuild.Enabled = picks;

            _syncingBuild = true;
            try
            {
                _cbBuild.SelectedIndex = IndexForMode(EffectiveBrowseMode);
            }
            finally { _syncingBuild = false; }
        }

        private void RefreshCurrent(bool force = false)
        {
            _pollTimer.Stop();
            SteamServerList.Stop();
            if (_searchPending != null || _slowSearchFor != null) StopSearch();

            if (!IsSteamTab(_tab)) { _visTimer.Stop(); RefreshMine(); return; }

            ReadFilterUi();

            int shown = 0;
            if (_cache.Count > 0)
            {
                shown = RenderFromCache();
                DateTime at;
                _cacheTimes.TryGetValue(CacheKey, out at);
                Log("Showing " + _cache.Count.ToString("N0") + " saved " + TabName(_tab).ToLower()
                    + " servers" + (at == DateTime.MinValue ? "" : " from " + at.ToString("HH:mm")) + ".");
                _status.Text = string.Format("{0} of {1} servers shown  (updating...)",
                                             shown, _cache.Count);
            }

            DateTime fetched;
            bool fresh = !force
                      && _cache.Count > 0
                      && _cacheTimes.TryGetValue(CacheKey, out fetched)
                      && fetched > DateTime.MinValue
                      && DateTime.Now - fetched < CacheFreshFor;

            if (fresh)
            {
                _status.Text = string.Format("{0} of {1} servers shown", shown, _cache.Count);
                return;
            }

            StartCommunityQuery();
        }

        // ------------------------------------------------- saved servers ----
        private void RefreshMine()
        {
            var rows = _favourites.Select(MakeEntryFromEndpoint)
                                  .Where(x => x != null && !IsPrivateAddress(x.Host))     // LAN tab only
                                  .Select(x => new Row { Name = x.Name, Host = x.Host, Port = x.Port })
                                  .ToList();

            // The query port the server lists report, as the Community tab
            // uses. Without it a favourite was asked on game port + 1, and a
            // server whose query port is anything else (27016, 27018, ...)
            // sat here as OFFLINE while it was up.
            var listed = ListedQueryPorts(rows.Select(r => r.Endpoint));
            foreach (var r in rows)
            {
                int q;
                if (listed.TryGetValue(r.Endpoint, out q)) r.QueryPort = q;
            }

            foreach (var r in rows)
            {
                ServerInfo known;
                if (_live.TryGetValue(r.Endpoint, out known)) Apply(r, known);
            }

            SortRows(rows);
            SetRows(rows, _selectedEndpoint);

            if (rows.Count == 0)
            {
                _status.Text = "No favorites yet - click the star beside a server to save it.";
                return;
            }

            _status.Text = "Querying " + rows.Count + " saved server(s)...";
            Enqueue(rows, true);
        }

        private void FinishMine()
        {
            int up = _rows.Count(r => r.Online == true);
            _status.Text = up + " of " + _rows.Count + " servers online."
                         + (_rows.Count > 1 && _favSortColumn < 0 ? "  Drag a server to move it." : "");
        }

        private static ServerEntry MakeEntryFromEndpoint(string ep)
        {
            int c = ep.LastIndexOf(':');
            int port;
            if (c <= 0 || !int.TryParse(ep.Substring(c + 1), out port)) return null;
            return new ServerEntry(ServerStore.NameFor(ep), ep.Substring(0, c), port);
        }

        private static void Apply(Row row, ServerInfo info)
        {
            row.Online = info.Online;
            if (info.Online)
            {
                if (!string.IsNullOrEmpty(info.Name)) row.Name = IpRegion.ReadableName(info.Name);
                row.Map = info.Map;
                row.Players = info.Players;
                row.MaxPlayers = info.MaxPlayers;
                row.Ping = info.PingMs;
                row.AppId = info.AppId;
                if (!string.IsNullOrEmpty(info.Version)) row.Version = info.Version;
                row.Tags = info.Keywords;
                row.Password = info.Password;
            }
            else
            {
                row.Error = info.Error;
            }
        }

        private void OnColumnClick(object sender, ColumnClickEventArgs e)
        {
            // Asking for a sort turns off append mode: the player has said what
            // order they want, so arrivals stop being pinned to the end.
            _appendWhileLoading = false;
            if (e.Column == ColReport || e.Column == ColRefresh || e.Column == ColStar) return;

            // On Favorites a third click lets go of the column, back to the
            // player's own order.
            if (_tab == Tab.Favourites && _sortColumn == e.Column && !_sortAscending) _sortColumn = -1;
            else if (_sortColumn == e.Column) _sortAscending = !_sortAscending;
            else { _sortColumn = e.Column; _sortAscending = true; }

            MarkSortedColumn();
            if (IsSteamTab(_tab)) RenderFromCache();
            else RefreshMine();
        }

        private void MarkSortedColumn()
        {
            string[] titles = { "", "", "Name", Games.IsZomboid ? "Version" : "Game",
                                Games.IsZomboid ? "" : "Build", "Status", "Map",
                                "Country", "Players", Games.IsZomboid ? "" : "Time", "Ping", "Mods",
                                Games.IsZomboid ? "" : "View", "Password", "Address", "" };
            for (int i = 0; i < _list.Columns.Count && i < titles.Length; i++)
            {
                string label = titles[i];
                if (i == _sortColumn && label.Length > 0)
                    label += _sortAscending ? "  \u25B2" : "  \u25BC";
                _list.Columns[i].Text = label;
            }
        }

        /// <summary>
        /// The Players cell: "40 / 40" normally, "40 / 40 (8)" when eight are
        /// queued. The queue is only shown when there IS one - a "(0)" on every
        /// row would be noise on a column players scan quickly.
        /// </summary>
        private static string PlayersCell(Row row)
        {
            if (row.MaxPlayers <= 0) return "";
            string cell = row.Players + " / " + row.MaxPlayers;
            int q = row.Queue;
            return q > 0 ? cell + " (" + q + ")" : cell;
        }

        /// <summary>
        /// Returns the rows in the order they are ALREADY displayed, with any
        /// server not previously shown appended in the order it arrived.
        /// </summary>
        /// <summary>
        /// A server left on its out-of-the-box name. DayZ ships "EXAMPLE NAME"
        /// and hosting panels leave their own placeholders behind, so a few
        /// obvious ones are treated the same way.
        /// </summary>
        /// <summary>
        /// A server still carrying the name its host gave it out of the box.
        ///
        /// Nobody is searching for one of these - the owner has not set it up
        /// yet - so they sort last whatever column is chosen. Matched on
        /// SUBSTRINGS as well as whole names, because the hosting companies
        /// each dress theirs up slightly differently ("DayZ gameserver hosted
        /// by nitrado.net", "nitrado.net gameserver") and chasing every exact
        /// spelling would be a losing game.
        /// </summary>
        private static bool Unconfigured(Row r)
        {
            if (r == null || string.IsNullOrWhiteSpace(r.Name)) return true;
            string n = r.Name.Trim();

            foreach (string exact in StockNames)
                if (n.Equals(exact, StringComparison.OrdinalIgnoreCase)) return true;

            foreach (string mark in HostDefaults)
                if (n.IndexOf(mark, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            return false;
        }

        /// <summary>Names that mean "never configured" on their own.</summary>
        private static readonly string[] StockNames =
        {
            "EXAMPLE NAME",
            "DayZ",
            "Server Name",
            "DayZ Server"
        };

        /// <summary>
        /// Fragments the hosting companies leave in a default name. A server
        /// whose name still advertises its host has not been named by anyone.
        /// </summary>
        private static readonly string[] HostDefaults =
        {
            "nitrado.net gameserver",
            "gameserver hosted by nitrado",
            // A hosting company's own test boxes - 36 of them in one sweep,
            // named "NFOservers.com - Chicago test # 19" and so on. Real
            // machines, but nobody's server.
            "nfoservers.com",
            "hosted by gtxgaming",
            "server by hosthavoc",
            "hosted by hosthavoc",
            "gportal.com gameserver",
            "hosted by gportal"
        };

        private List<Row> KeepOrderThenAppend(List<Row> rows)
        {
            var byEndpoint = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows) byEndpoint[r.Endpoint] = r;

            var ordered = new List<Row>(rows.Count);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var existing in _rows)
            {
                Row fresh;
                if (!byEndpoint.TryGetValue(existing.Endpoint, out fresh)) continue;  // filtered out now
                ordered.Add(fresh);
                used.Add(existing.Endpoint);
            }
            // New arrivals, in the order Steam handed them over.
            var arrived = new List<Row>();
            foreach (var r in rows)
                if (!used.Contains(r.Endpoint)) arrived.Add(r);

            ordered.AddRange(arrived);

            // The two groups that are positional rather than sorted stay where
            // they belong: favourites at the top, never-configured servers at
            // the very bottom. A STABLE partition, so within each group
            // everything keeps the order it already had and nothing visible
            // jumps. This is the only movement a loading list is allowed.
            var favourites = new List<Row>();
            var normal = new List<Row>();
            var stock = new List<Row>();

            foreach (var r in ordered)
            {
                if (Unconfigured(r)) stock.Add(r);
                else if (r.Favourite) favourites.Add(r);
                else normal.Add(r);
            }

            var result = new List<Row>(ordered.Count);
            result.AddRange(favourites);
            result.AddRange(normal);
            result.AddRange(stock);
            return result;
        }

        /// <summary>Re-sorts what is on screen using the last chosen column.</summary>
        private void ResortNow()
        {
            ResortNow(false);
        }

        /// <summary>
        /// <paramref name="quiet"/> is for the automatic re-sort that follows
        /// servers being found offline: it must not overwrite the status line,
        /// which is busy reporting the progress of that same sweep.
        /// </summary>
        private void ResortNow(bool quiet)
        {
            if (_rows == null || _rows.Count == 0) return;
            var rows = new List<Row>(_rows);
            SortRows(rows);
            SetRows(rows, _selectedEndpoint);
            if (!quiet) _status.Text = string.Format("Re-sorted {0} servers.", rows.Count);
        }

        private void SortRows(List<Row> rows)
        {
            Comparison<Row> byColumn;
            switch (_sortColumn)
            {
                case ColName:
                    byColumn = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    break;
                case ColGame:
                    // Versions compare as numbers: 42.9 is older than 42.21.
                    if (Games.IsZomboid)
                        byColumn = (a, b) => -Zomboid.CompareVersionsDescending(a.GameLabel, b.GameLabel);
                    else
                        byColumn = (a, b) => string.Compare(a.GameLabel, b.GameLabel, StringComparison.OrdinalIgnoreCase);
                    break;
                case ColBuild:
                    // As numbers, unknown last: 1.30.164446 is older than 1.30.164484.
                    byColumn = (a, b) =>
                    {
                        long ka = BuildKey(a.Version), kb = BuildKey(b.Version);
                        if ((ka == 0) != (kb == 0)) return ka == 0 ? 1 : -1;
                        return ka.CompareTo(kb);
                    };
                    break;
                case ColStatus:
                    byColumn = (a, b) => Rank(a).CompareTo(Rank(b));
                    break;
                case ColMap:
                    byColumn = (a, b) => string.Compare(a.Map, b.Map, StringComparison.OrdinalIgnoreCase);
                    break;
                case ColCountry:
                    // Blank sorts last either way - a server we cannot place is
                    // not "country A", it is an unknown.
                    byColumn = (a, b) =>
                    {
                        // "??" is an unknown, not a country beginning with a
                        // question mark - it sorts last either way, like a blank.
                        bool na = Unknown(a.Country), nb = Unknown(b.Country);
                        if (na != nb) return na ? 1 : -1;
                        return string.Compare(a.Country, b.Country, StringComparison.OrdinalIgnoreCase);
                    };
                    break;
                case ColPlayers:
                    // A queue means the server is full and MORE people want in,
                    // so it sorts above an equally full server with none.
                    byColumn = (a, b) =>
                    {
                        int c = a.Players.CompareTo(b.Players);
                        return c != 0 ? c : a.Queue.CompareTo(b.Queue);
                    };
                    break;
                case ColTime:
                    byColumn = (a, b) => string.Compare(TagTime(a.Tags), TagTime(b.Tags), StringComparison.Ordinal);
                    break;
                case ColPing:
                    byColumn = (a, b) => PingKey(a).CompareTo(PingKey(b));
                    break;
                case ColMods:
                    byColumn = (a, b) => Modded(a.Tags).CompareTo(Modded(b.Tags));
                    break;
                case ColView:
                    // 1PP, V3PP, 3PP - by how much third person there is; unknown last.
                    byColumn = (a, b) => ViewOrder(a).CompareTo(ViewOrder(b));
                    break;
                case ColPassword:
                    byColumn = (a, b) => a.Password.CompareTo(b.Password);
                    break;
                case ColAddress:
                    byColumn = (a, b) => string.Compare(a.Endpoint, b.Endpoint, StringComparison.OrdinalIgnoreCase);
                    break;
                default:
                    byColumn = null;
                    break;
            }

            if (_tab == Tab.Favourites) { SortFavourites(rows, byColumn); return; }

            // Worked out once per row, not inside the comparison: a sort of
            // 16,000 rows compares about 230,000 times, and Unconfigured's
            // text searches there took 0.66 s of every start-up.
            var unconfiguredRows = new HashSet<Row>();
            foreach (var r in rows)
                if (Unconfigured(r)) unconfiguredRows.Add(r);

            rows.Sort((x, y) =>
            {
                // Servers still carrying the stock name have never been
                // configured - nobody is looking for one, so they go last
                // whatever else the sort says.
                int unconfigured = (unconfiguredRows.Contains(x) ? 1 : 0) - (unconfiguredRows.Contains(y) ? 1 : 0);
                if (unconfigured != 0) return unconfigured;

                // The server named exactly as searched for comes first.
                int exact = (y.Exact ? 1 : 0) - (x.Exact ? 1 : 0);
                if (exact != 0) return exact;

                // FAVOURITES ARE ALWAYS AT THE TOP - offline or not.
                //
                // A favourite is a server the player has chosen to watch, and
                // whether it is up is often the very thing they opened the
                // launcher to find out. Sinking it when it goes down hides the
                // answer. Offline still sorts to the bottom, but only within
                // each group: dead favourites sit under live ones, and dead
                // strangers under live strangers.
                int fav = (y.Favourite ? 1 : 0) - (x.Favourite ? 1 : 0);
                if (fav != 0) return fav;

                int offline = (x.Offline ? 1 : 0) - (y.Offline ? 1 : 0);
                if (offline != 0) return offline;

                if (byColumn != null)
                {
                    int c = byColumn(x, y);
                    if (!_sortAscending) c = -c;
                    if (c != 0) return c;
                }
                else
                {
                    int byPlayers = y.Players.CompareTo(x.Players);
                    if (byPlayers != 0) return byPlayers;
                }
                return string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        /// <summary>
        /// The Favorites tab: servers that are up first, in the order the player
        /// dragged them into (busiest first until they have), or by the column
        /// they clicked. Offline ones always go underneath, in their saved
        /// order whatever the column - there is nothing live to sort them by.
        ///
        /// A server that has not answered yet counts as up, so the list does
        /// not start upside down while the first answers are on their way.
        /// </summary>
        private void SortFavourites(List<Row> rows, Comparison<Row> byColumn)
        {
            var places = _favourites.Places();
            Comparison<Row> byPlace = (x, y) =>
            {
                int a, b;
                if (!places.TryGetValue(x.Endpoint, out a)) a = int.MaxValue;
                if (!places.TryGetValue(y.Endpoint, out b)) b = int.MaxValue;
                return a.CompareTo(b);
            };
            bool ascending = _sortAscending, arranged = _favourites.Arranged;

            rows.Sort((x, y) =>
            {
                if (x.Offline != y.Offline) return x.Offline ? 1 : -1;
                if (x.Offline) return byPlace(x, y);

                if (byColumn != null)
                {
                    int c = byColumn(x, y);
                    if (c != 0) return ascending ? c : -c;
                }
                else if (!arranged)
                {
                    int c = y.Players.CompareTo(x.Players);
                    if (c != 0) return c;
                }
                if (!arranged)
                {
                    int c = string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return c;
                }
                return byPlace(x, y);
            });
        }

        /// <summary>
        /// The notice row. A ListViewItem carries its own Font, so this needs
        /// no owner-drawing - which matters, because owner-drawing the list
        /// would mean drawing every server row by hand as well.
        /// </summary>
        private ListViewItem HeadingItem(Row row)
        {
            // The text goes in the NAME column, not the first one - column 0
            // is the refresh arrow, about 26 pixels wide, so the notice was
            // being squeezed into it and was unreadable.
            var it = new ListViewItem("")
            {
                UseItemStyleForSubItems = true,
                ForeColor = Color.FromArgb(225, 175, 90),
                BackColor = Ink,
                // Drawn across the whole row, not cut off at the Name column.
                Tag = FastListView.SpanRow
            };

            while (it.SubItems.Count <= ColName) it.SubItems.Add("");
            it.SubItems[ColName].Text = row.Heading;

            // A VIRTUAL ListView DEMANDS ONE SUB-ITEM PER COLUMN.
            //
            // Give it fewer and it throws from inside WndProc - "RetrieveVirtual
            // ListItem event needs a list view SubItem for each ListView column"
            // - and it surfaces as a crash dialog when that row is scrolled into
            // view, not when it was built. The heading fills only the first
            // column, so the rest are padded.
            while (it.SubItems.Count < _list.Columns.Count) it.SubItems.Add("");

            if (row.Heading.Length > 0)
                it.Font = new Font("Segoe UI", 12f, FontStyle.Bold);

            return it;
        }

        /// <summary>A country cell with nothing real in it.</summary>
        private static bool Unknown(string cc)
        {
            return string.IsNullOrEmpty(cc) || cc == "??";
        }

        private static int Rank(Row r)
        {
            return !r.Online.HasValue ? 1 : r.Online.Value ? 0 : 2;
        }

        private static int PingKey(Row r)
        {
            return r.Ping > 0 ? r.Ping : int.MaxValue;
        }

        private static int ViewOrder(Row r)
        {
            switch (ViewModes.Of(r.Tags, r.Name))
            {
                case ViewMode.FirstPerson: return 0;
                case ViewMode.VehiclesOnly: return 1;
                case ViewMode.ThirdPerson: return 2;
                default: return 3;
            }
        }

        private void OnRetrieveItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            var rows = _rows;
            if (e.ItemIndex < 0 || e.ItemIndex >= rows.Count)
            {
                e.Item = new ListViewItem("");
                return;
            }

            // ONE BUILD PER ROW PER REPAINT.
            //
            // Windows asks for a row again and again while drawing it - once
            // for the row, then for every column's colours and every column's
            // text - and a virtual list answers each ask by raising this event.
            // Building the row afresh every time came to about thirty builds
            // per visible row, every repaint: the bulk of what made resizing
            // the list, and so opening the filter panel, slow.
            //
            // Kept only until the current message is done, so whatever changes
            // a row before the next paint is always picked up by it.
            var row = rows[e.ItemIndex];
            KeyValuePair<Row, ListViewItem> built;
            if (_paintItems.TryGetValue(e.ItemIndex, out built) && ReferenceEquals(built.Key, row))
            {
                e.Item = built.Value;
                return;
            }

            e.Item = row.IsHeading
                ? HeadingItem(row)
                : BuildItem(row, (e.ItemIndex & 1) == 0 ? RowBandA : RowBandB);

            _paintItems[e.ItemIndex] = new KeyValuePair<Row, ListViewItem>(row, e.Item);
            if (!_paintItemsDropQueued && IsHandleCreated)
            {
                _paintItemsDropQueued = true;
                BeginInvoke((Action)(() => { _paintItems.Clear(); _paintItemsDropQueued = false; }));
            }
        }

        private readonly Dictionary<int, KeyValuePair<Row, ListViewItem>> _paintItems =
            new Dictionary<int, KeyValuePair<Row, ListViewItem>>();
        private bool _paintItemsDropQueued;

        private static readonly Color ExactBand = Color.FromArgb(58, 50, 26);
        private static readonly Color ExactGold = Color.FromArgb(255, 210, 110);
        private Font _exactFont;
        private Font ExactFont { get { return _exactFont ?? (_exactFont = new Font(_list.Font, FontStyle.Bold)); } }

        private ListViewItem BuildItem(Row row)
        {
            return BuildItem(row, RowBandA);
        }

        private ListViewItem BuildItem(Row row, Color band)
        {
            bool fav = _favourites.Contains(row.Endpoint);

            var it = new ListViewItem(new[]
            {
                RefreshGlyph,
                fav ? StarOn : StarOff,
                StreamerMode.Name(row.Name, row.Endpoint),
                row.GameLabel,
                Games.IsZomboid ? "" : row.Version,
                row.StatusText,
                row.Map,
                row.Country,
                PlayersCell(row),
                TagTime(row.Tags),
                row.Ping > 0 ? row.Ping + " ms" : (row.Offline ? "-" : ""),
                Modded(row.Tags) ? "yes" : "",
                ViewModes.Label(ViewModes.Of(row.Tags, row.Name)),
                row.Password ? "Yes" : "No",
                StreamerMode.Address(row.Endpoint),
                ReportGlyph
            })
            {
                UseItemStyleForSubItems = false,
                ToolTipText = "Arrow re-checks this server; star saves it to Favorites; flag reports it"
            };

            // Same rule as the heading: a virtual list needs every column
            // filled, and columns get added over time.
            while (it.SubItems.Count < _list.Columns.Count) it.SubItems.Add("");

            Color body = row.Offline ? RowOffline : RowNormal;
            for (int i = ColName; i < it.SubItems.Count; i++) it.SubItems[i].ForeColor = body;

            it.SubItems[ColReport].ForeColor = FlagColour(row.Endpoint);
            it.SubItems[ColRefresh].ForeColor = Color.FromArgb(120, 150, 190);
            it.SubItems[ColStar].ForeColor = fav
                ? Color.FromArgb(235, 200, 90) : Color.FromArgb(95, 95, 102);
            it.SubItems[ColGame].ForeColor = Games.IsZomboid
                ? ZomboidVersionColour(row.GameLabel, body)
                : row.AppId == A2S.ExperimentalAppId ? Color.FromArgb(255, 170, 80)
                : row.AppId == A2S.StableAppId ? Color.FromArgb(110, 220, 140)
                : body;
            // The server runs another build than the one installed: DayZ would
            // turn the player away after loading, so it shows before they try.
            if (!Games.IsZomboid && BuildDiffersFromInstalled(row))
            {
                it.SubItems[ColGame].ForeColor = BuildMismatch;
                it.SubItems[ColBuild].ForeColor = BuildMismatch;
            }
            it.SubItems[ColPassword].ForeColor = row.Password
                ? Color.FromArgb(225, 175, 90) : Color.FromArgb(110, 110, 118);
            HideForStreamer(it, row);
            it.SubItems[ColStatus].ForeColor =
                !row.Online.HasValue ? Color.FromArgb(120, 120, 128)
                : row.Online.Value ? StatusOn : StatusOff;

            // The server named exactly as searched for: a gold-tinted row with
            // its name in bold gold, so it stands out from the looser matches.
            if (row.Exact)
            {
                band = ExactBand;
                it.SubItems[ColName].ForeColor = ExactGold;
                it.SubItems[ColName].Font = ExactFont;
            }

            it.BackColor = band;
            for (int i = 0; i < it.SubItems.Count; i++) it.SubItems[i].BackColor = band;

            // A launch is settling. The rows go dark grey to say "not now" -
            // last, so it overrides every colour set above, and text only: the
            // banding and the panel behind it are left exactly as they were.
            if (InLaunchCooldown)
                for (int i = 0; i < it.SubItems.Count; i++)
                    it.SubItems[i].ForeColor = RowQuiet;

            return it;
        }

        private void SetRows(List<Row> rows, string keepSelected)
        {
            rows = WithoutMalware(rows);
            // Not on Favorites: those are servers the player chose, whatever
            // they are called, and only being offline puts one at the bottom.
            if (_tab != Tab.Favourites) rows = WithHeadings(rows);

            // NOTHING CHANGED, SO CHANGE NOTHING.
            //
            // A refresh re-renders the whole list every time Steam's count
            // moves, which during a fetch is constantly - and most of those
            // renders produce exactly the same rows in exactly the same order.
            // Rebuilding a virtual ListView repaints every visible row, and
            // that is the flash. If the order is identical, the rows are the
            // same objects and their contents are read on demand, so a redraw
            // is all that is needed.
            if (SameOrder(rows))
            {
                _rows = rows;
                _rowIndex.Clear();
                for (int i = 0; i < rows.Count; i++) _rowIndex[rows[i].Endpoint] = i;
                _list.Invalidate();
                SweepAll(rows);
                return;
            }

            _rows = rows;
            _rowIndex.Clear();
            for (int i = 0; i < rows.Count; i++) _rowIndex[rows[i].Endpoint] = i;

            _rebuildingList = true;
            _list.BeginUpdate();
            try
            {
                _list.SelectedIndices.Clear();
                _list.VirtualListSize = rows.Count;

                int sel;
                if (keepSelected != null && _rowIndex.TryGetValue(keepSelected, out sel))
                {
                    _list.SelectedIndices.Add(sel);

                    // Deliberately NOT EnsureVisible. The list is rebuilt every
                    // time a ping comes back, and scrolling the view to the
                    // selected row each time dragged the player back to it the
                    // moment they tried to look anywhere else. The selection is
                    // kept; where they are looking is left alone.
                }
                else if (rows.Count > 0)
                {
                    _list.SelectedIndices.Add(0);
                }
            }
            catch { }
            finally
            {
                _list.EndUpdate();
                _rebuildingList = false;
            }

            // Now decide ONCE whether anything really changed. If the same
            // server is still selected, the mod panel is already correct and is
            // left completely alone - no clear, no re-query, no flicker.
            var current = SelectedRow;
            _selectedEndpoint = current != null ? current.Endpoint : null;
            if (_selectedEndpoint != _modsShownFor) ShowMods();

            FitNameColumn();

            _lastTopIndex = -1;
            _visTimer.Start();
            SweepAll(rows);
            _list.Invalidate();

            // A server asked for (ShowServerInList) before the list arrived.
            // Given up after a minute, so it can't take the selection away later.
            if (_revealEndpoint != null)
            {
                if (DateTime.UtcNow - _revealAsked > TimeSpan.FromMinutes(1)) _revealEndpoint = null;
                else RevealRow(_revealEndpoint);
            }
        }

        /// <summary>
        /// Scrolls to a server on purpose - used when the player asks to go to
        /// one, never as part of a refresh.
        /// </summary>
        private void ScrollTo(string endpoint)
        {
            int i;
            if (endpoint == null || !_rowIndex.TryGetValue(endpoint, out i)) return;
            if (i < 0 || i >= _list.VirtualListSize) return;
            try { _list.EnsureVisible(i); } catch { }
        }

        private void Redraw(string endpoint)
        {
            int i;
            if (!_rowIndex.TryGetValue(endpoint, out i)) return;
            if (i < 0 || i >= _list.VirtualListSize) return;
            try { _list.RedrawItems(i, i, true); } catch { }
        }

        /// <summary>
        /// Whether a server says it runs mods: DayZ's "mod" tag, Zomboid's
        /// "modded".
        /// </summary>
        private static bool Modded(string tags)
        {
            return Games.IsZomboid ? Zomboid.IsModded(tags) : HasTag(tags, "mod");
        }

        /// <summary>
        /// A Zomboid version in green when it is the version installed here -
        /// the game will not join any other - and amber when it is not.
        /// </summary>
        private static Color ZomboidVersionColour(string version, Color fallback)
        {
            if (string.IsNullOrEmpty(version)) return fallback;
            string mine = Zomboid.LocalVersion;
            if (mine.Length == 0) return fallback;
            return Zomboid.SameVersion(version, mine) ? Color.FromArgb(110, 220, 140)
                                                      : Color.FromArgb(255, 170, 80);
        }

        private static bool HasTag(string tags, string tag)
        {
            if (string.IsNullOrEmpty(tags)) return false;
            return tags.Split(',').Any(t => t.Trim().Equals(tag, StringComparison.OrdinalIgnoreCase));
        }

        private static string TagTime(string tags)
        {
            if (string.IsNullOrEmpty(tags)) return "";
            foreach (var t in tags.Split(','))
            {
                string s = t.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{1,2}:\d{2}$")) return s;
            }
            return "";
        }

        // --------------------------------------------------- community tab ----
        private void StartCommunityQuery()
        {
            ReadFilterUi();

            // THE READY-MADE LIST FIRST. The Beautiful Potato server list is a
            // complete copy of Steam's, rebuilt continuously - downloading it
            // takes seconds and asks Steam nothing. Only the Internet list
            // (Community and Official) comes from it; Recent, Friends and LAN
            // are the player's own and always come from Steam. BUILD INDEX is
            // an explicit request to ask Steam, so it does. See Relay.
            if (KindFor(_tab) == ListKind.Internet && !_buildingIndex && !_relaySkipOnce)
            {
                StartRelayDownload();
                return;
            }
            _relaySkipOnce = false;

            string steam = FindSteam();
            string gameDir = AnyGameDir(steam);

            if (gameDir == null)
            {
                _status.Text = "Cannot find " + Games.Name + ", so the server browser is unavailable.";
                return;
            }

            if (!_steamReady)
            {
                _steamReady = SteamServerList.TryInit(gameDir, Log);
                if (!_steamReady)
                {
                    // "Is Steam running?" is the wrong question when Steam is
                    // running as administrator and we are not: Windows will not
                    // let the two talk, and no amount of restarting Steam helps
                    // until the levels match. See Elevation.
                    string mismatch = Elevation.Mismatch();
                    Log(Elevation.Describe());

                    _status.Text = mismatch != null
                        ? "Steam and the launcher are not running at the same level - see the message."
                        : "Steam is not running, so the master server list is unavailable.";

                    MessageBox.Show(
                        mismatch ?? ("The community browser needs Steam running."
                                     + Environment.NewLine + Environment.NewLine
                                     + "Start Steam, then press REFRESH."),
                        mismatch != null ? "Steam cannot be reached" : "Steam not available",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            var kind = KindFor(_tab);

            _appQueue = new Queue<SweepPass>();
            foreach (uint a in AppsForQuery)
                _appQueue.Enqueue(new SweepPass(a, BuildLabel(a)));

            _merged.Clear();
            _mergedKeys.Clear();
            _deepSweepQueued = false;
            _retryWaitTicks = 0;
            _pollRetries = 0;

            // The saved list is carried into the new one, so a refresh never
            // empties what is on screen. Not on LAN, where a server is a test
            // copy that is started and stopped all day: carried over, every
            // server ever run stayed listed for good, and a refresh looked
            // like it did nothing. The LAN probe re-asks the saved ones itself
            // and keeps whichever still answer.
            if (kind != ListKind.Lan)
                foreach (var srv in _cache)
                    if (_mergedKeys.Add(srv.Endpoint)) _merged.Add(srv);

            var pass = _appQueue.Dequeue();
            uint app = pass.App;

            var steamFilters = FiltersFor(pass, kind);
            _lastSteamFilterKey = SteamFilterKey(steamFilters);

            _browser.Clear();
            if (_merged.Count == 0)
                _status.Text = "Asking Steam for the " + TabName(_tab).ToLower() + " list ("
                             + BuildLabel(app) + ")...";

            Log("Query: " + kind + ", app " + app + (steamFilters.Count == 0 ? ", no filters"
                : ", " + string.Join(", ", steamFilters.Select(f => f.Key + "=" + f.Value).ToArray())));

            if (kind == ListKind.Lan) StartLanProbe(_cache, _scanNetworkNext);
            _scanNetworkNext = false;

            if (!SteamServerList.Start(kind, app, steamFilters))
            {
                _status.Text = "Steam refused the server list request.";
                return;
            }
            _appendWhileLoading = true;
            _pollPass = pass;
            _pollApp = app;
            _pollTicks = 0;
            _stableTicks = 0;
            _lastRawCount = -1;
            _pollKind = kind;

            _pollTimer.Interval = PollingSmallList ? SmallListPollMs : InternetPollMs;
            _pollTimer.Start();
        }

        private int _pollTicks;

        // ------------------------------------------- the ready-made list --

        /// <summary>Set to go straight to Steam on the next query - the service just failed.</summary>
        private bool _relaySkipOnce;
        private bool _relayBusy;


        /// <summary>
        /// Opens the Steam session, so Steam shows the game being browsed.
        ///
        /// Asking Steam for the server list used to be what opened it. With the
        /// list downloaded instead - or a recent one reused - nothing else
        /// would until a mod was touched, and Steam stopped showing the game.
        /// So it is opened as soon as the launcher is up, whatever the list does.
        /// </summary>
        private void EnsureSteamSession()
        {
            if (_steamReady) return;
            string gameDir = AnyGameDir(FindSteam());
            if (gameDir != null) _steamReady = SteamServerList.TryInit(gameDir, Log);
        }

        /// <summary>
        /// The Steam session was let go (see SteamWorkshop.Release) and may be
        /// opened again: opens it, and binds the server browser to it.
        /// </summary>
        internal void ReconnectSteam()
        {
            if (_closing) return;
            _steamReady = false;
            EnsureSteamSession();
            Log(_steamReady ? "Steam: back on " + Games.Name + "."
                            : "Steam: could not reconnect yet - it will on the next refresh.");
        }

        /// <summary>A line in this window's log from another window (the Mod Manager).</summary>
        internal void LogFromElsewhere(string line)
        {
            if (_closing) return;
            if (InvokeRequired) { try { BeginInvoke((Action)(() => Log(line))); } catch { } }
            else Log(line);
        }

        private void StartRelayDownload()
        {
            if (_relayBusy) return;
            _relayBusy = true;

            EnsureSteamSession();
            FetchFlags();

            string key = CacheKey;
            var apps = new HashSet<uint>(AppsForQuery);
            if (_cache.Count == 0) _status.Text = "Downloading the server list...";

            System.Threading.Tasks.Task.Run(() =>
            {
                var seen = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                DateTime built;
                string problem;
                List<BrowserServer> list = null;
                try { list = Relay.TryList(seen, out built, out problem); }
                catch (Exception ex) { problem = ex.Message; built = DateTime.MinValue; }

                try { BeginInvoke((Action)(() => OnRelayList(list, seen, built, problem, key, apps))); }
                catch (InvalidOperationException) { }
            });
        }

        private Label _incognito;
        private Label _playersLabel;
        private Panel _playersChip;
        private readonly ToolTip _playersTip = new ToolTip();

        /// <summary>
        /// "12,345 playing DayZ" in the bottom bar: the players every server in
        /// the service's list reports, both builds, every tab. Added up from
        /// the list just downloaded - nothing more is asked for. Servers the
        /// service caught claiming players who are not there are already left
        /// out of that list. Steam's own list (the fallback) is not counted:
        /// it still holds those fakes, so the last figure stays instead.
        /// </summary>
        private void ShowPlayersOnline(List<BrowserServer> list, DateTime builtUtc)
        {
            _stats = ServerStats.From(list, builtUtc);
            _playersShownUtc = DateTime.UtcNow;
            ShowPlayersOnline(_stats.Players, _stats.WithPlayers, builtUtc);
        }

        /// <summary>The last list added up - the queue in the bottom bar, and STATS. Null until there is one.</summary>
        private ServerStats _stats;

        /// <summary>When a downloaded list last set the figure - the saved copy read at start-up must not overwrite it.</summary>
        private DateTime _playersShownUtc = DateTime.MinValue;

        /// <summary>
        /// At start-up, whatever the tab: the figure from the copy of the list
        /// kept last time, if it is recent - the list itself is only
        /// downloaded on the COMMUNITY and OFFICIAL tabs.
        /// </summary>
        private void ShowSavedPlayersOnline()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                DateTime saved;
                var list = Relay.TrySavedList(out saved);
                if (list == null) return;
                var stats = ServerStats.From(list, saved);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (_closing || _playersShownUtc != DateTime.MinValue) return;
                        _stats = stats;
                        ShowPlayersOnline(stats.Players, stats.WithPlayers, saved);
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        private void ShowPlayersOnline(long players, int servers, DateTime builtUtc)
        {
            _serverPlayers = players;
            _serverCount = servers;
            _serverPlayersBuilt = builtUtc;
            RenderPlayersOnline();
        }

        // The two figures in the bottom bar: Steam's count of everyone with the
        // game open (see SteamPlayerCount, asked every SteamPlayersEvery), and
        // the players on listed servers (from the server list). -1 = not known.
        private long _serverPlayers = -1, _steamPlayers = -1;
        private int _serverCount;
        private DateTime _serverPlayersBuilt, _steamPlayersAt;
        private string _steamPlayersParts = "";
        private static readonly TimeSpan SteamPlayersEvery = TimeSpan.FromMinutes(5);
        private readonly System.Windows.Forms.Timer _steamPlayersTimer = new System.Windows.Forms.Timer();
        private bool _steamPlayersBusy;

        /// <summary>Asks Steam how many have the game running (DayZ: Stable and Experimental), in the background.</summary>
        private void FetchSteamPlayers()
        {
            if (_steamPlayersBusy || _closing) return;
            _steamPlayersBusy = true;
            var apps = Games.IsZomboid
                ? new[] { new KeyValuePair<string, uint>("", Zomboid.AppId) }
                : new[] { new KeyValuePair<string, uint>("Stable", (uint)A2S.StableAppId),
                          new KeyValuePair<string, uint>("Experimental", (uint)A2S.ExperimentalAppId) };

            System.Threading.Tasks.Task.Run(() =>
            {
                long total = -1;
                var parts = new List<string>();
                foreach (var app in apps)
                {
                    long n = SteamPlayerCount.Fetch(app.Value);
                    if (n < 0) continue;
                    total = Math.Max(0, total) + n;
                    if (app.Key.Length > 0) parts.Add(app.Key + " " + n.ToString("N0"));
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _steamPlayersBusy = false;
                        if (_closing || total < 0) return;      // keep the last figure
                        _steamPlayers = total;
                        _steamPlayersAt = DateTime.Now;
                        _steamPlayersParts = parts.Count > 1 ? " (" + string.Join(", ", parts) + ")" : "";
                        RenderPlayersOnline();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>"33,715 playing DayZ · 22,104 on servers" - or whichever of the two is known.</summary>
        private void RenderPlayersOnline()
        {
            if (_steamPlayers < 0 && _serverPlayers < 0) return;

            if (_steamPlayers >= 0 && _serverPlayers >= 0)
                _playersLabel.Text = _steamPlayers.ToString("N0") + " playing " + Games.Name
                                   + "  ·  " + _serverPlayers.ToString("N0") + " on servers";
            else if (_steamPlayers >= 0)
                _playersLabel.Text = _steamPlayers.ToString("N0") + " playing " + Games.Name;
            else
                _playersLabel.Text = _serverPlayers.ToString("N0") + " on " + Games.Name + " servers";

            // The queue for the tab on screen: OFFICIAL counts Bohemia's
            // servers' queues, COMMUNITY everyone else's, other tabs all.
            string queueWhose;
            long queue = QueueForTab(out queueWhose);
            if (queue >= 0) _playersLabel.Text += "  ·  " + queue.ToString("N0") + " in queue";

            var tip = new List<string>();
            if (queue >= 0)
                tip.Add(queue.ToString("N0") + " in queue: players waiting to get into " + queueWhose
                        + " that are full, as the servers report it. They aren't counted in \"on servers\".");
            if (_steamPlayers >= 0)
                tip.Add(_steamPlayers.ToString("N0") + " playing" + _steamPlayersParts + ": everyone with " + Games.Name
                        + " running, as Steam counts it - in the menu, in a queue and offline too ("
                        + _steamPlayersAt.ToString("HH:mm") + ", updated every " + (int)SteamPlayersEvery.TotalMinutes + " minutes).");
            if (_serverPlayers >= 0)
                tip.Add(_serverPlayers.ToString("N0") + " on " + _serverCount.ToString("N0")
                        + " listed servers, as the servers report it (" + _serverPlayersBuilt.ToLocalTime().ToString("HH:mm")
                        + "). Every build and tab; servers caught claiming players who aren't there are left out."
                        + " Updated with the server list on every refresh.");
            _playersTip.SetToolTip(_playersLabel, string.Join("\r\n\r\n", tip));

            _playersChip.Width = TextRenderer.MeasureText(_playersLabel.Text, _playersLabel.Font).Width + 20 + _playersChip.Padding.Left;
            _playersChip.Visible = true;
        }

        /// <summary>
        /// Players waiting in queues on the servers of the tab on screen -
        /// Official or Community; every server on the other tabs. -1 when no
        /// list has been added up yet, or for Project Zomboid (no queue).
        /// </summary>
        private long QueueForTab(out string whose)
        {
            whose = "servers";
            if (_stats == null || Games.IsZomboid) return -1;
            if (_tab == Tab.Official) { whose = "Official servers"; return _stats.QueueOfficial; }
            if (_tab == Tab.Community) { whose = "Community servers"; return _stats.QueueCommunity; }
            whose = "servers (Official and Community)";
            return _stats.Queue;
        }

        private void OnRelayList(List<BrowserServer> list, Dictionary<string, long> seen, DateTime built,
                                 string problem, string key, HashSet<uint> apps)
        {
            _relayBusy = false;
            if (_closing) return;

            if (list == null)
            {
                Log("Couldn't reach the Beautiful Potato server list (" + problem + ") - getting servers "
                    + "from Steam instead, which can take a few minutes.");
                _relaySkipOnce = true;
                if (key == CacheKey) StartCommunityQuery();
                return;
            }
            if (problem != null && problem.StartsWith(Relay.SavedCopy))
                Log("Couldn't reach the Beautiful Potato server list - showing the copy saved from it "
                    + built.ToLocalTime().ToString("HH:mm") + "; it's asked again on the next refresh.");

            ShowPlayersOnline(list, built);

            // DayZ's list holds both builds; this tab may want only one.
            var mine = list.Where(s => apps.Contains(s.AppId)).ToList();

            // NEVER LOSE A SERVER THE PLAYER CHOSE. The download leaves out
            // entries the service judged fabricated or unnamed, and a favourite
            // or an address the player un-flagged in Settings is exactly the
            // kind of server they expect to see regardless. Anything like that
            // missing from the download keeps the entry it had before.
            var have = new HashSet<string>(mine.Select(s => s.Endpoint), StringComparer.OrdinalIgnoreCase);
            List<BrowserServer> before;
            if (_caches.TryGetValue(key, out before))
                foreach (var s in before)
                {
                    if (have.Contains(s.Endpoint)) continue;
                    bool chosen = _favourites.Contains(s.Endpoint)
                               || _allowed.Contains(s.Host ?? "")
                               || _allowed.Contains(BrowserFilters.Subnet24(s.Host));
                    if (!chosen) continue;
                    mine.Add(s);
                    have.Add(s.Endpoint);
                }

            // A favourite in neither list - dropped by an earlier download -
            // comes back from the favourite itself; the live query fills in
            // its map, players and build within seconds.
            foreach (string ep in _favourites)
            {
                if (have.Contains(ep)) continue;
                var e = MakeEntryFromEndpoint(ep);
                if (e == null) continue;
                mine.Add(new BrowserServer { Name = e.Name, Host = e.Host, Port = e.Port });
                have.Add(ep);
            }
            foreach (var s in mine)
            {
                long t;
                if (seen.TryGetValue(s.Endpoint, out t)) _lastSeen[s.Endpoint] = t;
            }

            _caches[key] = mine;
            _cacheTimes[key] = DateTime.Now;
            _indexByEndpoint.Clear();
            _indexMapList = null;
            ServerStore.SaveList(key, mine, _lastSeen);

            Log("Server list updated: " + mine.Count.ToString("N0") + " servers (as of "
                + built.ToLocalTime().ToString("HH:mm") + ").");

            if (key == CacheKey && IsSteamTab(_tab))
            {
                _appendWhileLoading = false;
                _lastShownCount = RenderFromCache();
                UpdateStatus(null);
            }

            // A new list can change the answer; ask again for what is picked.
            AskRelaySearch(true);

            if (key == CacheKey && IsSteamTab(_tab)) FinishSearch(true);
        }

        // ------------------------------------------------ mods, asked for --
        //
        // The mod filter and the game mode buttons are answered by the server
        // list service, from every server's mods and description - so a mod
        // filter finds every server running it at once, not only those read
        // here so far. Only the question goes out and only the matches come
        // back: a few KB, where every server's mods and descriptions were
        // 3.9 MB for DayZ, downloaded on every refresh whether used or not.
        //
        // Servers read here (the sweep, a click) still count as well, so a
        // service that cannot be reached leaves the filters working as before.

        /// <summary>Servers the service says run every picked mod / claim every picked mode; null when not answered.</summary>
        private volatile HashSet<string> _relayModMatches, _relayModeMatches;

        /// <summary>The question each answer above is for, and the one being asked.</summary>
        private string _relayModKey = "", _relayModeKey = "", _relayModAsking, _relayModeAsking;

        private static string SearchKey(IEnumerable<string> terms)
        {
            return string.Join("\n", terms.Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0)
                                          .Distinct().OrderBy(t => t, StringComparer.Ordinal));
        }

        /// <summary>
        /// Asks the service about the mods and game modes picked, if it has not
        /// answered that already (or <paramref name="again"/>: the list changed).
        /// An answer for an older choice is dropped at once, so it can never
        /// show servers for something no longer picked.
        /// </summary>
        private void AskRelaySearch(bool again = false)
        {
            // Start-up restoring the saved filters: asked once it is done and
            // the window is up - see RestoreFilterUi.
            if (_restoringFilters) return;

            string modKey = SearchKey(_filters.RequiredMods);
            string modeKey = SearchKey(_filters.GameModes);

            if (modKey != _relayModKey) { _relayModMatches = null; _relayModKey = ""; }
            if (modeKey != _relayModeKey) { _relayModeMatches = null; _relayModeKey = ""; }

            if (modKey.Length > 0 && (again || _relayModMatches == null) && _relayModAsking != modKey)
                AskRelay(modKey, _filters.RequiredMods.ToList(), true);
            if (modeKey.Length > 0 && (again || _relayModeMatches == null) && _relayModeAsking != modeKey)
                AskRelay(modeKey, _filters.GameModes.ToList(), false);
        }

        private void AskRelay(string key, List<string> terms, bool mods)
        {
            if (mods) _relayModAsking = key; else _relayModeAsking = key;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string problem = null;
                HashSet<string> found = null;
                try { found = mods ? Relay.Search(terms, null, out problem) : Relay.Search(null, terms, out problem); }
                catch (Exception ex) { problem = ex.Message; }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (mods) { if (_relayModAsking == key) _relayModAsking = null; }
                        else if (_relayModeAsking == key) _relayModeAsking = null;
                        if (_closing) return;

                        // Only if it is still what is picked.
                        string now = mods ? SearchKey(_filters.RequiredMods) : SearchKey(_filters.GameModes);
                        if (now != key) return;

                        string what = string.Join(" + ", terms);
                        if (found == null)
                        {
                            Log("Couldn't ask the server list for " + (mods ? "mods " : "game modes ") + what
                                + " (" + problem + ") - showing the servers read here so far.");
                            return;
                        }
                        if (mods) { _relayModMatches = found; _relayModKey = key; }
                        else { _relayModeMatches = found; _relayModeKey = key; }
                        Log(found.Count.ToString("N0") + " server(s) " + (mods ? "run " : "claim ") + what + ".");
                        if (IsSteamTab(_tab)) RenderFromCache();
                        UpdateStatus(null);
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>The commonest mods across every listed server, for the picker; null until fetched.</summary>
        private volatile List<KeyValuePair<string, int>> _relayModPicker;
        private DateTime _relayModPickerAsked = DateTime.MinValue;
        private bool _relayModPickerBusy;

        /// <summary>
        /// Fetches the picker's mod list when the filter panel is open, at
        /// most every half hour - a few bytes when unchanged.
        /// </summary>
        private void FetchModPicker()
        {
            if (_relayModPickerBusy || DateTime.UtcNow - _relayModPickerAsked < TimeSpan.FromMinutes(30)) return;
            _relayModPickerBusy = true;
            _relayModPickerAsked = DateTime.UtcNow;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<KeyValuePair<string, int>> mods = null;
                try { mods = Relay.TryModIndex(); }
                catch { }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _relayModPickerBusy = false;
                        if (_closing || mods == null || mods.Count == 0) return;
                        _relayModPicker = mods;
                        FillModChoices();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>
        /// Ticks left to wait before asking again for a pass that came back
        /// empty, and how many times the current pass has been re-asked.
        /// </summary>
        private int _retryWaitTicks;
        private int _pollRetries;

        /// <summary>
        /// STEAM RATIONS SERVER-LIST REQUESTS, and a Zomboid sweep hits the ration.
        ///
        /// Measured 3 October 2026: the first four requests of a sweep are
        /// answered, then roughly one in every 40-50 seconds; the rest are
        /// turned away within a second or two and look exactly like an empty
        /// answer. They are not empty - "b*" and "c*", refused inside the
        /// sweep, returned 1,538 and 1,172 servers asked on their own a minute
        /// later, and the requests straight after those were refused again.
        ///
        /// So a pass that comes back empty is asked again after a pause long
        /// enough for the ration to come round: about 20 seconds, then 40.
        /// A sweep therefore takes minutes rather than seconds, but it runs in
        /// the background with the list already usable.
        /// </summary>
        private static readonly int[] RetryAfterTicks = { 29, 57 };   // ~20 s, ~40 s at InternetPollMs

        /// <summary>
        /// Name slices on an ordinary Zomboid refresh. Fewer than DayZ's maps,
        /// because every one spends Steam's ration - which the player's own
        /// SEARCH needs too. BUILD INDEX still takes them all.
        /// </summary>
        private const int SlicesPerRefresh = 6;
        private ListKind _pollKind = ListKind.Internet;

        // ------------------------------------------------ localhost on LAN --
        //
        // Steam's LAN list is a broadcast, and a server running on this same
        // machine often never answers it - so the player's own test server,
        // the one they most want to join, was missing from the LAN tab. Every
        // LAN refresh therefore also:
        //   - asks THIS PC directly: every port a DayZ server process here
        //     holds, and the common query ports (LocalServers.CommonQueryPorts)
        //     - well under a second, since loopback refuses a closed port at once;
        //   - re-asks each server the saved LAN list has on another PC, so one
        //     found by REFRESH NETWORK stays listed for as long as it is up;
        //   - with REFRESH NETWORK, asks every address on the home network on
        //     the same common ports (LocalServers.ScanNetwork).
        // The list waits for this before it calls itself finished.

        private volatile List<BrowserServer> _localhost = new List<BrowserServer>();
        private volatile bool _lanProbeBusy;
        private volatile bool _lanProbeNetwork;
        private int _lanProbeGen;

        /// <summary>Set by REFRESH NETWORK: the next LAN refresh scans the network too.</summary>
        private bool _scanNetworkNext;

        private void RefreshNetwork()
        {
            if (_tab != Tab.Lan) return;
            _scanNetworkNext = true;
            var picked = SelectedRow;
            RefreshCurrent(true);
            RefreshOneRow(SelectedRow ?? picked, true);
        }

        private void StartLanProbe(List<BrowserServer> saved, bool network)
        {
            int gen = ++_lanProbeGen;
            _localhost = new List<BrowserServer>();
            _lanJoined = ServerStore.LoadLanJoined();
            _lanJoinedShown.Clear();
            _lanProbeBusy = true;
            _lanProbeNetwork = network;

            int[] ports = Games.IsZomboid ? new[] { Zomboid.DefaultPort } : LocalServers.CommonQueryPorts;
            var elsewhere = (saved ?? new List<BrowserServer>())
                .Where(x => x.QueryPort > 0 && !LocalServers.IsThisMachine(x.Host))
                .GroupBy(x => x.Host + ":" + x.QueryPort).Select(g => g.First()).ToList();

            System.Threading.Tasks.Task.Run(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var here = new List<LocalServer>();
                var others = new List<LocalServer>();
                List<string> networks = null;
                try
                {
                    here = LocalServers.FindQuick(ports);

                    var still = new System.Collections.Concurrent.ConcurrentBag<LocalServer>();
                    System.Threading.Tasks.Parallel.ForEach(elsewhere,
                        new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 16 }, x =>
                        {
                            var info = A2S.GetInfoAt(x.Host, x.QueryPort, 800);
                            if (info != null && info.Online)
                                still.Add(new LocalServer { Host = x.Host, QueryPort = x.QueryPort,
                                                            GamePort = info.GamePort > 0 ? info.GamePort : x.Port,
                                                            Info = info });
                        });
                    others.AddRange(still);

                    if (network) others.AddRange(LocalServers.ScanNetwork(ports, out networks));
                }
                catch { }

                // A Zomboid server's query port is its game port.
                if (Games.IsZomboid)
                    foreach (var x in here.Concat(others))
                        if (x.Info.GamePort <= 0) x.GamePort = x.QueryPort;

                var all = here.Concat(others)
                              .GroupBy(x => x.Host + ":" + x.GamePort).Select(g => g.First()).ToList();
                if (gen != _lanProbeGen) return;

                _localhost = all.Select(x => new BrowserServer
                {
                    Name = x.Info.Name,
                    Map = x.Info.Map,
                    Host = x.Host,
                    Port = x.GamePort,
                    QueryPort = x.QueryPort,
                    Players = x.Info.Players,
                    MaxPlayers = x.Info.MaxPlayers,
                    Ping = Math.Max(0, x.Info.PingMs),
                    AppId = (uint)x.Info.AppId,
                    Password = x.Info.Password,
                    Tags = x.Info.Keywords ?? ""
                }).ToList();
                _lanProbeBusy = false;

                long ms = watch.ElapsedMilliseconds;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (_closing) return;
                        Func<IEnumerable<LocalServer>, string> names = list => string.Join(", ",
                            list.OrderBy(x => x.Host).ThenBy(x => x.GamePort)
                                .Select(x => (x.Host == "127.0.0.1" ? "" : x.Host + ":") + x.GamePort
                                             + " \"" + x.Info.Name + "\"").ToArray());

                        Log("This PC, query ports " + (Games.IsZomboid ? Zomboid.DefaultPort.ToString()
                                                                       : LocalServers.CommonPortsText)
                            + " and any held by a server process: "
                            + (here.Count == 0 ? "no server answering." : names(here) + "."));
                        if (network)
                        {
                            var scanned = others.Where(o => !elsewhere.Any(e => e.Host == o.Host
                                                                              && e.QueryPort == o.QueryPort)).ToList();
                            Log(networks == null || networks.Count == 0
                                ? "Network scan: this PC is not on a home network (10.x, 172.16-31.x or 192.168.x)."
                                : "Network scan of " + string.Join(", ", networks.ToArray()) + " on the same ports ("
                                  + (ms / 1000.0).ToString("0.0") + " s): "
                                  + (others.Count == 0 ? "no servers found." : names(others) + "."));
                        }
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>
        /// The Steam LAN list plus any local server it did not already have.
        /// A server Steam DID find arrives under the machine's LAN address, so
        /// a match on game port and name counts as the same server.
        /// </summary>
        private static List<BrowserServer> AddLocalhost(List<BrowserServer> steam, uint app,
                                                        List<BrowserServer> local)
        {
            if (local == null || local.Count == 0) return steam;
            var all = new List<BrowserServer>(steam ?? new List<BrowserServer>());
            foreach (var s in local)
            {
                if (s.AppId != 0 && app != 0 && s.AppId != app) continue;   // other build's pass
                if (all.Any(x => x.Endpoint == s.Endpoint
                              || (x.Port == s.Port && string.Equals(x.Name, s.Name, StringComparison.Ordinal))))
                    continue;
                all.Add(s);
            }
            return all;
        }

        private List<BrowserServer> AddLocalhost(List<BrowserServer> steam, uint app)
        {
            return AddLocalhost(steam, app, _localhost);
        }

        // ------------------------------------------- LAN servers joined --

        /// <summary>The recently joined LAN servers, read when a LAN refresh starts.</summary>
        private List<BrowserServer> _lanJoined = new List<BrowserServer>();

        /// <summary>Joined servers already listed as offline this refresh - see AddLanJoined.</summary>
        private readonly HashSet<string> _lanJoinedShown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A server on the player's own network goes on the LAN tab's joined list.</summary>
        private static void RememberLanJoin(Row srv, ServerInfo live)
        {
            if (srv == null || !LocalServers.IsHomeAddress(srv.Host)) return;
            bool told = live != null && live.Online;
            ServerStore.RememberLanJoin(new BrowserServer
            {
                Host = srv.Host,
                Port = srv.Port,
                QueryPort = srv.QueryPort,
                AppId = (uint)(told ? live.AppId : srv.AppId),
                Name = told && !string.IsNullOrEmpty(live.Name) ? live.Name : srv.Name,
                Map = told && !string.IsNullOrEmpty(live.Map) ? live.Map : srv.Map
            });
        }

        /// <summary>
        /// The LAN list plus every recently joined LAN server it does not have,
        /// marked offline. Only once this PC and the network have been asked
        /// (the probe is done), so a server merely slow to answer is not shown
        /// offline first. One the list already has under another address - a
        /// local server Steam reports by the PC's LAN address - counts as the
        /// same server when the game port matches and the name or the machine does.
        /// </summary>
        private List<BrowserServer> AddLanJoined(List<BrowserServer> list, uint app)
        {
            if (_lanJoined.Count == 0) return list;
            var all = new List<BrowserServer>(list);
            foreach (var j in _lanJoined)
            {
                if (j.AppId != 0 && app != 0 && j.AppId != app) continue;   // other build's pass
                bool here = LocalServers.IsThisMachine(j.Host);
                if (all.Any(x => x.Endpoint == j.Endpoint
                              || (x.Port == j.Port && (string.Equals(x.Name, j.Name, StringComparison.Ordinal)
                                                       || (here && LocalServers.IsThisMachine(x.Host))))))
                    continue;

                all.Add(new BrowserServer
                {
                    Host = j.Host, Port = j.Port, QueryPort = j.QueryPort, AppId = j.AppId,
                    Name = j.Name, Map = j.Map, Offline = true
                });

                // An earlier answer would otherwise show it as up. Dropped once
                // per refresh, so a fresh check of the row is not undone.
                if (_lanJoinedShown.Add(j.Endpoint)) _live.Remove(j.Endpoint);
            }
            return all;
        }

        // ----------------------------------------------- the 10,000 cap ----
        //
        // Steam truncates ANY ONE request at 10,000 servers, and DayZ has far
        // more than that. Nothing can raise the cap - but it applies per
        // REQUEST, so several narrower requests together reach past it.
        //
        // MEASURED, 20 September 2026, against the live master list:
        //
        //     one plain query .................  4,997 servers with details
        //     plus per-map queries ............  9,644   (+4,647)
        //     plus populated-only .............  12,337  (+2,693)
        //     plus modded .....................  12,597    (+260)
        //     plus first-person ...............  18,502  (+5,905)
        //
        // Nearly four times the servers, out of the same list Steam was already
        // willing to give - it simply will not give it all at once.
        //
        // The extra passes only run when the plain query actually hits the cap,
        // so a narrow search still finishes in one round trip.
        private struct SweepPass
        {
            public uint App;
            public string Label;

            /// <summary>The map this pass asked for, or null for a tag pass.</summary>
            public string Map;

            /// <summary>Narrowing added on top of the player's own filters.</summary>
            public List<KeyValuePair<string, string>> Extra;

            public SweepPass(uint app, string label, params string[] keyValuePairs)
            {
                App = app;
                Label = label;
                Map = null;
                Extra = new List<KeyValuePair<string, string>>();
                for (int i = 0; i + 1 < keyValuePairs.Length; i += 2)
                {
                    Extra.Add(new KeyValuePair<string, string>(keyValuePairs[i], keyValuePairs[i + 1]));
                    if (keyValuePairs[i] == "map") Map = keyValuePairs[i + 1];
                }
            }
        }

        private Queue<SweepPass> _appQueue = new Queue<SweepPass>();
        private readonly List<BrowserServer> _merged = new List<BrowserServer>();
        private readonly HashSet<string> _mergedKeys = new HashSet<string>();
        private SweepPass _pollPass;
        private uint _pollApp;

        /// <summary>Set once the extra passes are queued, so they are queued once.</summary>
        private bool _deepSweepQueued;

        /// <summary>
        /// Coming within a whisker of Steam's 10,000 means the list was cut short.
        /// </summary>
        private const int NearlyCapped = 9900;

        /// <summary>
        /// The extra requests to make when the plain one came back truncated.
        ///
        /// The three tag passes come first because they contributed the most in
        /// the measurement above, so a sweep the player cuts short has still
        /// gained the most it could. Then the maps.
        ///
        /// HOW MANY MAPS
        ///   An ordinary refresh takes a SLICE of the known maps - all of them
        ///   would take twenty minutes and nobody wants that on every refresh.
        ///   The slice moves on each time, so consecutive refreshes cover
        ///   different maps and the index fills in over a few sessions. BUILD
        ///   INDEX takes the lot in one go for a player who wants it now.
        ///
        /// WHERE THE MAPS COME FROM
        ///   Servers already seen, remembered permanently in maps.txt. DayZ
        ///   gains community maps constantly and a hard-coded list would be
        ///   wrong within a month - and several names guessed by hand returned
        ///   nothing at all, which is a wasted round trip every single refresh.
        /// </summary>
        private List<SweepPass> DeepSweepPasses(uint app, bool everyMap)
        {
            if (Games.IsZomboid) return ZomboidSweepPasses(app, everyMap);

            var passes = new List<SweepPass>
            {
                // Since 1.30 the no3rd tag marks third-person servers (see
                // ViewModes). Either way it splits the list, which is all a
                // sweep pass needs.
                new SweepPass(app, "no3rd-tag",    "gametagsand", "no3rd"),
                new SweepPass(app, "populated",    "empty",       "1"),
                new SweepPass(app, "modded",       "gametagsand", "mod")
            };

            var maps = KnownMaps();

            // Maps Steam has twice told us nothing about. They are REAL maps
            // with real servers on them - Steam's map filter simply does not
            // match what those servers report - so asking again is a round trip
            // that reliably returns zero. They stay in the index; they just
            // stop costing time on every build.
            var barren = ServerStore.BarrenMaps();
            if (barren.Count > 0)
            {
                int was = maps.Count;
                maps = maps.Where(m => !barren.Contains(m)).ToList();
                if (was != maps.Count)
                    Log("  Skipping " + (was - maps.Count)
                        + " map(s) that have returned nothing twice running.");
            }

            if (maps.Count == 0) return passes;

            int take = everyMap ? maps.Count : Math.Min(MapsPerRefresh, maps.Count);

            for (int i = 0; i < take; i++)
            {
                string map = maps[(_mapCursor + i) % maps.Count];
                passes.Add(new SweepPass(app, "map " + map, "map", map));
            }

            // ASKING TWICE IS NOT WASTED.
            //
            // Steam does not return the same servers for the same query. Asked
            // for chernarusplus three times in a row it returned 3701, 3702 and
            // 3702 servers - but the second run added 289 the first had never
            // mentioned, and the third another 223. It hands back a slice, not
            // the list, and the slice moves.
            //
            // So a build repeats the busiest maps. Diminishing, but real, and
            // it is the only thing that actually works: combining a map with a
            // second filter - no3rd, full, mod - returns ZERO from Steam, so
            // there is no cleverer query to write. The index fills by asking
            // again, which is also why rebuilding it is worth doing.
            if (everyMap)
            {
                int busiest = Math.Min(MapsToRepeat, maps.Count);
                for (int pass = 2; pass <= RepeatBusiestMaps; pass++)
                    for (int i = 0; i < busiest; i++)
                        passes.Add(new SweepPass(app, "map " + maps[i] + " (again #" + pass + ")",
                                                 "map", maps[i]));
            }

            // Where the next ordinary refresh picks up.
            _mapCursor = maps.Count == 0 ? 0 : (_mapCursor + take) % maps.Count;
            return passes;
        }

        /// <summary>
        /// Project Zomboid's way past the cap. Its tag and map filters return
        /// nothing from Steam, but the name filter works, so the list is asked
        /// for one leading character at a time - see Zomboid.NameSlices.
        ///
        /// Populated servers first: those are the ones a player is looking
        /// for, and on its own that pass reached 9,884 servers with players
        /// where the plain request found 1,842. Then the name slices - a share
        /// of them on an ordinary refresh, moving on each time, and all of them
        /// for BUILD INDEX, the same arrangement DayZ's maps use.
        /// </summary>
        private List<SweepPass> ZomboidSweepPasses(uint app, bool everySlice)
        {
            var passes = new List<SweepPass> { new SweepPass(app, "populated", "empty", "1") };

            var slices = Zomboid.NameSlices;
            int take = everySlice ? slices.Length : Math.Min(SlicesPerRefresh, slices.Length);
            for (int i = 0; i < take; i++)
            {
                string slice = slices[(_mapCursor + i) % slices.Length];
                passes.Add(new SweepPass(app, "names " + slice, "name_match", slice));
            }

            _mapCursor = (_mapCursor + take) % slices.Length;
            return passes;
        }

        /// <summary>
        /// Every map ever seen, busiest first.
        ///
        /// Busiest first matters because a partial sweep is the normal case:
        /// the maps carrying thousands of servers are the ones the cap is
        /// hiding, and they should be asked about before a map with four.
        /// </summary>
        private List<string> KnownMaps()
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (string m in ServerStore.LoadKnownMaps())
                counts[m] = 0;

            foreach (var srv in _cache)
            {
                string m = (srv.Map ?? "").Trim();
                if (m.Length == 0) continue;
                int n;
                counts[m] = counts.TryGetValue(m, out n) ? n + 1 : 1;
            }

            return counts.OrderByDescending(k => k.Value)
                         .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                         .Select(k => k.Key)
                         .ToList();
        }

        /// <summary>Maps asked about on an ordinary refresh, before the cursor moves on.</summary>
        private const int MapsPerRefresh = 12;

        /// <summary>How many of the busiest maps a full build asks about repeatedly.</summary>
        private const int MapsToRepeat = 6;

        /// <summary>Total times a build asks about those maps. Measured: run 2
        /// found 289 servers run 1 missed, run 3 another 223.</summary>
        private const int RepeatBusiestMaps = 3;

        private int _mapCursor;

        /// <summary>Set by BUILD INDEX: this sweep takes every known map.</summary>
        private bool _buildingIndex;

        /// <summary>What one pass of a sweep actually brought back.</summary>
        private sealed class PassResult
        {
            public string Label;
            public string Map;      // null for the tag passes
            public int Returned;
            public int New;
        }

        private readonly List<PassResult> _sweepResults = new List<PassResult>();

        /// <summary>
        /// Prints what every pass contributed, worst last.
        ///
        /// This is the only way to tell whether a map is worth asking about.
        /// Several real DayZ maps return NOTHING from Steam's map filter even
        /// though servers run them, and without this the sweep just felt slow
        /// for no visible reason.
        /// </summary>
        // The breakdown of WHY servers were screened out is deliberately not
        // logged any more.
        //
        // The log is visible in the launcher, and the launcher is public. Every
        // line describing a rule - what a slot count has to be, how many
        // servers on one address is too many - is a line telling a redirect
        // farm precisely what to change to get back in. The counts alone say
        // whether the screening is working; the reasons are written to the
        // local diagnostics folder instead, which never leaves the machine.

        private void ReportSweep()
        {
            if (_sweepResults.Count == 0) return;

            Log("");
            Log("  ---- sweep results: " + _sweepResults.Count + " passes ----");
            Log(string.Format("  {0,-28} {1,8} {2,8}", "pass", "returned", "new"));

            int empty = 0;
            foreach (var r in _sweepResults.OrderByDescending(r => r.New).ThenBy(r => r.Label))
            {
                if (r.Returned == 0) { empty++; continue; }
                Log(string.Format("  {0,-28} {1,8} {2,8}", r.Label, r.Returned, r.New));
            }

            // What the repeats were worth on their own, since that is the part
            // that looks like wasted time and is not.
            var repeats = _sweepResults.Where(r => r.Label.Contains("(again")).ToList();
            if (repeats.Count > 0)
                Log("  repeat passes alone found " + repeats.Sum(r => r.New)
                    + " server(s) the first pass missed.");

            if (empty > 0)
            {
                var names = _sweepResults.Where(r => r.Returned == 0)
                                         .Select(r => r.Label)
                                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
                Log("  " + empty + " pass(es) returned nothing at all: "
                    + string.Join(", ", names.ToArray()));
            }

            Log("  ---- total " + _mergedKeys.Count + " unique servers ----");
            Log("");

            // Remember what each map gave, so a map that has twice returned
            // nothing can stop costing a round trip on every build.
            try
            {
                // The BEST reading for each map, not the last. A map asked
                // about three times must not be judged on whichever run
                // happened to come back thin.
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in _sweepResults)
                {
                    if (r.Map == null) continue;
                    int had;
                    if (!counts.TryGetValue(r.Map, out had) || r.Returned > had)
                        counts[r.Map] = r.Returned;
                }
                ServerStore.RecordMapCounts(counts);
            }
            catch { }

            _sweepResults.Clear();
        }

        /// <summary>
        /// Files away every map in the current list, so the next sweep can ask
        /// about maps this one only just discovered.
        /// </summary>
        private void RememberMapsSeen()
        {
            try
            {
                int added = ServerStore.RememberMaps(_cache.Select(c => c.Map));
                if (added > 0) Log("  Map index: " + added + " new map(s) learnt, "
                                   + ServerStore.LoadKnownMaps().Count + " known.");
            }
            catch { }
        }

        /// <summary>
        /// Sweeps every known map in one run rather than a slice.
        ///
        /// This is the "build me the whole list now" button. It takes a few
        /// minutes and the list fills as it goes, so it is not modal and the
        /// player can keep searching while it runs.
        /// </summary>
        private void BuildIndexNow()
        {
            if (!IsSteamTab(_tab))
            {
                _status.Text = "Switch to the Community or Official tab to build the index.";
                return;
            }

            if (_pollTimer.Enabled)
            {
                Log("A server query is already running - not starting another.");
                return;
            }

            int maps = Games.IsZomboid ? Zomboid.NameSlices.Length : KnownMaps().Count;
            if (MessageBox.Show(
                    (Games.IsZomboid
                        ? "Ask Steam for the server list one starting letter at a time (" + maps + " passes)?"
                          + "\r\n\r\nSteam only answers about one of these a minute once a sweep is under way, "
                          + "so this takes around half an hour."
                        : "Ask Steam for every one of the " + maps + " maps the launcher knows about?")
                    + "\r\n\r\nThis reaches past Steam's 10,000-server limit and builds the full "
                    + "list, but it takes several minutes. The list fills as it goes and you can "
                    + "keep using the launcher while it runs.",
                    "Build server index", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            _buildingIndex = true;
            _mapCursor = 0;
            RefreshCurrent(true);
        }

        /// <summary>
        /// The player's own filters plus whatever narrowing this pass adds.
        ///
        /// A pass never REPLACES a filter the player set. If they have already
        /// asked for one map, the map passes are pointless and their choice
        /// wins - their filter is the reason the list is small enough not to
        /// need sweeping in the first place.
        /// </summary>
        private List<KeyValuePair<string, string>> FiltersFor(SweepPass pass, ListKind kind)
        {
            var f = kind == ListKind.Internet
                  ? _filters.ToSteamFilters()
                  : new List<KeyValuePair<string, string>>();

            if (pass.Extra != null)
                foreach (var kv in pass.Extra)
                    if (!f.Any(x => x.Key == kv.Key)) f.Add(kv);

            return f;
        }

        private static string BuildLabel(uint app)
        {
            if (Games.IsZomboid) return Games.Name;
            return app == (uint)A2S.ExperimentalAppId ? "Experimental" : "stable";
        }

        private static readonly TimeSpan CacheFreshFor = TimeSpan.FromMinutes(1);

        /// <summary>How often the arriving list is actually redrawn.</summary>
        private static readonly TimeSpan RenderEvery = TimeSpan.FromMilliseconds(2500);
        private DateTime _lastRenderAt = DateTime.MinValue;

        private const int InternetPollMs = 700;
        private const int SmallListPollMs = 250;

        private bool PollingSmallList
        {
            get { return _pollKind != ListKind.Internet; }
        }

        private void OnPoll(object sender, EventArgs e)
        {
            bool done;
            int raw;
            // Waiting out the pause before re-asking an empty pass - see
            // RetryAfterTicks.
            if (_retryWaitTicks > 0)
            {
                if (--_retryWaitTicks > 0) return;

                var again = FiltersFor(_pollPass, _pollKind);
                _lastSteamFilterKey = SteamFilterKey(again);
                if (SteamServerList.Start(_pollKind, _pollPass.App, again))
                {
                    _pollRetries++;
                    _pollTicks = 0;
                    _stableTicks = 0;
                    _lastRawCount = -1;
                    return;
                }

                // Refused outright: take the empty answer and move on, rather
                // than asking again for ever.
                _pollRetries = RetryAfterTicks.Length;
            }

            _pollTicks++;
            _browser = SteamServerList.Poll(out done, out raw);
            if (_pollKind == ListKind.Lan)
            {
                _browser = AddLocalhost(_browser, _pollApp);
                if (!_lanProbeBusy) _browser = AddLanJoined(_browser, _pollApp);
            }

            int minTicks = PollingSmallList ? 2 : 5;
            if (_pollTicks < minTicks) done = false;

            // RECENT, FRIENDS AND LAN COUNT EVERY ENTRY FROM THE START. Steam's
            // history holds up to 100 servers and reports all 100 at once,
            // then pings them about one a second - measured, 32 of 100
            // answering over 27 s before Steam called it done. A count that
            // never moves is not a finished list there, so those lists wait
            // for Steam to say so, and progress is the servers that answered.
            int listed = raw;
            if (PollingSmallList) raw = _browser.Count;

            if (raw > 0 && raw == _lastRawCount) _stableTicks++;
            else _stableTicks = 0;

            if (!PollingSmallList && _stableTicks >= 12) done = true;

            // Nothing in the list at all - no history, no friends playing.
            if (PollingSmallList && listed == 0 && _pollTicks >= 8) done = true;

            if (_pollTicks > (PollingSmallList ? 240 : 150)) done = true;

            // Not finished while this PC or the network is still being asked.
            bool probing = _pollKind == ListKind.Lan && _lanProbeBusy && _pollTicks <= 240;
            if (probing) done = false;

            var combined = _merged.Count == 0 ? _browser : Combine(_browser);
            _caches[CacheKey] = combined;
            _cacheTimes[CacheKey] = DateTime.Now;

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var srv in _browser) _lastSeen[srv.Endpoint] = now;

            // Steam's count creeps up continuously while a list is arriving.
            // Re-rendering on every change meant a full repaint several times a
            // second; once every couple of seconds keeps the list visibly
            // filling without the flicker.
            bool worthRendering = done
                || (raw != _lastRawCount
                    && (DateTime.UtcNow - _lastRenderAt) >= RenderEvery);

            if (worthRendering)
            {
                _lastRawCount = raw;
                _lastRenderAt = DateTime.UtcNow;
                _lastShownCount = RenderFromCache();
            }

            UpdateStatus(done ? null
                         : probing && _lanProbeNetwork ? "(scanning your network...)"
                         : "(loading from Steam...)");

            if (!done) return;

            if (Games.IsZomboid && raw == 0 && _pollRetries < RetryAfterTicks.Length
                && _pollKind == ListKind.Internet && _pollPass.Extra != null && _pollPass.Extra.Count > 0)
            {
                _retryWaitTicks = RetryAfterTicks[_pollRetries];
                Log("  " + _pollPass.Label + ": Steam is pacing requests - asking again in about "
                    + (_retryWaitTicks * InternetPollMs / 1000) + " s.");
                SteamServerList.Stop();
                UpdateStatus((_buildingIndex ? "BUILDING SERVER INDEX - " : "sweeping - ")
                             + "waiting for Steam, " + (_appQueue.Count + 1) + " passes left...");
                return;
            }
            _pollRetries = 0;

            int before = _mergedKeys.Count;
            foreach (var srv in _browser)
                if (_mergedKeys.Add(srv.Endpoint)) _merged.Add(srv);
            int gained = _mergedKeys.Count - before;

            Log("  " + _pollPass.Label + ": " + _browser.Count + " returned, " + gained + " new"
                + (raw >= NearlyCapped ? "  (TRUNCATED at Steam's cap)" : ""));

            _sweepResults.Add(new PassResult
            {
                Label = _pollPass.Label,
                Map = _pollPass.Map,
                Returned = _browser.Count,
                New = gained
            });

            // The list came back full, which means it was cut short. Ask again
            // in narrower slices - see SweepPass for what that is worth.
            // Maps discovered by THIS pass are available to the passes queued
            // below it, so a new community map starts being indexed the same
            // run it is first seen.
            RememberMapsSeen();

            if ((raw >= NearlyCapped || _buildingIndex) && !_deepSweepQueued
                && _pollKind == ListKind.Internet && _appQueue.Count == 0)
            {
                _deepSweepQueued = true;
                var extra = DeepSweepPasses(_pollApp, _buildingIndex);
                foreach (var ep in extra) _appQueue.Enqueue(ep);

                Log(_buildingIndex
                    ? "  BUILD INDEX: sweeping every known map - " + extra.Count + " passes."
                    : "  Steam capped that list at " + raw + ". Sweeping it in "
                      + extra.Count + " narrower passes to reach past the cap.");
            }

            if (_appQueue.Count > 0)
            {
                var next = _appQueue.Dequeue();
                var nextFilters = FiltersFor(next, _pollKind);
                _lastSteamFilterKey = SteamFilterKey(nextFilters);

                if (SteamServerList.Start(_pollKind, next.App, nextFilters))
                {
                    _pollPass = next;
                    _pollApp = next.App;
                    _pollTicks = 0;
                    _stableTicks = 0;
                    _lastRawCount = -1;

                    UpdateStatus((_buildingIndex ? "BUILDING SERVER INDEX - " : "sweeping - ")
                                 + next.Label + ", " + _appQueue.Count + " passes left...");
                    return;
                }

                Log("  Steam refused the " + next.Label + " query; showing what we have.");
            }

            _pollTimer.Stop();
            _appendWhileLoading = false;

            // The list was left in arrival order while it loaded so nothing
            // moved under the player. Now that it has stopped growing, put it
            // in order once.
            ResortNow(true);

            ReportSweep();

            // The evidence goes to a local file rather than the log. See
            // Diagnostics for why.
            Diagnostics.WriteServerList(combined, Flagged, _serversPerIp);
            Log("  Diagnostics written to " + Diagnostics.Folder);
            _buildingIndex = false;
            RememberMapsSeen();

            Log("Master list cached: " + combined.Count + " servers across "
                + ServerStore.LoadKnownMaps().Count
                + " known maps. Searching now filters this list instantly.");

            _indexByEndpoint.Clear();
            _indexMapList = null;
            _indexDirty = true;
            ServerStore.SaveList(CacheKey, combined, _lastSeen);
            _indexDirty = false;

            FinishSearch(false);
        }

        private List<BrowserServer> Combine(List<BrowserServer> current)
        {
            var all = new List<BrowserServer>(_merged);
            var seen = new HashSet<string>(_mergedKeys);
            foreach (var srv in current)
                if (seen.Add(srv.Endpoint)) all.Add(srv);
            return all;
        }

        private int RenderFromCache()
        {
            var cache = _cache;
            RecomputeFarms(cache);
            UpdateMapHint();            // the maps it can offer come from this list

            _hiddenFakes = 0;
            _hiddenDefaultNames = 0;

            // Searching by address is how an owner finds their own server, so
            // the default-name rule steps aside for it. See IsDefaultName.
            bool addressSearch = !string.IsNullOrEmpty((_filters.Address ?? "").Trim());
            Flagged.Clear();

            bool lanTab = _tab == Tab.Lan;
            var rows = new List<Row>(cache.Count);

            // "Hide fake servers" unticked: everything, including the servers
            // the service left out of its list for their player or slot count
            // (Relay.TryHidden). Otherwise a wrong verdict there makes a real
            // server unfindable, whatever the player ticks.
            IEnumerable<BrowserServer> source = cache;
            var hidden = _relayHidden;
            if (!_filters.HideFakes && !Games.IsZomboid && (_tab == Tab.Official || _tab == Tab.Community) && hidden.Count > 0)
            {
                var have = new HashSet<string>(cache.Select(s => s.Endpoint), StringComparer.OrdinalIgnoreCase);
                source = cache.Concat(hidden.Where(s => !have.Contains(s.Endpoint)));
            }
            foreach (var srv in source)
            {
                // Other games' servers in Zomboid's list - see IsZomboidServer.
                if (Games.IsZomboid && !Zomboid.IsZomboidServer(srv)) continue;

                // Home-network and this-PC addresses show on the LAN tab only.
                if (!lanTab && IsPrivateAddress(srv.Host)) continue;

                // Never renamed from "My PZ Server" - half the list, and the name
                // says nothing. Kept when it is a favourite or being searched for
                // by address.
                if (Games.IsZomboid && !addressSearch && Zomboid.IsDefaultName(srv.Name)
                    && !_favourites.Contains(srv.Endpoint))
                {
                    _hiddenDefaultNames++;
                    continue;
                }

                // Judged fake by the service: not shown, whichever list this is
                // (see _relayFakes) - except a server the player chose, or with
                // "Hide fake servers" unticked, which means show everything.
                if (!Games.IsZomboid && _filters.HideFakes && _relayFakes.Excludes(srv) && !_favourites.Contains(srv.Endpoint)
                    && !_allowed.Contains(srv.Host ?? "") && !_allowed.Contains(BrowserFilters.Subnet24(srv.Host)))
                    continue;

                string reason = FakeReason(srv);
                if (reason != null)
                {
                    Flagged.Add(new FlaggedServer
                    {
                        Name = IpRegion.ReadableName(srv.Name),
                        Host = srv.Host,
                        Port = srv.Port,
                        Reason = reason
                    });

                    if (_filters.HideFakes) { _hiddenFakes++; continue; }
                }

                if (!_filters.Matches(srv)) continue;

                var row = new Row
                {
                    Name = IpRegion.ReadableName(srv.Name),
                    Map = srv.Map, Host = srv.Host, Port = srv.Port,
                    QueryPort = srv.QueryPort,
                    Players = srv.Players, MaxPlayers = srv.MaxPlayers, Ping = srv.Ping,
                    AppId = srv.AppId, Tags = srv.Tags, Password = srv.Password,
                    Version = srv.Build ?? "",
                    Favourite = _favourites.Contains(srv.Endpoint),
                    Exact = BrowserFilters.NameIsExact(srv.Name, _filters.Name)
                };
                if (srv.Offline) row.Online = false;

                ServerInfo live;
                if (_live.TryGetValue(srv.Endpoint, out live)) Apply(row, live);
                rows.Add(row);
            }

            // WHILE A LIST IS LOADING, NOTHING ALREADY ON SCREEN MOVES.
            //
            // Sorting every render meant a server arriving with 40 players
            // shoved its way into the middle and pushed everything below it
            // down a row - under the pointer, mid-click. Arrivals are appended
            // to the end instead, so the rows being read stay exactly where
            // they are. Pressing a column header or RESORT LIST puts the list
            // in order on demand, and the finished list sorts itself once.
            if (_appendWhileLoading && _rows != null && _rows.Count > 0)
                rows = KeepOrderThenAppend(rows);
            else
                SortRows(rows);

            SetRows(rows, _selectedEndpoint);
            FillVersionChoices();
            return rows.Count;
        }

        private static string ModSignature(ServerRules rules)
        {
            if (rules == null || rules.Mods == null || rules.Mods.Count == 0) return null;

            var ids = rules.Mods
                .Where(m => m != null && m.WorkshopId != 0)
                .Select(m => m.WorkshopId.ToString())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return ids.Length == 0 ? null : string.Join("|", ids);
        }

        private static bool LooksBranded(IEnumerable<string> names)
        {
            var entries = (names ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => Regex.Replace(n, @"[^A-Za-z0-9]+", " ").Trim())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => Regex.Replace(n, @"\s+", " ").Trim())
                .ToList();

            if (entries.Count < 2) return false;

            var exactCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
                exactCounts[entry] = exactCounts.TryGetValue(entry, out var count) ? count + 1 : 1;

            foreach (var kv in exactCounts)
            {
                if (kv.Value >= 2)
                    return true;
            }

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                foreach (var part in entry.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                {
                    string token = part.Trim();
                    if (token.Length < 4) continue;
                    if (token.Equals("server", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("servers", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("chernarus", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("dayz", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("pvp", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("pve", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("vanilla", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("mod", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("mods", StringComparison.OrdinalIgnoreCase) ||
                        token.Equals("bases", StringComparison.OrdinalIgnoreCase))
                        continue;

                    counts[token] = counts.TryGetValue(token, out var count) ? count + 1 : 1;
                }
            }

            foreach (var kv in counts)
            {
                if (kv.Value >= Math.Max(2, entries.Count / 2)) return true;
            }
            return false;
        }

        /// <summary>
        /// The (address, name) pairs where one address runs the same name too
        /// many times over. Keyed host + NUL + name so the two cannot run
        /// together into a false match.
        /// </summary>
        private readonly HashSet<string> _farmGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string GroupKey(string host, string name)
        {
            return (host ?? "") + "\u0000" + (name ?? "").Trim();
        }

        private void RecomputeFarms(List<BrowserServer> cache)
        {
            _farmIps.Clear();
            _farmGroups.Clear();

            // Plain count of servers per address. The farm rules below look for
            // patterns; this is just the crowd size, which is what a sentinel
            // slot count has to be weighed against.
            _serversPerIp.Clear();
            _sentinelOnlyIps.Clear();

            // No fake screening for Project Zomboid - see FakeReason.
            if (Games.IsZomboid) return;

            var sentinelCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var srv in cache)
            {
                if (srv == null || string.IsNullOrEmpty(srv.Host)) continue;

                int n;
                _serversPerIp[srv.Host] = _serversPerIp.TryGetValue(srv.Host, out n) ? n + 1 : 1;

                if (SlotsUnreported(srv.MaxPlayers))
                {
                    int k;
                    sentinelCount[srv.Host] = sentinelCount.TryGetValue(srv.Host, out k) ? k + 1 : 1;
                }
            }

            // THE SAME NAME ON MANY DIFFERENT ADDRESSES.
            //
            // A popular server group gets impersonated wholesale: one browse
            // found "KarmaKrew Chernarus #1 EU" on THIRTY separate addresses.
            // Only one of them is the real server.
            //
            // This cannot condemn on its own, because the genuine server is one
            // of the thirty - flagging every copy punishes the victim along
            // with the imposters. It is paired with a test for which copy looks
            // real, in ImpersonatedCopy below.
            _addressesPerName.Clear();
            var seen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var srv in cache)
            {
                if (srv == null || string.IsNullOrWhiteSpace(srv.Name)
                    || string.IsNullOrEmpty(srv.Host)) continue;

                string name = srv.Name.Trim();
                HashSet<string> hosts;
                if (!seen.TryGetValue(name, out hosts))
                {
                    hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    seen[name] = hosts;
                }
                hosts.Add(srv.Host);
            }
            foreach (var kv in seen) _addressesPerName[kv.Key] = kv.Value.Count;

            // An address is "sentinel only" when every server on it reports a
            // sentinel capacity and there is more than one of them. One server
            // reporting 127 is a server with nothing to say; six of them on one
            // address, all saying nothing, is a generator.
            foreach (var kv in sentinelCount)
            {
                int total;
                if (!_serversPerIp.TryGetValue(kv.Key, out total)) continue;
                if (total >= 2 && kv.Value == total) _sentinelOnlyIps.Add(kv.Key);
            }

            // One address, the same name over and over. Counted FIRST, because
            // every rule below collapses names into a set and therefore cannot
            // see a repeat at all - twenty identical names look like one.
            var sameName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var srv in cache)
            {
                if (srv == null || string.IsNullOrEmpty(srv.Host) || string.IsNullOrWhiteSpace(srv.Name))
                    continue;
                string gk = GroupKey(srv.Host, srv.Name);
                int c;
                sameName.TryGetValue(gk, out c);
                sameName[gk] = c + 1;
            }
            foreach (var kv in sameName)
                if (kv.Value >= BrowserFilters.FarmSameNamePerIp) _farmGroups.Add(kv.Key);
            _farmSubnets.Clear();
            if (cache.Count == 0) return;

            var names = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var ipsNearFull = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var ipsModSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var s in cache)
            {
                if (string.IsNullOrEmpty(s.Host)) continue;

                int c;
                counts.TryGetValue(s.Host, out c);
                counts[s.Host] = c + 1;

                HashSet<string> set;
                if (!names.TryGetValue(s.Host, out set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    names[s.Host] = set;
                }
                if (!string.IsNullOrEmpty(s.Name)) set.Add(s.Name);

                ServerRules rules;
                lock (_modLock)
                {
                    _modCache.TryGetValue(s.Endpoint, out rules);
                }

                if (rules != null)
                {
                    string sig = ModSignature(rules);
                    if (!string.IsNullOrEmpty(sig))
                    {
                        HashSet<string> mods;
                        if (!ipsModSets.TryGetValue(s.Host, out mods))
                        {
                            mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            ipsModSets[s.Host] = mods;
                        }
                        mods.Add(sig);
                    }
                }

                if (ImpossibleCapacity(s))
                {
                    int nearFull;
                    ipsNearFull.TryGetValue(s.Host, out nearFull);
                    ipsNearFull[s.Host] = nearFull + 1;
                }
            }

            foreach (var kv in counts)
            {
                bool branded = LooksBranded(names[kv.Key]);
                bool sameModSet = ipsModSets.TryGetValue(kv.Key, out var mods) && mods.Count >= 2 && names[kv.Key].Count >= 4 && kv.Value >= 4;

                if (!branded && sameModSet)
                {
                    _farmIps.Add(kv.Key);
                    continue;
                }

                if (!branded && kv.Value >= BrowserFilters.FarmServersPerIp && names[kv.Key].Count >= BrowserFilters.FarmNamesPerIp)
                {
                    _farmIps.Add(kv.Key);
                    continue;
                }

                if (!branded && ipsNearFull.TryGetValue(kv.Key, out var nearFull) && nearFull >= 4 && names[kv.Key].Count >= 4)
                    _farmIps.Add(kv.Key);
            }

            var netCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var netAddrs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var netNames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var netNearFull = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var netModSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var s in cache)
            {
                if (string.IsNullOrEmpty(s.Host)) continue;
                string net = BrowserFilters.Subnet24(s.Host);

                int c;
                netCount.TryGetValue(net, out c);
                netCount[net] = c + 1;

                HashSet<string> addrs;
                if (!netAddrs.TryGetValue(net, out addrs))
                {
                    addrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    netAddrs[net] = addrs;
                }
                addrs.Add(s.Host);

                HashSet<string> nm;
                if (!netNames.TryGetValue(net, out nm))
                {
                    nm = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    netNames[net] = nm;
                }
                if (!string.IsNullOrEmpty(s.Name)) nm.Add(s.Name);

                ServerRules rules;
                lock (_modLock)
                {
                    _modCache.TryGetValue(s.Endpoint, out rules);
                }

                if (rules != null)
                {
                    string sig = ModSignature(rules);
                    if (!string.IsNullOrEmpty(sig))
                    {
                        HashSet<string> mods;
                        if (!netModSets.TryGetValue(net, out mods))
                        {
                            mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            netModSets[net] = mods;
                        }
                        mods.Add(sig);
                    }
                }

                if (ImpossibleCapacity(s))
                {
                    int nearFull;
                    netNearFull.TryGetValue(net, out nearFull);
                    netNearFull[net] = nearFull + 1;
                }
            }

            foreach (var kv in netCount)
            {
                // DENSITY FIRST, FOR EVERY RULE BELOW. A hosting provider's
                // /24 is busy too: 172.111.51.x runs 153 real servers on 84
                // addresses. Its 11 odd slot counts (each hidden on its own
                // anyway) were enough for the near-full rule to hide all 153,
                // KarmaKrew and DayOne included. Farms pack 8 to 60 servers
                // onto each address; see BrowserFilters.FarmServersPerAddress.
                double perAddress = kv.Value / (double)Math.Max(1, netAddrs[kv.Key].Count);
                if (perAddress < BrowserFilters.FarmServersPerAddress) continue;

                bool branded = LooksBranded(netNames[kv.Key]);
                bool sameModSet = netModSets.TryGetValue(kv.Key, out var mods) && mods.Count >= 2 && netNames[kv.Key].Count >= 6 && kv.Value >= 12;

                if (!branded && sameModSet)
                {
                    _farmSubnets.Add(kv.Key);
                    continue;
                }

                if (!branded && kv.Value >= BrowserFilters.FarmServersPerSubnet &&
                    netNames[kv.Key].Count >= BrowserFilters.FarmNamesPerSubnet)
                {
                    _farmSubnets.Add(kv.Key);
                    continue;
                }

                if (!branded && netNearFull.TryGetValue(kv.Key, out var nearFull) && nearFull >= 5 &&
                    netNames[kv.Key].Count >= 6 && kv.Value >= 12)
                {
                    _farmSubnets.Add(kv.Key);
                }
            }

            foreach (string ok in _allowed)
            {
                _farmIps.Remove(ok);
                _farmSubnets.Remove(ok);
                _farmGroups.RemoveWhere(g => g.StartsWith(ok + "\u0000", StringComparison.OrdinalIgnoreCase));
            }

            // GUILT BY ADDRESS, worked out AFTER every other rule has run.
            //
            // A generator does not always finish the job: among a hundred
            // obvious fabrications it leaves two or three entries with a
            // plausible capacity and a plausible player count, and those slip
            // through every test that looks at one server at a time.
            //
            // But they are sitting on an address whose entire population has
            // just been condemned. An address running five or more servers of
            // which most are fabrications is not a host with a few bad
            // neighbours - it is the generator, and the survivors are its work
            // too. Requires five so that a small real host with one odd entry
            // is never swept up, and a clear majority so that a shared address
            // is not condemned by its worst tenant.
            _mostlyFakeIps.Clear();

            var perIpTotal = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var perIpFake = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var srv in cache)
            {
                if (srv == null || string.IsNullOrEmpty(srv.Host)) continue;

                int t;
                perIpTotal[srv.Host] = perIpTotal.TryGetValue(srv.Host, out t) ? t + 1 : 1;

                if (FakeReason(srv) == null) continue;
                int f;
                perIpFake[srv.Host] = perIpFake.TryGetValue(srv.Host, out f) ? f + 1 : 1;
            }

            foreach (var kv in perIpFake)
            {
                int total;
                if (!perIpTotal.TryGetValue(kv.Key, out total)) continue;
                if (total < MostlyFakeMinServers) continue;
                if (kv.Value * 100 >= total * MostlyFakePercent) _mostlyFakeIps.Add(kv.Key);
            }

        }

        private string FakeReason(BrowserServer s)
        {
            if (s == null) return null;

            // Project Zomboid's list does not have DayZ's redirect farms, and
            // its real servers run 170 and 200 slots - which every capacity
            // rule here would call impossible. So none of it applies.
            if (Games.IsZomboid) return null;

            if (_favourites.Contains(s.Endpoint)) return null;

            // A server on this very machine is the player's own. Never hide it.
            if ((s.Host ?? "").StartsWith("127.", StringComparison.Ordinal)) return null;

            if (_allowed.Contains(s.Host) ||
                _allowed.Contains(BrowserFilters.Subnet24(s.Host))) return null;

            if (SlotsApproved(s)) return null;

            if (ImpossibleCapacity(s))
            {
                if (s.MaxPlayers == 255) return "reports 255 slots";
                if (!SlotsUnreported(s.MaxPlayers))
                    return "claims " + s.MaxPlayers + " slots (DayZ maximum realistic capacity is "
                         + MaxRealisticSlots + ")";
                if (s.Players == s.MaxPlayers)
                    return "claims to be exactly full at " + s.MaxPlayers + "/" + s.MaxPlayers;
                if (_sentinelOnlyIps.Contains(s.Host ?? ""))
                    return "every server on " + s.Host + " reports no real slot count";
                return "reports no real slot count (" + s.MaxPlayers + ") and shares "
                     + s.Host + " with " + _serversPerIp[s.Host] + " servers";
            }

            if (ImpersonatedCopy(s))
                return "\"" + s.Name.Trim() + "\" also appears on "
                     + (_addressesPerName[s.Name.Trim()] - 1) + " other address(es), and this "
                     + "copy does not look like the original";

            if (_farmGroups.Contains(GroupKey(s.Host, s.Name)))
                return "address " + s.Host + " runs " + BrowserFilters.FarmSameNamePerIp
                     + "+ servers under this exact name";

            if (_farmIps.Contains(s.Host))
                return "address " + s.Host + " runs many servers under many names or identical mod arrays";

            string net = BrowserFilters.Subnet24(s.Host);
            if (_farmSubnets.Contains(net))
                return "subnet " + net + ".x is a redirect farm";

            // Deliberately last, and deliberately reading a set built during the
            // PREVIOUS scan rather than anything computed here - the set is
            // populated by calling this method, and a rule that consulted its
            // own output would chase its tail.
            if (_mostlyFakeIps.Contains(s.Host ?? ""))
                return "most of what runs on " + s.Host + " is fabricated";

            return null;
        }

        // ---------------------------------------------------- query pool ----

        private void StartPingPool()
        {
            if (_pingPool != null) return;
            _pingPool = new Thread[PingWorkers];
            for (int i = 0; i < PingWorkers; i++)
            {
                var t = new Thread(PingLoop) { IsBackground = true, Name = "a2s-" + i };
                _pingPool[i] = t;
                t.Start();
            }
        }

        /// <summary>One A2S attempt, never throwing.</summary>
        private ServerInfo Ask(Row row)
        {
            // A port found by trying earlier beats the game-port-plus-one guess,
            // and a stale one from a list: it was only kept because it answered.
            int listed = row.QueryPort;
            int learnt = LearntQueryPort(row.Endpoint);
            if (learnt > 0) row.QueryPort = learnt;
            ServerInfo info;
            try { info = A2S.GetInfoAt(row.Host, row.EffectiveQueryPort, 1200); }
            catch { info = new ServerInfo { Error = "query failed" }; }

            // The remembered port went quiet but the list reports another (the
            // server moved its query port): ask there, and remember it if it
            // answers for this game port.
            if ((info == null || !info.Online) && learnt > 0 && listed > 0 && listed != learnt && !_closing)
            {
                try
                {
                    var other = A2S.GetInfoAt(row.Host, listed, 1200);
                    if (other != null && other.Online && (other.GamePort <= 0 || other.GamePort == row.Port))
                    {
                        row.QueryPort = listed;
                        LearnQueryPort(row.Endpoint, listed);
                        return other;
                    }
                }
                catch { }
            }
            return info ?? new ServerInfo { Error = "query failed" };
        }

        /// <summary>
        /// The query ports the saved server lists (Community, Official, Recent,
        /// LAN) report for these addresses - what the Community tab asks on.
        /// </summary>
        private Dictionary<string, int> ListedQueryPorts(IEnumerable<string> endpoints)
        {
            var want = new HashSet<string>(endpoints, StringComparer.OrdinalIgnoreCase);
            var found = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (want.Count == 0) return found;
            foreach (var tab in new[] { Tab.Community, Tab.Official, Tab.Recent, Tab.Lan })
            {
                List<BrowserServer> list;
                try { list = SavedList(tab); }
                catch { continue; }
                foreach (var s in list)
                {
                    if (s.QueryPort <= 0 || s.QueryPort >= 65535) continue;
                    string ep = s.Endpoint;
                    if (want.Contains(ep) && !found.ContainsKey(ep)) found[ep] = s.QueryPort;
                }
                if (found.Count == want.Count) break;
            }
            return found;
        }

        // ------------------------------------------- query ports, learnt --
        //
        // A server known only by its game address - a favourite, a direct
        // connect - has its query port GUESSED as game port + 1. DayZ's default
        // when steamQueryPort is not set is 27016, so a server left at the
        // default answered nothing on the guessed port and sat in Favorites as
        // OFFLINE while it was running (measured: a local test server on 2402,
        // answering on 27016). Joining always worked - FindQueryPort tries the
        // likely ports - and now the status check does the same, and remembers
        // what worked so the next check goes straight to it.

        private Dictionary<string, int> _queryPorts;
        private readonly object _queryPortLock = new object();

        /// <summary>This PC, or a private (LAN or VPN) address.</summary>
        private static bool IsLocalNetwork(string host)
        {
            if (LocalServers.IsThisMachine(host)) return true;
            return IsPrivateAddress(host);
        }

        /// <summary>
        /// A non-routable address, reachable only from inside a network (or
        /// this PC) - "LAN only". Such servers belong on the LAN tab only: in
        /// the Community or Official list (a server advertising its inside
        /// address), in Recent or Favorites they are either unreachable or
        /// duplicates of the LAN tab's rows.
        ///
        ///   IPv4  10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16   private
        ///         127.0.0.0/8                                 loopback (the whole block)
        ///         169.254.0.0/16                              link-local
        ///         100.64.0.0/10                               carrier-grade NAT (also Tailscale)
        ///         0.0.0.0/8                                   "this network"
        ///   IPv6  ::1/128 loopback, fc00::/7 unique local, fe80::/10 link-local,
        ///         and any IPv4-mapped address (::ffff:a.b.c.d) of the above
        ///   name  localhost
        /// </summary>
        internal static bool IsPrivateAddress(string host)
        {
            string h = (host ?? "").Trim();
            if (h.StartsWith("[") && h.EndsWith("]")) h = h.Substring(1, h.Length - 2);   // [::1]
            int zone = h.IndexOf('%');                                                  // fe80::1%12
            if (zone > 0) h = h.Substring(0, zone);
            if (string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase)) return true;

            System.Net.IPAddress ip;
            if (!System.Net.IPAddress.TryParse(h, out ip)) return false;
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10
                    || b[0] == 127
                    || b[0] == 0
                    || (b[0] == 172 && (b[1] & 0xF0) == 16)          // 172.16.0.0/12
                    || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 169 && b[1] == 254)
                    || (b[0] == 100 && (b[1] & 0xC0) == 64);         // 100.64.0.0/10

            if (b.Length == 16)
                return System.Net.IPAddress.IsLoopback(ip)              // ::1
                    || (b[0] & 0xFE) == 0xFC                            // fc00::/7
                    || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);          // fe80::/10
            return false;
        }

        private int LearntQueryPort(string endpoint)
        {
            lock (_queryPortLock)
            {
                if (_queryPorts == null) _queryPorts = ServerStore.LoadQueryPorts();
                int q;
                return _queryPorts.TryGetValue(endpoint, out q) ? q : 0;
            }
        }

        private void LearnQueryPort(string endpoint, int queryPort)
        {
            lock (_queryPortLock)
            {
                if (_queryPorts == null) _queryPorts = ServerStore.LoadQueryPorts();
                int had;
                if (_queryPorts.TryGetValue(endpoint, out had) && had == queryPort) return;
                _queryPorts[endpoint] = queryPort;
                ServerStore.SaveQueryPorts(_queryPorts);
            }
        }

        /// <summary>
        /// The likely query ports other than the guess, for a server that did
        /// not answer on it: a local server's real one, then DayZ's defaults.
        /// Only an answer for THIS game port counts - 27015/27016 are shared by
        /// every server on a host that left them unset.
        /// </summary>
        private ServerInfo AskOtherQueryPorts(Row row)
        {
            var ports = new List<int>();
            if (LocalServers.IsThisMachine(row.Host))
            {
                int local = LocalServers.QueryPortFor(row.Port);
                if (local > 0) ports.Add(local);
            }
            foreach (int p in LocalServers.DefaultQueryPorts)
                if (!ports.Contains(p)) ports.Add(p);
            ports.Remove(row.EffectiveQueryPort);

            foreach (int p in ports)
            {
                if (_closing) return null;
                ServerInfo info;
                try { info = A2S.GetInfoAt(row.Host, p, 800); }
                catch { continue; }
                if (info == null || !info.Online) continue;
                if (info.GamePort > 0 && info.GamePort != row.Port) continue;

                row.QueryPort = p;
                LearnQueryPort(row.Endpoint, p);
                return info;
            }
            return null;
        }

        private void PingLoop()
        {
            while (!_closing)
            {
                // NOTHING IS SENT WHILE THE LAUNCHER IS NOT IN FRONT.
                //
                // Losing the focus nearly always means the game is starting or
                // the player went elsewhere, and no server needs asking again
                // until they come back (2026-12-18). Queued work waits, and
                // carries on where it stopped once the launcher is in front.
                // A query already sent still finishes and is kept.
                if (!LauncherInFront()) { Thread.Sleep(250); continue; }

                Row row = null;

                // Rows the player can SEE are urgent; the rest are filler. The
                // difference decides whether this worker may also spend a
                // second query reading the server's mod list - see below.
                bool urgent = false;

                lock (_pingLock)
                {
                    for (int i = 0; i < _pingFirst.Count && row == null; i++)
                    {
                        var candidate = _pingFirst[i];
                        if (_pingBusy.Contains(candidate.Endpoint)) continue;
                        _pingFirst.RemoveAt(i);
                        row = candidate;
                        urgent = true;
                    }

                    foreach (var candidate in _pingWanted)
                    {
                        if (row != null) break;
                        if (_pingBusy.Contains(candidate.Endpoint)) continue;
                        if (_asked.Contains(candidate.Endpoint)) continue;
                        row = candidate;
                        urgent = true;
                        break;
                    }

                    while (row == null && _sweep < _pingAll.Count)
                    {
                        var candidate = _pingAll[_sweep++];
                        if (_pingBusy.Contains(candidate.Endpoint)) continue;
                        if (_asked.Contains(candidate.Endpoint)) continue;
                        row = candidate;
                    }

                    if (row != null)
                    {
                        _pingBusy.Add(row.Endpoint);
                        _asked.Add(row.Endpoint);
                        _askedAt[row.Endpoint] = DateTime.UtcNow;
                    }
                }

                if (row == null) { Thread.Sleep(200); continue; }

                // ASK TWICE BEFORE GIVING UP.
                //
                // A2S is UDP, and a query is two round trips - the challenge,
                // then the answer - so there are four packets to lose. Measured
                // against a live server 370ms away: it answered 15 times out of
                // 16 and dropped one, with the timeout making no difference.
                // That server was being shown as OFFLINE with 73 players on it.
                //
                // A single retry takes a ~6% miss down to well under 1%, and
                // costs nothing for the servers that answer first time.
                ServerInfo info = Ask(row);
                if (!info.Online && !_closing) info = Ask(row);

                // No answer on the port we had - try the other likely ones when
                // that port was only a guess, or when the server is on this PC
                // or the local network, where a restarted test server often
                // answers somewhere else than Steam's LAN list last said
                // (measured: listed on 27015, answering on 27016). Internet
                // servers with a reported port are not retried: thousands are
                // simply offline. DayZ only - Zomboid answers on its game port.
                if (!info.Online && !_closing && !Games.IsZomboid
                    && (row.QueryPort <= 0 || IsLocalNetwork(row.Host)))
                {
                    var found = AskOtherQueryPorts(row);
                    if (found != null) info = found;
                }

                // WHILE WE HAVE ITS ATTENTION, ASK WHAT IT RUNS.
                //
                // A mod list only comes from A2S_RULES, and it used to be asked
                // only when somebody clicked a server - so the launcher knew
                // the mods of FOURTEEN servers out of twelve thousand and
                // filtering by mod matched almost nothing.
                //
                // NEVER on an urgent row. A row the player is looking at must
                // get its ping and nothing else; the extra query would add
                // ~85 ms to something they are watching. Mod lists are only
                // collected on the background sweep, where nobody is waiting.
                //
                // Measured cost of a full pass: 228 ms per server blended
                // (83 ms when a server answers, 1.2 s for the 13% that never
                // do), about five minutes across the whole index on sixteen
                // workers, 16 MB down, 0.4 MB up.
                if (!urgent && info.Online && _sweepModLists && KnownModsFor(row) == null)
                {
                    try
                    {
                        var rules = A2S.GetRulesAt(row.Host, row.EffectiveQueryPort, 1800);
                        if (rules != null) RememberServerMods(row.Endpoint, rules);
                    }
                    catch { }
                }

                lock (_pingLock) { _pingBusy.Remove(row.Endpoint); }

                // ONE POST FOR MANY ANSWERS. A post per answer from sixteen
                // workers kept the UI thread's queue full at start-up, and
                // Windows only paints when that queue is empty - so plain
                // controls (the rail's buttons, the bottom bar) stayed white
                // for seconds. Answers now wait in a queue and one post applies
                // all of them, leaving room to paint between batches.
                _liveResults.Enqueue(new KeyValuePair<Row, ServerInfo>(row, info));
                PostLiveDrain();
            }
        }

        /// <summary>
        /// Asks the UI thread to apply the queued answers, unless it already has
        /// been asked.
        ///
        /// NOT BEFORE THE WINDOW EXISTS. On FAVORITES (and the other saved-server
        /// tabs) the queries start in the constructor, and the first answers
        /// come back before Windows has made the window - when BeginInvoke
        /// throws. That used to leave the "already asked" flag set for good, so
        /// no answer was ever shown again, on any tab, all session (2026-11-28:
        /// a player's FAVORITES with no ping, players or time). Now the flag is
        /// let go, and HandleCreated drains whatever arrived early.
        /// </summary>
        private void PostLiveDrain()
        {
            if (Interlocked.Exchange(ref _liveDrainPosted, 1) != 0) return;
            if (IsHandleCreated)
            {
                try { BeginInvoke((Action)DrainLiveResults); return; }
                catch (InvalidOperationException) { }       // closing, or the handle just went
            }
            Interlocked.Exchange(ref _liveDrainPosted, 0);
        }

        private readonly System.Collections.Concurrent.ConcurrentQueue<KeyValuePair<Row, ServerInfo>> _liveResults
            = new System.Collections.Concurrent.ConcurrentQueue<KeyValuePair<Row, ServerInfo>>();
        private int _liveDrainPosted;

        private void DrainLiveResults()
        {
            // Cleared first: an answer arriving during the drain posts again
            // rather than waiting for one that never comes.
            Interlocked.Exchange(ref _liveDrainPosted, 0);
            KeyValuePair<Row, ServerInfo> next;
            int n = 0;
            while (_liveResults.TryDequeue(out next)) { ApplyLive(next.Key, next.Value); n++; }
            if (n > 0 && IsSteamTab(_tab)) UpdateStatus(null);
        }

        /// <summary>
        /// True when this list is the same servers in the same order as the one
        /// already on screen. Compared by endpoint, which is what identifies a
        /// server - the row objects themselves are rebuilt each render.
        /// </summary>
        /// <summary>
        /// Inserts the notice above the block of unconfigured servers.
        ///
        /// Those servers sort to the bottom and stay there, and without a
        /// marker the list just appears to trail off into junk - people scroll
        /// into them and assume the launcher is broken. A blank gap and a line
        /// of large text says what they are looking at.
        ///
        /// Done here rather than in the sort so that every path gets it: the
        /// full sort, the append-while-loading path, and the favourites tab.
        /// </summary>
        private List<Row> WithHeadings(List<Row> rows)
        {
            if (rows == null || rows.Count == 0) return rows;

            // Strip any notice already in the list before adding one.
            //
            // The append-while-loading path hands back the list that is on
            // screen, which has already been decorated - so without this, every
            // render inserted another notice and another pair of blank rows
            // until the list was mostly gaps.
            //
            // Into a COPY, never in place: the caller owns that list and may
            // still be holding it, and quietly shortening someone else's list
            // is how a count comes out wrong three screens away.
            bool alreadyDecorated = false;
            foreach (var r in rows)
                if (r.IsHeading) { alreadyDecorated = true; break; }

            if (alreadyDecorated)
            {
                var plain = new List<Row>(rows.Count);
                foreach (var r in rows)
                    if (!r.IsHeading) plain.Add(r);
                rows = plain;
            }

            int first = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!Unconfigured(rows[i])) continue;
                first = i;
                break;
            }

            // Nothing unconfigured, or the whole list is - in which case a
            // heading at row zero helps nobody.
            if (first <= 0) return rows;

            var result = new List<Row>(rows.Count + HeadingGap + 1);
            for (int i = 0; i < first; i++) result.Add(rows[i]);

            // Blank rows first, so the notice is not crowded against the last
            // real server.
            for (int i = 0; i < HeadingGap; i++)
                result.Add(new Row { Heading = "", Host = "", Port = -(i + 1) });

            result.Add(new Row
            {
                Heading = "THESE SERVERS APPEAR TO NOT BE CONFIGURED YET",
                Host = "",
                Port = -99
            });

            for (int i = first; i < rows.Count; i++) result.Add(rows[i]);
            return result;
        }

        /// <summary>Blank rows above the notice.</summary>
        private const int HeadingGap = 2;

        /// <summary>
        /// Widens the Name column to fit the longest name on screen.
        ///
        /// MEASURES ONLY WHAT IS VISIBLE. Measuring twelve thousand strings on
        /// every render would cost more than the render; the rows in view are
        /// at most a few dozen and they are the only ones whose truncation
        /// anyone can see. Scrolling re-measures, so a longer name further down
        /// widens it when it arrives.
        ///
        /// Bounded at both ends: never narrower than the original width, and
        /// never so wide it pushes Players and Ping off the right edge.
        /// </summary>
        private void FitNameColumn()
        {
            if (_list == null || _list.Columns.Count <= ColName) return;
            if (_rows == null || _rows.Count == 0) return;

            try
            {
                int first = _list.TopItem != null ? _list.TopItem.Index : 0;
                if (first < 0) first = 0;

                int rowHeight = Math.Max(1, _list.TopItem != null ? _list.TopItem.Bounds.Height : 18);
                int visible = Math.Max(10, _list.ClientSize.Height / rowHeight + 4);
                int last = Math.Min(_rows.Count, first + visible);

                int widest = 0;
                using (var g = _list.CreateGraphics())
                {
                    for (int i = first; i < last; i++)
                    {
                        var r = _rows[i];
                        if (r.IsHeading || string.IsNullOrEmpty(r.Name)) continue;

                        int w = (int)Math.Ceiling(g.MeasureString(r.Name, _list.Font).Width);
                        if (w > widest) widest = w;
                    }
                }

                if (widest == 0) return;

                // A little air after the text, and a ceiling so the columns
                // that matter for choosing a server stay on screen.
                int want = widest + 18;
                int ceiling = Math.Max(NameColumnMin, _list.ClientSize.Width - 420);

                want = Math.Max(NameColumnMin, Math.Min(want, ceiling));

                // Only touch it when it actually moved - setting Width forces a
                // repaint of the whole list.
                if (Math.Abs(_list.Columns[ColName].Width - want) > 4)
                    _list.Columns[ColName].Width = want;
            }
            catch { }
        }

        /// <summary>The Name column never shrinks below the width it was designed at.</summary>
        private const int NameColumnMin = 244;

        private bool SameOrder(List<Row> rows)
        {
            if (_rows == null || rows == null) return false;
            if (_rows.Count != rows.Count || rows.Count == 0) return false;
            if (_list.VirtualListSize != rows.Count) return false;

            for (int i = 0; i < rows.Count; i++)
                if (!string.Equals(_rows[i].Endpoint, rows[i].Endpoint,
                                   StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private void Enqueue(IEnumerable<Row> rows, bool force)
        {
            lock (_pingLock)
            {
                _pingWanted.Clear();
                foreach (var r in rows)
                {
                    if (force) _asked.Remove(r.Endpoint);
                    _pingWanted.Add(r);
                }
            }
            StartPingPool();
        }

        /// <summary>
        /// Worth spending a query on.
        ///
        /// A server still carrying its host's stock name has never been set up.
        /// Pinging thousands of them costs real time on every sweep and tells
        /// nobody anything, so they are listed but never queried - they sit at
        /// the bottom with a blank status, which is the honest answer.
        /// </summary>
        private static bool Pingable(Row r)
        {
            return r != null && !r.IsHeading && !Unconfigured(r);
        }

        private void SweepAll(List<Row> rows)
        {
            // The background sweep walks the whole list, so this is where
            // skipping the stock names saves the most.
            var worth = rows.Where(Pingable).ToList();

            lock (_pingLock)
            {
                _pingAll = worth;
                _sweep = 0;
            }
            StartPingPool();
        }

        private void OnVisTick(object sender, EventArgs e)
        {
            if (_rows.Count == 0) return;

            // NOTHING IS ASKED WHILE THE LIST IS MOVING. The rows on screen
            // are asked once it has stood still for a tick (half a second) -
            // except a list just put up, which is asked straight away. A query
            // sent before the player scrolled on is never cancelled; only rows
            // still waiting their turn are dropped, unasked, and are asked when
            // the list stops on them again.
            int top = _list.TopItem != null ? _list.TopItem.Index : 0;
            if (top != _lastTopIndex)
            {
                bool fresh = _lastTopIndex < 0;
                _lastTopIndex = top;
                // New rows are in view, so the longest visible name may have changed.
                FitNameColumn();
                if (!fresh) { _scrollSettled = false; return; }
            }
            else if (_scrollSettled) return;

            _scrollSettled = true;
            AskVisibleNotRecent();
        }

        /// <summary>The list is standing still - see OnVisTick. OnLiveTick waits while it is not.</summary>
        private bool _scrollSettled = true;

        /// <summary>A server asked within this long is not asked again when the list stops or the player comes back.</summary>
        private static readonly TimeSpan AskedRecently = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Asks the servers on screen that have not been asked within
        /// AskedRecently: when scrolling stops, and when the player comes back
        /// to the launcher.
        /// </summary>
        private void AskVisibleNotRecent()
        {
            if (_closing || _rows.Count == 0) return;
            int top = _list.TopItem != null ? _list.TopItem.Index : 0;
            int rowHeight = Math.Max(1, _list.TopItem != null ? _list.TopItem.Bounds.Height : 18);
            int perPage = Math.Max(1, _list.ClientSize.Height / rowHeight);
            int end = Math.Min(_rows.Count, top + perPage + 4);

            var want = new List<Row>(Math.Max(0, end - top));
            DateTime now = DateTime.UtcNow;
            lock (_pingLock)
                for (int i = Math.Max(0, top); i < end; i++)
                {
                    var r = _rows[i];
                    DateTime at;
                    if (Pingable(r) && !(_askedAt.TryGetValue(r.Endpoint, out at) && now - at < AskedRecently))
                        want.Add(r);
                }
            Enqueue(want, true);
        }

        // ------------------------------------------------ hover refresh --

        /// <summary>Resting the pointer on a server this long asks it again...</summary>
        private static readonly TimeSpan HoverAfter = TimeSpan.FromSeconds(2);

        /// <summary>...and again this often for as long as it stays there.</summary>
        private static readonly TimeSpan HoverEvery = TimeSpan.FromSeconds(4);

        private readonly System.Windows.Forms.Timer _hoverTimer = new System.Windows.Forms.Timer { Interval = 500 };
        private string _hoverEndpoint;
        private DateTime _hoverSince, _hoverAsked;

        /// <summary>
        /// The server under the pointer: asked after HoverAfter, then every
        /// HoverEvery while the pointer stays on it - only while the launcher
        /// is in front and the list is still. Ping and players only, never the
        /// mod list (see PingLoop's urgent rows).
        /// </summary>
        private void OnHoverTick(object sender, EventArgs e)
        {
            Row row = null;
            if (!_closing && _scrollSettled && _list != null && _list.IsHandleCreated && _list.Visible && LauncherInFront())
            {
                var pt = _list.PointToClient(Cursor.Position);
                if (_list.ClientRectangle.Contains(pt))
                {
                    var hit = _list.HitTest(pt);
                    int index = hit.Item != null ? hit.Item.Index : -1;
                    var rows = _rows;
                    if (index >= 0 && index < rows.Count && Pingable(rows[index])) row = rows[index];
                }
            }

            string ep = row != null ? row.Endpoint : null;
            DateTime now = DateTime.UtcNow;
            if (!string.Equals(ep, _hoverEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                _hoverEndpoint = ep;
                _hoverSince = now;
                _hoverAsked = DateTime.MinValue;
                return;
            }
            if (row == null || now - _hoverSince < HoverAfter || now - _hoverAsked < HoverEvery) return;

            _hoverAsked = now;
            lock (_pingLock)
            {
                _asked.Remove(row.Endpoint);
                _pingFirst.RemoveAll(r => r.Endpoint == row.Endpoint);
                _pingFirst.Add(row);
            }
            StartPingPool();
        }

        // ------------------------------------------------ launcher in front --

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static readonly uint OwnProcessId = (uint)Process.GetCurrentProcess().Id;

        /// <summary>
        /// The window in front is one of the launcher's own - its main window or
        /// any dialog it opened. Safe from any thread. False while minimized,
        /// while the game or another program is in front, and while the screen
        /// is locked.
        /// </summary>
        internal static bool LauncherInFront()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            return pid == OwnProcessId;
        }

        // ------------------------------------------- keeping it current --

        /// <summary>How often the rows on screen are re-asked while the launcher is in use.</summary>
        private const int LiveEveryMs = 10000;

        /// <summary>
        /// A server was asked once, when it first came into view, and its ping
        /// and player count then stood still however long the launcher was
        /// open. This re-asks the rows ON SCREEN - only those, 20 to 40 of them
        /// - every 10 seconds while the launcher is in front. Two small UDP
        /// packets per server: under 1 KB a second for a full screen.
        ///
        /// ONLY WHILE THE LAUNCHER IS IN FRONT. Most players leave it open
        /// behind the game, and nothing should be sent from this PC while they
        /// play or are elsewhere - so it stops whenever another window is in
        /// front (2026-12-18; it used to carry on every 30 seconds), and while
        /// the game is running or the launcher is minimised. It also waits while a list is still arriving or a sweep
        /// is still working through servers, rather than queueing on top.
        /// </summary>
        private void OnLiveTick(object sender, EventArgs e)
        {
            // The launcher is hosted inside LauncherWindow - that is the
            // window that is minimised or has the focus.
            var window = TopLevelControl as Form ?? this;
            if (_closing || _rows.Count == 0 || !window.Visible || window.WindowState == FormWindowState.Minimized) return;
            if (_pollTimer.Enabled || PingsOutstanding) return;

            // Only while the launcher is in front - see PingLoop - and not
            // while the list is moving (OnVisTick asks once it stops).
            if (!LauncherInFront()) return;
            if (_visTimer.Enabled && !_scrollSettled) return;

            if (IsRunning(Games.IsZomboid ? Zomboid.GameExe : GameExe)) return;
            FetchFlags();

            int top = _list.TopItem != null ? _list.TopItem.Index : 0;
            int rowHeight = Math.Max(1, _list.TopItem != null ? _list.TopItem.Bounds.Height : 18);
            int end = Math.Min(_rows.Count, top + _list.ClientSize.Height / rowHeight + 1);

            var want = new List<Row>(Math.Max(0, end - top));
            for (int i = Math.Max(0, top); i < end; i++)
                if (Pingable(_rows[i])) want.Add(_rows[i]);
            if (want.Count > 0) Enqueue(want, true);
        }

        private void ApplyLive(Row row, ServerInfo info)
        {
            _live[row.Endpoint] = info;
            _checked++;

            // The list may have been rebuilt since this server was asked, and
            // then the answer belongs to a row that is no longer on screen.
            int at;
            Row shown = _rowIndex.TryGetValue(row.Endpoint, out at) && at < _rows.Count ? _rows[at] : row;
            bool? was = shown.Online;
            Apply(row, info);
            if (!ReferenceEquals(shown, row)) Apply(shown, info);

            // The index is what the player searches, so what the server SAYS
            // about itself has to go back into it. Steam's browser copy of a
            // name can be hours stale; the server's own reply cannot. Without
            // this a rename showed up for a moment and was then overwritten by
            // the next render, and was never saved.
            UpdateIndexFrom(row.Endpoint, info, row.QueryPort);

            // Only this one row is repainted. NOT a re-render and NOT a re-sort:
            // a server renaming itself, filling up or going quiet must change
            // the line the player is reading, never move it out from under them.
            Redraw(row.Endpoint);
            // The status line is updated once per batch - see DrainLiveResults.

            // Offline servers DO sort to the bottom - but only once the sweep
            // has gone quiet.
            //
            // Sorting the moment each one is found took every row below it up
            // one, mid-read and mid-click, which is exactly what must not
            // happen. Waiting until nothing is left to check lets the list
            // settle once, when the player has stopped watching rows arrive.
            //
            // Favorites settles when a server goes down OR comes back, and not
            // again each time the same dead one fails to answer.
            bool settle = _tab == Tab.Favourites ? was != info.Online : !info.Online;
            if (settle && !_idleSort.Enabled) _idleSort.Start();

            if (!IsSteamTab(_tab)) FinishMine();
        }

        /// <summary>
        /// Folds a server's own answer back into the cached index.
        ///
        /// The index exists so that searching is instant - it is answered from
        /// memory, never from the network. That only holds up if what is in it
        /// is what the server currently says, so every live reply is written
        /// back here and saved with the rest.
        /// </summary>
        private void UpdateIndexFrom(string endpoint, ServerInfo info, int queryPort)
        {
            if (info == null || !info.Online || string.IsNullOrEmpty(endpoint)) return;

            BrowserServer entry;
            if (!_indexByEndpoint.TryGetValue(endpoint, out entry))
            {
                // Filled from the whole list in one pass, not searched per
                // answer: a search of 22,000 entries for every reply cost about
                // 6 ms each and held up the window at start-up. Rebuilt when
                // the list is a different one or has grown since.
                var cache = _cache;
                if (!ReferenceEquals(_indexMapList, cache) || _indexMapCount != cache.Count)
                {
                    _indexByEndpoint.Clear();
                    foreach (var c in cache)
                    {
                        string ep = c.Endpoint;
                        if (!_indexByEndpoint.ContainsKey(ep)) _indexByEndpoint[ep] = c;
                    }
                    _indexMapList = cache;
                    _indexMapCount = cache.Count;
                }
                if (!_indexByEndpoint.TryGetValue(endpoint, out entry)) return;
            }

            bool changed = false;

            // Deliberately not logged. A refresh re-checks thousands of
            // servers and any number of them will have been renamed since they
            // were last seen; a line each buries the sweep totals, which are
            // the part worth reading. The row updates on screen regardless.
            // ReadableName here rather than at draw time: the index is what is
            // searched, sorted and saved, so the spelling has to live in it or
            // typing "Miami" would find nothing.
            string liveName = IpRegion.ReadableName(info.Name);
            if (!string.IsNullOrEmpty(liveName) && entry.Name != liveName)
            {
                entry.Name = liveName;
                changed = true;
            }

            if (!string.IsNullOrEmpty(info.Map) && entry.Map != info.Map) { entry.Map = info.Map; changed = true; }
            if (queryPort > 0 && queryPort < 65535 && entry.QueryPort != queryPort)
            {
                entry.QueryPort = queryPort;
                changed = true;
            }
            if (entry.Players != info.Players) { entry.Players = info.Players; changed = true; }
            if (entry.MaxPlayers != info.MaxPlayers) { entry.MaxPlayers = info.MaxPlayers; changed = true; }
            if (info.Keywords != null && entry.Tags != info.Keywords) { entry.Tags = info.Keywords; changed = true; }
            if (entry.Password != info.Password) { entry.Password = info.Password; changed = true; }
            // A2S reports the app id as 64-bit, Steam's browser as 32-bit. Only
            // ever 221100 or 1024020 in practice, so the narrowing is safe, but
            // it is checked rather than assumed.
            if (info.AppId != 0 && info.AppId <= uint.MaxValue && entry.AppId != (uint)info.AppId)
            {
                entry.AppId = (uint)info.AppId;
                changed = true;
            }

            if (changed) _indexDirty = true;
        }

        /// <summary>Endpoint to its entry in the index, so a reply is not a linear scan.</summary>
        private readonly Dictionary<string, BrowserServer> _indexByEndpoint =
            new Dictionary<string, BrowserServer>(StringComparer.OrdinalIgnoreCase);
        private List<BrowserServer> _indexMapList;
        private int _indexMapCount = -1;

        private bool _indexDirty;

        /// <summary>
        /// Writes the index to disk if anything has changed since last time.
        /// Cheap when nothing has, which is why it can run on a timer.
        /// </summary>
        private void SaveIndex()
        {
            if (!_indexDirty) return;
            try
            {
                var cache = _cache;
                if (cache == null || cache.Count == 0) return;

                ServerStore.SaveList(CacheKey, cache, _lastSeen);
                _indexDirty = false;
            }
            catch { }
        }

        private void UpdateStatus(string suffix)
        {
            int online = 0, done = 0, servers = 0;
            foreach (var r in _rows)
            {
                if (r.IsHeading) continue;        // the notice is not a server
                servers++;
                if (r.Online.HasValue) done++;
                if (r.Online == true) online++;
            }

            // A build takes minutes, so it says so before anything else -
            // a status line that only counts servers looks like it has hung.
            string text = "";
            if (_buildingIndex) text = "BUILDING SERVER INDEX  -  ";
            else if (_deepSweepQueued && _pollTimer.Enabled) text = "Indexing  -  ";

            text += servers + " servers";
            if (_hiddenFakes > 0) text += "  (" + _hiddenFakes + " fake hidden)";
            if (_hiddenDefaultNames > 0)
                text += "  (" + _hiddenDefaultNames.ToString("N0") + " named \"My PZ Server\" hidden - search an address to find one)";

            // A mod filter can only match servers whose mods have been read, so
            // say how far along that is. Without it the filter looks broken: it
            // matches almost nothing at first and nothing says it is working.
            if (_filters.RequiredMods.Count > 0)
            {
                text += string.Format("  -  mod lists read for {0} of {1}{2}",
                                      ModListsKnown(), _cache.Count,
                                      _sweepModLists && PingsOutstanding ? ", still reading..." : "");
            }
            if (done > 0)
                text += string.Format("  -  {0} checked, {1} online{2}",
                                      done, online, done >= servers ? " (all checked)" : "");
            if (!string.IsNullOrEmpty(suffix)) text += "   " + suffix;
            _status.Text = text;
        }

        private void OnSettings(object sender, EventArgs e)
        {
            bool hide;
            bool streamerWas = StreamerMode.On;
            bool changed = SettingsDialog.Show(Host, Flagged, _allowed, _filters.HideFakes, out hide, FindSteam());
            if (StreamerMode.On != streamerWas) ApplyStreamerMode();
            _incognito.Visible = StreamerMode.HideFromCapture;
            if (!changed) return;

            _filters.HideFakes = hide;
            if (_chkHideFakes != null) _chkHideFakes.Checked = hide;

            if (IsSteamTab(_tab)) RenderFromCache();
            else RefreshMine();
        }

        /// <summary>Streamer mode: give a server the name shown for it instead of its real one.</summary>
        private void NicknameServer(Row row)
        {
            if (row == null || row.IsHeading) return;
            string nick = StreamerMode.AskNickname(Host, StreamerMode.Name(row.Name, row.Endpoint),
                                                   StreamerMode.Nickname(row.Endpoint));
            if (nick == null) return;
            StreamerMode.SetNickname(row.Endpoint, nick);
            _paintItems.Clear();
            _list.Invalidate();
            RepopulateModsFromCache();
        }

        /// <summary>Streamer mode was switched: redraw everything that shows a name, an address or typed text.</summary>
        private void ApplyStreamerMode()
        {
            if (_search != null) _search.PasswordChar = StreamerMode.On ? '*' : '\0';
            RedrawLog();
            _status.Text = StreamerMode.On ? "Streamer mode on." : "Streamer mode off.";
            _modsRevealed = false;
            _playersShown.Clear();
            _pingShown.Clear();
            UpdateModsCover();
            _paintItems.Clear();
            _list.Invalidate();
            RepopulateModsFromCache();
        }

        /// <summary>Streamer mode: covers the mod panel unless SHOW was clicked; outside it, no cover and no button.</summary>
        private void UpdateModsCover()
        {
            if (_modsCover == null) return;
            bool streamer = StreamerMode.On;
            _modsShowHide.Visible = streamer;
            _modsShowHide.Text = _modsRevealed ? "Hide" : "Show";
            _modsHeader.Padding = new Padding(8, 0, streamer ? _modsShowHide.Width + 6 : 0, 0);
            _modsCover.Visible = streamer && !_modsRevealed;
            if (_modsCover.Visible) _modsCover.BringToFront();
        }

        /// <summary>Streamer mode: a click on a server's Players or Ping cell shows it, a second click hides it.</summary>
        private void ToggleShown(HashSet<string> shown, Row row)
        {
            if (!shown.Remove(row.Endpoint)) shown.Add(row.Endpoint);
            _paintItems.Clear();
            _list.Invalidate();
        }

        private const string ShowCell = "Show";

        /// <summary>
        /// Streamer mode hides the cells that, read together on stream, point
        /// to one server: players and ping ("Show" until clicked), and the
        /// time, mods, view and password ones (masked). Empty cells stay empty.
        /// </summary>
        private void HideForStreamer(ListViewItem it, Row row)
        {
            if (!StreamerMode.On) return;
            Action<int, HashSet<string>> hide = (col, shown) =>
            {
                var cell = it.SubItems[col];
                if (string.IsNullOrEmpty(cell.Text) || (shown != null && shown.Contains(row.Endpoint))) return;
                cell.Text = shown != null ? ShowCell : StreamerMode.Mask;
                if (shown != null) cell.ForeColor = Color.FromArgb(120, 150, 190);
            };
            hide(ColPlayers, _playersShown);
            hide(ColPing, _pingShown);
            hide(ColTime, null);
            hide(ColMods, null);
            hide(ColView, null);
            hide(ColPassword, null);
        }

        private void ClearModCache(Row row)
        {
            if (row == null) return;
            lock (_modLock)
            {
                _modCache.Remove(row.Endpoint);
                _modLoading.Remove(row.Endpoint);
            }
        }

        // ------------------------------------------- feedback and reports --

        /// <summary>The Feedback window, with the selected server filled in.</summary>
        private void OpenFeedback()
        {
            var row = SelectedRow;
            string server = row == null || row.IsHeading ? "" : row.Name + "  (" + row.Endpoint + ")";
            FeedbackDialog.Ask(Host, server, named => ModsListFor(named == server ? row : null));
        }

        /// <summary>
        /// What "Send the server's mods list" sends: the mods the server lists,
        /// as the launcher read them - only when the feedback is about the
        /// server that was selected, null otherwise. Nothing about the mods on
        /// this PC is ever sent.
        /// </summary>
        private string ModsListFor(Row row)
        {
            if (row == null) return null;
            var sb = new StringBuilder();
            ServerRules rules;
            lock (_modLock) _modCache.TryGetValue(row.Endpoint, out rules);
            sb.Append("Mods ").Append(row.Name).Append(" (").Append(row.Endpoint).Append(") lists");
            if (rules == null) sb.Append(": not read yet\r\n");
            else
            {
                sb.Append(", ").Append(rules.Mods.Count).Append(rules.Complete ? "" : " - list may be cut short").Append(":\r\n");
                foreach (var m in rules.Mods)
                    sb.Append("  ").Append(m.Name).Append("  ").Append(m.WorkshopId == 0 ? "local" : m.WorkshopId.ToString()).Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>The flag at the end of a row: report the server for review.</summary>
        private void ReportServer(Row row)
        {
            if (row == null || row.IsHeading || string.IsNullOrEmpty(row.Host)) return;
            bool review;
            if (ReportServerDialog.Ask(Host, row, out review))
                _status.Text = review ? "Review requested for " + row.Endpoint + " - we'll be in touch."
                                      : "Report sent for " + row.Endpoint + " - thank you.";
        }

        /// <summary>
        /// Reviewed servers, by "host:port": 1 caution, 2 danger, 3 trusted (a
        /// curated server). Decided by a person reviewing reports, and published
        /// by the server list service as a level only - why is never sent, and
        /// never shown here. Only Trusted has words, on hovering over the flag.
        /// </summary>
        private volatile Dictionary<string, int> _flags = new Dictionary<string, int>();
        private DateTime _flagsAsked = DateTime.MinValue;
        private bool _flagsBusy;

        /// <summary>
        /// How often the reviewed list is fetched again while the launcher is
        /// open - and at once on Refresh. Unchanged, it costs a few bytes.
        /// </summary>
        private static readonly TimeSpan FlagsEvery = TimeSpan.FromMinutes(5);

        private static readonly Color FlagNone    = Color.FromArgb(105, 105, 112);
        private static readonly Color FlagCaution = Color.FromArgb(240, 150, 50);
        private static readonly Color FlagDanger  = Color.FromArgb(230, 65, 65);
        private static readonly Color FlagTrusted = Color.FromArgb(90, 200, 110);

        private const int FlagLevelTrusted = 3;

        /// <summary>
        /// Servers over 127 slots the service vouches for, by "host:port" -
        /// approved by a person, or proved real by their own player list
        /// (Rearmed runs 200). Fetched with the flags. See SlotsApproved.
        /// </summary>
        private volatile HashSet<string> _slotsApproved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The slot counts an approval covers: over 127, under the 255 that
        /// is always fake. Was 128-179 until Rearmed went to 200 (2026-12-13);
        /// the service decides which servers, this only bounds it.
        /// </summary>
        private const int ApprovedSlotsMin = 128, ApprovedSlotsMax = 254;

        /// <summary>
        /// Approved, and still claiming a slot count inside the band. Such a
        /// server is not judged by its capacity, nor by any other fake rule:
        /// a person has looked at it.
        /// </summary>
        private bool SlotsApproved(BrowserServer s)
        {
            return s != null && s.MaxPlayers >= ApprovedSlotsMin && s.MaxPlayers <= ApprovedSlotsMax
                && _slotsApproved.Contains(s.Endpoint);
        }

        private int FlagLevel(string endpoint)
        {
            int level;
            return _flags.TryGetValue(endpoint, out level) ? level : 0;
        }

        /// <summary>The report flag's colour: grey, or orange / red / green once reviewed.</summary>
        private Color FlagColour(string endpoint)
        {
            switch (FlagLevel(endpoint))
            {
                case 1: return FlagCaution;
                case 2: return FlagDanger;
                case FlagLevelTrusted: return FlagTrusted;
                default: return FlagNone;
            }
        }

        private readonly ToolTip _flagTip = new ToolTip();
        private bool _anyTrusted;
        private string _flagTipShown;

        /// <summary>"Trusted" while the pointer is over a trusted server's flag; nothing for any other cell.</summary>
        private void OnListMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging != null)
            {
                // Let go somewhere this list never heard about it.
                if ((MouseButtons & MouseButtons.Left) == 0 && e.Button != MouseButtons.Left) EndFavouriteDrag(false);
                else ShowDropLine(e.Y);
                return;
            }

            // Hit-testing a virtual list builds items, so not on every move
            // unless some server is Trusted at all.
            string tip = null;
            var hit = _anyTrusted ? _list.HitTest(e.Location) : null;
            if (hit != null && hit.Item != null && hit.SubItem != null && hit.Item.SubItems.IndexOf(hit.SubItem) == ColReport)
            {
                int index = hit.Item.Index;
                if (index >= 0 && index < _rows.Count && !_rows[index].IsHeading
                    && FlagLevel(_rows[index].Endpoint) == FlagLevelTrusted)
                    tip = "Trusted";
            }
            if (tip == _flagTipShown) return;
            _flagTipShown = tip;
            if (tip == null) _flagTip.Hide(_list);
            else _flagTip.Show(tip, _list, e.X + 12, e.Y + 18, 3000);
        }

        /// <summary>
        /// Fetches the reviewed list in the background, at most every
        /// FlagsEvery. A few bytes when nothing changed (ETag). Without the
        /// service, the copy from last time is used; without that, all grey.
        /// </summary>
        private void FetchFlags(bool now = false)
        {
            if (_flagsBusy || (!now && DateTime.UtcNow - _flagsAsked < FlagsEvery)) return;
            _flagsBusy = true;
            _flagsAsked = DateTime.UtcNow;

            // Read here, on the UI thread: the box itself, since the filters
            // catch up with it only when they are next applied.
            bool wantHidden = !Games.IsZomboid && _chkHideFakes != null && !_chkHideFakes.Checked;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<BrowserServer> hidden = null;
                if (wantHidden)
                {
                    try { hidden = Relay.TryHidden(); }
                    catch { }
                }
                Dictionary<string, int> found = null;
                HashSet<string> approved = null;
                try { found = Relay.TryFlags(); }
                catch { }
                try { approved = Relay.TryApproved(); }
                catch { }
                MalwareInfo malware = null;
                try { malware = Relay.TryMalware(); }
                catch { }
                RelayFakes fakes = null;
                try { fakes = Relay.TryFakes(); }
                catch { }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _flagsBusy = false;
                        if (_closing) return;
                        // Unticked while this fetch was already under way without it.
                        if (!wantHidden && !Games.IsZomboid && _chkHideFakes != null && !_chkHideFakes.Checked) FetchFlags(true);
                        if (malware != null) ApplyMalware(malware);
                        if (hidden != null)
                        {
                            _relayHidden = hidden;
                            if (!_filters.HideFakes && (_tab == Tab.Official || _tab == Tab.Community) && _cache.Count > 0)
                                RenderFromCache();
                        }
                        if (fakes != null && !fakes.SameAs(_relayFakes))
                        {
                            _relayFakes = fakes;
                            if (IsSteamTab(_tab) && _cache.Count > 0) RenderFromCache();
                        }
                        if (approved != null && !approved.SetEquals(_slotsApproved))
                        {
                            _slotsApproved = approved;
                            if (IsSteamTab(_tab) && _cache.Count > 0) RenderFromCache();
                        }
                        if (found == null) return;
                        bool same = found.Count == _flags.Count
                                    && found.All(kv => { int v; return _flags.TryGetValue(kv.Key, out v) && v == kv.Value; });
                        if (same) return;
                        _flags = found;
                        _anyTrusted = found.ContainsValue(FlagLevelTrusted);
                        _list.Invalidate();
                    }));
                }
                catch { }     // the window closed meanwhile
            });
        }

        // ------------------------------------------------------- malware --

        /// <summary>Mods flagged as malware, and servers running them - see MalwareInfo.</summary>
        private MalwareInfo _malware = new MalwareInfo();

        /// <summary>
        /// What the service judged fake (Relay.TryFakes) - left out of EVERY
        /// list, as the service's own download leaves them out, so a list
        /// taken from Steam while the service is down is screened the same.
        /// </summary>
        private RelayFakes _relayFakes = new RelayFakes();

        /// <summary>
        /// The servers the service left out of its list (Relay.TryHidden) -
        /// fetched and shown only while "Hide fake servers" is unticked.
        /// </summary>
        private List<BrowserServer> _relayHidden = new List<BrowserServer>();

        /// <summary>The current malware list, for the Mod Manager.</summary>
        internal MalwareInfo Malware { get { return _malware; } }

        /// <summary>Installed malware mods already warned about this session, by id.</summary>
        private readonly HashSet<ulong> _malwareWarned = new HashSet<ulong>();

        /// <summary>A new malware list from the relay: hide what it names, and check what is installed.</summary>
        private void ApplyMalware(MalwareInfo next)
        {
            bool same = next.Ids.SetEquals(_malware.Ids) && next.Names.SetEquals(_malware.Names)
                     && next.Servers.SetEquals(_malware.Servers)
                     && next.BlockedServers.SetEquals(_malware.BlockedServers)
                     && next.BlockedHosts.SetEquals(_malware.BlockedHosts);
            _malware = next;
            if (same) return;

            if (IsSteamTab(_tab)) RenderFromCache();
            else RefreshMine();
            WarnInstalledMalware();
        }

        /// <summary>
        /// The flagged mod this server runs, or null: the relay says so, or the
        /// mods the launcher read from the server itself (with Workshop ids
        /// when it asked this session, by name from the saved lists).
        /// </summary>
        private string MalwareOn(string endpoint)
        {
            if (_malware.IsEmpty || string.IsNullOrEmpty(endpoint)) return null;
            if (_malware.IsBlocked(endpoint)) return Blocked;
            if (_malware.Servers.Contains(endpoint)) return "a mod flagged as malware";

            ServerRules rules;
            lock (_modLock) _modCache.TryGetValue(endpoint, out rules);
            string found = rules == null ? null : _malware.FlaggedAmong(rules.Mods);
            return found ?? _malware.FlaggedAmongNames(KnownModsFor(endpoint));
        }

        /// <summary>Servers already reported in the log as hidden, so each is named there once.</summary>
        private readonly HashSet<string> _malwareHidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every list shown leaves out servers running a malware mod (see MalwareInfo).</summary>
        private List<Row> WithoutMalware(List<Row> rows)
        {
            if (_malware.IsEmpty) return rows;
            var kept = new List<Row>(rows.Count);
            int newlyHidden = 0;
            foreach (var r in rows)
            {
                if (!r.IsHeading && MalwareOn(r.Endpoint) != null)
                {
                    if (_malwareHidden.Add(r.Endpoint)) newlyHidden++;
                    continue;
                }
                kept.Add(r);
            }
            if (newlyHidden > 0)
                Log("Hid " + newlyHidden + " blocked server(s).");
            return kept;
        }

        /// <summary>
        /// Names any installed mod that is flagged as malware - once each per
        /// session - and offers to remove it (see RemoveMod: Steam deletes it).
        /// </summary>
        private void WarnInstalledMalware()
        {
            if (_malware.Ids.Count == 0 && _malware.Names.Count == 0) return;
            string steam = FindSteam();
            if (steam == null) return;

            var found = new List<KeyValuePair<ulong, string>>();
            try
            {
                foreach (ulong id in _malware.Ids)
                    if (!_malwareWarned.Contains(id) && SteamWorkshop.IsInstalled(steam, id))
                    {
                        string shown;
                        found.Add(new KeyValuePair<ulong, string>(id, _malware.Shown.TryGetValue(id.ToString(), out shown) ? shown : id.ToString()));
                    }
                // By name too: a re-upload under an id not on the list yet.
                foreach (var e in ModIndex.All())
                    if (e != null && !e.IsLocal && !_malwareWarned.Contains(e.WorkshopId)
                        && _malware.IsFlagged(0, e.Name) && !found.Any(f => f.Key == e.WorkshopId))
                        found.Add(new KeyValuePair<ulong, string>(e.WorkshopId, e.Name));
            }
            catch { }
            if (found.Count == 0) return;

            foreach (var f in found) _malwareWarned.Add(f.Key);
            string names = string.Join("\r\n", found.Select(f => "    " + f.Value + "  (" + f.Key + ")"));
            Log("WARNING: installed mod(s) flagged as malware: " + string.Join(", ", found.Select(f => f.Value + " (" + f.Key + ")")) + ".");
            if (MessageBox.Show(Host,
                    "These installed mods are flagged as malware:\r\n\r\n" + names
                    + "\r\n\r\nThe launcher will not load them, and servers running them are hidden.\r\n\r\n"
                    + "Remove " + (found.Count == 1 ? "it" : "them") + " now? Steam deletes the files.",
                    "Malware mod installed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            RemoveModsInTurn(steam, found);
        }

        /// <summary>
        /// True, after saying why, when this server runs a mod flagged as
        /// malware - by the relay's word, or in the mod list just read from it.
        /// </summary>
        /// <summary>What MalwareOn says for a server blocked by hand rather than for a mod.</summary>
        private const string Blocked = "(blocked)";

        private bool RefuseMalwareServer(string endpoint, List<Mod> mods)
        {
            if (_malware.IsBlocked(endpoint))
            {
                Log("Refused: " + StreamerMode.Address(endpoint) + " is blocked.");
                MessageBox.Show(Host, "This server can't be joined from the launcher.",
                                "Server blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return true;
            }
            string flagged = _malware.FlaggedAmong(mods);
            if (flagged == null && _malware.Servers.Contains(endpoint)) flagged = "a mod flagged as malware";
            if (flagged == null) return false;

            Log("Refused: " + StreamerMode.Address(endpoint) + " runs " + flagged + ", which is flagged as malware.");
            MessageBox.Show(Host,
                "This server runs " + (flagged.StartsWith("a mod") ? flagged : "\"" + flagged + "\"")
                + ", which is flagged as malware.\r\n\r\n"
                + "The launcher won't download or load it, so it won't join this server.",
                "Malware mod", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        /// <summary>One at a time: each Remove moves the Steam session aside while Steam deletes.</summary>
        private async void RemoveModsInTurn(string steam, List<KeyValuePair<ulong, string>> mods)
        {
            foreach (var m in mods)
            {
                if (_closing) return;
                await RemoveModAsync(steam, m.Key, m.Value);
            }
        }

        /// <summary>
        /// Asks this server again, now: its status (trying the other query
        /// ports when the known one is silent) and, when it is the selected
        /// server, its mod list - with the local mod folders re-read, so the
        /// installed / missing marks are current too.
        /// </summary>
        private void RefreshOneRow(Row row, bool quiet = false)
        {
            if (row == null) return;
            ClearModCache(row);
            lock (_pingLock)
            {
                _asked.Remove(row.Endpoint);
                _pingFirst.RemoveAll(r => r.Endpoint == row.Endpoint);
                _pingFirst.Add(row);
            }
            StartPingPool();
            if (SelectedRow != null && SelectedRow.Endpoint == row.Endpoint)
                ShowMods(true);
            if (!quiet) _status.Text = "Re-checking " + row.Endpoint + "...";
        }

        private void OnListClick(object sender, MouseEventArgs e)
        {
            var hit = _list.HitTest(e.Location);
            if (hit.Item == null || hit.SubItem == null) return;

            int col = hit.Item.SubItems.IndexOf(hit.SubItem);
            int index = hit.Item.Index;
            if (index < 0 || index >= _rows.Count) return;
            var row = _rows[index];

            if (col == ColReport) { ReportServer(row); return; }
            if (col == ColRefresh) { RefreshOneRow(row); return; }
            if (col == ColStar) { ToggleFavourite(row); return; }
            if (StreamerMode.On && !row.IsHeading && (col == ColPlayers || col == ColPing)
                && !string.IsNullOrEmpty(hit.SubItem.Text))
            {
                ToggleShown(col == ColPlayers ? _playersShown : _pingShown, row);
                return;
            }
        }

        private void OnListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            var hit = _list.HitTest(e.Location);
            if (hit.Item != null) hit.Item.Selected = true;
        }

        // --------------------------------------------- arranging favorites ----

        /// <summary>The favorite being dragged, or null.</summary>
        private string _dragging;

        private readonly System.Windows.Forms.Timer _dragScroll = new System.Windows.Forms.Timer();

        private void OnFavouriteDrag(object sender, ItemDragEventArgs e)
        {
            if (_tab != Tab.Favourites || e.Button != MouseButtons.Left) return;
            var item = e.Item as ListViewItem;
            int index = item != null ? item.Index : -1;
            if (index < 0 || index >= _rows.Count || !_favourites.Contains(_rows[index].Endpoint)) return;

            // Dragging in a sorted list would have to replace the order they
            // made with the column's - so an order they made is left alone.
            if (_favSortColumn >= 0 && _favourites.Arranged)
            {
                _status.Text = "Sorted by a column. Click its heading until the arrow is gone to get your own order back, then drag.";
                return;
            }

            _dragging = _rows[index].Endpoint;
            _list.Capture = true;
            _list.Cursor = Cursors.SizeNS;
            _dragScroll.Start();
        }

        /// <summary>
        /// The gap (0 = above the first row) nearest to this height. Kept to
        /// the dragged server's own part of the list: one that is up cannot be
        /// put among the offline ones, or the other way round, because the next
        /// sort would only take it back.
        /// </summary>
        private int DropGap(int y)
        {
            int from;
            if (_dragging == null || !_rowIndex.TryGetValue(_dragging, out from) || from >= _rows.Count) return -1;

            bool offline = _rows[from].Offline;
            int first = from, last = from;
            while (first > 0 && _rows[first - 1].Offline == offline) first--;
            while (last < _rows.Count - 1 && _rows[last + 1].Offline == offline) last++;

            Rectangle row;
            try { row = _list.GetItemRect(0); }
            catch { return -1; }
            int gap = (int)Math.Round((y - row.Top) / (double)Math.Max(1, row.Height));
            return Math.Max(first, Math.Min(last + 1, gap));
        }

        private void ShowDropLine(int y)
        {
            _list.DropLine = DropGap(y);
        }

        private void ScrollWhileDragging()
        {
            if (_dragging == null || _rows.Count == 0) { _dragScroll.Stop(); return; }
            int y = _list.PointToClient(Cursor.Position).Y;
            var top = _list.TopItem;
            if (top == null) return;
            int height = Math.Max(1, top.Bounds.Height), header = top.Bounds.Top;

            int show = -1;
            if (y < header + height / 2) show = top.Index - 1;
            else if (y > _list.ClientSize.Height - height / 2)
                show = top.Index + (_list.ClientSize.Height - header) / height;
            if (show < 0 || show >= _rows.Count) return;

            try { _list.EnsureVisible(show); } catch { }
            ShowDropLine(y);
        }

        private void EndFavouriteDrag(bool drop)
        {
            string moved = _dragging;
            int gap = _list.DropLine;
            _dragging = null;
            _dragScroll.Stop();
            _list.DropLine = -1;
            _list.Cursor = Cursors.Default;
            _list.Capture = false;
            if (drop && moved != null && gap >= 0) DropFavourite(moved, gap);
        }

        /// <summary>Puts a favorite in the gap it was dropped in, and saves the order.</summary>
        private void DropFavourite(string endpoint, int gap)
        {
            int from;
            if (!_rowIndex.TryGetValue(endpoint, out from) || gap > _rows.Count) return;
            if (gap == from || gap == from + 1) return;          // where it already is

            // The first time, what is on screen becomes the player's order.
            if (!_favourites.Arranged) _favourites.TakeOrder(_rows.Select(r => r.Endpoint));
            _favSortColumn = -1;
            MarkSortedColumn();

            // Beside the server it was dropped next to, so offline servers in
            // between keep their own places.
            bool after = gap > from;
            if (!_favourites.MoveBeside(endpoint, _rows[after ? gap - 1 : gap].Endpoint, after)) return;

            ServerStore.SaveFavourites(_favourites);
            ResortNow(true);
        }

        // ------------------------------------------------ filter/search UI ----
        private void OnSearchKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ApplyFilters();
            }
        }

        private void ReadFilterUi()
        {
            // The name part only: the box's filter terms are already in the
            // panel's controls (ApplySearchTermsToPanel), read below.
            string search = SearchFree.Trim();

            if (BrowserFilters.LooksLikeAddressSearch(search))
            {
                _filters.Name = _fName != null ? _fName.Text.Trim() : "";
                _filters.Address = search;
            }
            else
            {
                _filters.Name = search.Length > 0
                    ? search
                    : (_fName != null ? _fName.Text.Trim() : "");
                _filters.Address = _fAddr?.Text ?? "";
            }

            string mapText = _fMap == null ? "" : (_fMap.Text ?? "").Trim();
            if (mapText.Equals("(any map)", StringComparison.OrdinalIgnoreCase)) mapText = "";
            bool mapQuoted;
            mapText = SearchQuery.Unquote(mapText, out mapQuoted);     // "krasna": the whole name
            _filters.Map = mapText;
            _filters.MapWhole = mapQuoted && mapText.Length > 0;
            _filters.Search = search;
            ReadCountryFilter();

            // THE TAB DECIDES. Nothing was setting this, so it sat on Any and
            // both tabs showed each other's servers: OFFICIAL was listing
            // community servers, and COMMUNITY was listing Bohemia's.
            //
            // Applied after the rest of the panel is read so it cannot be
            // overridden by a stale control, and applied to BOTH the Steam
            // query and the local match - the query narrows what arrives, the
            // local test keeps anything already cached from leaking through.
            switch (_tab)
            {
                case Tab.Official:
                    _filters.Official = TriState.Enabled;
                    break;

                case Tab.Community:
                    _filters.Official = TriState.Disabled;
                    break;

                default:
                    // Recent, Friends, LAN and Favourites are lists of servers
                    // the player has a relationship with. Which hive they are
                    // on is not the point, so neither is filtered out.
                    _filters.Official = TriState.Any;
                    break;
            }
            int ping;
            _filters.MaxPing = int.TryParse(_fPing?.Text, out ping) ? ping : 0;
            if (_playerRange != null)
            {
                _filters.MinPlayers = _playerRange.Low;
                _filters.MaxPlayersWanted = _playerRange.High;
            }
            if (_timeRange != null)
            {
                _filters.MinHour = _timeRange.Low;
                _filters.MaxHour = _timeRange.High;
            }
            if (Games.IsZomboid)
            {
                // The first segment is PvP for Zomboid; see BuildFilterPanel.
                _filters.Pvp = (TriState)(_segThird?.SelectedIndex ?? 0);
                _filters.ThirdPersonMode = TriState.Any;
                _filters.Official = TriState.Any;
                _filters.Version = VersionFilter;
            }
            else _filters.ThirdPersonMode = (TriState)(_segThird?.SelectedIndex ?? 0);
            _filters.ModsMode = (TriState)(_segMods?.SelectedIndex ?? 0);
            _filters.NoPassword = _chkNoPass?.Checked ?? false;
            _filters.HideFull = _chkHideFull?.Checked ?? false;
            _filters.HideEmpty = _chkHideEmpty?.Checked ?? false;
            _filters.HideFakes = _chkHideFakes?.Checked ?? true;
        }

        private void ClearFilterUi()
        {
            if (_fName != null) _fName.Text = "";
            if (_fAddr != null) _fAddr.Text = "";
            if (_fMap != null) _fMap.Text = "";
            if (_fCountry != null) _fCountry.Text = "";

            // The region buttons keep their state in the filters, not in
            // themselves, so clearing means clearing both and repainting.
            _filters.Regions.Clear();
            _filters.HiddenRegions.Clear();
            _filters.Countries.Clear();
            _filters.HiddenCountries.Clear();
            PaintRegionButtons();

            _filters.RequiredMods.Clear();
            PublishRequiredMods();
            if (_modFilter != null) _modFilter.Clear();
            _modSweepTimer.Stop();

            if (_fPing != null) _fPing.Text = "";
            if (_playerRange != null)
                _playerRange.SetRange(0, BrowserFilters.PlayerCeiling);

            _filters.MinPlayers = 0;
            _filters.MaxPlayersWanted = BrowserFilters.PlayerCeiling;
            _filters.GameModes.Clear();
            PaintGameModeButtons();
            AskRelaySearch();       // drops the answers for what was picked
            if (_timeRange != null) _timeRange.SetRange(0, 24);
            _filters.MinHour = 0;
            _filters.MaxHour = 24;
            if (_segThird != null) _segThird.SelectedIndex = 0;
            if (_segMods != null) _segMods.SelectedIndex = 0;
            if (_chkNoPass != null) _chkNoPass.Checked = false;
            if (_chkHideFull != null) _chkHideFull.Checked = false;
            if (_chkHideEmpty != null) _chkHideEmpty.Checked = false;
            if (_chkHideFakes != null) _chkHideFakes.Checked = true;

            // The regions above change no control, so nothing queued a
            // rewrite for them; the box drops every term here instead.
            WriteFilterTermsToSearch();
        }

        // ------------------------------------------- terms in the search box --
        //
        // The filters panel and the search box show the same filters: map:krasna,
        // country:US, mod:CF ... (SearchQuery). Typing or deleting a term sets or
        // clears its control (ApplySearchTermsToPanel); changing a control writes
        // its term (WriteFilterTermsToSearch). The panel's controls stay what the
        // filters are read from (ReadFilterUi); the box is the other way in.

        /// <summary>True while one side is being brought in step with the other, so it is not echoed back.</summary>
        private bool _syncingSearch;

        /// <summary>The search box's name part - its text with the filter terms taken out.</summary>
        private string SearchFree
        {
            get
            {
                if (_search == null) return "";
                string free;
                List<SearchQuery.Term> terms;
                SearchQuery.Parse(_search.Text, out free, out terms);
                return free;
            }
        }

        /// <summary>Sets the box without it setting the panel back - for text built from the panel.</summary>
        private void SetSearchTextQuietly(string text)
        {
            if (_search == null || _search.Text == text) return;
            _syncingSearch = true;
            try
            {
                _search.Text = text;
                _search.SelectionStart = _search.Text.Length;
            }
            finally { _syncingSearch = false; }
        }

        /// <summary>The panel's filters as search box terms, in a fixed order.</summary>
        private List<string> PanelTerms()
        {
            var t = new List<string>();
            if (_filterPanel == null) return t;

            string map = _fMap == null ? "" : (_fMap.Text ?? "").Trim();
            if (map.Equals("(any map)", StringComparison.OrdinalIgnoreCase)) map = "";
            bool quoted;
            map = SearchQuery.Unquote(map, out quoted);
            if (map.Length > 0) t.Add(SearchQuery.TermText("map", map, quoted));

            string countries = CountryCodes(_fCountry == null ? "" : _fCountry.Text);
            if (countries.Length > 0) t.Add("country:" + countries);

            var regions = new List<string>();
            foreach (var r in _regionButtons.Keys)
            {
                if (_filters.Regions.Contains(r)) regions.Add(ShortName(r));
                else if (_filters.HiddenRegions.Contains(r)) regions.Add("-" + ShortName(r));
            }
            if (regions.Count > 0) t.Add("region:" + string.Join(",", regions));

            if (_modFilter != null)
                foreach (string m in _modFilter.Entries) t.Add(SearchQuery.TermText("mod", m, false));

            // "NO KOS" is written NOKOS, so the term needs no quotes.
            var modes = _modeButtons.Keys.Where(k => _filters.GameModes.Contains(k)).Select(k => k.Replace(" ", "")).ToList();
            if (modes.Count > 0) t.Add("mode:" + string.Join(",", modes));

            int ping;
            if (_fPing != null && int.TryParse((_fPing.Text ?? "").Trim(), out ping) && ping > 0) t.Add("ping:" + ping);

            if (_playerRange != null)
            {
                string p = SearchQuery.PlayersText(_playerRange.Low, _playerRange.High, BrowserFilters.PlayerCeiling);
                if (p != null) t.Add("players:" + p);
            }

            string ip = _fAddr == null ? "" : (_fAddr.Text ?? "").Trim();
            if (ip.Length > 0) t.Add(SearchQuery.TermText("ip", ip, false));
            return t;
        }

        /// <summary>
        /// The country box's codes as one term value, "US,DE,-RU" - read the way
        /// ReadCountryFilter reads them, so "US   (2084)" from the dropdown is US.
        /// </summary>
        private static string CountryCodes(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text.StartsWith("(any", StringComparison.OrdinalIgnoreCase)) return "";
            var codes = new List<string>();
            foreach (string piece in text.Split(',', ';', ' '))
            {
                string c = piece.Trim();
                if (c.Length == 0) continue;
                bool exclude = c[0] == '-' || c[0] == '!';
                if (exclude) c = c.Substring(1).Trim();
                if (c.Length != 2) continue;
                c = (exclude ? "-" : "") + c.ToUpperInvariant();
                if (!codes.Contains(c)) codes.Add(c);
            }
            return string.Join(",", codes);
        }

        /// <summary>
        /// The panel changed: rewrite the box's terms from it, keeping the name
        /// part. Never while the box itself is setting the panel, and never from
        /// the typing timer - rewriting what is being typed would move the caret
        /// and eat a half-typed "map:".
        /// </summary>
        private void WriteFilterTermsToSearch()
        {
            if (_syncingSearch || _restoringFilters || _search == null || _filterPanel == null) return;
            SetSearchTextQuietly(SearchQuery.Compose(SearchFree, PanelTerms()));
            UpdateMapHint();
        }

        /// <summary>
        /// The box changed: set every control a term stands for from the terms
        /// in it. A key with no term clears its control - deleting map:krasna
        /// clears the map. The last term of a key wins, except mod: (each one
        /// a mod) and the comma lists of country:, region: and mode:.
        /// </summary>
        private void ApplySearchTermsToPanel()
        {
            if (_syncingSearch || _restoringFilters || _filterPanel == null || _search == null) return;

            string free;
            List<SearchQuery.Term> terms;
            SearchQuery.Parse(_search.Text, out free, out terms);
            Func<string, List<SearchQuery.Term>> of = k => terms.Where(x => x.Key == k).ToList();
            Func<string, SearchQuery.Term> last = k => terms.LastOrDefault(x => x.Key == k);

            _syncingSearch = true;
            try
            {
                // map
                var m = last("map");
                string mapText = m == null || m.Value.Length == 0 ? "" : (m.Quoted ? "\"" + m.Value + "\"" : m.Value);
                if (_fMap != null)
                {
                    string now = (_fMap.Text ?? "").Trim();
                    if (now.Equals("(any map)", StringComparison.OrdinalIgnoreCase)) now = "";
                    if (!string.Equals(now, mapText, StringComparison.Ordinal)) _fMap.Text = mapText;
                }

                // country - a half-typed code reads as none, so the box is left alone until it is two letters
                string countries = string.Join(",", of("country").Select(x => x.Value).Where(v => v.Length > 0));
                if (_fCountry != null && CountryCodes(_fCountry.Text) != CountryCodes(countries))
                    _fCountry.Text = CountryCodes(countries).Replace(",", ", ");

                // region
                var shown = new HashSet<WorldRegion>();
                var hidden = new HashSet<WorldRegion>();
                foreach (var term in of("region"))
                    foreach (string piece in term.Value.Split(','))
                    {
                        string code = piece.Trim();
                        bool exclude = code.StartsWith("-") || code.StartsWith("!");
                        if (exclude) code = code.Substring(1).Trim();
                        foreach (var r in _regionButtons.Keys)
                            if (code.Equals(ShortName(r), StringComparison.OrdinalIgnoreCase)
                                || code.Equals(r.ToString(), StringComparison.OrdinalIgnoreCase))
                            {
                                if (exclude) { hidden.Add(r); shown.Remove(r); }
                                else { shown.Add(r); hidden.Remove(r); }
                            }
                    }
                if (!shown.SetEquals(_filters.Regions) || !hidden.SetEquals(_filters.HiddenRegions))
                {
                    _filters.Regions.Clear();
                    _filters.Regions.UnionWith(shown);
                    _filters.HiddenRegions.Clear();
                    _filters.HiddenRegions.UnionWith(hidden);
                    PaintRegionButtons();
                }

                // mod - one each; SetEntries does nothing when they are the same
                if (_modFilter != null)
                    _modFilter.SetEntries(of("mod").Select(x => x.Value).Where(v => v.Length > 0));

                // mode - PVE,NOKOS; spaces and case do not matter
                var modes = new HashSet<string>(_filters.GameModes.Comparer);
                foreach (var term in of("mode"))
                    foreach (string piece in term.Value.Split(','))
                    {
                        string want = piece.Replace(" ", "").Trim();
                        foreach (string k in _modeButtons.Keys)
                            if (want.Length > 0 && k.Replace(" ", "").Equals(want, StringComparison.OrdinalIgnoreCase)) modes.Add(k);
                    }
                if (!modes.SetEquals(_filters.GameModes))
                {
                    _filters.GameModes.Clear();
                    _filters.GameModes.UnionWith(modes);
                    PaintGameModeButtons();
                    AskRelaySearch();
                }

                // ping - "ping:<100" reads as 100
                var pt = last("ping");
                string ping = pt == null ? "" : new string(pt.Value.Where(char.IsDigit).ToArray());
                if (_fPing != null && (_fPing.Text ?? "").Trim() != ping) _fPing.Text = ping;

                // players
                if (_playerRange != null)
                {
                    int lo = 0, hi = BrowserFilters.PlayerCeiling;
                    var pl = last("players");
                    if (pl != null) SearchQuery.TryPlayers(pl.Value, BrowserFilters.PlayerCeiling, out lo, out hi);
                    if (_playerRange.Low != lo || _playerRange.High != hi) _playerRange.SetRange(lo, hi);
                }

                // ip
                var ipt = last("ip");
                string ip = ipt == null ? "" : ipt.Value;
                if (_fAddr != null && (_fAddr.Text ?? "").Trim() != ip) _fAddr.Text = ip;
            }
            finally { _syncingSearch = false; }

            ReadFilterUi();
            PaintFilterToggle();
        }

        // ------------------------------------------------------ map hint --
        //
        // A plain word is never read as a map ("outpost" is a map AND part of 19
        // other servers' names). When one IS the name of a map in the list, a
        // small "map:outpost?" sits at the box's right end; a click turns the
        // word into the term.

        private Label _mapHint;
        private ToolTip _mapHintTip;
        private string _mapHintWord, _mapHintMap;

        /// <summary>Map names in the current list, by lower case name - rebuilt when the list changes.</summary>
        private Dictionary<string, string> _mapNames = new Dictionary<string, string>();
        private object _mapNamesFor;
        private int _mapNamesCount = -1;

        private Dictionary<string, string> MapNamesInList()
        {
            var cache = _cache;
            if (cache == null) return _mapNames;
            if (!ReferenceEquals(cache, _mapNamesFor) || cache.Count != _mapNamesCount)
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var srv in cache)
                {
                    string m = (srv.Map ?? "").Trim();
                    if (m.Length >= 3 && !d.ContainsKey(m)) d[m] = m;
                }
                _mapNames = d;
                _mapNamesFor = cache;
                _mapNamesCount = cache.Count;
            }
            return _mapNames;
        }

        private void UpdateMapHint()
        {
            if (_mapHint == null || _search == null) return;

            string word = null, map = null;
            // Streamer mode hides what is typed; the hint would show it.
            if (!StreamerMode.On && _search.Text.Length > 0)
            {
                string free;
                List<SearchQuery.Term> terms;
                SearchQuery.Parse(_search.Text, out free, out terms);
                if (!terms.Any(t => t.Key == "map"))
                {
                    var maps = MapNamesInList();
                    foreach (string w in BrowserFilters.SearchWords(free))
                        if (maps.TryGetValue(w, out map)) { word = w; break; }
                }
            }

            if (word == null) { _mapHint.Visible = false; return; }

            string text = "map:" + map + "?";
            int textWidth = TextRenderer.MeasureText(_search.Text, _search.Font).Width;
            int hintWidth = TextRenderer.MeasureText(text, _mapHint.Font).Width + 6;
            int right = _search.Right - 24;                       // left of the X
            if (textWidth + hintWidth + 36 > _search.Width) { _mapHint.Visible = false; return; }

            _mapHintWord = word;
            _mapHintMap = map;
            _mapHint.Text = text;
            _mapHint.Bounds = new Rectangle(right - hintWidth, _search.Top + 2, hintWidth, _search.Height - 4);
            _mapHintTip.SetToolTip(_mapHint, "\"" + word + "\" is also a map. Click to show only servers on map "
                                              + map + " (map:" + map + ").\r\nWithout it, \"" + word
                                              + "\" only searches server names.");
            _mapHint.Visible = true;
            _mapHint.BringToFront();
        }

        /// <summary>The hint was clicked: the word becomes map:word.</summary>
        private void TakeMapHint()
        {
            if (_mapHintWord == null || _search == null) return;
            var once = new System.Text.RegularExpressions.Regex(
                "(^|\\s)[\"“”]?" + System.Text.RegularExpressions.Regex.Escape(_mapHintWord) + "[\"“”]?(?=\\s|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string rest = once.Replace(_search.Text, "", 1).Trim();
            _search.Text = (rest.Length > 0 ? rest + " " : "") + SearchQuery.TermText("map", _mapHintMap, false);
            _search.Focus();
            _search.SelectionStart = _search.Text.Length;
            ApplyFilters();
        }

        // ------------------------------------------------- saved filters --
        //
        // The filters panel and the game-mode buttons, kept in filters.txt (per
        // game) so the launcher reopens with the filters the player last used -
        // as it already does with the tab and the search box. What is saved is
        // the CONTROLS, not _filters: ReadFilterUi rebuilds _filters from them,
        // and the tab and search box are saved on their own.

        /// <summary>Between mod names in the "mods" value - a character no name has.</summary>
        private const char SavedListSep = '\u001f';

        /// <summary>True while RestoreFilterUi fills the controls, so the half-filled panel is not saved.</summary>
        private bool _restoringFilters;

        private void SaveFilterUi()
        {
            if (_restoringFilters || _filterPanel == null) return;
            var d = new Dictionary<string, string>();
            d["name"] = _fName != null ? _fName.Text : "";
            d["address"] = _fAddr != null ? _fAddr.Text : "";
            d["map"] = _fMap != null ? _fMap.Text : "";
            d["country"] = _fCountry != null ? _fCountry.Text : "";
            d["regions"] = string.Join(",", _filters.Regions.Select(r => r.ToString()));
            d["hiddenRegions"] = string.Join(",", _filters.HiddenRegions.Select(r => r.ToString()));
            d["mods"] = _modFilter != null ? string.Join(SavedListSep.ToString(), _modFilter.Entries) : "";
            d["gameModes"] = string.Join(SavedListSep.ToString(), _filters.GameModes);
            d["ping"] = _fPing != null ? _fPing.Text : "";
            if (_playerRange != null) d["players"] = _playerRange.Low + "-" + _playerRange.High;
            if (_timeRange != null) d["time"] = _timeRange.Low + "-" + _timeRange.High;
            d["third"] = (_segThird != null ? _segThird.SelectedIndex : 0).ToString();
            d["modsMode"] = (_segMods != null ? _segMods.SelectedIndex : 0).ToString();
            d["noPassword"] = _chkNoPass != null && _chkNoPass.Checked ? "1" : "0";
            d["hideFull"] = _chkHideFull != null && _chkHideFull.Checked ? "1" : "0";
            d["hideEmpty"] = _chkHideEmpty != null && _chkHideEmpty.Checked ? "1" : "0";
            d["hideFakes"] = _chkHideFakes == null || _chkHideFakes.Checked ? "1" : "0";
            ServerStore.SaveFilters(d);
        }

        /// <summary>
        /// Puts the saved filters back into the controls, at start-up. Any
        /// value that no longer reads (a region renamed, a range past the
        /// slider's end) is skipped, leaving that control as built.
        /// </summary>
        private void RestoreFilterUi()
        {
            var d = ServerStore.LoadFilters();
            if (d.Count == 0 || _filterPanel == null) return;

            _restoringFilters = true;
            try
            {
                string v;
                if (_fName != null && d.TryGetValue("name", out v)) _fName.Text = v;
                if (_fAddr != null && d.TryGetValue("address", out v)) _fAddr.Text = v;
                if (_fMap != null && d.TryGetValue("map", out v)) _fMap.Text = v;
                if (_fCountry != null && d.TryGetValue("country", out v)) _fCountry.Text = v;
                if (_fPing != null && d.TryGetValue("ping", out v)) _fPing.Text = v;

                Action<string, HashSet<WorldRegion>> regions = (key, set) =>
                {
                    string list;
                    if (!d.TryGetValue(key, out list)) return;
                    set.Clear();
                    foreach (string part in list.Split(','))
                    {
                        WorldRegion r;
                        if (Enum.TryParse(part.Trim(), out r) && Enum.IsDefined(typeof(WorldRegion), r)) set.Add(r);
                    }
                };
                regions("regions", _filters.Regions);
                regions("hiddenRegions", _filters.HiddenRegions);
                _filters.HiddenRegions.ExceptWith(_filters.Regions);
                PaintRegionButtons();

                if (d.TryGetValue("gameModes", out v) && _modeButtons.Count > 0)
                {
                    _filters.GameModes.Clear();
                    foreach (string m in v.Split(SavedListSep))
                        if (_modeButtons.ContainsKey(m)) _filters.GameModes.Add(m);
                    PaintGameModeButtons();
                }

                if (_modFilter != null && d.TryGetValue("mods", out v))
                    foreach (string m in v.Split(SavedListSep))
                        if (m.Trim().Length > 0) _modFilter.Add(m);

                Func<string, int, int, int[]> range = (key, min, max) =>
                {
                    string r;
                    if (!d.TryGetValue(key, out r)) return null;
                    string[] p = r.Split('-');
                    int lo, hi;
                    if (p.Length != 2 || !int.TryParse(p[0], out lo) || !int.TryParse(p[1], out hi)) return null;
                    if (lo < min || hi > max || lo > hi) return null;
                    return new[] { lo, hi };
                };
                int[] got;
                if (_playerRange != null && (got = range("players", 0, BrowserFilters.PlayerCeiling)) != null)
                    _playerRange.SetRange(got[0], got[1]);
                if (_timeRange != null && (got = range("time", 0, 24)) != null)
                    _timeRange.SetRange(got[0], got[1]);

                int idx;
                if (_segThird != null && d.TryGetValue("third", out v) && int.TryParse(v, out idx) && idx >= 0 && idx <= 2)
                    _segThird.SelectedIndex = idx;
                if (_segMods != null && d.TryGetValue("modsMode", out v) && int.TryParse(v, out idx) && idx >= 0 && idx <= 2)
                    _segMods.SelectedIndex = idx;

                if (_chkNoPass != null && d.TryGetValue("noPassword", out v)) _chkNoPass.Checked = v == "1";
                if (_chkHideFull != null && d.TryGetValue("hideFull", out v)) _chkHideFull.Checked = v == "1";
                if (_chkHideEmpty != null && d.TryGetValue("hideEmpty", out v)) _chkHideEmpty.Checked = v == "1";
                if (_chkHideFakes != null && d.TryGetValue("hideFakes", out v)) _chkHideFakes.Checked = v != "0";
            }
            finally { _restoringFilters = false; }

            // The restored filters show in the search box as terms.
            WriteFilterTermsToSearch();

            // The controls' own change events queued a filter pass; it is not
            // wanted yet - there is no list - and the first render reads the
            // panel anyway. _filters is brought up to date here instead.
            _typeTimer.Stop();
            ReadFilterUi();
            PaintFilterToggle();

            // The service's answer for restored mods and game modes comes back
            // through BeginInvoke, which fails without a window - and a failed
            // ask is never repeated (AskRelay's "asking" marker stays set). So
            // it is asked once the window exists.
            if (IsHandleCreated) AskRelaySearch();
            else
            {
                EventHandler once = null;
                once = (s, e) => { HandleCreated -= once; AskRelaySearch(); };
                HandleCreated += once;
            }
        }

        /// <summary>
        /// Puts every map the launcher knows into the dropdown.
        ///
        /// Built from what has been seen rather than a hard-coded list: DayZ
        /// gains maps constantly and a fixed list would be wrong within a month.
        ///
        /// NOT ONLY THE MAPS ON SCREEN. That was the whole of it, so on LAN,
        /// Recent or Favorites - a handful of servers - the dropdown offered
        /// two or three maps. Every map in the Beautiful Potato server list is
        /// offered (see Relay.TryMaps), fetched once in the background, plus
        /// any on screen it does not have - a LAN server's own map, say.
        ///
        /// Not maps.txt, which KnownMaps searches by: Steam's master list
        /// answers with other games' servers now and then, and their maps are
        /// in there too.
        /// </summary>
        private void FillMapChoices()
        {
            if (_fMap == null || _fMap.DroppedDown) return;

            if (!_listMapsAsked)
            {
                _listMapsAsked = true;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var found = Relay.TryMaps();
                    if (found == null || found.Count == 0) return;
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (_closing) return;
                            _listMaps = found;
                            FillMapChoices();
                        }));
                    }
                    catch { }     // the window closed meanwhile
                });
            }

            try
            {
                var maps = _cache
                    .Select(s2 => (s2.Map ?? "").Trim())
                    .Where(m => m.Length > 0)
                    .Concat(_listMaps ?? new List<string>())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                // Rebuilding while the list is open would close it, so only
                // touch it when the contents have actually changed.
                if (TypeAhead.ChoiceCount(_fMap) == maps.Length + 1) return;

                var all = new string[maps.Length + 1];
                all[0] = "(any map)";
                Array.Copy(maps, 0, all, 1, maps.Length);

                RefillCombo(_fMap, all);
            }
            catch { }
        }

        /// <summary>Map names from the server list - see FillMapChoices.</summary>
        private List<string> _listMaps;
        private bool _listMapsAsked;

        /// <summary>
        /// The servers the Country dropdown is counted from: the list on screen
        /// plus the saved Community and Official lists, each once. Without the
        /// saved lists, LAN, Recent or Favorites - a handful of servers -
        /// offered one or two countries.
        /// </summary>
        private IEnumerable<BrowserServer> ChoiceServers()
        {
            var lists = new List<List<BrowserServer>> { _cache };
            foreach (var tab in new[] { Tab.Community, Tab.Official })
            {
                var l = SavedList(tab);
                if (!lists.Contains(l)) lists.Add(l);
            }
            return lists.SelectMany(l => l);
        }

        /// <summary>
        /// A tab's servers, as saved - read from disk once and then kept.
        /// </summary>
        private List<BrowserServer> SavedList(Tab tab)
        {
            string key = tab + "/" + (Games.IsZomboid || TabForcesAllBuilds(tab) ? "all" : _browseMode);
            List<BrowserServer> c;
            if (_caches.TryGetValue(key, out c)) return c;

            c = ServerStore.LoadList(key, _lastSeen);
            _caches[key] = c;
            if (c.Count > 0) _cacheTimes[key] = ServerStore.ListSavedAt(key);
            return c;
        }

        /// <summary>
        /// One small tri-state button per region.
        ///
        /// Off means the region is not mentioned at all, which is different
        /// from excluded: with nothing picked every region shows, and the
        /// moment one is picked the rest are implicitly out. Excluded is the
        /// third state, for "everywhere except here".
        /// </summary>
        private void BuildRegionButtons(Control parent, int x, int y)
        {
            _regionButtons.Clear();

            foreach (var region in IpRegion.All)
            {
                var b = new Button
                {
                    Text = ShortName(region),
                    Bounds = new Rectangle(x, y, 34, 23),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Panel2,
                    ForeColor = Color.Gainsboro,
                    Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
                    Tag = region,
                    TabStop = false
                };
                b.FlatAppearance.BorderColor = Color.FromArgb(75, 75, 82);

                var captured = region;
                b.Click += (s2, e2) =>
                {
                    CycleRegion(captured);
                    PaintRegionButtons();
                    QueueFilter();
                };

                new ToolTip().SetToolTip(b, IpRegion.Name(region)
                    + " - click to show only this, again to hide it, again for neither.");

                parent.Controls.Add(b);
                _regionButtons[region] = b;
                x += 36;
            }

            PaintRegionButtons();
        }

        /// <summary>Short enough to fit on a 34px button.</summary>
        private static string ShortName(WorldRegion r)
        {
            switch (r)
            {
                case WorldRegion.NorthAmerica: return "NA";
                case WorldRegion.SouthAmerica: return "SA";
                case WorldRegion.Europe:       return "EU";
                case WorldRegion.Asia:         return "AS";
                case WorldRegion.Oceania:      return "OC";
                case WorldRegion.MiddleEast:   return "ME";
                case WorldRegion.Africa:       return "AF";
                default:                       return "??";
            }
        }

        private readonly Dictionary<WorldRegion, Button> _regionButtons =
            new Dictionary<WorldRegion, Button>();

        private void CycleRegion(WorldRegion r)
        {
            if (_filters.Regions.Contains(r))
            {
                _filters.Regions.Remove(r);
                _filters.HiddenRegions.Add(r);
            }
            else if (_filters.HiddenRegions.Contains(r))
            {
                _filters.HiddenRegions.Remove(r);
            }
            else
            {
                _filters.Regions.Add(r);
            }
        }

        private void PaintRegionButtons()
        {
            foreach (var kv in _regionButtons)
            {
                bool shown = _filters.Regions.Contains(kv.Key);
                bool hidden = _filters.HiddenRegions.Contains(kv.Key);

                kv.Value.BackColor = shown ? Color.FromArgb(60, 95, 60)
                                   : hidden ? Color.FromArgb(95, 55, 55)
                                   : Panel2;
                kv.Value.ForeColor = shown || hidden ? Color.White : Color.Gainsboro;
                kv.Value.FlatAppearance.BorderColor = shown ? Color.FromArgb(90, 140, 90)
                                                    : hidden ? Color.FromArgb(150, 80, 80)
                                                    : Color.FromArgb(75, 75, 82);
            }
        }

        /// <summary>
        /// Puts the countries actually present into the dropdown, busiest
        /// first, so the list is the handful that matter rather than 239.
        /// </summary>
        private void FillCountryChoices()
        {
            if (_fCountry == null || _fCountry.DroppedDown) return;

            try
            {
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var srv in ChoiceServers())
                {
                    string cc = IpRegion.Country(srv.Host);
                    if (cc.Length == 0) continue;
                    int n;
                    counts[cc] = counts.TryGetValue(cc, out n) ? n + 1 : 1;
                }

                var ordered = counts.OrderByDescending(k => k.Value)
                                    .Select(k => k.Key + "   (" + k.Value + ")")
                                    .ToArray();

                if (TypeAhead.ChoiceCount(_fCountry) == ordered.Length + 1) return;

                var all = new string[ordered.Length + 1];
                all[0] = "(any country)";
                Array.Copy(ordered, 0, all, 1, ordered.Length);

                RefillCombo(_fCountry, all);
            }
            catch { }
        }

        /// <summary>
        /// Reads the country box: codes separated by commas, a leading minus
        /// meaning "hide this one".
        /// </summary>
        private void ReadCountryFilter()
        {
            _filters.Countries.Clear();
            _filters.HiddenCountries.Clear();

            string text = _fCountry == null ? "" : (_fCountry.Text ?? "").Trim();
            if (text.Length == 0
                || text.StartsWith("(any", StringComparison.OrdinalIgnoreCase)) return;

            foreach (string piece in text.Split(',', ';', ' '))
            {
                string t = piece.Trim();
                if (t.Length == 0) continue;

                bool exclude = t[0] == '-' || t[0] == '!';
                if (exclude) t = t.Substring(1).Trim();

                // The dropdown shows "US   (2084)"; keep only the code.
                int space = t.IndexOf(' ');
                if (space > 0) t = t.Substring(0, space);

                if (t.Length != 2) continue;

                if (exclude) _filters.HiddenCountries.Add(t);
                else _filters.Countries.Add(t);
            }
        }

        /// <summary>
        /// Opens or closes the filter panel.
        ///
        /// THE AREA UNDER THE SERVER LIST KEEPS ITS LAYOUT.
        ///
        /// Opening the panel takes room from everything below it. Left to
        /// WinForms, every control in the lower area - the mod list, its
        /// search bar, the description, the log - was resized to fit, twenty-odd
        /// windows, and that was most of the pause on every open and close.
        /// Instead the lower area is held at its size while the panel is open,
        /// and its bottom edge runs off the bottom of the window. Closing the
        /// panel gives it back its room exactly, with nothing to recalculate.
        ///
        /// The panel's lists are already filled (see RefreshFilterChoices) and
        /// its windows already built (see PrebuildFilterPanelStep), so there
        /// is nothing else to do here.
        /// </summary>
        private void SetFiltersOpen(bool open)
        {
            if (_filterPanel == null || _filterPanel.Visible == open) return;

            // Opening Filters is a clear sign the player is about to want the
            // mod list; waiting out the startup delay would show it empty.
            if (open) WarmModIndexNow();

            // Still being built in the background - finish it now.
            if (_prebuildQueue == null || _prebuildQueue.Count > 0)
            {
                _prebuildTimer.Stop();
                CreateWindows(_filterPanel);
                _prebuildQueue = new Queue<Control>();
            }

            if (open) HoldLowerArea(true);

            _filterPanel.Visible = open;
            PaintFilterToggle();

            if (!open) HoldLowerArea(false);
        }

        /// <summary>
        /// Stops, or restarts, the area under the server list following its
        /// container's size. See SetFiltersOpen.
        /// </summary>
        private void HoldLowerArea(bool hold)
        {
            SplitContainer outer;
            if (!_splitters.TryGetValue("list", out outer) || hold == _lowerHeld) return;

            var holder = outer.Panel2;
            _lowerHeld = hold;
            if (hold)
            {
                holder.SuspendLayout();
                holder.Resize += FollowHolder;
            }
            else
            {
                holder.Resize -= FollowHolder;
                holder.ResumeLayout(true);
            }
        }

        /// <summary>
        /// While held, the lower area still follows anything that would leave
        /// a gap - the window widened, or the split dragged to give it more
        /// room. It is only ever allowed to be cut off, never to fall short.
        /// </summary>
        private void FollowHolder(object sender, EventArgs e)
        {
            var holder = (Control)sender;
            foreach (Control c in holder.Controls)
            {
                if (c.Dock != DockStyle.Fill) continue;
                if (c.Width == holder.ClientSize.Width && c.Height >= holder.ClientSize.Height) continue;

                holder.ResumeLayout(true);
                holder.SuspendLayout();
                return;
            }
        }

        private bool _lowerHeld;

        /// <summary>
        /// Creates the windows of a control and everything in it, shown or
        /// not. Reading Handle creates it; a child's window is created inside
        /// its parent's, which is why the parent goes first.
        /// </summary>
        private static void CreateWindows(Control root)
        {
            if (root == null || root.IsDisposed) return;
            IntPtr unused = root.Handle;
            foreach (Control child in root.Controls) CreateWindows(child);
        }

        /// <summary>
        /// Builds the filter panel's windows while it is still closed, a few
        /// at a time, then fills its lists.
        ///
        /// WinForms only creates a control's window when it is first shown, so
        /// the first click on FILTERS used to build thirty-odd of them at once.
        /// Done here in small slices between everything else, no single step
        /// is long enough to notice.
        /// </summary>
        private void PrebuildFilterPanelStep()
        {
            if (_filterPanel == null || _filterPanel.IsDisposed) { _prebuildTimer.Stop(); return; }

            if (_prebuildQueue == null)
            {
                // Parents before children: a window is created inside its parent's.
                _prebuildQueue = new Queue<Control>();
                var pending = new Stack<Control>();
                pending.Push(_filterPanel);
                while (pending.Count > 0)
                {
                    var c = pending.Pop();
                    _prebuildQueue.Enqueue(c);
                    for (int i = c.Controls.Count - 1; i >= 0; i--) pending.Push(c.Controls[i]);
                }
                _prebuildTimer.Interval = 30;
            }

            var sw = Stopwatch.StartNew();
            while (_prebuildQueue.Count > 0 && sw.ElapsedMilliseconds < 12)
            {
                var c = _prebuildQueue.Dequeue();
                if (!c.IsDisposed && !c.IsHandleCreated) { IntPtr unused = c.Handle; }
            }

            if (_prebuildQueue.Count > 0) return;
            _prebuildTimer.Stop();
            RefreshFilterChoices();
        }

        /// <summary>
        /// Lights the FILTERS button while the panel is open.
        ///
        /// Without it the button looks the same either way, and the only clue
        /// that filters exist at all is a panel the player has to remember
        /// opening.
        /// </summary>
        private void PaintFilterToggle()
        {
            if (_filterToggle == null) return;

            bool open = _filterPanel != null && _filterPanel.Visible;

            // Whether anything is SET matters more than whether the panel is
            // open: a filter left on with the panel closed is invisible, and
            // "why can I not see any servers" usually ends there.
            bool narrowed = _filters != null && _filters.AnyPlayerChose;

            _filterToggle.BackColor = open ? Color.FromArgb(60, 95, 60) : Panel2;

            _filterToggle.ForeColor = narrowed
                ? Color.FromArgb(255, 200, 90)          // amber: filters are on
                : open ? Color.White : Color.Gainsboro;

            _filterToggle.FlatAppearance.BorderColor = narrowed
                ? Color.FromArgb(190, 150, 70)
                : open ? Color.FromArgb(100, 150, 100)
                : Color.FromArgb(75, 75, 82);

            _filterToggle.Text = (narrowed ? "FILTERS \u2022 " : "FILTERS ")
                               + (open ? "\u25B2" : "\u25BC");
        }

        /// <summary>
        /// The chip list changed, so rebuild the filter from it.
        ///
        /// Rebuilt wholesale rather than added to or removed from: the control
        /// owns the entries, and mirroring its edits one at a time is how the
        /// two drift apart.
        /// </summary>
        private void ModFilterChanged()
        {
            _filters.RequiredMods.Clear();
            foreach (string m in _modFilter.Entries) _filters.RequiredMods.Add(m);
            PublishRequiredMods();
            AskRelaySearch();

            if (_filters.RequiredMods.Count > 0)
            {
                lock (_modListLock) _newModMatches = true;   // render once on the way in
                StartModSweep();
            }

            QueueFilter();
        }

        /// <summary>
        /// Sends the sweep round again for servers whose mods are still
        /// unknown, and re-renders every few seconds so matches appear as they
        /// are found.
        /// </summary>
        private void StartModSweep()
        {
            _sweepModLists = true;

            // Only servers with no mod list yet are re-asked. Clearing the
            // whole "already asked" set would re-ping thousands of servers that
            // were answered seconds ago - the point is to fill the gaps, not to
            // start over.
            lock (_pingLock)
            {
                var again = new List<string>();
                foreach (var r in _rows)
                    if (!r.IsHeading && KnownModsFor(r.Endpoint) == null) again.Add(r.Endpoint);
                foreach (string ep in again) _asked.Remove(ep);
            }

            SweepAll(_rows);
            _modSweepTimer.Start();
        }

        /// <summary>
        /// Warms the mod index and starts collecting, a little after the window
        /// has settled.
        ///
        /// DELIBERATELY LATE. The first thing a player does is look at the list
        /// and type in the search box, and both have to be instant. Reading a
        /// seven megabyte index and starting twelve thousand queries while that
        /// is happening would be felt. A few seconds later, nothing is.
        /// </summary>
        private void BeginBackgroundModIndex()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    // Off the UI thread: this parses the whole file and builds
                    // the popularity tally once, so opening the dropdown never
                    // has to walk it.
                    int known;
                    lock (_modListLock)
                    {
                        known = ServerMods.Count;

                        _modPopularity.Clear();
                        foreach (var kv in ServerMods)
                            foreach (string m in kv.Value)
                            {
                                int n;
                                _modPopularity[m] = _modPopularity.TryGetValue(m, out n) ? n + 1 : 1;
                            }
                    }

                    BeginInvoke((Action)(() =>
                    {
                        if (_closing) return;
                        Log("Mod index: " + known + " server(s) already known. "
                            + "Reading the rest in the background.");

                        // The panel may already be open and showing empty
                        // lists - fill them now that there is something to put
                        // in them.
                        RefreshFilterChoices();

                        StartModSweep();
                    }));
                }
                catch { }
            });
        }

        /// <summary>
        /// Every mod the launcher has ever seen a server ask for, commonest
        /// first - which puts the mods worth filtering on at the top rather
        /// than burying them among one-server curiosities.
        /// </summary>
        private void FillModChoices()
        {
            // Never while it is open - see RefreshFilterChoices for why.
            if (_fMod == null || _fMod.DroppedDown) return;

            try
            {
                // WHY THIS USED TO TAKE SECONDS
                //
                //   1. It counted every mod of every server - 370,000 entries -
                //      WHILE HOLDING the lock that sixteen sweep workers are
                //      taking constantly. The click waited its turn behind
                //      them, over and over.
                //   2. It then handed a ComboBox three thousand items with
                //      AutoCompleteSource.ListItems set, and WinForms rebuilds
                //      the whole box every time the collection changes. That
                //      alone is worth seconds - see TypeAhead, which replaced
                //      the autocomplete.
                //
                // Now the tally is kept up to date as mod lists arrive, so this
                // copies a small dictionary under a brief lock and sorts it
                // outside. The list is capped, because nobody scrolls three
                // thousand entries - and the box is editable, so anything not
                // shown can still be typed.
                // The service's list counts every listed server, not only those
                // read here - so it is the one to show once it has arrived.
                KeyValuePair<string, int>[] tally;
                var picker = _relayModPicker;
                if (picker != null)
                {
                    if (ReferenceEquals(picker, _modChoiceSource) && TypeAhead.ChoiceCount(_fMod) > 0) return;
                    _modChoiceSource = picker;
                    _modChoiceCount = -1;           // a different list: always refill
                    tally = picker.ToArray();
                }
                else
                lock (_modListLock)
                {
                    // Unchanged since the last fill - nothing to sort.
                    if (_modPopularity.Count == _modChoiceCount
                        && TypeAhead.ChoiceCount(_fMod) > 0) return;
                    tally = _modPopularity.ToArray();
                }

                var ordered = tally
                    .OrderByDescending(k => k.Value)
                    .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                    .Take(ModChoicesShown)
                    .Select(k => k.Key + "   (" + k.Value + " servers)")
                    .ToArray();

                // Rebuilding an unchanged list would pay the autocomplete cost
                // for nothing.
                if (TypeAhead.ChoiceCount(_fMod) == ordered.Length && _modChoiceCount == tally.Length) return;
                _modChoiceCount = tally.Length;

                // Belt and braces: nothing this method does should be able to
                // reach AddModFilter, but rebuilding a live ComboBox raises
                // several events and one more guard costs nothing.
                if (_fillingModChoices) return;
                _fillingModChoices = true;

                try { RefillCombo(_fMod, ordered); }
                finally { _fillingModChoices = false; }
            }
            catch { _fillingModChoices = false; }
        }

        private bool _fillingModChoices;

        /// <summary>
        /// Replaces a combo's items, keeping what is typed in it.
        ///
        /// These boxes no longer use Windows' autocomplete at all - attaching
        /// it cost half a second a refill and could crash the launcher with no
        /// trace. TypeAhead narrows the list as the player types instead.
        /// </summary>
        private static void RefillCombo(ComboBox box, string[] items)
        {
            TypeAhead.SetChoices(box, items);
        }

        /// <summary>
        /// How many mods the dropdown offers. The rest are still filterable by
        /// typing - this is about what is worth scrolling.
        /// </summary>
        private const int ModChoicesShown = 400;

        private int _modChoiceCount = -1;

        /// <summary>The service's mod list the picker was last filled from, if it was.</summary>
        private object _modChoiceSource;

        /// <summary>
        /// How many servers run each mod, kept current as lists arrive rather
        /// than counted from scratch when the dropdown opens.
        /// </summary>
        private readonly Dictionary<string, int> _modPopularity =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------ known server mods --
        //
        // What each server was last seen asking for. Read from disk at startup
        // so the mod filter is useful immediately, and added to every time a
        // server answers an A2S_RULES query.

        private readonly object _modListLock = new object();

        private Dictionary<string, List<string>> _serverMods;

        private Dictionary<string, List<string>> ServerMods
        {
            get
            {
                lock (_modListLock)
                {
                    if (_serverMods == null) _serverMods = ServerStore.LoadServerMods();
                    return _serverMods;
                }
            }
        }

        private bool _serverModsDirty;

        /// <summary>The mods a server is known to run, or null if never asked.</summary>
        private List<string> KnownModsFor(BrowserServer s)
        {
            return s == null ? null : KnownModsFor(s.Endpoint);
        }

        private List<string> KnownModsFor(Row r)
        {
            return r == null ? null : KnownModsFor(r.Endpoint);
        }

        private List<string> KnownModsFor(string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint)) return null;

            lock (_modListLock)
            {
                List<string> mods;
                return ServerMods.TryGetValue(endpoint, out mods) ? mods : null;
            }
        }

        /// <summary>
        /// Whether the background sweep also reads mod lists.
        ///
        /// On from startup, because a mod filter is useless if it starts empty
        /// and only begins learning once somebody uses it. It costs nothing the
        /// player can feel: it is confined to the background sweep, which was
        /// already walking the same servers.
        /// </summary>
        private bool _sweepModLists = true;

        /// <summary>
        /// Set when a server whose mods were just read satisfies the current
        /// filter - the only event that can add a row to a mod-filtered list.
        /// </summary>
        private bool _newModMatches;

        /// <summary>
        /// The mods being filtered on, as a snapshot the worker threads can
        /// read safely.
        ///
        /// THIS IS WHY IT EXISTS: the workers used to enumerate
        /// _filters.RequiredMods directly while the player was adding and
        /// removing entries on the UI thread. A HashSet being modified during
        /// enumeration throws InvalidOperationException, and an unhandled
        /// exception on a background thread TERMINATES THE PROCESS - no dialog,
        /// no catch, the launcher just vanishes. Reproduced in 59,000
        /// iterations.
        ///
        /// The reference is swapped whole, never mutated, so a worker either
        /// sees the old array or the new one and both are complete.
        /// </summary>
        private volatile string[] _requiredModsSnapshot = new string[0];

        /// <summary>Republishes the snapshot. UI thread only.</summary>
        private void PublishRequiredMods()
        {
            var copy = new string[_filters.RequiredMods.Count];
            _filters.RequiredMods.CopyTo(copy);
            _requiredModsSnapshot = copy;
        }

        /// <summary>Whether one mod list satisfies every mod the player asked for.</summary>
        private bool MatchesRequiredMods(List<string> mods)
        {
            if (mods == null) return false;

            var wanted = _requiredModsSnapshot;      // one atomic read
            if (wanted.Length == 0) return false;

            foreach (string want in wanted)
            {
                bool found = false;
                foreach (string has in mods)
                {
                    if (has.IndexOf(want, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    found = true;
                    break;
                }
                if (!found) return false;
            }
            return true;
        }

        /// <summary>How many servers in the current list have a known mod list.</summary>
        private int ModListsKnown()
        {
            int n = 0;
            lock (_modListLock)
            {
                foreach (var r in _rows)
                    if (!r.IsHeading && ServerMods.ContainsKey(r.Endpoint)) n++;
            }
            return n;
        }

        /// <summary>Files away what a server just told us it runs.</summary>
        private void RememberServerMods(string endpoint, ServerRules rules)
        {
            if (string.IsNullOrEmpty(endpoint) || rules == null) return;

            // The description arrives on the same reply as the mod list, so it
            // is filed here rather than costing a second query. Game mode
            // filtering reads it.
            if (!string.IsNullOrWhiteSpace(rules.Description))
            {
                lock (_modListLock)
                {
                    ServerDescriptions[endpoint] = rules.Description.Trim();
                    _serverModsDirty = true;
                }
            }

            if (rules.Mods == null) return;

            var names = new List<string>();
            foreach (var m in rules.Mods)
                if (m != null && !string.IsNullOrWhiteSpace(m.Name)) names.Add(m.Name.Trim());

            if (names.Count == 0) return;

            lock (_modListLock)
            {
                // Replacing a server's list means un-counting the old one, or
                // a server re-queried twice would count twice.
                List<string> before;
                if (ServerMods.TryGetValue(endpoint, out before))
                    foreach (string m in before)
                    {
                        int n;
                        if (_modPopularity.TryGetValue(m, out n))
                        {
                            if (n <= 1) _modPopularity.Remove(m);
                            else _modPopularity[m] = n - 1;
                        }
                    }

                ServerMods[endpoint] = names;

                foreach (string m in names)
                {
                    int n;
                    _modPopularity[m] = _modPopularity.TryGetValue(m, out n) ? n + 1 : 1;
                }

                _serverModsDirty = true;

                // Does THIS server satisfy the filter the player has set? The
                // list is right here, so the answer costs nothing, and it is
                // the only thing that can make the visible set change.
                if (!_newModMatches && _requiredModsSnapshot.Length > 0
                    && MatchesRequiredMods(names)) _newModMatches = true;
            }
        }

        /// <summary>
        /// Writes the mod index to disk, on a background thread.
        ///
        /// MEASURED: 60 ms and 8.5 MB at full size. That ran on the UI thread
        /// every three seconds while the sweep was active, holding the lock the
        /// mod dropdown needs - so opening that dropdown queued behind a file
        /// write. The snapshot is taken under the lock, which is quick; the
        /// writing happens outside it and off the thread that draws.
        /// </summary>
        private void SaveServerMods()
        {
            Dictionary<string, List<string>> snapshot;

            lock (_modListLock)
            {
                if (!_serverModsDirty || _serverMods == null) return;
                if (_savingServerMods) return;          // one writer is enough

                snapshot = new Dictionary<string, List<string>>(_serverMods, StringComparer.OrdinalIgnoreCase);
                _serverModsDirty = false;
                _savingServerMods = true;
            }

            Dictionary<string, string> descSnapshot;
            lock (_modListLock)
                descSnapshot = new Dictionary<string, string>(ServerDescriptions, StringComparer.OrdinalIgnoreCase);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ServerStore.SaveServerMods(snapshot);
                    ServerStore.SaveServerDescriptions(descSnapshot);
                }
                catch { }
                finally { lock (_modListLock) _savingServerMods = false; }
            });
        }

        private bool _savingServerMods;

        /// <summary>
        /// Two rows of toggles for the way a server says it plays.
        ///
        /// These match against the server NAME, because DayZ publishes nothing
        /// about game mode - a PvE server announces itself in its title and
        /// nowhere else. Several are selectable at once and they read as OR:
        /// "PvE or Trader" is a sensible ask, "PvE and Trader and Hardcore"
        /// usually is not, and would return nothing.
        /// </summary>
        private int BuildGameModeButtons(Control parent, int x, int y)
        {
            _modeButtons.Clear();

            string[] row1 = { "PVP", "PVE", "RP", "TRADER", "AI", "NO KOS", "KOS" };
            string[] row2 = { "HARDCORE", "DEATHMATCH", "PVP ZONES" };

            int top = y;
            foreach (string[] row in new[] { row1, row2 })
            {
                int cx = x;
                foreach (string mode in row)
                {
                    // Sized to the word so "DEATHMATCH" is not clipped and
                    // "AI" is not a slab of empty button.
                    int w = Math.Max(38, TextRenderer.MeasureText(mode,
                        new Font("Segoe UI", 7.5f, FontStyle.Bold)).Width + 14);

                    var b = new Button
                    {
                        Text = mode,
                        Bounds = new Rectangle(cx, top, w, 22),
                        FlatStyle = FlatStyle.Flat,
                        Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
                        Tag = mode,
                        TabStop = false
                    };

                    string captured = mode;
                    b.Click += (s2, e2) =>
                    {
                        if (_filters.GameModes.Contains(captured)) _filters.GameModes.Remove(captured);
                        else _filters.GameModes.Add(captured);

                        PaintGameModeButtons();
                        AskRelaySearch();
                        QueueFilter();
                    };

                    parent.Controls.Add(b);
                    _modeButtons[mode] = b;
                    cx += w + 4;
                }
                top += 25;
            }

            PaintGameModeButtons();
            return top + 4;
        }

        /// <summary>
        /// The description a server gave when it was last queried, or null.
        /// </summary>
        private string KnownDescriptionFor(BrowserServer s)
        {
            if (s == null) return null;

            lock (_modListLock)
            {
                string d;
                return ServerDescriptions.TryGetValue(s.Endpoint, out d) ? d : null;
            }
        }

        private Dictionary<string, string> _serverDescriptions;

        private Dictionary<string, string> ServerDescriptions
        {
            get
            {
                if (_serverDescriptions == null)
                    _serverDescriptions = ServerStore.LoadServerDescriptions();
                return _serverDescriptions;
            }
        }

        private readonly Dictionary<string, Button> _modeButtons =
            new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        private void PaintGameModeButtons()
        {
            foreach (var kv in _modeButtons)
            {
                bool on = _filters.GameModes.Contains(kv.Key);

                kv.Value.BackColor = on ? Color.FromArgb(60, 120, 60) : Panel2;
                kv.Value.ForeColor = on ? Color.White : Color.FromArgb(150, 150, 158);
                kv.Value.FlatAppearance.BorderColor = on
                    ? Color.FromArgb(110, 180, 110)
                    : Color.FromArgb(70, 70, 78);
            }
        }

        /// <summary>
        /// Fills every dropdown in the filter panel from what is known now.
        ///
        /// WHY NOT ON DropDown, WHICH IS THE OBVIOUS PLACE
        ///   Rebuilding a ComboBox's Items from inside its own DropDown event
        ///   means the list is being replaced at the exact moment Windows is
        ///   opening it. Click twice quickly and the second open lands in the
        ///   middle of the first rebuild - and because the shell autocomplete
        ///   object is unmanaged, the failure is an access violation, not an
        ///   exception: no stack trace, nothing in the log, the launcher just
        ///   disappears.
        ///
        ///   So the lists are built BEFORE anyone can click them - in the
        ///   background whether the panel is open or not, and again as new
        ///   data arrives. By the time the panel is opened, or a dropdown
        ///   clicked, there is nothing left to do.
        ///
        /// Skips any list that is currently open, because replacing the items
        /// under an open dropdown is the thing being avoided.
        /// </summary>
        private void RefreshFilterChoices()
        {
            if (_filterPanel == null) return;

            // Closed, the map and country lists only need redoing when the
            // server list has changed size - they walk every server.
            int servers = _cache == null ? 0 : _cache.Count;
            bool stale = _filterPanel.Visible || servers != _choicesServerCount;
            _choicesServerCount = servers;

            try
            {
                if (stale && _fMap != null && !_fMap.DroppedDown) FillMapChoices();
                if (stale && _fCountry != null && !_fCountry.DroppedDown) FillCountryChoices();
                if (_fMod != null && !_fMod.DroppedDown) FillModChoices();
                if (_filterPanel.Visible) FetchModPicker();
            }
            catch { }
        }

        private int _choicesServerCount = -1;

        /// <summary>
        /// Starts the mod index load immediately if the startup delay has not
        /// elapsed yet. Harmless to call repeatedly - the load itself only
        /// happens once.
        /// </summary>
        private void WarmModIndexNow()
        {
            if (!_modIndexStart.Enabled) return;      // already started or done

            _modIndexStart.Stop();
            BeginBackgroundModIndex();
        }

        /// <summary>
        /// A filter control changed. Debounces the actual work, and repaints
        /// the FILTERS button so the indicator keeps up with the controls.
        /// </summary>
        private void QueueFilter()
        {
            // Every caller is a filters panel control: the box shows its
            // filters as terms (map:krasna ...). See WriteFilterTermsToSearch.
            WriteFilterTermsToSearch();

            // Reading the panel is a handful of property reads and one small
            // string split - cheap enough to do per keystroke, and it is what
            // lets the button light up as soon as something is typed rather
            // than a second later when the timer fires.
            ReadFilterUi();
            PaintFilterToggle();

            _typeTimer.Stop();
            _typeTimer.Start();
        }

        /// <summary>How long after the last keystroke the one-shot search runs.</summary>
        private const int AutoSearchAfterMs = 5000;

        /// <summary>
        /// How long after the last keystroke the mod panel is allowed to
        /// refresh. Selecting a row queries the server for its mods, so doing it
        /// per keystroke is what made typing feel heavy.
        /// </summary>
        private const int ModsAfterTypingMs = 2000;

        private readonly System.Windows.Forms.Timer _modsDelay = new System.Windows.Forms.Timer();

        /// <summary>True while the player is still typing in the search box.</summary>
        private bool _typing;

        private readonly System.Windows.Forms.Timer _autoSearchTimer = new System.Windows.Forms.Timer();

        /// <summary>The last text actually sent to Steam, so it is never sent twice.</summary>
        private string _lastSteamSearch = "\u0000";

        /// <summary>
        /// Draws the current filters over the CACHED list. No network, ever.
        ///
        /// This used to compare the Steam filter key and force a full master
        /// list re-fetch whenever it changed. The search box feeds name_match
        /// into that key, so every single keystroke started another download of
        /// ten thousand servers - which is what made the app feel like it was
        /// dragging, and is a fine way to get rate limited. Searching now reads
        /// the cache and nothing else; RunSteamSearch is the only way to the
        /// network, and it runs once.
        /// </summary>
        private void ApplyFilters()
        {
            _typeTimer.Stop();
            ReadFilterUi();
            SaveFilterUi();

            if (IsSteamTab(_tab)) RenderFromCache();
            else RefreshMine();
        }

        /// <summary>
        /// Runs ONE narrowed query against Steam for whatever is in the search
        /// box, and folds the result into the cached list.
        ///
        /// It exists because Steam caps a list at 10,000 servers and DayZ has
        /// more than that - measured: the raw count reaches exactly 10,000 in
        /// about a second and never moves again, however long it is polled. A
        /// server the player is hunting for may simply not be in the copy on
        /// hand. Sending the name as a filter asks Steam a NARROWER question,
        /// and that answer can contain servers the cap left out.
        ///
        /// <paramref name="fromButton"/> only changes what the log says.
        /// </summary>
        private void RunSteamSearch(bool fromButton)
        {
            _autoSearchTimer.Stop();
            ReadFilterUi();

            if (!IsSteamTab(_tab)) { RefreshMine(); return; }

            // Show what the cache already has, immediately.
            RenderFromCache();

            // The name only: Steam knows nothing of map:krasna and the like,
            // and a box holding only filter terms has no name to ask for.
            string text = SearchFree.Trim();
            if (text.Length == 0) return;

            // The typing timer asks once per text. SEARCH always goes: the
            // player presses it BECAUSE the server isn't showing (or shows as
            // offline), and "already searched" told them nothing.
            if (!fromButton && string.Equals(text, _lastSteamSearch, StringComparison.OrdinalIgnoreCase))
                return;

            if (_pollTimer.Enabled && _slowSearchFor == null && _searchPending == null)
            {
                Log("A server query is already running - not starting another.");
                return;
            }

            _lastSteamSearch = text;
            Log(fromButton
                ? "SEARCH pressed - refreshing the list for \"" + text + "\"."
                : "No SEARCH pressed within " + (AutoSearchAfterMs / 1000)
                  + "s - refreshing the list once for \"" + text + "\".");
            RefreshCurrent(true);           // cancels any search still running

            // Answered when the fresh list arrives - see FinishSearch.
            _searchPending = text;
            StartSearchClock();
        }

        // ------------------------------------------------ search clock --
        //
        // SEARCH refreshes the list; when the fresh list still has nothing by
        // that name (the server list service doesn't know it), Steam is asked
        // for it by name - which can take a minute, so the button shows a
        // ticking clock and the status bar says what is happening until the
        // answer is in.

        private Button _searchButton;
        private readonly System.Windows.Forms.Timer _searchClock = new System.Windows.Forms.Timer();
        private DateTime _searchStartedUtc;

        /// <summary>The text SEARCH asked for, until the refreshed list arrives.</summary>
        private string _searchPending;

        /// <summary>The text being searched for on Steam by name (the slow search), until it finishes.</summary>
        private string _slowSearchFor;

        private void StartSearchClock()
        {
            _searchStartedUtc = DateTime.UtcNow;
            _searchClock.Stop();
            _searchClock.Start();
            TickSearchClock();
        }

        private void TickSearchClock()
        {
            if (_searchButton == null) return;
            var gone = DateTime.UtcNow - _searchStartedUtc;

            // Never left ticking: nothing is being fetched any more (a query
            // that ended some other way), or Steam is taking far too long.
            if (gone.TotalSeconds > 3 && !_pollTimer.Enabled && !_relayBusy)
            {
                StopSearch(ServersShown > 0 ? null : "Nothing found for \"" + (_slowSearchFor ?? _searchPending) + "\".");
                return;
            }
            if (gone.TotalMinutes >= 3)
            {
                Log("Search stopped after 3 minutes without an answer.");
                _pollTimer.Stop();
                SteamServerList.Stop();
                _appendWhileLoading = false;
                StopSearch("Steam didn't answer the search in time - try again later.");
                return;
            }

            int n = (int)gone.TotalSeconds;
            // SEARCH stays SEARCH; dots after it come and go while it works:
            // "SEARCH." "SEARCH.." "SEARCH..." - the trailing spaces keep the
            // word from shifting as they change.
            int dots = 1 + (int)(gone.TotalMilliseconds / _searchClock.Interval) % 3;
            _searchButton.Text = "SEARCH" + new string('.', dots) + new string(' ', 3 - dots);
            _status.Text = _slowSearchFor != null
                ? "Slow search: asking Steam for servers named \"" + _slowSearchFor + "\" - this can take a minute...  "
                  + (n / 60) + ":" + (n % 60).ToString("00")
                : "Refreshing the server list for \"" + _searchPending + "\"...";
        }

        private void StopSearch(string message = null)
        {
            _searchClock.Stop();
            _searchPending = null;
            _slowSearchFor = null;
            if (_searchButton != null) _searchButton.Text = "SEARCH";
            if (message != null) _status.Text = message;
        }

        /// <summary>Rows on screen that are servers, not notices.</summary>
        private int ServersShown { get { return _rows.Count(r => !r.IsHeading); } }

        /// <summary>
        /// The refreshed list is in (the service's, or Steam's). Something by
        /// that name: re-check those servers now, so one that was offline shows
        /// as it is. Nothing: when that was the service's list, ask Steam by
        /// name - the slow search.
        /// </summary>
        private void FinishSearch(bool fromService)
        {
            if (_slowSearchFor != null)
            {
                string asked = _slowSearchFor;
                int found = _rows.Count(r => !r.IsHeading && BrowserFilters.NameHasEveryWholeWord(r.Name, asked));
                Log("Slow search for \"" + asked + "\" done: " + found + " server" + (found == 1 ? "" : "s")
                    + " named that, " + ServersShown + " shown.");
                StopSearch(found > 0
                    ? found + " server" + (found == 1 ? "" : "s") + " found for \"" + asked + "\"."
                    : "Steam has no server named \"" + asked + "\" right now - it may be offline, or check the filters.");
                return;
            }

            string text = _searchPending;
            if (text == null) return;

            // Re-check what is shown now, so one that was offline shows as it is.
            Enqueue(_rows.Where(Pingable).Take(40).ToList(), true);

            // ALWAYS FALL BACK TO STEAM when the service's list doesn't have
            // the server. "Has it" means a name holding every typed word as a
            // whole word: the loose match the list shows ("nightmare" inside
            // "The Nightmares ... [NAMALSK]") once passed for "Namalsk
            // Nightmare" while that server - back after a day offline - was
            // not in the list yet, and Steam was never asked. Only the list
            // download leads here; Steam's own answer (fromService false) is final.
            bool have = _rows.Any(r => !r.IsHeading && BrowserFilters.NameHasEveryWholeWord(r.Name, text));
            if (!fromService || have)
            {
                StopSearch(ServersShown > 0 ? null : "No server named \"" + text + "\" found.");
                return;
            }

            // The service's list doesn't have it: ask Steam itself.
            EnsureSteamSession();
            if (!_steamReady)
            {
                StopSearch("No server named \"" + text + "\" in the list, and Steam isn't running to ask it.");
                return;
            }
            Log("\"" + text + "\" isn't in the server list - asking Steam for it by name (slow search).");
            _searchPending = null;
            _slowSearchFor = text;
            _relaySkipOnce = true;
            StartCommunityQuery();
            if (!_pollTimer.Enabled) StopSearch("Steam refused the search.");
            else TickSearchClock();
        }

        private static string SteamFilterKey(List<KeyValuePair<string, string>> filters)
        {
            if (filters == null || filters.Count == 0) return "";
            return string.Join("&", filters.Select(f => f.Key + "=" + f.Value).ToArray());
        }

        // -------------------------------------------------------- details ----
        /// <summary>
        /// Shows the mod list for the selected server.
        ///
        /// A server is asked ONCE, when it is first selected. After that the
        /// panel is left completely alone unless the player picks a different
        /// server or asks for a refresh - <paramref name="force"/> is the only
        /// way to make it query again.
        ///
        /// The early return below is the important part. Without it, every
        /// re-render of the server list rebuilt this panel, so the mods
        /// visibly cleared and reappeared several times a second while pings
        /// came in.
        /// </summary>
        /// <summary>
        /// Redraws the mod rows from the rules already held, recomputing each
        /// mod's installed / missing / outdated state. No network.
        /// </summary>
        private void RepopulateModsFromCache()
        {
            var row = SelectedRow;
            if (row == null || row.Endpoint != _modsShownFor) return;

            ServerRules rules;
            lock (_modLock) { _modCache.TryGetValue(row.Endpoint, out rules); }
            if (rules != null) PopulateMods(row, rules);
        }

        private void ShowMods(bool force = false)
        {
            var row = SelectedRow;
            if (row == null)
            {
                _modsShownFor = null;
                _modsHeader.Text = "No server selected";
                _mods.Items.Clear();
                _desc.Clear();
                return;
            }

            // Already showing this server, and not being asked to re-check it:
            // touch nothing at all.
            if (!force && row.Endpoint == _modsShownFor && _mods.Items.Count > 0)
                return;

            ServerRules rules, previous = null;
            bool loading;
            DateTime failedAt;
            lock (_modLock)
            {
                if (force)
                {
                    _modCache.TryGetValue(row.Endpoint, out previous);
                    _modCache.Remove(row.Endpoint);
                    _modFailedAt.Remove(row.Endpoint);
                    // A fresh ask replaces one still out: its answer may predate a restart.
                    _modLoading.Remove(row.Endpoint);
                }
                _modCache.TryGetValue(row.Endpoint, out rules);
                loading = _modLoading.Contains(row.Endpoint);
                if (!_modFailedAt.TryGetValue(row.Endpoint, out failedAt)) failedAt = DateTime.MinValue;
            }

            if (rules != null)
            {
                PopulateMods(row, rules);
                return;
            }

            // Asked recently and got no answer: say so, rather than asking again
            // on every redraw. Refreshing the server (or waiting) asks again.
            if (!loading && DateTime.UtcNow - failedAt < ModRetryAfter)
            {
                _modsShownFor = null;
                _modsHeader.Text = "No answer to the mod query from " + StreamerMode.Address(row.Endpoint)
                                 + "  -  refresh the server to try again";
                _mods.Items.Clear();
                _desc.Clear();
                return;
            }

            if (!loading)
            {
                lock (_modLock) { _modLoading.Add(row.Endpoint); }
                _modsShownFor = null;
                _modsHeader.Text = "Querying server rules (" + StreamerMode.Address(row.Endpoint) + ")...";
                _mods.Items.Clear();
                _desc.Clear();

                string steam = force ? FindSteam() : null;
                int ask;
                lock (_modLock) { ask = ++_modAskGen; _modAskFor[row.Endpoint] = ask; }
                ThreadPool.QueueUserWorkItem(_ => FetchRules(row, steam, previous, ask));
            }
        }

        /// <summary>Numbers each mod query; _modAskFor holds the newest per server, so only its answer is used.</summary>
        private int _modAskGen;
        private readonly Dictionary<string, int> _modAskFor = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <param name="rescanFrom">Set on a click or refresh: the Steam path to
        /// re-read the local mod folders from - off the UI thread, alongside the
        /// query - so the installed / missing marks are as current as the
        /// server's list.</param>
        /// <param name="previous">The list shown before this re-ask, put back if
        /// the server does not answer, rather than showing nothing.</param>
        private void FetchRules(Row row, string rescanFrom = null, ServerRules previous = null, int ask = 0)
        {
            ServerRules rules = null;
            System.Threading.Tasks.Task scan = null;
            if (rescanFrom != null)
                scan = System.Threading.Tasks.Task.Run(() =>
                {
                    try { ModIndex.Invalidate(); ModIndex.EnsureScanned(rescanFrom); }
                    catch { }
                });
            try
            {
                // The same port the status check found, not the game-port-plus-
                // one guess: a server left at DayZ's default answers on 27015 or
                // 27016, and asking the guess got nothing, every time.
                int learnt = LearntQueryPort(row.Endpoint);
                if (learnt > 0) row.QueryPort = learnt;
                rules = A2S.GetRulesAt(row.Host, row.EffectiveQueryPort, 1800);

                if (rules == null && AskOtherQueryPorts(row) != null)
                    rules = A2S.GetRulesAt(row.Host, row.EffectiveQueryPort, 1800);
            }
            catch { }

            if (scan != null) { try { scan.Wait(5000); } catch { } }

            lock (_modLock)
            {
                // A newer ask for this server is out (clicked again): its answer wins.
                int newest;
                if (ask != 0 && _modAskFor.TryGetValue(row.Endpoint, out newest) && newest != ask) return;
                _modAskFor.Remove(row.Endpoint);

                _modLoading.Remove(row.Endpoint);
                if (rules == null && previous != null)
                {
                    // No answer this time: keep showing the list from before.
                    rules = previous;
                    _modCache[row.Endpoint] = rules;
                }
                else if (rules != null)
                {
                    _modCache[row.Endpoint] = rules;
                    _modFailedAt.Remove(row.Endpoint);
                    RememberServerMods(row.Endpoint, rules);
                }
                else
                {
                    // Remembered, so the redraw below shows the failure instead
                    // of starting the same query again - which it did, forever.
                    _modFailedAt[row.Endpoint] = DateTime.UtcNow;
                }
            }

            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (SelectedRow != null && SelectedRow.Endpoint == row.Endpoint)
                        ShowMods();
                }));
            }
            catch { }
        }

        /// <summary>
        /// Looks, in the background, for add-ons two of this server's mods both
        /// carry (see DoubleAddons), and marks those mods in the panel.
        /// </summary>
        private void FindDoubleAddons(string endpoint, List<Mod> mods, string steamPath)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                List<DoubleAddons.Double> doubles;
                try
                {
                    doubles = DoubleAddons.Find(mods.Where(m => m != null)
                        .Select(m => new KeyValuePair<string, string>(m.Name, ModCopies.InUseFolder(m, steamPath))).ToList());
                }
                catch { return; }
                if (doubles.Count == 0) return;
                try { BeginInvoke((Action)(() => MarkDoubleAddons(endpoint, doubles))); }
                catch (InvalidOperationException) { }
            });
        }

        private void MarkDoubleAddons(string endpoint, List<DoubleAddons.Double> doubles)
        {
            if (_closing || _modsShownFor != endpoint) return;
            foreach (ListViewItem it in _mods.Items)
            {
                var m = it.Tag as Mod;
                if (m == null) continue;
                var mine = doubles.Where(d => d.Mods.Contains(m.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                if (mine.Count == 0) continue;

                var others = mine.SelectMany(d => d.Mods).Where(n => !n.Equals(m.Name, StringComparison.OrdinalIgnoreCase))
                                 .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                it.ToolTipText = "Loaded twice: " + string.Join("; ", mine.Select(d => d.File + " is also in "
                                     + string.Join(", ", d.Mods.Where(n => !n.Equals(m.Name, StringComparison.OrdinalIgnoreCase)))))
                               + ".\r\nWhen the copies differ, DayZ refuses the join: \"the server has a more recent version\".";

                // Only over a plain "installed": missing, out of date or
                // malware say more, and stay.
                var status = it.SubItems[MColStatus];
                if (!status.Text.StartsWith("installed", StringComparison.OrdinalIgnoreCase)) continue;
                status.Text = "double add-on - also in " + string.Join(", ", others);
                status.ForeColor = Color.FromArgb(225, 175, 90);
            }
        }

        private void PopulateMods(Row row, ServerRules rules)
        {
            _mods.BeginUpdate();
            _mods.Items.Clear();
            try
            {
                int modCount = rules.Mods != null ? rules.Mods.Count : 0;
                _modsShownFor = row.Endpoint;
                _modsShownAt = DateTime.Now;

                // Say WHEN this was read. The panel no longer updates itself, so
                // without a time the player cannot tell whether they are looking
                // at something current or something from ten minutes ago.
                _modsHeader.Text = string.Format("Content required by {0} ({1} mods)  -  checked {2:HH:mm:ss}",
                                                 StreamerMode.Name(row.Name, row.Endpoint), modCount, _modsShownAt);

                // Project Zomboid lists mod ids; the workshop item behind each
                // is filled in from what is on disk and from earlier Workshop
                // searches, and the rest are looked up below.
                if (Games.IsZomboid && rules.Mods != null)
                {
                    foreach (var mod in rules.Mods)
                        if (mod != null && mod.WorkshopId == 0)
                            mod.WorkshopId = Zomboid.WorkshopIdFor(mod.Name);

                    // A server's rules hold only so much text, and a big mod list
                    // is cut short - ONE/LIFE publishes 8 of its 272. Say so,
                    // rather than let 8 look like the whole list.
                    int stated;
                    if (int.TryParse(rules.Get("modCount"), out stated) && stated > modCount)
                        _modsHeader.Text = string.Format(
                            "Content required by {0} ({1} of {2} mods listed - the server publishes no more)  -  checked {3:HH:mm:ss}",
                            StreamerMode.Name(row.Name, row.Endpoint), modCount, stated, _modsShownAt);

                    _modsHeader.Text += "   -  the game downloads anything missing when you join";
                }

                if (rules.Mods != null)
                {
                    string steamPath = FindSteam();
                    int shown = 0;

                    foreach (var mod in rules.Mods)
                    {
                        if (!ModFindMatches(mod)) continue;
                        var modRow = MakeModRow(mod, steamPath);
                        RowBands.Paint(modRow, shown);       // banded like the server list
                        _mods.Items.Add(modRow);
                        shown++;
                    }

                    if (!Games.IsZomboid) FindDoubleAddons(row.Endpoint, rules.Mods.ToList(), steamPath);

                    // Say so when the list is being narrowed, otherwise a
                    // forgotten search looks like a server that lost its mods.
                    if (_modFind != null && _modFind.Count > 0)
                        _modsHeader.Text = string.Format(
                            "Content required by {0}  -  showing {1} of {2} mods matching your search",
                            StreamerMode.Name(row.Name, row.Endpoint), shown, modCount);
                }

                // The query port this list was just read from - the one that
                // answered. Hidden in streamer mode, like the address.
                if (!StreamerMode.On)
                    _modsHeader.Text += "      Query port " + row.EffectiveQueryPort;

                FillModFindChoices(rules);

                // Which of these have other versions on this PC - see ModNameText.
                FindOtherCopies(row.Endpoint, rules.Mods);

                // ASK STEAM WHEN THESE WERE LAST PUBLISHED.
                //
                // Without it every staleness test silently answers "fine":
                // StaleBy compares the workshop timestamp against the local
                // meta.cpp, and with no workshop timestamp it has nothing to
                // compare and returns zero. So the panel said "installed" for
                // mods that were months behind, and the Info window left the
                // "Workshop version" row out altogether - it only knew the
                // number after a launch had fetched it.
                PrefetchModTimes(rules);
                if (Games.IsZomboid) LookUpZomboidMods(rules);

                _desc.Clear();
                if (!string.IsNullOrEmpty(rules.Description))
                {
                    _desc.Text = StreamerMode.Scrub(rules.Description, row.Name, row.Endpoint);
                }
            }
            finally
            {
                _mods.EndUpdate();
            }
        }

        /// <summary>
        /// Stocks the Find mod dropdown with every mod this server runs.
        ///
        /// ALWAYS the full list, never narrowed by what is already typed or
        /// added - the dropdown is how you find out what is on the server, so
        /// hiding entries from it defeats the point. Called whenever the panel
        /// is populated, which is the only time the answer changes.
        /// </summary>
        private void FillModFindChoices(ServerRules rules)
        {
            if (_modFind == null || _modFind.Box.DroppedDown) return;

            try
            {
                string[] names = rules == null || rules.Mods == null
                    ? new string[0]
                    : rules.Mods.Where(m => m != null && !string.IsNullOrWhiteSpace(m.Name))
                                .Select(m => m.Name.Trim())
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                                .ToArray();

                RefillCombo(_modFind.Box, names);
            }
            catch { }
        }

        /// <summary>
        /// Fetches publication times for this server's mods, off the UI thread,
        /// and repaints the panel once they arrive.
        ///
        /// Only ids we have not already asked about - the answers are cached
        /// for the session, so flicking between servers costs nothing after the
        /// first look.
        /// </summary>
        private void PrefetchModTimes(ServerRules rules)
        {
            if (rules == null || rules.Mods == null) return;
            if (_fetchingModTimes) return;          // one at a time

            // ASKED, not ANSWERED.
            //
            // This used to select ids whose publication time was still unknown,
            // which reads correctly and is a live lock: the fetch finishes, the
            // panel repopulates, this runs again - and any id Steam did not
            // answer for is STILL unknown, so it asks again, forever. The panel
            // flashed continuously and the window could not be clicked.
            //
            // Steam has no time for an item it has only just been told about,
            // which is why installing a mod by hand set it off every time.
            //
            // Remembering what was asked ends it: an id is requested once per
            // session whether or not an answer ever comes back.
            var want = rules.Mods
                .Where(m => m != null && m.WorkshopId != 0)
                .Select(m => m.WorkshopId)
                .Where(id => !_modTimesAsked.Contains(id))
                .Distinct()
                .ToList();

            if (want.Count == 0) return;

            foreach (ulong id in want) _modTimesAsked.Add(id);

            string forServer = _modsShownFor;
            _fetchingModTimes = true;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    // Quietly: this runs on every server the player clicks, and
                    // the launch path already narrates its own check.
                    SteamWorkshop.PrefetchWorkshopTimes(want, null);
                }
                catch { }
                finally { _fetchingModTimes = false; }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        // Only if they are still looking at the same server -
                        // otherwise this repaints somebody else's mod list.
                        if (_closing || _modsShownFor != forServer) return;
                        RepopulateModsFromCache();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>
        /// Workshop ids already requested this session. Membership means
        /// "asked", not "answered" - see PrefetchModTimes for why that
        /// distinction is the difference between working and looping.
        /// </summary>
        private readonly HashSet<ulong> _modTimesAsked = new HashSet<ulong>();

        private volatile bool _fetchingModTimes;

        /// <summary>
        /// Forgets what has been asked, so the next panel populate checks
        /// again. Used after installing a mod by hand, where Steam has just
        /// learnt about an item it had no timestamp for.
        /// </summary>
        public void ForgetModTimeChecks()
        {
            _modTimesAsked.Clear();
        }

        /// <summary>
        /// Whether a mod matches what is being searched for in the panel.
        ///
        /// ANY of the terms, not all - a row is one mod and cannot be two
        /// things at once, so requiring every term would always show nothing.
        /// That is the opposite of the Has Mods filter, where each term is a
        /// separate demand on one SERVER.
        /// </summary>
        private bool ModFindMatches(Mod mod)
        {
            if (_modFind == null || _modFind.Count == 0) return true;
            if (mod == null) return false;

            string name = (mod.Name ?? "").ToLowerInvariant();
            string id = mod.WorkshopId.ToString();

            foreach (string want in _modFind.Entries)
            {
                string w = want.ToLowerInvariant();
                if (name.IndexOf(w, StringComparison.Ordinal) >= 0) return true;
                if (id.IndexOf(w, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a mod that passed the timestamp check still needs Steam's
        /// word before joining.
        ///
        /// NO when the copy on disk was downloaded AFTER the workshop last
        /// published - nothing newer can exist, so there is nothing to ask.
        /// Measured: 862 of 880 installed mods are in that position.
        ///
        /// YES when the workshop moved after our download - which is exactly
        /// a mod republished minutes ago, the case the day of timestamp slack
        /// lets through - or when either date is unknown.
        ///
        /// This matters because Steam answers these one at a time, ~1.4 s
        /// each: asking about every mod would stall a 76-mod server for well
        /// over a minute, while asking only about the doubtful ones is about
        /// two seconds.
        /// </summary>
        private static bool InDoubt(string steam, ulong id)
        {
            if (SteamWorkshop.IsConfirmedCurrent(id)) return false;

            DateTime published = SteamWorkshop.WorkshopUpdated(id);
            DateTime downloaded = SteamWorkshop.InstalledAt(steam, id);

            if (published == DateTime.MinValue || downloaded == DateTime.MinValue) return true;

            // More than five minutes out of step, the same line StaleBy draws.
            return published - downloaded > SteamWorkshop.StaleTolerance;
        }

        /// <summary>
        /// Asks Steam to bring every one of these mods up to date, and reports
        /// which ones it actually had to fetch.
        ///
        /// HOW "ALREADY CURRENT" IS TOLD APART FROM "STARTING A DOWNLOAD"
        ///   Steam flips an item to DownloadPending about 250 ms after the
        ///   request, whether or not there is anything to fetch, then clears it
        ///   about a second later when there is not. So an item only counts as
        ///   settled once it has been through that and come back out - reading
        ///   it straight away would see the pre-request "Installed" and wave
        ///   it through. Anything still busy with bytes to transfer is a real
        ///   update, and goes to the download window to be waited on.
        ///
        ///   Anything that has not settled by the deadline is treated as
        ///   updating too. Joining with a mod that might be stale is the thing
        ///   this exists to prevent, so the doubtful case errs towards waiting.
        /// </summary>
        private List<Mod> VerifyWithSteam(List<Mod> check, string gameDir)
        {
            var updating = new List<Mod>();
            if (check == null || check.Count == 0) return updating;

            Log("");
            Log("Asking Steam to confirm " + check.Count + " mod(s) are the latest version...");

            // NO STEAM, NO VERDICT.
            //
            // This used to go straight to asking, and everything below reads
            // silence as "still updating" - so when the Steam API was not
            // connected, every request went nowhere, nothing ever settled, and
            // all of them came back [WAITING] and were sent to the download
            // window. Mods that were perfectly up to date, downloaded again,
            // and a join that could not finish.
            //
            // The API is only connected once something has asked for it, and
            // a player who presses CONNECT without ever pressing REFRESH has
            // asked for nothing. So it is initialised here, and if it will not
            // come up the timestamps - which have already passed every mod in
            // this list - are left to stand.
            if (!SteamWorkshop.EnsureWorkshopApp(gameDir, Log))
            {
                Log("  Steam could not be asked, so the timestamps stand: all "
                    + check.Count + " mod(s) look current, and the join goes ahead.");
                string levels = Elevation.Short();
                if (levels != null) Log("  " + levels);
                return updating;
            }

            var cursor = Cursor;
            Cursor = Cursors.WaitCursor;
            _status.Text = "Checking your mods are the latest version...";
            _status.Refresh();

            try
            {
                foreach (var m in check) SteamWorkshop.ForceDownload(m.WorkshopId);

                var pending = new List<Mod>(check);
                var sawBusy = new HashSet<ulong>();
                var clock = System.Diagnostics.Stopwatch.StartNew();

                // Steam answers these ONE AT A TIME, ~1.4 s each, so a fixed
                // deadline was wrong: with a dozen doubtful mods the later ones
                // had not even been reached when it expired, and perfectly
                // current mods were sent off to be "downloaded". The allowance
                // grows with the list, up to a ceiling.
                long deadline = Math.Min(VerifyCeilingMs, VerifyBaseMs + (long)check.Count * VerifyPerModMs);

                while (pending.Count > 0 && clock.ElapsedMilliseconds < deadline)
                {
                    System.Threading.Thread.Sleep(250);
                    SteamWorkshop.RunCallbacks();

                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        var m = pending[i];
                        var state = SteamWorkshop.GetState(m.WorkshopId);

                        bool busy = (state & (ItemState.DownloadPending | ItemState.Downloading
                                              | ItemState.NeedsUpdate)) != 0;
                        if (busy) sawBusy.Add(m.WorkshopId);

                        long done, total;
                        bool moving = SteamWorkshop.TryGetProgress(m.WorkshopId, out done, out total)
                                      && total > 0;

                        if (busy && moving)
                        {
                            // Bytes to fetch: there really was a newer version.
                            Log(string.Format("  [UPDATE]   {0,-12} {1}  - Steam is fetching a newer version",
                                              m.WorkshopId, m.Name));
                            updating.Add(m);
                            pending.RemoveAt(i);
                            continue;
                        }

                        bool installed = (state & ItemState.Installed) != 0;
                        bool settled = !busy && installed
                                       && (sawBusy.Contains(m.WorkshopId)
                                           || clock.ElapsedMilliseconds > QuietSettleMs);

                        if (!settled) continue;

                        Log(string.Format("  [current]  {0,-12} {1}", m.WorkshopId, m.Name));

                        // Remember Steam's answer for this release, so a page
                        // edit does not bring the mod back as "out of date"
                        // on every connect.
                        SteamWorkshop.ConfirmCurrent(m.WorkshopId);
                        pending.RemoveAt(i);
                    }
                }

                foreach (var m in pending)
                {
                    Log(string.Format("  [WAITING]  {0,-12} {1}  - Steam has not confirmed it; waiting for it",
                                      m.WorkshopId, m.Name));
                    updating.Add(m);
                }

                Log(updating.Count == 0
                    ? "Steam confirms every mod is the latest version."
                    : updating.Count + " mod(s) need fetching before joining.");
            }
            catch (Exception ex)
            {
                // Better to launch on the timestamp verdict than to refuse to
                // launch at all because Steam hiccupped.
                Log("  Could not confirm with Steam (" + ex.Message + ") - going by timestamps.");
            }
            finally
            {
                Cursor = cursor;
            }

            return updating;
        }

        /// <summary>
        /// Time allowed for Steam's confirmation: a base, plus a share per mod
        /// because Steam takes them in turn (~1.4 s each, measured), capped so
        /// a Steam client that has stopped answering cannot hold Connect
        /// hostage.
        /// </summary>
        private const int VerifyBaseMs = 4000;
        private const int VerifyPerModMs = 2500;
        private const int VerifyCeilingMs = 90000;

        /// <summary>
        /// If Steam never visibly flips an item to pending, it is taken as
        /// current after this long rather than waiting out the full deadline.
        /// </summary>
        private const int QuietSettleMs = 3000;

        /// <summary>A time span in the largest unit that still reads naturally.</summary>
        private static string Age(TimeSpan t)
        {
            if (t.TotalDays >= 365) return string.Format("{0:F1} years", t.TotalDays / 365.0);
            if (t.TotalDays >= 1)   return string.Format("{0:F0} days", t.TotalDays);
            if (t.TotalHours >= 1)  return string.Format("{0:F0} hours", t.TotalHours);
            return string.Format("{0:F0} minutes", t.TotalMinutes);
        }

        /// <summary>
        /// One mod row: what state it is actually in, plus the four actions.
        ///
        /// WHY EVERY SUB-ITEM IS COLOURED SEPARATELY
        ///   A ListView ignores per-sub-item colours unless
        ///   UseItemStyleForSubItems is false. Leave it at its default and every
        ///   ForeColor set below is silently discarded - the rows render in one
        ///   flat colour and the panel loses every state it was trying to show.
        ///   That is exactly what happened here: the row builder was replaced by
        ///   one that set no colours and never cleared the flag, so "installed",
        ///   "MISSING" and "OUT OF DATE" all looked identical.
        ///
        ///   The status is also computed, not taken from a fixed string. Whether
        ///   a mod is present, broken or behind the workshop is the entire point
        ///   of the panel.
        /// </summary>
        /// <summary>A mod loaded from a copy the player picked, not its normal one.</summary>
        private static readonly Color ChosenCopy = Color.FromArgb(130, 190, 230);

        private Font _boldModFont;

        /// <summary>The mod panel's font in bold - Repair on a mod with an update.</summary>
        private Font BoldModFont
        {
            get { return _boldModFont ?? (_boldModFont = new Font(_mods.Font, FontStyle.Bold)); }
        }

        private ListViewItem MakeModRow(Mod m, string steam)
        {
            if (Games.IsZomboid) return MakeZomboidModRow(m, steam);

            // A mod the server loaded from its own disk has no workshop id, so
            // it is matched against the player's library by name. There is
            // nothing to download and nothing to be out of date against.
            if (m.IsLocal)
            {
                // A folder the player pointed at earlier outranks the search:
                // they have already answered this question once.
                var chosen = ModOverrides.For(m);
                string picked = chosen == null ? null : chosen.Folder;
                bool havePicked = !string.IsNullOrEmpty(picked) && Directory.Exists(picked);

                var found = havePicked ? null : ModIndex.FindLocalByName(m.BareName, steam);
                bool localOff = chosen != null && !chosen.Enabled;
                var localRow = new ListViewItem(new[]
                {
                    ModNameText(m),
                    "Local",
                    localOff ? "OFF - not loaded"
                             : havePicked ? "your copy: " + Path.GetFileName(picked.TrimEnd('\\'))
                             : found != null ? "installed (local)"
                                             : "NOT FOUND - click to say where it is",
                    // Blank, not greyed-out words: Steam has no item here to
                    // repair, subscribe to or remove, so offering the words at
                    // all only invites a click that can do nothing.
                    "", "", "", "Info"
                })
                {
                    Tag = m,
                    UseItemStyleForSubItems = false,
                    ToolTipText = havePicked
                        ? "Loaded from " + picked
                        : found != null
                            ? "Loaded from " + found.Folder
                            : "This server loads a mod from its own disk. Click this row to point "
                              + "at the @" + m.BareName + " folder, or add the folder that holds it "
                              + "under Settings - Additional mods folder."
                };

                Color lc = localOff ? Color.FromArgb(150, 150, 158)
                         : havePicked ? ChosenCopy
                         : found != null ? Good : Color.FromArgb(230, 130, 130);
                localRow.SubItems[MColName].ForeColor = lc;
                localRow.SubItems[MColId].ForeColor = Color.FromArgb(150, 150, 158);
                localRow.SubItems[MColStatus].ForeColor = lc;

                localRow.SubItems[MColInfo].ForeColor = Color.FromArgb(120, 150, 190);
                return localRow;
            }

            bool have = steam != null && SteamWorkshop.IsInstalled(steam, m.WorkshopId);
            bool broken = !have && steam != null && SteamWorkshop.IsBrokenInstall(steam, m.WorkshopId);
            bool stale = have && SteamWorkshop.NeedsUpdate(steam, m.WorkshopId);

            string status;
            Color colour;
            if (_malware.IsFlagged(m.WorkshopId, m.Name))
            {
                status = have ? "MALWARE - remove it" : "MALWARE - never downloaded";
                colour = Color.FromArgb(240, 90, 90);
            }
            else if (broken) { status = "BROKEN - files present but no meta.cpp"; colour = Color.FromArgb(230, 130, 130); }
            else if (!have) { status = "NOT installed"; colour = Color.FromArgb(220, 190, 120); }
            else if (ModRemoval.IsPending(m.WorkshopId)) { status = ModRemoval.PendingStatus; colour = Dim; }
            else if (stale)
            {
                TimeSpan behind = steam == null ? TimeSpan.Zero : SteamWorkshop.StaleBy(steam, m.WorkshopId);
                status = behind > TimeSpan.Zero
                    ? "OUT OF DATE by " + Age(behind) + " - will update"
                    : "OUT OF DATE - will update";
                colour = Color.FromArgb(225, 175, 90);
            }
            else { status = "installed"; colour = Good; }

            // THE PLAYER'S CHOICE WINS, AND THE ROW SAYS SO. A copy picked from
            // the mod's drop-down (or the Edit window) is what joining loads,
            // so showing the workshop copy's state instead made the choice look
            // as if it had not worked.
            var choice = ModOverrides.For(m);
            string tip = "Click the name to pick which copy is loaded. Repair re-downloads, Sub subscribes, "
                       + "Remove unsubscribes, Info shows details";
            if (choice != null && !choice.Enabled)
            {
                status = "OFF - not loaded";
                colour = Color.FromArgb(150, 150, 158);
            }
            else if (choice != null && !string.IsNullOrEmpty(choice.Folder))
            {
                bool there = Directory.Exists(choice.Folder);
                status = there ? "your copy: " + Path.GetFileName(choice.Folder.TrimEnd('\\'))
                               : "your copy is missing - click the name";
                colour = there ? ChosenCopy : Color.FromArgb(230, 130, 130);
                tip = (there ? "Loaded from " : "Your chosen folder no longer exists: ") + choice.Folder + "\r\n" + tip;
            }

            var it = new ListViewItem(new[]
            {
                ModNameText(m), m.WorkshopId.ToString(), status, "Repair", "Sub", "Remove", "Info"
            })
            {
                Tag = m,
                UseItemStyleForSubItems = false,
                ToolTipText = tip
            };

            it.SubItems[MColName].ForeColor = colour;
            it.SubItems[MColId].ForeColor = colour;
            it.SubItems[MColStatus].ForeColor = colour;

            var link = Color.FromArgb(120, 150, 190);
            it.SubItems[MColRepair].ForeColor = link;
            // An update waiting: Repair is the thing to click, so it stands out.
            if (stale && have) it.SubItems[MColRepair].Font = BoldModFont;
            it.SubItems[MColSub].ForeColor = have ? Color.FromArgb(90, 90, 96) : link;
            it.SubItems[MColRemove].ForeColor = have ? Color.FromArgb(190, 130, 130)
                                                     : Color.FromArgb(90, 90, 96);
            it.SubItems[MColInfo].ForeColor = link;
            return it;
        }

        /// <summary>
        /// One Project Zomboid mod row. The server names a MOD ID; the workshop
        /// item behind it may be known (from disk or a Workshop search), still
        /// being looked up, or not findable at all - and the game fetches it on
        /// joining whichever of those it is, so a mod not installed is not the
        /// emergency it is for DayZ.
        /// </summary>
        private ListViewItem MakeZomboidModRow(Mod m, string steam)
        {
            var link = Color.FromArgb(120, 150, 190);
            var quiet = Color.FromArgb(150, 150, 158);
            string title = Zomboid.TitleFor(m.Name);

            if (m.WorkshopId == 0)
            {
                bool userMod = Zomboid.IsUserMod(m.Name);
                bool looking;
                lock (_zomboidLookupLock) looking = _zomboidLooking.Contains(m.Name);

                string status = userMod ? "installed (your mods folder)"
                              : looking ? "looking it up on the Workshop..."
                              : "not found on the Workshop - the game fetches it on join";
                var row = new ListViewItem(new[]
                {
                    m.Name, userMod ? "Local" : looking ? "..." : "?", status, "", "", "", ""
                })
                {
                    Tag = m,
                    UseItemStyleForSubItems = false,
                    ToolTipText = userMod
                        ? "Loaded from your Zomboid\\mods folder."
                        : "The server lists this mod id, but no Workshop item could be matched to it. "
                          + "The game asks the server for the exact item when it connects and downloads it then."
                };
                Color c = userMod ? Good : quiet;
                row.SubItems[MColName].ForeColor = c;
                row.SubItems[MColId].ForeColor = quiet;
                row.SubItems[MColStatus].ForeColor = c;
                return row;
            }

            bool have = steam != null && SteamWorkshop.IsInstalled(steam, m.WorkshopId);
            bool broken = !have && steam != null && SteamWorkshop.IsBrokenInstall(steam, m.WorkshopId);
            bool stale = have && SteamWorkshop.NeedsUpdate(steam, m.WorkshopId);
            bool busy = SteamWorkshop.IsBusy(m.WorkshopId);

            string state;
            Color colour;
            if (busy) { state = "downloading..."; colour = Color.FromArgb(200, 190, 130); }
            else if (broken) { state = "BROKEN - no mods folder in it"; colour = Color.FromArgb(230, 130, 130); }
            else if (!have) { state = "not installed - fetched on join"; colour = Color.FromArgb(220, 190, 120); }
            else if (ModRemoval.IsPending(m.WorkshopId)) { state = ModRemoval.PendingStatus; colour = Dim; }
            else if (stale)
            {
                TimeSpan behind = SteamWorkshop.StaleBy(steam, m.WorkshopId);
                state = behind > TimeSpan.Zero ? "OUT OF DATE by " + Age(behind) : "OUT OF DATE";
                colour = Color.FromArgb(225, 175, 90);
            }
            else { state = "installed"; colour = Good; }

            var it = new ListViewItem(new[]
            {
                m.Name, m.WorkshopId.ToString(), state, "Verify", "Sub", "Remove", "Page"
            })
            {
                Tag = m,
                UseItemStyleForSubItems = false,
                ToolTipText = (title.Length > 0 ? title + "\r\n" : "")
                    + "Verify re-downloads it, Sub subscribes, Remove unsubscribes, Page opens it on the Workshop"
            };

            it.SubItems[MColName].ForeColor = colour;
            it.SubItems[MColId].ForeColor = colour;
            it.SubItems[MColStatus].ForeColor = colour;
            it.SubItems[MColRepair].ForeColor = link;
            if (stale) it.SubItems[MColRepair].Font = BoldModFont;   // Verify fetches the update
            it.SubItems[MColSub].ForeColor = have ? Color.FromArgb(90, 90, 96) : link;
            it.SubItems[MColRemove].ForeColor = have ? Color.FromArgb(190, 130, 130) : Color.FromArgb(90, 90, 96);
            it.SubItems[MColInfo].ForeColor = link;
            return it;
        }

        private readonly object _zomboidLookupLock = new object();

        /// <summary>Mod ids being looked up on the Workshop right now.</summary>
        private readonly HashSet<string> _zomboidLooking = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _zomboidLookupRunning;

        /// <summary>How many mod ids are searched for between repaints of the panel.</summary>
        private const int ZomboidLookupChunk = 24;

        /// <summary>
        /// Finds the workshop items behind a server's mod ids that are not on
        /// disk and have not been searched for already, off the UI thread, and
        /// redraws the panel as answers arrive - a server listing two hundred
        /// mods should not sit blank while every one is asked about.
        /// One lookup at a time; the next server clicked is picked up when it
        /// finishes, because its answers mostly overlap anyway.
        /// </summary>
        private void LookUpZomboidMods(ServerRules rules)
        {
            if (rules == null || rules.Mods == null) return;

            List<string> want;
            lock (_zomboidLookupLock)
            {
                if (_zomboidLookupRunning) return;
                want = Zomboid.NeedLookup(rules.Mods.Where(m => m != null && m.WorkshopId == 0)
                                                    .Select(m => m.Name));
                if (want.Count == 0) return;

                _zomboidLookupRunning = true;
                foreach (string id in want) _zomboidLooking.Add(id);
            }

            // Bound here, on the UI thread, where the session is normally
            // opened; the search itself runs below.
            string steam = FindSteam();
            string gameDir = AnyGameDir(steam);
            if (gameDir == null || !SteamWorkshop.TryInit(gameDir, Log))
            {
                lock (_zomboidLookupLock) { _zomboidLooking.Clear(); _zomboidLookupRunning = false; }
                return;
            }

            Log("Looking up " + want.Count + " mod id(s) on the Steam Workshop...");
            string forServer = _modsShownFor;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                int matched = 0;
                try
                {
                    for (int start = 0; start < want.Count && !_closing; start += ZomboidLookupChunk)
                    {
                        var chunk = want.Skip(start).Take(ZomboidLookupChunk).ToList();
                        var found = SteamWorkshop.FindZomboidMods(chunk, () => _closing);
                        Zomboid.RememberLookups(found);
                        matched += found.Values.Count(v => v.WorkshopId != 0);

                        lock (_zomboidLookupLock) foreach (string id in chunk) _zomboidLooking.Remove(id);

                        try
                        {
                            BeginInvoke((Action)(() =>
                            {
                                if (!_closing && _modsShownFor == forServer) RepopulateModsFromCache();
                            }));
                        }
                        catch (InvalidOperationException) { return; }
                    }
                }
                catch { }
                finally
                {
                    lock (_zomboidLookupLock) { _zomboidLooking.Clear(); _zomboidLookupRunning = false; }
                }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        Log("  Workshop lookup: matched " + matched + " of " + want.Count + " mod id(s).");
                        if (!_closing && _modsShownFor == forServer) RepopulateModsFromCache();
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>
        /// Drops every cached judgement about what is installed, and redraws
        /// the mod panel from disk.
        ///
        /// Called once a download has actually finished. Nothing here is
        /// expensive - the panel is at most a few dozen rows - but the order
        /// matters: forget the paths, invalidate the index, THEN repopulate, or
        /// the fresh scan is answered from the stale caches.
        /// </summary>
        private void RefreshInstalledState()
        {
            try
            {
                SteamWorkshop.ForgetItemPaths();
                ModIndex.Invalidate();
                Zomboid.Invalidate();

                if (_modsShownFor != null) ShowMods(true);
            }
            catch { }
        }

        /// <summary>
        /// Workshop items downloading because the player pressed Repair, and
        /// the timer that notices when they land.
        /// </summary>
        private readonly HashSet<ulong> _awaitingDownload = new HashSet<ulong>();
        private readonly System.Windows.Forms.Timer _downloadWatch = new System.Windows.Forms.Timer();

        /// <summary>
        /// Watches one item until Steam has it on disk, then refreshes the
        /// panel. Steam gives no completion callback we can rely on from here -
        /// a forged callback vtable was tried and proven not to deliver - so
        /// this asks, every couple of seconds, until the answer changes.
        /// </summary>
        private void WatchDownload(ulong id)
        {
            if (id == 0) return;

            _awaitingDownload.Add(id);

            if (!_downloadWatch.Enabled)
            {
                _downloadWatchTicks = 0;
                _downloadWatch.Start();
            }
        }

        private int _downloadWatchTicks;

        /// <summary>
        /// Asks where a local mod lives and remembers the answer against that
        /// mod, so it is asked once rather than on every join. Returns the
        /// folder, or null if the player skipped.
        ///
        /// The answer is kept as an ordinary mod override - the same mechanism
        /// that lets a player point a workshop mod at their own build - so
        /// nothing new has to understand it: the command line already prefers
        /// an override folder over anything the search found.
        /// </summary>
        private string LocateLocalMod(Mod mod)
        {
            if (mod == null) return null;

            var existing = ModOverrides.For(mod);
            string start = existing != null && !string.IsNullOrEmpty(existing.Folder)
                ? existing.Folder
                : ServerStore.LoadExtraModPaths().FirstOrDefault() ?? "";

            string folder = FindModDialog.Ask(Host, "@" + mod.BareName, start);
            if (folder == null) return null;

            ModOverrides.Set(mod, new ModOverride { Enabled = true, Folder = folder });
            Log("Local mod @" + mod.BareName + " will be loaded from " + folder);

            // The panel is showing the old verdict, and the index may well be
            // able to see this folder now that it has been named.
            ModIndex.Invalidate();
            ShowMods(true);
            return folder;
        }

        /// <summary>
        /// The drop-down under a mod's name: every copy of it on this PC (the
        /// normal one, and local folders holding the same PBOs), with a tick on
        /// the one that will be loaded, plus Browse, and leaving it off.
        /// </summary>
        private void ShowModCopiesMenu(Mod mod, Rectangle cell)
        {
            // Never worked out here: it can mean opening thousands of PBOs, and
            // that froze the window for over a minute. Usually it is ready at
            // once; when it isn't, the menu opens anyway and fills in.
            var finding = ModCopies.FindAsync(mod, FindSteam());
            bool ready = finding.Wait(100);

            var menu = new ContextMenuStrip
            {
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenu())
            };
            menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);

            if (ready) FillModCopiesMenu(menu, mod, finding.Result);
            else
            {
                menu.Items.Add(new ToolStripMenuItem("Looking for copies of " + mod.Name + " on this PC...")
                {
                    ForeColor = Color.FromArgb(110, 110, 118),
                    BackColor = Panel2,
                    Enabled = false
                });
                finding.ContinueWith(t =>
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (_closing || menu.IsDisposed || !menu.Visible) return;   // closed meanwhile
                            menu.Items.Clear();
                            FillModCopiesMenu(menu, mod, t.Result);
                        }));
                    }
                    catch (InvalidOperationException) { }       // the window closed
                });
            }
            menu.Show(_mods, new Point(cell.Left, cell.Bottom));
        }

        private void FillModCopiesMenu(ContextMenuStrip menu, Mod mod, List<ModCopy> copies)
        {
            var ov = ModOverrides.For(mod);
            bool off = ov != null && !ov.Enabled;

            Func<string, bool, bool, EventHandler, ToolStripMenuItem> add = (text, check, enabled, handler) =>
            {
                var item = new ToolStripMenuItem(text)
                {
                    ForeColor = enabled ? Color.Gainsboro : Color.FromArgb(110, 110, 118),
                    BackColor = Panel2,
                    Checked = check,
                    Enabled = enabled
                };
                if (handler != null) item.Click += handler;
                menu.Items.Add(item);
                return item;
            };

            add("Load " + mod.Name + " from:", false, false, null);
            foreach (var c in copies)
            {
                var copy = c;
                bool exists = WorkshopLinks.IsLive(copy.Folder);
                add(copy.Label + "   " + copy.Folder, copy.InUse && !off, exists, (s, e) =>
                    ChooseModCopy(mod, new ModOverride { Enabled = true, Folder = copy.IsDefault ? "" : copy.Folder }));
            }
            if (copies.Count == 1)
                add("No local copy shares this mod's PBOs", false, false, null);

            menu.Items.Add(new ToolStripSeparator());
            add("Browse for a folder...", false, true, (s, e) =>
            {
                using (var fb = new FolderBrowserDialog { Description = "Pick the folder to load " + mod.Name + " from (the one holding addons)" })
                {
                    if (fb.ShowDialog(Host) == DialogResult.OK)
                        ChooseModCopy(mod, new ModOverride { Enabled = true, Folder = fb.SelectedPath });
                }
            });
            add(off ? "Load this mod again" : "Don't load this mod", off, true, (s, e) =>
            {
                if (!off && MessageBox.Show(Host, "The server requires " + mod.Name + ". Leaving it off will usually get you kicked.\r\n\r\nLeave it off anyway?",
                                            "Leave a mod off", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                                            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                var cur = ModOverrides.For(mod);
                ChooseModCopy(mod, new ModOverride { Enabled = off, Folder = cur == null ? "" : cur.Folder });
            });
        }

        // ---- "other versions on this PC" marker ----
        //
        // A mod whose name drops down other copies shows a ▾ after its name, so
        // the click is discoverable without opening Info and pressing Edit.
        // Finding copies reads PBO headers, so it is worked out off the UI
        // thread after the list appears, remembered per mod, and the rows are
        // redrawn once if anything turned up.

        private readonly Dictionary<string, bool> _otherCopies = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private const string CopiesMark = "  ▾";

        private string ModNameText(Mod m)
        {
            if (Games.IsZomboid) return m.Name;
            bool more;
            lock (_otherCopies)
                if (_otherCopies.TryGetValue(ModOverrides.KeyFor(m) ?? "", out more) && more) return m.Name + CopiesMark;
            return m.Name;
        }

        private void FindOtherCopies(string endpoint, List<Mod> mods)
        {
            if (Games.IsZomboid || mods == null || mods.Count == 0) return;
            var todo = new List<Mod>();
            lock (_otherCopies)
                foreach (var m in mods)
                    if (m != null && !_otherCopies.ContainsKey(ModOverrides.KeyFor(m) ?? "")) todo.Add(m);
            if (todo.Count == 0) return;

            string steam = FindSteam();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool anyNew = false;
                foreach (var m in todo)
                {
                    if (_closing) return;
                    bool more;
                    try { more = ModCopies.For(m, steam).Count > 1; }
                    catch { more = false; }
                    lock (_otherCopies) _otherCopies[ModOverrides.KeyFor(m) ?? ""] = more;
                    if (more) anyNew = true;
                }
                if (!anyNew) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (_modsShownFor == endpoint) RepopulateModsFromCache();
                    }));
                }
                catch { }
            });
        }

        private void ChooseModCopy(Mod mod, ModOverride choice)
        {
            ModOverrides.Set(mod, choice);
            lock (_otherCopies) _otherCopies.Remove(ModOverrides.KeyFor(mod) ?? "");   // a browsed folder is a new copy
            string where = !choice.Enabled ? "NOT loaded"
                         : string.IsNullOrEmpty(choice.Folder) ? "loaded from its normal copy"
                         : "loaded from " + choice.Folder;
            Log(mod.Name + " will be " + where + ".");
            ModIndex.Invalidate();
            RepopulateModsFromCache();
        }

        private void OnModClick(object sender, MouseEventArgs e)
        {
            // Right-click opens the Copy Mod Info menu; it must not also act
            // as a click on Repair, Remove or the name's drop-down.
            if (e.Button != MouseButtons.Left) return;

            var hit = _mods.HitTest(e.Location);
            if (hit.Item == null || hit.SubItem == null) return;

            // Mod, NOT ServerMod. ServerRules.Mods is a List<Mod>, so the tag
            // holds a base Mod - casting to the subclass returned null on every
            // single click and the whole panel silently did nothing.
            var mod = hit.Item.Tag as Mod;
            if (mod == null) return;
            int col = hit.Item.SubItems.IndexOf(hit.SubItem);

            if (col == MColInfo)
            {
                // Zomboid's last column opens the item's Workshop page; the
                // details window reads DayZ's own files.
                if (Games.IsZomboid)
                {
                    if (mod.WorkshopId != 0) SteamWorkshop.OpenWorkshopPage(mod.WorkshopId);
                    return;
                }

                // Reads local files, so it works even with Steam shut.
                ModInfoDialog.Show(Host, mod, FindSteam(), () => SubscribeTo(mod));
                RepopulateModsFromCache();          // Edit in there may have changed the copy
                return;
            }

            // The mod's name drops down every copy of it on this PC - see
            // ModCopies - to pick which one is loaded.
            if (col == MColName && !Games.IsZomboid)
            {
                ShowModCopiesMenu(mod, hit.SubItem.Bounds);
                return;
            }

            // A local mod the launcher could not find is the one case where
            // clicking the status is worth something: it asks where the mod is
            // and remembers the answer. Everything else on this row acts on a
            // workshop item, which a local mod does not have.
            if (mod.IsLocal && col == MColStatus && !Games.IsZomboid)
            {
                LocateLocalMod(mod);
                return;
            }

            if (col != MColRepair && col != MColSub && col != MColRemove) return;

            // Every one of these asks Steam about a workshop item. A mod loaded
            // from the server's own disk has none, and passing 0 would act on
            // nothing at all.
            if (mod.IsLocal || mod.WorkshopId == 0) return;

            string steam = FindSteam();
            if (!SteamReady(steam)) return;

            // Steam can't replace or delete files a program holds open - DayZ,
            // or a server here that loads this mod, through a junction or not -
            // and gives up without a word, so say so instead.
            if (col == MColRepair || col == MColRemove)
            {
                var cursor = Cursor;
                Cursor = Cursors.WaitCursor;       // a second or so when something holds it
                List<ModLock> holders;
                try { holders = ModLocks.Holders(steam == null ? null : SteamWorkshop.ItemPath(steam, mod.WorkshopId)); }
                finally { Cursor = cursor; }
                if (holders.Count > 0)
                {
                    Log("Mod is locked: " + mod.Name + " (" + mod.WorkshopId + ") is in use by " + ModLocks.Describe(holders) + ".");
                    MessageBox.Show(ModLocks.Message(mod.Name, holders,
                                                     col == MColRemove ? "remove" : Games.IsZomboid ? "verify" : "repair"),
                                    "Mod is locked", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            if (col == MColRepair && RefuseMalware(mod)) return;

            if (col == MColRepair)
            {
                // Subscribe first: repairing something unsubscribed would
                // otherwise ask Steam to download an item it does not own.
                SteamWorkshop.Subscribe(mod.WorkshopId);
                SteamWorkshop.ForceDownload(mod.WorkshopId);
                WatchDownload(mod.WorkshopId);
                Log((Games.IsZomboid ? "Verifying " : "Repairing ") + mod.Name + " (" + mod.WorkshopId
                    + ") - Steam is re-downloading it.");
                hit.Item.SubItems[MColStatus].Text = Games.IsZomboid ? "verifying..." : "repairing...";
            }
            else if (col == MColSub)
            {
                if (!SubscribeTo(mod)) return;
                hit.Item.SubItems[MColStatus].Text = "subscribing...";
            }
            else
            {
                if (MessageBox.Show(
                        "Unsubscribe from " + mod.Name + "?\r\n\r\nSteam will delete it from disk. " +
                        "Any server that requires it will need it downloaded again.",
                        "Remove mod", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;

                Log("Removing " + mod.Name + " (" + mod.WorkshopId + ")...");
                hit.Item.SubItems[MColStatus].Text = "removing...";
                RemoveMod(steam, mod.WorkshopId, mod.Name);
            }

            hit.Item.SubItems[MColStatus].ForeColor = Color.FromArgb(200, 190, 130);
            _modRecheck.Stop();
            _modRecheck.Start();
        }

        /// <summary>Whether mods can be changed through Steam now. Says why when they can't.</summary>
        private bool SteamReady(string steam)
        {
            string gameDir = AnyGameDir(steam);
            if (gameDir != null && SteamWorkshop.TryInit(gameDir, Log)) return true;

            string why = Elevation.Mismatch();
            MessageBox.Show(why ?? "Steam is not available, so mods cannot be changed from here.",
                            why != null ? "Steam cannot be reached" : "Steam not available",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        /// <summary>True, after saying so, when the mod is flagged and must not be downloaded.</summary>
        private bool RefuseMalware(Mod mod)
        {
            if (!_malware.IsFlagged(mod.WorkshopId, mod.Name)) return false;
            MessageBox.Show(Host, mod.Name + " is flagged as malware, so the launcher won't download it.",
                            "Malware mod", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        /// <summary>
        /// Subscribes and starts the download - the panel's Sub and the
        /// Subscribe button in Mod info. False when it didn't happen.
        /// </summary>
        private bool SubscribeTo(Mod mod)
        {
            if (!SteamReady(FindSteam()) || RefuseMalware(mod)) return false;
            if (!SteamWorkshop.Subscribe(mod.WorkshopId))
            {
                Log("Steam did not accept the subscription to " + mod.Name + " (" + mod.WorkshopId + ").");
                return false;
            }
            WatchDownload(mod.WorkshopId);
            Log("Subscribed to " + mod.Name + " (" + mod.WorkshopId + ").");
            return true;
        }

        /// <summary>Unsubscribes (see ModRemoval - Steam does the deleting), then redraws the mod panel.</summary>
        private async void RemoveMod(string steam, ulong id, string name)
        {
            await RemoveModAsync(steam, id, name);
        }

        private async System.Threading.Tasks.Task RemoveModAsync(string steam, ulong id, string name)
        {
            string result;
            try { result = await ModRemoval.RemoveAsync(steam, id, name, Log); }
            catch (Exception ex) { result = "Removing " + name + " failed: " + ex.Message; }
            if (_closing) return;
            Log(result);
            RefreshInstalledState();
        }

        // ---------------------------------------------------- connections ----
        /// <summary>
        /// How long a launch is left alone before another one is allowed.
        /// Twenty seconds: by then DayZ's own window is on its way up, so a
        /// player can see for themselves that something is happening and has
        /// no reason to click again.
        /// </summary>
        private static readonly TimeSpan LaunchCooldown = TimeSpan.FromSeconds(20);

        /// <summary>Row text while a launch is settling: dark grey, still legible.</summary>
        private static readonly Color RowQuiet = Color.FromArgb(88, 88, 94);

        private DateTime _launchQuietUntil = DateTime.MinValue;
        private System.Windows.Forms.Timer _cooldownTimer;

        private bool InLaunchCooldown { get { return DateTime.UtcNow < _launchQuietUntil; } }

        /// <summary>
        /// Starts the quiet period after a launch: CONNECT goes dead, the
        /// server list is greyed so it neither invites nor accepts a click,
        /// and both come back by themselves.
        /// </summary>
        private void BeginLaunchCooldown()
        {
            _launchQuietUntil = DateTime.UtcNow + LaunchCooldown;

            _connect.Enabled = false;
            _connect.Text = "STARTING...";

            // The rows are drawn dark grey while this lasts - see BuildItem.
            // The list itself is left alone: disabling it changed the whole
            // panel's colouring, and the double-click it would have blocked is
            // already refused at the door in OnConnect.
            _list.Invalidate();

            if (_cooldownTimer == null)
            {
                _cooldownTimer = new System.Windows.Forms.Timer { Interval = 500 };
                _cooldownTimer.Tick += (s, e) => { if (!InLaunchCooldown) EndLaunchCooldown(); };
            }
            _cooldownTimer.Start();
        }

        /// <summary>
        /// Gives the list and the button back. Called by the clock, and
        /// straight away when a launch is cancelled - somebody who has just
        /// cancelled is entitled to pick a different server immediately.
        /// </summary>
        private void EndLaunchCooldown()
        {
            _launchQuietUntil = DateTime.MinValue;
            if (_cooldownTimer != null) _cooldownTimer.Stop();

            _connect.Text = "CONNECT";
            _connect.Enabled = true;
            _list.Invalidate();             // back to their normal colours
        }

        private void OnConnect(object sender, EventArgs e)
        {
            // ONE LAUNCH AT A TIME.
            //
            // A double-click on the list launches, and so does CONNECT, and
            // for the first few seconds nothing on screen has changed yet - so
            // an impatient second click started a SECOND copy of DayZ. That is
            // worse than it sounds: BattlEye's launcher is still waiting, and
            // when the first game is closed it starts the game AGAIN.
            //
            // Refused silently, on purpose. A dialog here would be one more
            // thing to click away from someone who is already clicking too
            // fast, and the launch they asked for is happening regardless.
            if (InLaunchCooldown)
            {
                Log("Ignoring a second launch - one is already starting. "
                    + "Press CANCEL on the starting window to stop it.");
                return;
            }

            var row = SelectedRow;
            if (row == null) { MessageBox.Show("Pick a server first."); return; }

            bool again = true;
            while (again)
            {
                again = false;
                _connect.Enabled = false;
                Cursor = Cursors.WaitCursor;
                ServerNotAnsweringException noAnswer = null;
                try { Launch(row); }
                catch (ServerNotAnsweringException ex)
                {
                    // The details are for the log; the window says what to do.
                    Log("ERROR: " + ex.Message);
                    noAnswer = ex;
                }
                catch (Exception ex)
                {
                    Log("ERROR: " + ex.Message);
                    MessageBox.Show(ex.Message, "A Beautiful Potato Launcher",
                                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    // Not while a launch is settling: the cooldown owns the button
                    // until it ends, and re-enabling here would undo it.
                    if (!InLaunchCooldown) _connect.Enabled = true;
                    Cursor = Cursors.Default;
                }

                // Auto reJoin found it answering: the whole join runs again.
                if (noAnswer != null)
                {
                    again = ShowConnectFailed(row, noAnswer);
                    if (again) Log("Auto reJoin: " + row.Endpoint + " answered - joining again.");
                }
            }
        }

        /// <summary>
        /// The "Failed to connect" window for a server that did not answer.
        /// True when Auto reJoin found it answering and the join should run again.
        /// </summary>
        private bool ShowConnectFailed(Row row, ServerNotAnsweringException ex)
        {
            string host = row.Host;
            var ports = ex.Tried.Count > 0 ? ex.Tried.ToArray() : new[] { row.EffectiveQueryPort };

            Func<bool> answers = () =>
            {
                foreach (int p in ports)
                    if (A2S.GetInfoAt(host, p, 1500).Online) return true;
                return false;
            };

            // Everything we need to check the server - the player types nothing.
            string server = row.Name + "  (" + row.Endpoint + ")";
            string message = "Server showing offline while online - sent from the Failed to connect window.\n"
                           + "Address: " + row.Endpoint + "\n"
                           + "Query ports tried: " + string.Join(", ", ports) + "\n"
                           + "Listed query port: " + (row.QueryPort > 0 ? row.QueryPort.ToString() : "none") + "\n"
                           + "Answer: " + (string.IsNullOrEmpty(ex.Error) ? "none" : ex.Error) + "\n"
                           + "Map: " + (row.Map ?? "") + "   Players (last seen): " + row.Players + "/" + row.MaxPlayers + "\n"
                           + "Build: " + row.GameLabel;
            Func<string> report = () =>
            {
                string problem;
                bool sent = Relay.SendFeedback(message, null, server, null, null, out problem);
                if (sent)
                    try { BeginInvoke((Action)(() => Log("Reported " + row.Endpoint + " as showing offline while online."))); }
                    catch (InvalidOperationException) { }
                return sent ? null : (problem ?? "no answer");
            };

            return ConnectFailedDialog.Show(Host, StreamerMode.Name(row.Name, row.Endpoint), answers, report);
        }

private void Launch(Row srv)
        {
            if (Games.IsZomboid) { LaunchZomboid(srv); return; }

            ServerStore.SaveName(_name.Text.Trim());

            // DayZ's crash reporter, left open by an earlier crash, gets in
            // the way of starting again: force it closed, off the UI thread.
            DayZCrashReporter.CloseInBackground(msg =>
            {
                try { BeginInvoke((Action)(() => Log(msg))); }
                catch { Program.LogLine(msg); }
            });

            // Launching on top of a running game is itself a cause of "Game
            // restart required", so it is closed first or not launched at all.
            if (IsRunning(GameExe) && !OfferToCloseGame(this, "DayZ", "DayZ_x64.exe", "DayZ_BE.exe"))
                return;

            // ELEVATION IS RECORDED, NOT ENFORCED.
            //
            // A launcher running normally against an elevated Steam can still
            // reach the Steam API - measured, with Steam started as
            // administrator: the browser connected and ISteamUGC bound. So
            // this does not refuse to launch. What it does do is put the state
            // in the log, because when a join DOES fail - the game refusing to
            // start, or a download that never arrives - this is the first
            // thing worth knowing, and the player cannot be asked afterwards.
            Log(Elevation.Describe());

            string steam = FindSteam();
            if (steam == null) throw new Exception("Could not find Steam.");
            Log("Steam : " + steam);

            // Ask the server what it runs before choosing an exe. Getting this
            // wrong means launching Experimental against a stable server, which
            // simply will not connect.
            Log("");
            Log("Asking " + srv.Endpoint + " what it is running...");
            List<int> tried;
            var live = FindQueryPort(srv, out tried);

            // A SERVER ON THIS PC THAT ANSWERED ON NONE OF THE USUAL PORTS.
            //
            // Its query port is whatever steamQueryPort says, and the likely
            // ones have all been tried. The last resort is to knock on every
            // port on this PC - quick on loopback, but it IS a port scan, so it
            // is asked first, and only once per connect.
            if (!live.Online && LocalServers.IsThisMachine(srv.Host))
            {
                if (!LocalServers.AnyRunning())
                {
                    MessageBox.Show(this, "No DayZ server is running on this PC, so there is nothing at "
                                    + srv.Endpoint + " to join.", "Local server not running",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Log("Local server " + srv.Endpoint + " - no DayZ server process is running.");
                    return;
                }

                int found = 0;
                if (MessageBox.Show(this,
                        "The local server at " + srv.Endpoint + " did not answer on any of the usual query ports ("
                        + string.Join(", ", tried) + ").\r\n\r\n"
                        + "Scan this PC's ports to find it? It takes a few seconds and only looks at this PC.",
                        "Find the query port", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    Log("Scanning this PC for the query port of " + srv.Endpoint + "...");
                    Cursor = Cursors.WaitCursor;
                    try { found = LocalServers.ScanForQueryPort(srv.Port); }
                    finally { Cursor = Cursors.Default; }
                }

                if (found > 0)
                {
                    Log("Found it: query port " + found + ".");
                    srv.QueryPort = found;
                    LearnQueryPort(srv.Endpoint, found);
                    live = A2S.GetInfoAt(srv.Host, found, 3000);
                }

                if (!live.Online)
                {
                    MessageBox.Show(this,
                        "Local server query port not found, Please configure in ServerDZ.\r\n\r\n"
                        + "Add a line like  steamQueryPort = 27016;  to the server's serverDZ.cfg, restart the "
                        + "server, and join again.",
                        "Query port not found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Log("Local server query port not found for " + srv.Endpoint + ".");
                    return;
                }
            }

            if (!live.Online)
                throw new ServerNotAnsweringException("The server at " + srv.Endpoint + " did not answer on "
                                    + (tried.Count == 1 ? "query port " : "any of the query ports ")
                                    + string.Join(", ", tried) + ". "
                                    + "The query port is steamQueryPort in the server's cfg - "
                                    + "27015 (or 27016) when it is not set. " + live.Error, tried, live.Error);
            Log("Query : port " + srv.QueryPort);
            Log("Server: " + live.Name);
            Log("Build : " + live.GameLabel + " (app " + live.AppId + ")  version " + live.Version);

            string gameDir = FindGameDir(steam, live.AppId);
            if (gameDir == null)
            {
                string[] wanted = live.AppId == A2S.StableAppId ? StableFolders : ExpFolders;
                var looked = SteamLibraries.All(steam)
                    .Select(r => Path.Combine(r, "steamapps", "common"))
                    .ToArray();
                throw new Exception("This server runs " + live.GameLabel
                    + ", but that build is not installed." + Environment.NewLine + Environment.NewLine
                    + "Looked for: " + string.Join(", ", wanted) + Environment.NewLine
                    + "in:" + Environment.NewLine + "  "
                    + string.Join(Environment.NewLine + "  ", looked));
            }
            Log("Game  : " + gameDir);

            // A DIFFERENT GAME VERSION WILL NOT LET YOU IN - and DayZ only says
            // so after it has loaded. Compared here, while it costs nothing.
            if (!VersionMatchesOrAccepted(srv, live.Version, gameDir)) return;

            Log("");
            Log("Asking which mods it requires...");
            // Same re-check as the panel: joining with an unread mod list is a
            // kick, so a contradicted "no mods" is retried before trusting it.
            var rulesForLaunch = QueryModsChecked(srv);
            var mods = rulesForLaunch == null ? null : rulesForLaunch.Mods;

            if (mods != null && mods.Count == 0 && HasTag(srv.Tags, "mod"))
                throw new Exception(
                    "This server reports that it is modded, but its mod list could not be read."
                    + Environment.NewLine + Environment.NewLine
                    + "Joining now would very likely end in a \"missing mod\" kick. "
                    + "Press REFRESH on the server and try again.");
            if (mods == null)
                throw new Exception("The server did not answer the mod query on port " +
                                    srv.EffectiveQueryPort + ".");
            Log("Server publishes " + mods.Count + " mod(s).");

            // A MALWARE MOD IS NEVER DOWNLOADED OR LOADED - and a server that
            // requires one can't be joined without it. See MalwareInfo.
            if (RefuseMalwareServer(srv.Endpoint, mods)) return;

            Log("Note: a server only advertises as many mods as its steamProtocolMaxDataSize");
            Log("      allows. If it kicks you for a mod not listed above, that setting is");
            Log("      too small on the server and no launcher can see the rest.");

            // Only warn when the reply could not be proven whole.
            if (!rulesForLaunch.Complete)
            {
                Log("WARNING: this server's mod list did not end cleanly, so it may be");
                Log("         incomplete. If it kicks you for a missing mod, that is why.");
            }

            // Ask Steam, once, when each of these items was last published, so
            // the per-mod check below can compare that against the timestamp in
            // each local meta.cpp. Without this the only staleness signal is
            // Steam's own flag, which is what let a player onto Emergence with
            // outdated mods and got them kicked.
            Log("Checking published versions with Steam...");
            SteamWorkshop.PrefetchWorkshopTimes(mods.Select(m => m.WorkshopId), Log);

            // The library as it is NOW, not as it was when the panel was drawn:
            // a test build made a minute ago must not lose to an older one.
            // A fifth of a second, once per join.
            ModIndex.Invalidate();

            // Anything missing OR out of date gets fetched before launching -
            // joining with a stale mod is a kick waiting to happen.
            var missing = new List<Mod>();

            // Mods the timestamp check passed. They still get asked about - see
            // VerifyWithSteam - because timestamps cannot see a same-day update.
            var passed = new List<Mod>();

            foreach (var m in mods)
            {
                // No point fetching something that has been turned off, or that
                // will be loaded from a folder of the player's choosing.
                // A mod the server loaded from its own disk cannot be fetched
                // from the workshop at all - there is nothing to fetch. It is
                // matched against the player's own library by name instead.
                if (m.IsLocal)
                {
                    var localHave = ModIndex.FindLocalByName(m.BareName, steam);
                    Log(string.Format("  {0} {1,-12} {2}",
                        localHave != null ? "[local]   " : "[NOT HERE]", "local", m.Name));
                    if (localHave == null)
                        Log("            no folder called @" + m.BareName + " in your mod folders");
                    continue;
                }

                var choice = ModOverrides.For(m.WorkshopId);
                if (choice != null && (!choice.Enabled || !string.IsNullOrEmpty(choice.Folder)))
                {
                    Log(string.Format("  {0} {1,-12} {2}",
                        choice.Enabled ? "[CUSTOM]  " : "[SKIPPED] ", m.WorkshopId, m.Name));
                    continue;
                }

                SteamWorkshop.RunCallbacks();           // read a fresh state, not a cached one

                bool have = SteamWorkshop.IsInstalled(steam, m.WorkshopId);
                bool broken = !have && SteamWorkshop.IsBrokenInstall(steam, m.WorkshopId);
                bool stale = have && SteamWorkshop.NeedsUpdate(steam, m.WorkshopId);

                // Steam may already be part-way through fetching this one.
                // Launching now would load a half-written mod, so it has to be
                // waited for just like a missing one.
                bool inFlight = SteamWorkshop.IsBusy(m.WorkshopId);

                Log(string.Format("  {0} {1,-12} {2}",
                    broken ? "[BROKEN]  " : !have ? "[MISSING] " : stale ? "[OUTDATED]"
                           : inFlight ? "[UPDATING]" : "[ok]      ",
                    m.WorkshopId, m.Name));

                if (broken)
                {
                    // Steam believes this is installed, so a plain download is a
                    // no-op; it has to be forced.
                    Log("            files are present but there is no meta.cpp - forcing a re-download");
                    SteamWorkshop.Subscribe(m.WorkshopId);
                    SteamWorkshop.ForceDownload(m.WorkshopId);
                    missing.Add(m);
                }
                else if (!have) missing.Add(m);
                else if (stale)
                {
                    // More than five minutes out of step. Steam is told to
                    // update it - the same request VerifyWithSteam makes - and
                    // it either fetches the newer files or confirms we already
                    // have them. Going through the verifier rather than straight
                    // to the download window matters for the second case: an
                    // already-current mod transfers nothing, and a window
                    // waiting for bytes that will never come would hang there.
                    TimeSpan behind = SteamWorkshop.StaleBy(steam, m.WorkshopId);
                    if (behind > TimeSpan.Zero)
                        Log("            local copy is " + Age(behind) + " behind the workshop - updating");
                    SteamWorkshop.Subscribe(m.WorkshopId);
                    passed.Add(m);
                }
                else if (inFlight) missing.Add(m);       // wait, do not re-request
                else if (InDoubt(steam, m.WorkshopId)) passed.Add(m);
            }

            // THE LAST WORD GOES TO STEAM.
            //
            // Everything above is inference from timestamps, and timestamps
            // have a blind spot this launcher's own author walked straight into:
            // a mod republished at 04:47 and joined at 04:50 is three minutes
            // behind, and the timestamp rule allows a day of slack - because
            // the workshop's "updated" time also moves when only a description
            // or a picture changes, and without the slack every such edit would
            // force a re-download.
            //
            // Steam does not have that problem. It compares the content
            // manifest it has against the one the workshop is serving, which
            // changes only when the files do. Asking it costs ~1.4 s for the
            // whole list at once and, measured, transfers nothing and rewrites
            // nothing when the copy is already current. So every mod that
            // passed above is handed to Steam, and anything Steam decides to
            // fetch joins the download list below.
            if (passed.Count > 0)
            {
                var updating = VerifyWithSteam(passed, gameDir);
                foreach (var m in updating)
                    if (!missing.Contains(m)) missing.Add(m);
            }

            if (missing.Count > 0)
            {
                Log("");
                Log("Fetching " + missing.Count + " mod(s) that are missing, out of date, or still downloading...");
                using (var dl = new ModDownloadForm(steam, gameDir, missing.ToArray()))
                {
                    if (dl.ShowDialog(Host) != DialogResult.OK)
                    {
                        Log("Download cancelled - not launching.");
                        return;
                    }
                }
                Log("All mods are present now.");

                // The panel still says "NOT installed" for everything that just
                // arrived: those rows were built from a scan taken before the
                // download. Both caches have to be dropped first - the path
                // cache because the folders did not exist when it was filled,
                // and the library index because it counted them as missing.
                RefreshInstalledState();
            }

            // Short mod paths. Absolute !Workshop paths run ~90 characters each;
            // junctions named by workshop id inside the game folder let the
            // argument be relative and tiny, and the working directory below is
            // the game folder so they resolve. Verified in a real launch.
            var modArgs = new List<string>();
            var loadedKeys = new List<string>();      // for the Mod Manager - see LoadedMods
            var loadedFolders = new List<KeyValuePair<string, string>>();   // for DoubleAddons
            foreach (var m in mods)
            {
                // The player may have turned this mod off, or pointed it at a
                // different copy on disk. See ModOverrides.
                var choice = ModOverrides.For(m);
                if (choice != null && !choice.Enabled)
                {
                    Log("  [SKIPPED] " + m.Name + " - you chose not to load this one.");
                    continue;
                }

                string source;
                if (choice != null && !string.IsNullOrEmpty(choice.Folder)
                    && Directory.Exists(choice.Folder))
                {
                    source = choice.Folder;
                    Log("  [CUSTOM]  " + m.Name + " -> " + source);
                }
                else if (m.IsLocal)
                {
                    // No workshop id to look up - find the folder by name.
                    var found = ModIndex.FindLocalByName(m.BareName, steam);
                    if (found == null)
                    {
                        // Ask, rather than skip and let the server kick them for
                        // a mod they do have, just not where the launcher looked.
                        Log("  [MISSING] " + m.Name + " - not in your mod folders; asking where it is.");
                        string given = LocateLocalMod(m);
                        if (given == null)
                        {
                            Log("  [SKIPPED] " + m.Name + " - not found, and no folder given.");
                            continue;
                        }
                        source = given;
                        Log("  [FOUND]   " + m.Name + " -> " + source);
                    }
                    else
                    {
                        source = found.Folder;
                        Log("  [local]   " + m.Name + " -> " + source);
                    }
                }
                else
                {
                    source = SteamWorkshop.ItemPath(steam, m.WorkshopId);

                    // The version date DayZ compares with the server's - see
                    // SteamWorkshop.RefreshMetaTimestamp.
                    DateTime was, now;
                    if (SteamWorkshop.RefreshMetaTimestamp(steam, m.WorkshopId, out was, out now))
                        Log("  [date]    " + m.Name + " - its meta.cpp said "
                            + (was == DateTime.MinValue ? "nothing" : was.ToLocalTime().ToString("d MMM yyyy"))
                            + "; set to " + now.ToLocalTime().ToString("d MMM yyyy HH:mm")
                            + ", the copy Steam installed, so the server sees the right version.");
                }

                // Local mods have no id to name a link after, so the mod's own
                // name is used - it is unique within a server's list.
                string linkName = m.IsLocal ? SafeLinkName(m.BareName) : m.WorkshopId.ToString();
                modArgs.Add(ModArg(gameDir, linkName, source));
                loadedFolders.Add(new KeyValuePair<string, string>(m.Name, source));

                loadedKeys.Add(m.IsLocal || source != SteamWorkshop.ItemPath(steam, m.WorkshopId)
                    ? LoadedMods.FolderKey(source) : m.WorkshopId.ToString());
            }

            // Any of them installed without its !Workshop link (by this launcher
            // before it made them, say) gets one now.
            LinkWorkshopMods(steam, mods.Where(m => !m.IsLocal).Select(m => m.WorkshopId));

            // The same add-on in two of them: said here, so a "the server has a
            // more recent version" kick has its reason in the log. See DoubleAddons.
            try
            {
                foreach (var d in DoubleAddons.Find(loadedFolders))
                    Log("  [double]  " + d.File + " is in " + string.Join(" and ", d.Mods)
                        + " - the same add-on loads twice; if the copies differ, DayZ refuses the join.");
            }
            catch { }

            var args = new List<string>();
            if (modArgs.Count > 0)
            {
                string joined = string.Join(";", modArgs.ToArray());
                Log("Mod argument: " + joined.Length + " characters.");
                args.Add("\"-mod=" + joined + "\"");
            }

            args.Add("-connect=" + srv.Host);
            args.Add("-port=" + srv.Port);

            // A locked server needs the password on the command line, and there
            // is no way to supply it afterwards - DayZ simply bounces off. Ask
            // now, and take a cancel as "do not launch" rather than launching
            // into a refusal the player cannot read.
            if (live.Password || srv.Password)
            {
                string pw = PasswordDialog.Ask(Host, srv.Name, srv.Endpoint);
                if (pw == null)
                {
                    Log("Password required, and none was given - not launching.");
                    return;
                }
                args.Add("\"-password=" + pw + "\"");
                Log("Password supplied.");
            }

            // A NAME, ALWAYS, AND NEVER "SURVIVOR".
            //
            // DayZ takes the name only from the command line, and with none it
            // calls the player Survivor - as it does everyone else who never
            // set one. Asked once, on the first join that has no name, and
            // remembered from then on. Pressing OK with the box empty is a
            // real answer: it means "you pick".
            args.Add("\"-name=" + PlayerNameForLaunch() + "\"");

            // The player's own extras - see LaunchOptions, which never lets
            // them replace any argument set above.
            var extra = LaunchOptions.Arguments();
            if (extra.Count > 0)
            {
                args.AddRange(extra);
                Log("Launch options: " + string.Join(" ", extra));
            }

            args.Add("-nolauncher");
            args.Add("-world=empty");

            string bePath = CheckGameFiles(gameDir);
            if (bePath == null) return;             // the player chose to fix it properly

            string full = BeArgs + " -exe " + GameExe + " " + string.Join(" ", args.ToArray());
            LogLoadOrder(modArgs, loadedFolders.Select(k => k.Value).ToList(), steam);
            Log("");
            Log("Launching through " + BeExe + " so BattlEye attaches:");
            Log("  " + BeExe + " " + full);

            Process started = StartGame(bePath, gameDir, full, live.AppId, live.GameLabel);
            FollowGameApp(live.AppId, live.GameLabel, gameDir);
            RememberLanJoin(srv, live);

            // Remember which mods this server actually used, so the Mod
            // Manager can show when each was last needed. Written now rather
            // than on exit: the launcher is often closed while the game runs.
            try { ModIndex.MarkLoaded(mods.Select(m => m.WorkshopId)); }
            catch { }

            // The Mod Manager's checked mods become this server's, so its
            // START WITH MODS starts the same set - see LoadedMods.
            LoadedMods.Replace(loadedKeys, srv.Name, null);

            // SAY IT WHERE IT WILL BE SEEN.
            //
            // The log line below is the whole of what the launcher used to
            // tell anyone, and the log panel is small and easy to miss - so
            // players took the silence for failure and pressed CONNECT again.
            // Shown modeless: the launcher stays usable behind it, and it
            // closes itself when the game's process appears.
            // The list and CONNECT go quiet now, not when Launch returns -
            // the seconds being guarded against are the ones right here.
            BeginLaunchCooldown();

            var waiting = new LaunchingForm(srv.Name, GameExe, started, Log, EndLaunchCooldown);
            waiting.Show(Host);

            // "Playing DayZ" in Discord until the game closes - see DiscordPresence.
            DiscordPresence.ShowWhilePlaying(GameExe, line => { try { BeginInvoke((Action)(() => Log(line))); } catch { } });

            Log("");
            Log("Started. DayZ takes a minute or two to appear - be patient.");
            _status.Text = "Launched " + srv.Endpoint;
        }

        /// <summary>
        /// The -mod entry for one mod: a short link in the game folder's !m
        /// when one can be made, else the full path. Absolute !Workshop paths
        /// run ~90 characters each; junctions inside the game folder let the
        /// argument be relative and tiny, and the game starts in its own folder
        /// so they resolve.
        /// </summary>
        private static string ModArg(string gameDir, string linkName, string source)
        {
            string shortRoot = Path.Combine(gameDir, "!m");
            try { Directory.CreateDirectory(shortRoot); } catch { }
            return Junction.TryCreate(Path.Combine(shortRoot, linkName), source)
                ? "!m\\" + linkName
                : source;                            // long, but it still works
        }

        /// <summary>
        /// Lists the mods about to load, in load order, by their "@Name" folder
        /// next to the short path the command line uses. The command line
        /// itself keeps the short paths - see ModArg - which say nothing to
        /// somebody reading the log.
        /// </summary>
        private void LogLoadOrder(List<string> modArgs, List<string> folders, string steam)
        {
            if (modArgs.Count == 0) return;
            Log("");
            Log("Loading " + modArgs.Count + (modArgs.Count == 1 ? " mod:" : " mods, in this order:"));
            foreach (string line in LoadOrderLines(modArgs, folders, steam)) Log(line);
        }

        private static List<string> LoadOrderLines(List<string> modArgs, List<string> folders, string steam)
        {
            var names = folders.Select(f => LoadName(f, steam)).ToList();
            int width = Math.Min(48, names.Count == 0 ? 0 : names.Max(n => n.Length));
            return modArgs.Select((a, i) => "  " + (i + 1).ToString().PadLeft(3) + "  "
                                          + names[i].PadRight(width) + "  " + a).ToList();
        }

        /// <summary>A mod folder's name as DayZ shows it: its junction's when it is a numbered Workshop folder.</summary>
        private static string LoadName(string folder, string steam)
        {
            string leaf = Path.GetFileName((folder ?? "").TrimEnd('\\', '/'));
            ulong id;
            if (!ulong.TryParse(leaf, out id)) return leaf;
            string link = WorkshopLinks.LinkFolder(steam, id);
            return link == null ? leaf : Path.GetFileName(link);
        }

        /// <summary>
        /// A NAME, ALWAYS, AND NEVER "SURVIVOR".
        ///
        /// DayZ takes the name only from the command line, and with none it
        /// calls the player Survivor - as it does everyone else who never set
        /// one. Asked once, on the first start that has no name, and remembered
        /// from then on. Pressing OK with the box empty is a real answer: it
        /// means "you pick".
        /// </summary>
        private string PlayerNameForLaunch()
        {
            string playerName = _name.Text.Trim();
            if (playerName.Length == 0 || NameDialog.IsDefault(playerName))
            {
                playerName = NameDialog.Ask(Host);
                _name.Text = playerName;
                ServerStore.SaveName(playerName);
                Log("Player name set to " + playerName + " - saved for next time.");
            }
            return playerName;
        }

        /// <summary>
        /// Checks the game can be started at all, and returns the BattlEye exe
        /// to start it through. Throws with the reason when it cannot; null when
        /// the player chose to restart the launcher to fix Steam access instead.
        /// </summary>
        private string CheckGameFiles(string gameDir)
        {
            string bePath = Path.Combine(gameDir, BeExe);
            if (!File.Exists(bePath))
                throw new Exception(BeExe + " not found in:\r\n" + gameDir +
                                    "\r\n\r\nWithout it BattlEye cannot attach and the server will kick you.");

            // CAN THIS USER ACTUALLY RUN THESE FILES?
            //
            // The launcher starts DayZ_BE.exe, and BattlEye in turn starts
            // DayZ_x64.exe. When the second one is refused, the box the player
            // sees comes from BattlEye, not from here - "Windows cannot access
            // the specified device, path, or file", titled with the path to
            // DayZ_x64.exe - and it looks like a broken installation. It is
            // usually permissions: files an elevated Steam wrote that the
            // player's own account cannot read. Checking first means the
            // launcher gets to explain it instead.
            foreach (string exe in new[] { bePath, Path.Combine(gameDir, GameExe) })
            {
                if (CanRead(exe)) continue;

                string advice = Elevation.Mismatch();
                throw new Exception(
                    "Windows will not let your account run:" + Environment.NewLine + Environment.NewLine
                    + exe + Environment.NewLine + Environment.NewLine
                    + (advice ?? ("The file is there, but reading it is refused." + Environment.NewLine
                        + Environment.NewLine
                        + "Usually one of:" + Environment.NewLine
                        + "  - anti-virus has quarantined or locked it," + Environment.NewLine
                        + "  - the game was installed by a Steam running as administrator, so the "
                        + "files belong to that account. In Steam: DayZ - Properties - Installed "
                        + "Files - Verify integrity of game files, with Steam started normally.")));
            }

            // WILL THE GAME BE ABLE TO SEE STEAM?
            //
            // DayZ asks SteamAPI_IsSteamRunning() the moment it starts, and
            // when the answer is no it shows its own box - "Unable to locate a
            // running instance of Steam" - which says nothing about why and
            // which the launcher cannot reword, because it belongs to the
            // game. Asking the same question here, through the same dll the
            // game will load, means the player gets the reason instead of the
            // riddle, and gets it before anything is started.
            if (SteamWorkshop.IsSteamRunning(gameDir) == false)
            {
                Log("Steam API: SteamAPI_IsSteamRunning() says no - the game would refuse to start.");
                Log(Elevation.Describe());

                if (!OfferElevation()) return null;     // the player chose to fix it properly
            }
            return bePath;
        }

        /// <summary>
        /// Starts BattlEye's launcher with <paramref name="full"/>, under the
        /// app id of the build being started. Throws with an explanation when
        /// Windows refuses.
        /// </summary>
        private Process StartGame(string bePath, string gameDir, string full, ulong appId, string gameLabel)
        {
            // THE GAME MUST START UNDER ITS OWN APP ID, NOT THE LAUNCHER'S.
            //
            // Stable DayZ and Experimental are separate Steam applications -
            // 221100 and 1024020 - and a server checks the auth ticket against
            // the one it runs. A ticket issued for the wrong app is refused
            // with "Steam authentication failed: Ticket is not for this game."
            //
            // This launcher has to claim 221100 for itself, because that is
            // where workshop content lives and there is no other way to
            // subscribe (see SteamWorkshop). Doing so puts SteamAppId and
            // SteamGameId into ITS OWN environment - and a child process
            // inherits its parent's environment, so the game was being started
            // as app 221100 whichever build was actually launched. Both game
            // folders ship a correct steam_appid.txt, but the environment
            // variables take precedence over that file, so it could not help.
            //
            // That is also why Steam showed the wrong game as running: the id
            // the process announces is the one Steam displays.
            //
            // So the child is given the id of the build being launched,
            // explicitly. That requires UseShellExecute = false, because the
            // environment block can only be set when .NET creates the process
            // itself rather than handing it to the shell.
            var psi = new ProcessStartInfo
            {
                FileName = bePath,
                Arguments = full,
                WorkingDirectory = gameDir,
                UseShellExecute = false
            };
            // Only ever set a value that is actually one of DayZ's two apps.
            // For a join, the id is decoded from the server's reply, and a
            // server that answered oddly must not lead to inventing an app id -
            // clearing the variables instead lets the game fall back to the
            // steam_appid.txt sitting in its own folder, which is correct for
            // both builds.
            if (appId == A2S.StableAppId || appId == A2S.ExperimentalAppId)
            {
                psi.EnvironmentVariables["SteamAppId"] = appId.ToString();
                psi.EnvironmentVariables["SteamGameId"] = appId.ToString();
                Log("  SteamAppId for the game process: " + appId + " (" + gameLabel + ")");
            }
            else
            {
                psi.EnvironmentVariables.Remove("SteamAppId");
                psi.EnvironmentVariables.Remove("SteamGameId");
                Log("  The server reported app " + appId + ", which is neither DayZ");
                Log("  build - letting the game read its own steam_appid.txt instead.");
            }

            // The launcher asks Steam not to draw its overlay in the launcher
            // (see SteamWorkshop.TryInit); the game must not inherit that.
            psi.EnvironmentVariables.Remove("SteamNoOverlayUIDrawing");

            // The launcher's own Steam session is deliberately LEFT OPEN.
            //
            // An earlier version shut it down here, to stop Steam reporting the
            // wrong game as running. That was a bad trade: the same session
            // backs the server browser, so closing it would have killed live
            // player counts and refreshing the list for anyone who keeps the
            // launcher open beside the game - which is most of the point of
            // having one.
            Process started;
            try
            {
                started = Process.Start(psi);
            }
            catch (Exception ex)
            {
                // "Windows cannot access the specified device, path, or file"
                // is what this looks like on the player's screen, and it names
                // the game exe, so it reads as a broken installation.
                Log("ERROR: Windows would not start " + psi.FileName + " - " + ex.Message);

                string advice = Elevation.Mismatch();
                throw new Exception(
                    "Windows would not start the game:" + Environment.NewLine + Environment.NewLine
                    + psi.FileName + Environment.NewLine + Environment.NewLine
                    + (advice ?? ("Windows said: " + ex.Message + Environment.NewLine + Environment.NewLine
                        + "Usually one of:" + Environment.NewLine
                        + "  - anti-virus is blocking DayZ_x64.exe," + Environment.NewLine
                        + "  - the game files were installed by an elevated Steam and your own "
                        + "account cannot run them - Steam - DayZ - Properties - Installed Files - "
                        + "Verify integrity puts that right," + Environment.NewLine
                        + "  - the game folder is on a drive that is no longer attached.")));
            }
            return started;
        }

        private void FollowGameApp(ulong appId, string gameLabel, string gameDir)
        {
            // ONE GAME RUNNING, NOT TWO.
            //
            // The launcher's Steam session claims DayZ (221100), because that
            // is the only way to reach the workshop. Join Experimental and the
            // game announces 1024020 while the launcher is still announcing
            // 221100, so Steam shows both as running and adds play time to
            // both for as long as the launcher is open. The session is moved
            // onto the build actually being played; it moves back to 221100 by
            // itself the next time anything needs the workshop.
            if (appId == A2S.ExperimentalAppId || SteamWorkshop.SessionApp != SteamWorkshop.DayZAppId)
            {
                Log("");
                Log("Moving the launcher's Steam session onto " + gameLabel
                    + " so Steam does not count both builds as running.");
                SteamWorkshop.SwitchApp((uint)appId, gameDir, Log);

                // NOTHING ON SCREEN SHOULD CHANGE.
                //
                // Only the Steam session is re-opened - the launcher itself
                // never closes, the window does not flicker and no work is
                // lost. The one thing a player could notice is the browser
                // going quiet, because its matchmaking interface belonged to
                // the session that just ended. So it is bound again right
                // here rather than waiting for the next REFRESH; by the time
                // the game window appears, live player counts are already
                // working off the new session.
                _steamReady = SteamServerList.TryInit(gameDir, Log);
                if (!_steamReady)
                    Log("The browser will reconnect to Steam on the next REFRESH.");
            }
        }

        /// <summary>
        /// The Mod Manager's START WITH MODS: DayZ with the checked mods and no
        /// server - to the main menu, where the player can play offline or pick
        /// a server in the game's own browser. Errors are shown, never thrown.
        /// </summary>
        internal void StartWithMods(List<ModEntry> mods, ulong appId, int notOnPc)
        {
            if (InLaunchCooldown)
            {
                MessageBox.Show(Host, "DayZ is already starting - give it a minute.", "Already starting",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Cursor = Cursors.WaitCursor;
            try { StartWithModsCore(mods, appId, notOnPc); }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
                MessageBox.Show(Host, ex.Message, "A Beautiful Potato Launcher",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Cursor = Cursors.Default; }
        }

        private void StartWithModsCore(List<ModEntry> mods, ulong appId, int notOnPc)
        {
            ServerStore.SaveName(_name.Text.Trim());
            if (IsRunning(GameExe) && !OfferToCloseGame(Host, "DayZ", "DayZ_x64.exe", "DayZ_BE.exe"))
                return;

            string label = appId == A2S.ExperimentalAppId ? "DayZ Experimental" : "DayZ";
            string steam = FindSteam();
            if (steam == null) throw new Exception("Could not find Steam.");
            string gameDir = FindGameDir(steam, appId);
            if (gameDir == null) throw new Exception(label + " is not installed.");

            Log("");
            Log("Starting " + label + " with the Mod Manager's " + mods.Count + " loaded mod(s), no server:");
            Log("Game  : " + gameDir);

            // Unfinished downloads and vanished folders would stop the game
            // with a missing-file error, so they are left out - after asking.
            var ready = new List<KeyValuePair<ModEntry, string>>();
            var left = new List<string>();
            foreach (var m in mods)
            {
                string folder = m.Folder;
                if (!m.IsLocal && _malware.IsFlagged(m.WorkshopId, m.Name))
                    left.Add(m.Name + " - flagged as malware; never loaded");
                else if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    left.Add(m.Name + " - its folder is gone");
                else if (m.Status(steam) == "Corrupt")
                    left.Add(m.Name + " - its download never finished (Repair it in the Mod Manager)");
                else
                    ready.Add(new KeyValuePair<ModEntry, string>(m, folder));
            }
            if (notOnPc > 0)
                left.Add(notOnPc + " mod(s) from the list that are no longer on this PC");

            if (left.Count > 0)
            {
                foreach (string l in left) Log("  [SKIPPED] " + l);
                if (MessageBox.Show(Host,
                        "These will not be loaded:\r\n\r\n  " + string.Join("\r\n  ", left.Take(12))
                        + (left.Count > 12 ? "\r\n  ...and " + (left.Count - 12) + " more" : "")
                        + "\r\n\r\nStart " + label + " with the other " + ready.Count + " anyway?",
                        "Some mods cannot be loaded", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            // Link names are unique within one start: two local builds of the
            // same mod in different folders would otherwise share one.
            var modArgs = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in ready)
            {
                var m = r.Key;
                string name = m.IsLocal
                    ? SafeLinkName(Path.GetFileName(r.Value.TrimEnd('\\')).TrimStart('@'))
                    : m.WorkshopId.ToString();
                string unique = name;
                for (int n = 2; !used.Add(unique); n++) unique = name + "_" + n;

                modArgs.Add(ModArg(gameDir, unique, r.Value));
                Log("  " + (m.IsLocal ? "[local]   " : "[ok]      ") + m.Name + " -> " + r.Value);
            }

            // Any of them installed without its !Workshop link (by this launcher
            // before it made them, say) gets one now.
            LinkWorkshopMods(steam, mods.Where(m => !m.IsLocal).Select(m => m.WorkshopId));

            // The same add-on in two of them. See DoubleAddons.
            try
            {
                foreach (var d in DoubleAddons.Find(ready.Select(r => new KeyValuePair<string, string>(r.Key.Name, r.Value))))
                    Log("  [double]  " + d.File + " is in " + string.Join(" and ", d.Mods)
                        + " - the same add-on loads twice; if the copies differ, DayZ refuses the join.");
            }
            catch { }

            var args = new List<string>();
            if (modArgs.Count > 0)
            {
                string joined = string.Join(";", modArgs.ToArray());
                Log("Mod argument: " + joined.Length + " characters.");
                args.Add("\"-mod=" + joined + "\"");
            }
            args.Add("\"-name=" + PlayerNameForLaunch() + "\"");

            var extra = LaunchOptions.Arguments();
            if (extra.Count > 0)
            {
                args.AddRange(extra);
                Log("Launch options: " + string.Join(" ", extra));
            }
            args.Add("-nolauncher");

            string bePath = CheckGameFiles(gameDir);
            if (bePath == null) return;

            string full = BeArgs + " -exe " + GameExe + " " + string.Join(" ", args.ToArray());
            LogLoadOrder(modArgs, ready.Select(r => r.Value).ToList(), steam);
            Log("");
            Log("Launching through " + BeExe + ":");
            Log("  " + BeExe + " " + full);

            Process started = StartGame(bePath, gameDir, full, appId, label);
            FollowGameApp(appId, label, gameDir);

            try { ModIndex.MarkLoaded(ready.Select(r => r.Key.WorkshopId).Where(id => id != 0)); }
            catch { }

            BeginLaunchCooldown();
            var waiting = new LaunchingForm(label + " - " + ready.Count + " mod(s)", GameExe, started, Log, EndLaunchCooldown);
            waiting.Show(Host);
            DiscordPresence.ShowWhilePlaying(GameExe, line => { try { BeginInvoke((Action)(() => Log(line))); } catch { } });

            Log("");
            Log("Started. DayZ takes a minute or two to appear - be patient.");
            _status.Text = "Started " + label + " with " + ready.Count + " mod(s)";
        }

        /// <summary>
        /// Joins a Project Zomboid server.
        ///
        /// Far less to do than DayZ: no BattlEye wrapper, no mod list on the
        /// command line, and no downloading first - the game asks the server
        /// for its workshop items while it connects and fetches whatever is
        /// missing itself. What the launcher CAN catch beforehand is the one
        /// thing that wastes the player's time: a server on a different game
        /// version, which the game would only refuse after loading.
        ///
        /// The game opens its own connect window, with the server password
        /// already filled in; the account name and password for that server
        /// are typed there, and the game remembers them.
        /// </summary>
        private void LaunchZomboid(Row srv)
        {
            // It only joins a server it was started for, so a running copy has
            // to go first.
            if (IsRunning(Zomboid.GameExe) && !OfferToCloseGame(this, "Project Zomboid", Zomboid.GameExe))
                return;

            Log(Elevation.Describe());

            string steam = FindSteam();
            if (steam == null) throw new Exception("Could not find Steam.");

            string gameDir = Zomboid.FindGameDir(steam);
            if (gameDir == null)
                throw new Exception("Project Zomboid is not installed in any Steam library."
                    + Environment.NewLine + Environment.NewLine + "Looked for "
                    + Zomboid.InstallFolder + "\\" + Zomboid.GameExe + " under:" + Environment.NewLine + "  "
                    + string.Join(Environment.NewLine + "  ",
                        SteamLibraries.All(steam).Select(r => Path.Combine(r, "steamapps", "common")).ToArray()));
            Log("Game  : " + gameDir);

            Log("");
            Log("Asking " + srv.Endpoint + " what it is running...");
            List<int> tried;
            var live = FindQueryPort(srv, out tried);
            if (!live.Online)
                throw new Exception("The server at " + srv.Endpoint + " did not answer on "
                                    + (tried.Count == 1 ? "port " : "any of the ports ")
                                    + string.Join(", ", tried) + ".\r\n\r\n" + live.Error);
            Log("Server: " + live.Name);

            // A DIFFERENT VERSION WILL NOT LET YOU IN, and the game only says so
            // after it has loaded - so it is asked here, while it costs nothing.
            string theirs = Zomboid.VersionOf(live.Keywords);
            if (theirs.Length == 0) theirs = Zomboid.VersionOf(srv.Tags);
            string mine = Zomboid.LocalVersion;
            Log("Version: server " + (theirs.Length > 0 ? theirs : "(not stated)")
                + ", yours " + (mine.Length > 0 ? mine : "(unknown - run the game once)"));

            if (theirs.Length > 0 && mine.Length > 0 && !Zomboid.SameVersion(theirs, mine))
            {
                int cmp = Zomboid.CompareVersionsDescending(theirs, mine);     // > 0: the server's is older
                if (!BuildMismatchDialog.JoinAnyway(this, "Project Zomboid", StreamerMode.Name(srv.Name, srv.Endpoint),
                        theirs, mine, cmp == 0 ? (bool?)null : cmp > 0,
                        "In Steam, Project Zomboid - Properties - Betas picks which version is installed."))
                {
                    Log("Not launching - the versions differ.");
                    return;
                }
            }

            // The mods are the game's job - see the summary above - so they are
            // only reported.
            ServerRules rules = null;
            try { rules = A2S.GetRulesAt(srv.Host, srv.EffectiveQueryPort, 2500); }
            catch { }
            if (rules != null)
                Log("Server lists " + rules.Mods.Count + " mod(s); the game downloads any you are missing as it connects.");

            // The game would download a malware mod itself, so the join is refused here.
            if (RefuseMalwareServer(srv.Endpoint, rules != null ? rules.Mods : null)) return;

            // WHICH ACCOUNT, AND HOW. The command line carries only the server
            // password; the account and Steam Relay are filled into the game's
            // connect window by the launcher's helper mod, from a request left
            // just before the game starts. See ZomboidJoinHelper.
            string problem;
            var accounts = ZomboidAccounts.For(srv.Host, srv.Port, out problem);
            var choice = ZomboidJoinDialog.Ask(Host, srv.Name, live.Password || srv.Password, accounts, problem,
                                               ServerStore.LoadZomboidAccountChoice(srv.Endpoint));
            if (choice == null)
            {
                Log("Join cancelled.");
                return;
            }

            string password = choice.ServerPassword;
            if (password != null) Log("Server password supplied.");

            if (!string.IsNullOrEmpty(choice.Username))
            {
                if (ZomboidJoinHelper.Prepare(srv.Host, srv.Port, choice.Username, choice.SteamRelay, Log))
                    ServerStore.SaveZomboidAccountChoice(srv.Endpoint, choice.Username);
            }
            else Log("No account chosen - the game will ask for one.");

            string exe = Path.Combine(gameDir, Zomboid.GameExe);
            if (!CanRead(exe))
                throw new Exception("Windows will not let your account run:" + Environment.NewLine
                    + Environment.NewLine + exe + Environment.NewLine + Environment.NewLine
                    + (Elevation.Mismatch() ?? "The file is there, but reading it is refused - anti-virus, "
                       + "or files installed by a Steam running as administrator."));

            string args = Zomboid.ConnectArgs(srv.Host, srv.Port, password);
            Log("");
            Log("Launching " + Zomboid.GameExe + " " + Zomboid.ConnectArgs(srv.Host, srv.Port,
                password == null ? null : "********"));

            // Started under its own app id explicitly: the launcher's session
            // already claims 108600, and the child inherits the environment -
            // set it rather than trust what was inherited. See Launch.
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = gameDir,
                UseShellExecute = false
            };
            psi.EnvironmentVariables["SteamAppId"] = Zomboid.AppId.ToString();
            psi.EnvironmentVariables["SteamGameId"] = Zomboid.AppId.ToString();
            psi.EnvironmentVariables.Remove("SteamNoOverlayUIDrawing");   // the launcher's, not the game's

            Process started;
            try { started = Process.Start(psi); }
            catch (Exception ex)
            {
                Log("ERROR: Windows would not start " + exe + " - " + ex.Message);
                throw new Exception("Windows would not start the game:" + Environment.NewLine
                    + Environment.NewLine + exe + Environment.NewLine + Environment.NewLine
                    + (Elevation.Mismatch() ?? ("Windows said: " + ex.Message)));
            }

            RememberLanJoin(srv, live);

            BeginLaunchCooldown();
            var waiting = new LaunchingForm(srv.Name, Zomboid.GameExe, started, Log, EndLaunchCooldown);
            waiting.Show(Host);

            Log("");
            Log("Started. The game opens its connect window with the server filled in - "
                + "enter your account name for this server there.");
            _status.Text = "Launched " + srv.Endpoint;
        }

        /// <summary>
        /// The game cannot see Steam. Explains why - almost always Steam
        /// running as administrator while the launcher does not - and offers
        /// the two ways out.
        ///
        /// THE RIGHT FIX IS TO CLOSE STEAM AND START IT NORMALLY, because
        /// files an elevated Steam writes belong to the administrator account
        /// and keep causing this. But that is a lot to ask of someone who just
        /// wants to play, so matching Steam is offered too: the launcher
        /// restarts elevated, and the game it starts inherits that.
        ///
        /// Returns false when nothing should be launched now - either the
        /// player is going to restart Steam, or the launcher is on its way to
        /// restarting itself.
        /// </summary>
        private bool OfferElevation()
        {
            string why = Elevation.Mismatch();

            string text =
                "DayZ will not start: it cannot see Steam." + Environment.NewLine + Environment.NewLine
                + (why ?? ("Steam is running, but the game is not being allowed to reach it."
                           + Environment.NewLine + Environment.NewLine
                           + "This is almost always because Steam is running as administrator "
                           + "while the game is not."))
                + Environment.NewLine + Environment.NewLine
                + "YES - restart this launcher as administrator, so it matches Steam. The game "
                + "will start elevated too. Quickest, but everything it downloads keeps "
                + "belonging to the administrator account." + Environment.NewLine + Environment.NewLine
                + "NO - leave it. Close Steam completely, start it normally, then press CONNECT "
                + "again. This is the fix that lasts.";

            var answer = MessageBox.Show(Host, text, "The game cannot see Steam",
                                         MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                                         MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.Yes)
            {
                Log("Not launching: the player is restarting Steam normally.");
                _status.Text = "Close Steam, start it without \"Run as administrator\", then press CONNECT.";
                return false;
            }

            if (RestartElevated()) return false;    // this instance is closing

            MessageBox.Show(Host,
                "The launcher was not given administrator rights, so nothing has changed."
                + Environment.NewLine + Environment.NewLine
                + "Close Steam completely and start it normally instead - that fixes this "
                + "without any elevation at all.",
                "Not restarted", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        /// <summary>
        /// Starts a second copy of the launcher elevated and closes this one.
        /// False when Windows refused or the player dismissed the UAC prompt,
        /// in which case this instance carries on as it was.
        /// </summary>
        private bool RestartElevated()
        {
            try
            {
                var psi = new ProcessStartInfo(Application.ExecutablePath)
                {
                    // Waits for this copy to close rather than handing back to it.
                    Arguments = SingleInstance.RestartedSwitch,
                    UseShellExecute = true,          // required for the runas verb
                    Verb = "runas",
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                // 1223 is "the operation was cancelled by the user" - the UAC
                // prompt was dismissed. Anything else is worth the log line.
                Log("Could not restart as administrator: " + ex.Message);
                return false;
            }

            Log("Restarting as administrator to match Steam.");
            BeginInvoke((Action)(() => ((TopLevelControl as Form) ?? this).Close()));
            return true;
        }

        /// <summary>
        /// Whether this account can actually read a file - opened for real
        /// rather than inferred from the ACL, because a deny can come from
        /// ownership, from anti-virus or from the file being on a drive that
        /// has gone away, and only opening it covers all three.
        /// </summary>
        private static bool CanRead(string path)
        {
            try
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
            catch { return true; }   // anything else is not ours to diagnose
        }

        /// <summary>
        /// A mod name reduced to something usable as a folder name.
        ///
        /// Local mods have no workshop id to name their junction after, so the
        /// mod's own name is used - and mod names carry brackets, slashes and
        /// exclamation marks that a directory cannot.
        /// </summary>
        private static string SafeLinkName(string name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in name ?? "")
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            string trimmed = sb.ToString().Trim('_');
            return trimmed.Length == 0 ? "local" : trimmed;
        }

private static bool IsRunning(string exeName)
        {
            try { return Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName)).Length > 0; }
            catch { return false; }
        }

        /// <summary>
        /// The game is already running - often a copy stuck in the background
        /// after a crash, or one started by something else, with no window to
        /// close. Asks whether to force it closed; true when nothing of it is
        /// running any more and the join can go on. Same idea as the crash
        /// reporter (see DayZCrashReporter), but asked first: this one may be
        /// a game the player is still in.
        /// </summary>
        private bool OfferToCloseGame(IWin32Window owner, string game, params string[] exeNames)
        {
            // BETA ONLY: copies started by a script are left running. The
            // developer's cinematics and test clients run hidden in the
            // background for minutes at a time; a release still treats every
            // copy as in the way, because a player never has one of these.
            var inTheWay = new List<KeyValuePair<string, int>>();     // exe, pid
            foreach (string exe in exeNames)
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                    using (p)
                    {
                        string why = Program.IsBeta ? ScriptStartedClient(p.Id) : null;
                        if (why != null) Log("Beta: leaving " + exe + " (pid " + p.Id + ") running - " + why + ".");
                        else inTheWay.Add(new KeyValuePair<string, int>(exe, p.Id));
                    }
            if (inTheWay.Count == 0) return true;

            var answer = MessageBox.Show(owner,
                game + " is already running.\r\n\r\n"
                + "It may be stuck in the background - after a crash, or started by something else - "
                + "and it has to be closed before " + game + " can start again.\r\n\r\n"
                + "Close it now and carry on? If you are still playing in it, that game ends.",
                "Close " + game + "?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return false;

            Cursor = Cursors.WaitCursor;
            string failed = null;
            bool allGone = true;
            try
            {
                foreach (var kv in inTheWay)
                {
                    Process p;
                    try { p = Process.GetProcessById(kv.Value); }
                    catch (ArgumentException) { continue; }          // already gone
                    using (p)
                    {
                        try
                        {
                            p.Kill();
                            if (!p.WaitForExit(10000)) allGone = false;
                            Log("Closed " + kv.Key + " (pid " + kv.Value + ") so " + game + " can start again.");
                        }
                        catch (Exception ex)
                        {
                            try { if (!p.HasExited) { allGone = false; failed = ex.Message; } }
                            catch { allGone = false; failed = ex.Message; }
                            Log("Could not close " + kv.Key + " (pid " + kv.Value + "): " + ex.Message);
                        }
                    }
                }
            }
            finally { Cursor = Cursors.Default; }

            if (!allGone)
            {
                MessageBox.Show(owner,
                    game + " could not be closed" + (failed != null ? " (" + failed + ")" : "") + ".\r\n\r\n"
                    + "Close it in Task Manager - look for " + string.Join(" and ", exeNames)
                    + " - then try again. If it was started as administrator, Task Manager may need to be too.",
                    "Close " + game + " first", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Why a running game copy is a script's, not a player's - null when it
        /// looks like a real game. A real launch goes through BattlEye
        /// (DayZ_BE.exe starts DayZ_x64.exe); the developer's cinematics and
        /// test clients are started straight from a script, and offline
        /// missions run with -mission=. Only consulted in a beta.
        /// </summary>
        private static string ScriptStartedClient(int pid)
        {
            try
            {
                string cmd = null; int parent = 0;
                using (var q = new System.Management.ManagementObjectSearcher(
                    "SELECT CommandLine, ParentProcessId FROM Win32_Process WHERE ProcessId = " + pid))
                    foreach (System.Management.ManagementObject o in q.Get())
                        using (o)
                        {
                            cmd = o["CommandLine"] as string;
                            parent = Convert.ToInt32(o["ParentProcessId"]);
                        }

                if (cmd != null && cmd.IndexOf("-mission=", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "an offline mission (-mission=)";

                if (parent > 0)
                {
                    string parentName;
                    try { using (var pp = Process.GetProcessById(parent)) parentName = pp.ProcessName; }
                    catch { return null; }                          // its starter is gone: can't tell
                    foreach (string host in new[] { "powershell", "pwsh", "cmd", "bash", "python", "pythonw", "node", "wscript", "cscript" })
                        if (parentName.Equals(host, StringComparison.OrdinalIgnoreCase))
                            return "started by " + parentName + ", not BattlEye";
                }
            }
            catch { }
            return null;
        }

        // ------------------------------------------------- game version --

        /// <summary>
        /// "1.29.163709" -> (1, 29, 163709). Zero for anything missing.
        ///
        /// A server reports major.minor.build. The installed exe puts the
        /// build in different places - stable's DayZ_x64.exe reads
        /// 1.29.0.163709, Experimental's 1.30.164014.27 (measured) - so the
        /// build is taken as the first part after the minor that is large
        /// enough to be a build number.
        /// </summary>
        internal static void ParseDayZVersion(string v, out int major, out int minor, out int build)
        {
            major = minor = build = 0;
            var parts = (v ?? "").Split('.');
            if (parts.Length >= 1) int.TryParse(parts[0], out major);
            if (parts.Length >= 2) int.TryParse(parts[1], out minor);
            for (int i = 2; i < parts.Length; i++)
            {
                int n;
                if (int.TryParse(parts[i], out n) && n >= 1000) { build = n; break; }
            }
        }

        // ------------------------------------------------ installed builds -----

        /// <summary>Game and Build cells of a server running another build than the one installed.</summary>
        private static readonly Color BuildMismatch = Color.FromArgb(240, 215, 60);

        /// <summary>
        /// The installed DayZ_x64.exe version for Stable and Experimental, ""
        /// when that one is not installed. Read by RefreshInstalledBuilds, not
        /// while painting: the list asks for every row's colors on each repaint.
        /// </summary>
        private string _installedStable = "", _installedExp = "";

        /// <summary>
        /// Re-reads the installed builds and puts them in the window title. Run
        /// when the launcher opens and whenever its window is activated, so a
        /// Steam update made while it was open shows when the player comes
        /// back. Repaints the list only when a build actually changed.
        /// </summary>
        private void RefreshInstalledBuilds()
        {
            if (Games.IsZomboid) return;
            string stable = "", exp = "";
            try
            {
                string steam = FindSteam();
                stable = InstalledBuild(FindGameDir(steam, A2S.StableAppId));
                exp = InstalledBuild(FindGameDir(steam, A2S.ExperimentalAppId));
            }
            catch { }

            bool changed = stable != _installedStable || exp != _installedExp;
            _installedStable = stable;
            _installedExp = exp;

            // "A Beautiful Potato Launcher  -  DayZ 1.30.164484", Experimental's
            // build after it only when it is not the same one.
            string title = "A Beautiful Potato Launcher  -  " + Games.Name
                         + (stable.Length > 0 ? " " + stable : "")
                         + (exp.Length > 0 && exp != stable ? "   (Experimental " + exp + ")" : "")
                         + (Elevation.Self ? "   (elevated User: Administrator)" : "");
            if (Text != title) Text = title;
            var top = TopLevelControl as Form;
            if (top != null && !ReferenceEquals(top, this) && top.Text != title) top.Text = title;

            if (changed && _list != null && IsHandleCreated)
            {
                _paintItems.Clear();
                _list.Invalidate();
            }
        }

        /// <summary>"1.30.164484" from the game's exe, or "" when it cannot be read.</summary>
        private static string InstalledBuild(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return "";
            try
            {
                string v = FileVersionInfo.GetVersionInfo(Path.Combine(gameDir, GameExe)).ProductVersion ?? "";
                int maj, min, build;
                ParseDayZVersion(v, out maj, out min, out build);
                if (maj == 0) return "";
                return maj + "." + min + (build > 0 ? "." + build : "");
            }
            catch { return ""; }
        }

        /// <summary>
        /// The server has reported its version and it is not the installed
        /// build of the same game. Nothing known on either side is not a mismatch.
        /// </summary>
        private bool BuildDiffersFromInstalled(Row row)
        {
            if (string.IsNullOrEmpty(row.Version)) return false;
            string mine = row.AppId == A2S.ExperimentalAppId ? _installedExp
                        : row.AppId == A2S.StableAppId ? _installedStable : "";
            return mine.Length > 0 && BuildsDiffer(row.Version, mine);
        }

        /// <summary>
        /// The rule joining goes by (VersionMatchesOrAccepted): major and minor
        /// must match, and the build number too when both sides have one.
        /// </summary>
        internal static bool BuildsDiffer(string serverVersion, string installed)
        {
            int sMaj, sMin, sBuild, mMaj, mMin, mBuild;
            ParseDayZVersion(serverVersion, out sMaj, out sMin, out sBuild);
            ParseDayZVersion(installed, out mMaj, out mMin, out mBuild);
            if (sMaj == 0 || mMaj == 0) return false;
            return sMaj != mMaj || sMin != mMin || (sBuild > 0 && mBuild > 0 && sBuild != mBuild);
        }

        /// <summary>A version as one sortable number; 0 when there is none.</summary>
        private static long BuildKey(string version)
        {
            int maj, min, build;
            ParseDayZVersion(version, out maj, out min, out build);
            if (maj == 0) return 0;
            return ((long)maj * 1000 + min) * 100000000L + build;
        }

        /// <summary>
        /// Warns, before anything is launched, when the installed game is not
        /// the version the server runs. Returns false when the player chose not
        /// to launch. Anything that cannot be read is let through silently -
        /// a missing number is not a mismatch.
        /// </summary>
        private bool VersionMatchesOrAccepted(Row srv, string serverVersion, string gameDir)
        {
            string mine = "";
            try { mine = FileVersionInfo.GetVersionInfo(Path.Combine(gameDir, GameExe)).ProductVersion ?? ""; }
            catch { }

            int sMaj, sMin, sBuild, mMaj, mMin, mBuild;
            ParseDayZVersion(serverVersion, out sMaj, out sMin, out sBuild);
            ParseDayZVersion(mine, out mMaj, out mMin, out mBuild);
            if (sMaj == 0 || mMaj == 0) return true;

            string theirs = sMaj + "." + sMin + (sBuild > 0 ? "." + sBuild : "");
            string ours = mMaj + "." + mMin + (mBuild > 0 ? "." + mBuild : "");

            bool differ = BuildsDiffer(serverVersion, mine);
            if (!differ)
            {
                Log("Version: " + ours + " - matches the server.");
                return true;
            }

            bool serverNewer = sMaj != mMaj ? sMaj > mMaj : sMin != mMin ? sMin > mMin : sBuild > mBuild;
            Log("Version: server " + theirs + ", installed " + ours + " - MISMATCH.");

            string advice = serverNewer
                ? "Your game is older than the server. Let Steam update DayZ, then join again."
                : LocalServers.IsThisMachine(srv.Host)
                    ? "This server is on your PC and runs the older build. Update DayZ Server in Steam, restart it, then join again."
                    : "The server has not updated to your version yet. Wait for it to update, or join another server.";

            bool join = BuildMismatchDialog.JoinAnyway(this, "DayZ", StreamerMode.Name(srv.Name, srv.Endpoint),
                                                       theirs, ours, !serverNewer, advice);
            Log(join ? "Joining anyway." : "Not launching - the versions differ.");
            return join;
        }

        /// <summary>
        /// Finds the port this server answers queries on, and stores it in
        /// srv.QueryPort so the mod query after it asks the same place.
        ///
        /// A query port cannot be derived from the game port, so this asks,
        /// in order: the port Steam reported; for a server on this machine, the
        /// port its process really has open (see LocalServers); game port + 1;
        /// and 27015/27016, where a server with no steamQueryPort set answers. It
        /// used to ask game port + 1 alone - a direct connect to 2402 asked
        /// 2403 only, while the server was answering on 27015.
        /// </summary>
        private ServerInfo FindQueryPort(Row srv, out List<int> tried)
        {
            var ports = new List<int>();
            Action<int> add = p => { if (p > 0 && p < 65535 && !ports.Contains(p)) ports.Add(p); };

            add(LearntQueryPort(srv.Endpoint));      // what answered last time
            add(srv.QueryPort);
            if (LocalServers.IsThisMachine(srv.Host)) add(LocalServers.QueryPortFor(srv.Port));
            add(A2S.QueryPort(srv.Port));
            foreach (int p in LocalServers.DefaultQueryPorts) add(p);

            tried = new List<int>();
            ServerInfo last = new ServerInfo { Error = "no port to ask" };
            foreach (int p in ports)
            {
                tried.Add(p);
                var info = A2S.GetInfoAt(srv.Host, p, tried.Count == 1 ? 3000 : 1500);
                if (info == null) continue;
                last = info;
                if (!info.Online) continue;

                // 27015 is shared by every server on a host that left it unset;
                // only accept an answer that is really for this game port.
                if (info.GamePort > 0 && info.GamePort != srv.Port) continue;

                srv.QueryPort = p;
                LearnQueryPort(srv.Endpoint, p);      // the status check uses it from now on
                return info;
            }
            last.Online = false;
            return last;
        }

private static ServerRules QueryModsChecked(Row row)
        {
            bool tagged = HasTag(row.Tags, "mod");

            var ports = new List<int>();
            if (row.QueryPort > 0 && row.QueryPort < 65535) ports.Add(row.QueryPort);
            int effective = row.EffectiveQueryPort;
            if (!ports.Contains(effective)) ports.Add(effective);
            int fallback = A2S.QueryPort(row.Port);
            if (!ports.Contains(fallback)) ports.Add(fallback);

            ServerRules rules = null;
            foreach (int port in ports)
            {
                var candidate = A2S.GetRulesAt(row.Host, port);
                if (candidate != null && candidate.Mods.Count > 0) return candidate;
                if (rules == null) rules = candidate;

                if (!tagged) continue;

                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Thread.Sleep(220);
                    var retry = A2S.GetRulesAt(row.Host, port, 4000 + attempt * 2000);
                    if (retry != null && retry.Mods.Count > 0) return retry;
                    if (rules == null) rules = retry;
                }
            }

            return rules;
        }

        /// <summary>
        /// Asks for an address and joins it. This had been cut down to a log
        /// line - the button wrote "Direct connect requested." and nothing else
        /// happened, because nothing opened DirectConnectDialog any more.
        /// </summary>
        private void OnDirectConnect(object sender, EventArgs e)
        {
            Log("Direct connect requested.");
            SavePlayerName();

            // Same door as CONNECT - see OnConnect.
            if (InLaunchCooldown)
            {
                Log("Ignoring a second launch - one is already starting. "
                    + "Press CANCEL on the starting window to stop it.");
                return;
            }

            string host;
            int port;
            bool save;
            if (!DirectConnectDialog.Show(Host, out host, out port, out save)) return;

            var row = new Row { Host = host, Port = port, Name = host + ":" + port };
            if (save && !_favourites.Contains(row.Endpoint))
            {
                _favourites.Add(row.Endpoint);
                ServerStore.RememberName(row.Endpoint, row.Name);
                ServerStore.SaveFavourites(_favourites);
                Log("Saved " + row.Endpoint + " to favorites.");
            }

            Log("Direct connect to " + row.Endpoint);
            _connect.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try { Launch(row); }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
                MessageBox.Show(ex.Message, "A Beautiful Potato Launcher",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!InLaunchCooldown) _connect.Enabled = true;
                Cursor = Cursors.Default;
            }
        }

        /// <summary>Opens the mod library window.</summary>
        private void OnModManager(object sender, EventArgs e)
        {
            string steam = FindSteam();
            if (steam == null)
            {
                MessageBox.Show("Could not find Steam, so the mod folder cannot be located.",
                                "Steam not found", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string gameDir = AnyGameDir(steam);

            // MODELESS on purpose. ShowDialog would freeze the server list
            // behind it, and the mod library is exactly the thing a player
            // wants open BESIDE the browser - checking what a server needs
            // while looking at what they have. Show() keeps both alive.
            if (_modManager != null && !_modManager.IsDisposed)
            {
                // Already open - bring it forward rather than opening a second.
                if (_modManager.WindowState == FormWindowState.Minimized)
                    _modManager.WindowState = FormWindowState.Normal;
                _modManager.BringToFront();
                _modManager.Activate();
                return;
            }

            // The DayZ builds START WITH MODS can start - stable first.
            var builds = Games.IsZomboid ? new ulong[0]
                : new[] { A2S.StableAppId, A2S.ExperimentalAppId }
                      .Where(app => FindGameDir(steam, app) != null).ToArray();

            _modManager = new ModManagerForm(steam, gameDir, builds, StartWithMods);
            _modManager.FormClosed += (s2, e2) => _modManager = null;
            _modManager.Show(Host);
        }

        /// <summary>The mod library window, while it is open.</summary>
        private ModManagerForm _modManager;

        private void OnToggleFavourite(object sender, EventArgs e)
        {
            var row = SelectedRow;
            if (row != null) ToggleFavourite(row);
        }

        private void ToggleFavourite(Row row)
        {
            if (row == null) return;
            if (_favourites.Contains(row.Endpoint))
            {
                _favourites.Remove(row.Endpoint);
                row.Favourite = false;
                Log("Removed " + row.Name + " from favorites.");
            }
            else
            {
                _favourites.Add(row.Endpoint);
                row.Favourite = true;
                ServerStore.RememberName(row.Endpoint, row.Name);
                Log("Added " + row.Name + " to favorites.");
            }
            ServerStore.SaveFavourites(_favourites);
            Redraw(row.Endpoint);
        }

        /// <summary>
        /// The right-click menu.
        ///
        /// WHY THE COLOURS ARE SET IN TWO PLACES
        ///   DarkMenu is a ProfessionalColorTable, and a colour table only
        ///   describes BACKGROUNDS - it has no say over text. Setting the
        ///   renderer alone therefore produces a dark menu painted with the
        ///   default near-black text, which is unreadable on it. ForeColor has
        ///   to be set as well, on the strip AND on each item, because an item
        ///   does not inherit it once a custom renderer is in play.
        /// </summary>
        private ContextMenuStrip BuildServerMenu()
        {
            var menu = new ContextMenuStrip
            {
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                ShowImageMargin = false,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenu())
            };

            Action<string, EventHandler> add = (text, handler) =>
            {
                var item = new ToolStripMenuItem(text)
                {
                    ForeColor = Color.Gainsboro,
                    BackColor = Panel2
                };
                item.Click += handler;
                menu.Items.Add(item);
            };

            add("Copy server info", (s, e) => CopyServerInfo(false));
            add("Copy address only", (s, e) => CopyServerInfo(true));
            add("Search / validate query port", (s, e) => SearchQueryPort(SelectedRow));
            menu.Items.Add(new ToolStripSeparator());
            add("Add to / remove from Favorites", (s, e) => ToggleFavourite(SelectedRow));
            add("Refresh this server", (s, e) => RefreshOneRow(SelectedRow));

            // Streamer mode only: what the server is called on screen instead
            // of its real name. See StreamerMode.
            var nickSep = new ToolStripSeparator();
            menu.Items.Add(nickSep);
            add("Nickname this server...", (s, e) => NicknameServer(SelectedRow));
            var nickItem = menu.Items[menu.Items.Count - 1];

            menu.Items.Add(new ToolStripSeparator());
            add("Connect", OnConnect);

            // Nothing sensible to act on with no row selected.
            menu.Opening += (s, e) =>
            {
                if (SelectedRow == null) { e.Cancel = true; return; }
                nickSep.Visible = nickItem.Visible = StreamerMode.On;
            };
            return menu;
        }

        private bool _queryPortSearchBusy;

        private void SearchQueryPort(Row row)
        {
            if (row == null || _queryPortSearchBusy) return;

            // Start from the port the server is assumed to answer on: one that
            // answered before, else the one the lists report, else game port + 1.
            int learnt = LearntQueryPort(row.Endpoint);
            int assumed = learnt > 0 ? learnt : row.EffectiveQueryPort;

            int firstPort, lastPort;
            if (!QueryPortSearchDialog.Show(this, assumed, out firstPort, out lastPort)) return;

            _queryPortSearchBusy = true;
            _status.Text = "Searching query ports for " + row.Endpoint + "...";
            Log("Searching query ports " + firstPort + "-" + lastPort + " for " + row.Endpoint + ".");

            System.Threading.Tasks.Task.Run(() =>
            {
                var answers = new System.Collections.Concurrent.ConcurrentBag<Tuple<int, ServerInfo>>();
                Tuple<int, ServerInfo> match = null;
                string problem = null;
                try
                {
                    System.Threading.Tasks.Parallel.ForEach(
                        Enumerable.Range(firstPort, lastPort - firstPort + 1),
                        new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 },
                        port =>
                        {
                            var info = A2S.GetInfoAt(row.Host, port, 1000);
                            if (info != null && info.Online && info.GamePort == row.Port)
                                answers.Add(Tuple.Create(port, info));
                        });

                    match = answers.OrderBy(x => x.Item1 == row.QueryPort ? 0 : 1)
                                   .ThenBy(x => x.Item1).FirstOrDefault();
                }
                catch (Exception ex) { problem = ex.Message; }

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _queryPortSearchBusy = false;
                        if (_closing) return;
                        if (problem != null)
                        {
                            Log("Query port search failed for " + row.Endpoint + ": " + problem);
                            _status.Text = "Query port search failed for " + row.Endpoint + ".";
                            MessageBox.Show(this, problem, "Query port search failed",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                        if (match == null)
                        {
                            Log("No query port in " + firstPort + "-" + lastPort + " reported game port " + row.Port + ".");
                            _status.Text = "No matching query port found for " + row.Endpoint + ".";
                            MessageBox.Show(this,
                                "No server answering on those ports reported game port " + row.Port + ".\r\n"
                                + "Try a different, narrower port range.",
                                "Query port not found", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }

                        row.QueryPort = match.Item1;
                        LearnQueryPort(row.Endpoint, match.Item1);
                        _live[row.Endpoint] = match.Item2;
                        Apply(row, match.Item2);
                        UpdateIndexFrom(row.Endpoint, match.Item2, match.Item1);
                        Redraw(row.Endpoint);
                        SaveIndex();
                        Log("Query port verified: " + row.Endpoint + " uses " + match.Item1
                            + " (" + match.Item2.Name + ").");
                        _status.Text = "Verified query port " + match.Item1 + " for " + row.Endpoint + ".";
                    }));
                }
                catch (InvalidOperationException) { }
            });
        }

        /// <summary>Puts the selected server on the clipboard.</summary>
        /// <summary>The mods panel's right-click menu. Colours set as for the server menu - see BuildServerMenu.</summary>
        private ContextMenuStrip BuildModMenu()
        {
            var menu = new ContextMenuStrip
            {
                BackColor = Panel2,
                ForeColor = Color.Gainsboro,
                ShowImageMargin = false,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenu())
            };
            var copy = new ToolStripMenuItem("Copy Mod Info") { ForeColor = Color.Gainsboro, BackColor = Panel2 };
            copy.Click += (s, e) => CopyModInfo();
            menu.Items.Add(copy);

            menu.Opening += (s, e) =>
            {
                int n = SelectedMods().Count;
                if (n == 0) { e.Cancel = true; return; }
                copy.Text = n == 1 ? "Copy Mod Info" : "Copy Mod Info (" + n + " mods)";
            };
            return menu;
        }

        private List<KeyValuePair<Mod, string>> SelectedMods()
        {
            var picked = new List<KeyValuePair<Mod, string>>();
            foreach (ListViewItem it in _mods.SelectedItems)
            {
                var m = it.Tag as Mod;
                if (m != null) picked.Add(new KeyValuePair<Mod, string>(m, it.SubItems[MColStatus].Text));
            }
            return picked;
        }

        /// <summary>
        /// The selected mods, ready to paste into Discord or a bug report:
        /// name, workshop id and link (or "local"), and the status shown.
        /// </summary>
        private void CopyModInfo()
        {
            var picked = SelectedMods();
            if (picked.Count == 0) return;

            var sb = new StringBuilder();
            foreach (var p in picked)
            {
                var m = p.Key;
                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine(m.IsLocal ? "@" + m.BareName : m.Name);
                if (m.IsLocal)
                    sb.AppendLine("Local mod (the server loads it from its own disk - not on the Workshop)");
                else
                {
                    sb.AppendLine("Workshop ID: " + m.WorkshopId);
                    sb.AppendLine("https://steamcommunity.com/sharedfiles/filedetails/?id=" + m.WorkshopId);
                }
                if (!string.IsNullOrWhiteSpace(p.Value)) sb.AppendLine("Status: " + p.Value);
            }

            try
            {
                Clipboard.SetText(sb.ToString().TrimEnd());
                _status.Text = picked.Count == 1
                    ? "Copied mod info for " + (picked[0].Key.IsLocal ? "@" + picked[0].Key.BareName : picked[0].Key.Name) + "."
                    : "Copied mod info for " + picked.Count + " mods.";
            }
            catch (Exception ex)
            {
                _status.Text = "Could not copy: " + ex.Message;
            }
        }

        private void CopyServerInfo(bool addressOnly)
        {
            var row = SelectedRow;
            if (row == null) return;

            string text;
            if (addressOnly) text = row.Endpoint;
            else
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine(row.Name);
                sb.AppendLine("IP: " + row.Host);
                sb.AppendLine("Port: " + row.Port);
                text = sb.ToString().TrimEnd();
            }

            try
            {
                // An empty string throws, and the clipboard can be locked by
                // another application - neither deserves an error dialog.
                if (text.Length > 0) Clipboard.SetText(text);
                _status.Text = addressOnly
                    ? "Copied " + row.Endpoint + " to the clipboard."
                    : "Copied server info for " + StreamerMode.Name(row.Name, row.Endpoint) + " to the clipboard.";
            }
            catch (Exception ex)
            {
                _status.Text = "Could not copy: " + ex.Message;
            }
        }

        private void SavePlayerName()
        {
            if (_name != null && !string.IsNullOrWhiteSpace(_name.Text))
                ServerStore.SaveName(_name.Text.Trim());
        }

        /// <summary>
        /// Where Steam is installed, ALWAYS in normal Windows form.
        ///
        /// The registry hands this back with forward slashes - "c:/program
        /// files (x86)/steam" - and everything built from it inherits them, so
        /// a mod folder ends up as
        ///
        ///     c:/program files (x86)/steam\steamapps\workshop\content\...
        ///
        /// .NET does not care: Directory.Exists happily returns true. But
        /// explorer.exe cannot parse a path like that, and when it fails it
        /// silently opens Documents instead - which is exactly what "Open
        /// folder" was doing. Normalising here fixes it for every caller
        /// rather than at each place a path is used.
        /// </summary>
        private static string FindSteam()
        {
            // Resolving this walks libraryfolders.vdf and touches the disk, and
            // it is asked for on every selection, every refresh and every
            // launch. Libraries do not move while the launcher is open, so the
            // answer is kept for half a minute.
            if (_steamAnswer != null && (DateTime.UtcNow - _steamAskedAt).TotalSeconds < 30)
                return _steamAnswer;

            string found = FindSteamRaw();
            if (string.IsNullOrEmpty(found)) return found;
            try { found = System.IO.Path.GetFullPath(found); }
            catch { }

            // THE LIBRARY WITH THE GAME IN IT, which is not necessarily where
            // Steam itself lives. A player with DayZ on a second drive has an
            // empty steamapps\common under the main install, and the launcher
            // used to report the game as not installed. Workshop content sits
            // in the same library as the game, so this fixes the mod folders
            // too.
            found = SteamLibraries.WithDayZ(found, Games.IsZomboid
                ? new[] { Zomboid.InstallFolder }
                : StableFolders.Concat(ExpFolders));

            _steamAnswer = found;
            _steamAskedAt = DateTime.UtcNow;
            return found;
        }

        private static string _steamAnswer;
        private static DateTime _steamAskedAt;

        private static string FindSteamRaw()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    var path = key == null ? null : key.GetValue("SteamPath") as string;
                    if (!string.IsNullOrWhiteSpace(path)) return path;
                }
            }
            catch { }

            // HKCU is written when Steam runs as the logged-in user. It is
            // missing if Steam has been installed but never started, and it is
            // the WRONG hive when the launcher is started as a different
            // administrator account - one more way "run as administrator"
            // makes things worse rather than better. The machine-wide key is
            // the fallback; reading it needs no elevation either.
            foreach (string where in new[] { @"Software\Valve\Steam", @"Software\Wow6432Node\Valve\Steam" })
            {
                try
                {
                    using (var key = Registry.LocalMachine.OpenSubKey(where))
                    {
                        var path = key == null ? null : key.GetValue("InstallPath") as string;
                        if (!string.IsNullOrWhiteSpace(path)) return path;
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// An installed copy of the current game - whichever build, for DayZ -
        /// for things that only need its steam_api64.dll.
        /// </summary>
        /// <summary>
        /// Gives installed workshop mods the "@Name" link in DayZ's !Workshop
        /// folder (Stable and Experimental, where installed) that DayZ's own
        /// launcher makes - see WorkshopLinks.Ensure. In the background; a mod
        /// that already has one is left alone. DayZ only.
        /// </summary>
        internal static void LinkWorkshopMods(string steam, IEnumerable<ulong> ids)
        {
            if (Games.IsZomboid || string.IsNullOrEmpty(steam) || ids == null) return;
            var list = ids.Where(i => i != 0).Distinct().ToList();
            if (list.Count == 0) return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var games = new[] { FindGameDir(steam, A2S.StableAppId), FindGameDir(steam, A2S.ExperimentalAppId) }
                        .Where(d => d != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var made = WorkshopLinks.Ensure(games,
                        list.Select(id => new KeyValuePair<ulong, string>(id, SteamWorkshop.ItemPath(steam, id))));
                    if (made.Count == 0) return;

                    foreach (string link in made) Program.LogLine("Workshop link made: " + link);
                    var main = Active;
                    if (main != null && !main._closing)
                        main.BeginInvoke((Action)(() =>
                        {
                            if (main._closing) return;
                            foreach (string link in made)
                                main.Log("  Linked in !Workshop: " + Path.GetFileName(link));
                        }));
                }
                catch (Exception ex) { Program.LogLine("Workshop links failed: " + ex.Message); }
            });
        }

        private static string AnyGameDir(string steamPath)
        {
            if (steamPath == null) return null;
            if (Games.IsZomboid) return Zomboid.FindGameDir(steamPath);
            return FindGameDir(steamPath, A2S.ExperimentalAppId) ?? FindGameDir(steamPath, A2S.StableAppId);
        }

        private static string FindGameDir(string steamPath, ulong appId)
        {
            if (string.IsNullOrEmpty(steamPath)) return null;
            if (Games.IsZomboid) return Zomboid.FindGameDir(steamPath);
            string[] targets = appId == A2S.ExperimentalAppId ? ExpFolders : StableFolders;

            // Every library, not only the main install - see SteamLibraries.
            // Stable and Experimental can easily sit on different drives.
            foreach (string root in SteamLibraries.All(steamPath))
            {
                string apps = Path.Combine(root, "steamapps", "common");
                foreach (var t in targets)
                {
                    string candidate = Path.Combine(apps, t);
                    if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, GameExe)))
                        return candidate;
                }
            }
            return null;
        }

        private static void OpenLink(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { }
        }

        /// <summary>The log as written, so streamer mode can be switched off and the lines come back.</summary>
        private readonly List<string> _logLines = new List<string>();
        private const int LogLinesKept = 3000;

        private CheckBox _showSecrets;

        private string LogLineShown(string line)
        {
            // "[12:34:56] *****" - the times still show the launcher is busy.
            if (StreamerMode.On && line.Length > 11) return line.Substring(0, 11) + StreamerMode.Mask;
            return _showSecrets != null && _showSecrets.Checked ? line : Secrets.Mask(line);
        }

        /// <summary>Redraws the log box from the lines kept - after streamer mode changes.</summary>
        private void RedrawLog()
        {
            if (_log == null) return;
            var sb = new StringBuilder();
            foreach (string l in _logLines) sb.Append(LogLineShown(l)).Append(Environment.NewLine);
            _log.Text = sb.ToString();
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        private void Log(string msg)
        {
            if (_log == null) return;
            string time = DateTime.Now.ToString("HH:mm:ss");
            string line = "[" + time + "] " + msg;
            _logLines.Add(line);
            if (_logLines.Count > LogLinesKept) _logLines.RemoveRange(0, _logLines.Count - LogLinesKept);
            _log.AppendText(LogLineShown(line) + Environment.NewLine);

            try
            {
                // Never a secret in the file: players attach it to feedback.
                File.AppendAllText(Program.LogFile, "[" + time + "] " + Secrets.Mask(msg) + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>
        /// One of the launcher's own images.
        ///
        /// FROM INSIDE THE EXECUTABLE FIRST. These are embedded resources - the
        /// csproj puts them there with an explicit LogicalName - and nothing
        /// copies an assets folder next to the exe. This used to look only on
        /// disk, find nothing, and quietly return a 1x1 bitmap, which is why
        /// the logos were simply absent rather than broken-looking.
        ///
        /// The disk fallback stays for running out of a source tree, where the
        /// folder does exist beside the build.
        /// </summary>
        internal static Image LoadImage(string file)
        {
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream(file))
                {
                    // Copied out before the stream closes: Image.FromStream
                    // keeps reading from it lazily, and a disposed stream makes
                    // the image throw the first time it is drawn.
                    if (stream != null)
                    {
                        using (var copy = new MemoryStream())
                        {
                            stream.CopyTo(copy);
                            copy.Position = 0;
                            return Image.FromStream(copy);
                        }
                    }
                }
            }
            catch { }

            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", file);
                if (File.Exists(path)) return Image.FromFile(path);
            }
            catch { }

            return new Bitmap(1, 1);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Shutdown();
            base.OnFormClosing(e);
        }

        private bool _shutDown;

        /// <summary>
        /// Stops everything this launcher has running and saves what it learnt.
        /// Called by LauncherWindow when the window closes and when the game is
        /// switched - a form hosted inside another is never sent FormClosing.
        /// Safe to call more than once.
        /// </summary>
        internal void Shutdown()
        {
            if (_shutDown) return;
            _shutDown = true;
            if (Active == this) Active = null;

            _closing = true;
            SaveSearches();
            SaveFilterUi();
            _updateTimer.Stop();
            _steamPlayersTimer.Stop();
            ModIndex.Changed -= OnModIndexChanged;
            _modsChangedDelay.Stop();
            if (_cooldownTimer != null) _cooldownTimer.Stop();

            // The mod library window is DayZ's, and belongs to this launcher.
            if (_modManager != null && !_modManager.IsDisposed) _modManager.Close();

            _pollTimer.Stop();
            _visTimer.Stop();
            _liveTimer.Stop();
            _typeTimer.Stop();
            _modRecheck.Stop();
            _saveTimer.Stop();
            _idleSort.Stop();
            _dragScroll.Stop();
            _modSweepTimer.Stop();
            _modIndexStart.Stop();
            _choicesTimer.Stop();
            _downloadWatch.Stop();

            // Whatever the index has learnt this session is kept, including
            // from a build that never finished.
            SaveIndex();
            SaveServerMods();

            RememberAllSplits();

            SteamServerList.Stop();
        }
    }
}