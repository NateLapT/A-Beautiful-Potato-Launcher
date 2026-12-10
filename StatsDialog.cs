// ---------------------------------------------------------------------------
//  STATS: everything the launcher knows about the game's servers right now,
//  in one window.
//
//    Players    - with the game open (Steam's count), on a server, waiting in
//                 a queue (Official and Community apart), and the rest - in
//                 the menu, loading, or playing offline.
//    Servers    - listed, Official / Community, Stable / Experimental, with
//                 players, full, empty, modded.
//    Filtered   - what the service left out of the list it sends: entries
//                 it judged fake, those caught inventing their player count,
//                 and those blocked. Asked for when the window opens.
//    Busiest maps.
//
//  Everything but the filtered counts comes from the list the launcher
//  already has (see ServerStats) - opening the window asks Steam nothing.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ABeautifulPotatoLauncher
{
    internal static class StatsDialog
    {
        private static readonly Color Ink = Color.FromArgb(24, 24, 27);
        private static readonly Color Dim = Color.FromArgb(150, 150, 158);
        private static readonly Color Head = Color.FromArgb(225, 175, 90);

        private const int LabelW = 230, ValueX = 262;

        /// <param name="stats">The last list added up; null when there is none yet.</param>
        /// <param name="steamPlayers">Steam's count of everyone with the game open; -1 when not known.</param>
        /// <param name="hiddenFakes">Fakes the launcher hid from the tab on screen; -1 for a tab that isn't a server list.</param>
        public static void Show(IWin32Window owner, ServerStats stats, long steamPlayers, string steamParts,
                                DateTime steamAt, int hiddenFakes, string tabName,
                                Action<string, bool> showServer = null)
        {
            // A server link clicked: shown in the list once this window has closed.
            string pickEndpoint = null;
            bool pickOfficial = false;
            using (var f = new Form())
            {
                f.Text = Games.Name + " stats";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.BackColor = Ink;
                f.ForeColor = Color.Gainsboro;
                f.Font = new Font("Segoe UI", 9f);
                f.ClientSize = new Size(620, 200);

                var tips = new ToolTip { AutoPopDelay = 20000 };
                int y = 14;
                int rowIndex = 0;
                var bold = new Font("Segoe UI", 9f, FontStyle.Bold);

                Action<string> section = t =>
                {
                    if (y > 14) y += 8;
                    f.Controls.Add(new Label
                    {
                        Text = t,
                        Bounds = new Rectangle(14, y, 590, 20),
                        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                        ForeColor = Head
                    });
                    y += 24;
                    rowIndex = 0;
                };
                Func<string, string, string, Label> row = (name, value, tip) =>
                {
                    var band = new Panel { Bounds = new Rectangle(14, y, 592, 22), BackColor = RowBands.For(rowIndex++) };
                    var l = new Label
                    {
                        Text = name,
                        Bounds = new Rectangle(6, 2, LabelW, 18),
                        ForeColor = Dim,
                        BackColor = Color.Transparent,
                        UseMnemonic = false
                    };
                    var v = new Label
                    {
                        Text = value,
                        Bounds = new Rectangle(ValueX - 14, 2, 592 - (ValueX - 14) - 6, 18),
                        ForeColor = Color.Gainsboro,
                        Font = bold,
                        BackColor = Color.Transparent,
                        AutoEllipsis = true,
                        UseMnemonic = false
                    };
                    band.Controls.Add(l);
                    band.Controls.Add(v);
                    if (!string.IsNullOrEmpty(tip)) { tips.SetToolTip(l, tip); tips.SetToolTip(v, tip); tips.SetToolTip(band, tip); }
                    f.Controls.Add(band);
                    y += 22;
                    return v;
                };

                // ---------------------------------------------------- players
                section("PLAYERS");
                row("Have " + Games.Name + " open",
                    steamPlayers >= 0 ? N(steamPlayers) + steamParts : "not known yet",
                    "Everyone with the game running, as Steam counts it - in a game, in a queue, in the menu or offline"
                    + (steamPlayers >= 0 ? " (" + steamAt.ToString("HH:mm") + ")." : "."));
                if (stats != null)
                {
                    row("On a server", N(stats.Players) + " on " + N(stats.WithPlayers) + " servers",
                        "Players in a game, as the servers report it. Servers caught claiming players who aren't there are left out.");
                    if (!Games.IsZomboid)
                    {
                        row("Waiting in a queue", N(stats.Queue) + "  (Official " + N(stats.QueueOfficial)
                                                 + "  ·  Community " + N(stats.QueueCommunity) + ")",
                            "Players waiting to get into a full server. Not counted in \"on a server\".");
                        row("  on how many servers", N(stats.WithQueue), null);
                        if (stats.LongestQueue > 0)
                        {
                            var link = row("Longest queue", N(stats.LongestQueue) + "  -  "
                                + StreamerMode.Name(stats.LongestQueueName, stats.LongestQueueEndpoint),
                                showServer != null ? "Click to show this server in the list." : null);
                            if (showServer != null)
                            {
                                link.Font = new Font("Segoe UI", 9f, FontStyle.Bold | FontStyle.Underline);
                                link.ForeColor = Color.FromArgb(120, 175, 240);
                                link.Cursor = Cursors.Hand;
                                link.Width = Math.Min(link.Width, TextRenderer.MeasureText(link.Text, link.Font).Width + 4);
                                link.Click += (s, e) =>
                                {
                                    pickEndpoint = stats.LongestQueueEndpoint;
                                    pickOfficial = stats.LongestQueueOfficial;
                                    f.Close();
                                };
                            }
                        }
                    }
                    if (steamPlayers >= 0)
                    {
                        long rest = steamPlayers - stats.Players - stats.Queue;
                        if (rest >= 0)
                            row("In the menu, loading or offline", "about " + N(rest),
                                "Have the game open, less those on a server or in a queue. Approximate: Steam and the "
                                + "servers are counted at different moments, and unlisted servers aren't in the list.");
                    }
                    row("Players by kind", "Official " + N(stats.PlayersOfficial) + "  ·  Community " + N(stats.PlayersCommunity), null);
                }

                // ---------------------------------------------------- servers
                if (stats != null)
                {
                    section("SERVERS");
                    row("Listed", N(stats.Servers), "Every server in the list, both builds.");
                    if (!Games.IsZomboid)
                    {
                        row("Official  ·  Community", N(stats.Official) + "  ·  " + N(stats.Community), null);
                        row("Stable  ·  Experimental", N(stats.Stable) + "  ·  " + N(stats.Experimental), null);
                    }
                    row("With players  ·  empty", N(stats.WithPlayers) + "  ·  " + N(stats.Empty), null);
                    row("Full", N(stats.Full), null);
                    // No passworded count: Steam's web list (what the service
                    // sends) doesn't say which servers have a password.
                    row("Modded  ·  unmodded", N(stats.Modded) + "  ·  " + N(stats.Servers - stats.Modded), null);
                    if (stats.Slots > 0)
                        row("Slots taken", N(stats.Players) + " of " + N(stats.Slots) + "  ("
                            + (100.0 * stats.Players / stats.Slots).ToString("0.0") + "%)", null);
                }

                // --------------------------------------------------- filtered
                section("FILTERED OUT");
                Label listed = null, fakes = null, fakePop = null, blocked = null;
                if (Relay.Base != null)
                {
                    listed = row("Listed by Steam", "asking...", "Every entry Steam lists, before anything is left out.");
                    fakes = row("Fake servers filtered", "asking...",
                        "Entries left out of the list as fabricated - redirect farms, impossible slot counts, invented players.");
                    fakePop = row("  of them inventing players", "asking...", null);
                    blocked = row("Blocked servers left out", "asking...", null);
                }
                if (hiddenFakes >= 0)
                    row("Fakes hidden on " + tabName, N(hiddenFakes),
                        "Servers the \"hide fakes\" filter took off the tab on screen.");

                // ----------------------------------------------- busiest maps
                if (stats != null && stats.TopMaps.Count > 0)
                {
                    section("BUSIEST MAPS");
                    foreach (var kv in stats.TopMaps)
                        row(kv.Key, N(kv.Value) + " players", null);
                }

                y += 8;
                var foot = new Label
                {
                    Text = stats == null
                        ? "No server list yet - open COMMUNITY or OFFICIAL to get one."
                        : "From the server list of " + stats.BuiltUtc.ToLocalTime().ToString("HH:mm") + ".",
                    Bounds = new Rectangle(14, y + 4, 460, 20),
                    ForeColor = Dim
                };
                f.Controls.Add(foot);
                var close = new Button
                {
                    Text = "Close",
                    Bounds = new Rectangle(516, y, 90, 30),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(60, 60, 64),
                    ForeColor = Color.White,
                    DialogResult = DialogResult.OK
                };
                f.Controls.Add(close);
                f.AcceptButton = close;
                f.CancelButton = close;
                f.ClientSize = new Size(620, y + 44);

                if (listed != null)
                {
                    f.Shown += (s, e) => Task.Run(() =>
                    {
                        var d = Relay.TryStats();
                        try
                        {
                            f.BeginInvoke((Action)(() =>
                            {
                                if (f.IsDisposed) return;
                                Fill(listed, d, "listed");
                                Fill(fakes, d, "fabricated");
                                Fill(fakePop, d, "fakepop");
                                Fill(blocked, d, "leftout");
                            }));
                        }
                        catch (InvalidOperationException) { }      // closed meanwhile
                    });
                }

                UiCursors.ApplyTo(f);
                f.ShowDialog(owner);
            }
            if (pickEndpoint != null && showServer != null) showServer(pickEndpoint, pickOfficial);
        }

        private static void Fill(Label l, Dictionary<string, long> d, string key)
        {
            long v;
            if (d != null && d.TryGetValue(key, out v)) l.Text = N(v);
            else { l.Text = "not available"; l.ForeColor = Dim; }
        }

        private static string N(long v) { return v.ToString("N0"); }
    }
}
