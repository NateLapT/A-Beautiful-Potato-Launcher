// ---------------------------------------------------------------------------
//  Mod details, in the spirit of the official launcher's expanded mod row.
//
//  Everything here is read locally - from Steam's install info and from the
//  mod's own mod.cpp / meta.cpp - rather than from a UGC web query. That keeps
//  it instant and working offline, at the cost of a couple of fields that only
//  the website knows. The Workshop page is one click away for those.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ABeautifulPotatoLauncher
{
    internal static class ModInfoDialog
    {
        private static readonly Color Ink    = Color.FromArgb(24, 24, 27);
        private static readonly Color Panel2 = Color.FromArgb(38, 38, 42);
        private static readonly Color Dim    = Color.FromArgb(150, 150, 158);

        private const string CreatorRow = "Creator";

        /// <summary>
        /// The mod's Workshop preview, top right; rows beside it are kept clear
        /// of it. It scales with the window - about a third of its width, never
        /// under PreviewSize or over PreviewMax - and keeps the picture's shape.
        /// </summary>
        private const int PreviewSize = 128;
        private const int PreviewMax = 640;

        /// <param name="subscribe">Subscribes to the mod; false when it couldn't (and it has said why).</param>
        public static void Show(IWin32Window owner, Mod mod, string steamPath, Func<bool> subscribe)
        {
            var facts = Gather(mod, steamPath);

            using (var f = new Form())
            {
                f.Text = "Mod info";
                // Resizable on purpose. Some of these values are long - an
                // installed-at path runs well past 560 pixels - and a fixed
                // dialog gives the player no way to read the end of one.
                f.FormBorderStyle = FormBorderStyle.Sizable;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = true;
                f.ClientSize = new Size(680, 470);
                f.MinimumSize = new Size(520, 360);
                f.BackColor = Ink;
                f.ForeColor = Color.Gainsboro;
                f.Font = new Font("Segoe UI", 9f);

                var title = new Label
                {
                    Text = mod.DisplayName,
                    Bounds = new Rectangle(16, 14, f.ClientSize.Width - 32, 26),
                    Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                    ForeColor = Color.White,
                    UseMnemonic = false,          // "&" in a mod name is not a shortcut
                    AutoEllipsis = true,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };
                f.Controls.Add(title);

                var tips = new ToolTip { AutoPopDelay = 20000 };

                // The Workshop preview, top right, once it has been fetched.
                PictureBox preview = null;
                if (!mod.IsLocal)
                {
                    preview = new PictureBox
                    {
                        Bounds = new Rectangle(f.ClientSize.Width - 16 - PreviewSize, 50, PreviewSize, PreviewSize),
                        SizeMode = PictureBoxSizeMode.Zoom,
                        BackColor = Panel2,
                        Anchor = AnchorStyles.Top | AnchorStyles.Right
                    };
                    f.Controls.Add(preview);
                }
                Label creatorValue = null;
                var values = new List<Label>();
                var byName = new Dictionary<string, Label>();

                int y = 50;
                foreach (var kv in facts)
                {
                    f.Controls.Add(new Label
                    {
                        Text = kv.Key,
                        Bounds = new Rectangle(16, y, 110, 20),
                        TextAlign = ContentAlignment.MiddleRight,
                        ForeColor = Dim,
                        Anchor = AnchorStyles.Top | AnchorStyles.Left
                    });

                    // Its width is set by Layout below: it grows with the window,
                    // so widening the dialog really does reveal more of a long
                    // value, and rows beside the preview stop short of it.
                    var value = new Label
                    {
                        Text = kv.Value,
                        Bounds = new Rectangle(134, y, 100, 20),
                        ForeColor = Color.Gainsboro,
                        UseMnemonic = false,
                        AutoEllipsis = true,
                        Anchor = AnchorStyles.Top | AnchorStyles.Left
                    };
                    // And when it still does not fit, hovering shows all of it.
                    tips.SetToolTip(value, kv.Value);
                    f.Controls.Add(value);
                    values.Add(value);
                    byName[kv.Key] = value;
                    if (kv.Key == CreatorRow) creatorValue = value;
                    y += 23;
                }
                int factsBottom = y;

                // The overview box, when the mod has one; Layout places it.
                TextBox desc = null;
                const int minBox = 120;
                const int bottomGap = 44 + 10;               // button row + margin

                // Preview, rows and overview, worked out again whenever the
                // window changes size (and when the picture arrives, since its
                // shape decides its height).
                Action layout = () =>
                {
                    int cw = f.ClientSize.Width, ch = f.ClientSize.Height;
                    if (cw <= 0 || ch <= 0) return;        // minimized

                    int pw = 0, ph = 0;
                    bool pic = preview != null && preview.Visible;
                    if (pic)
                    {
                        Image img = preview.Image;
                        double aspect = img != null && img.Width > 0 ? (double)img.Height / img.Width : 1.0;

                        // About a third of the width, leaving the values at
                        // least 220 pixels beside it ...
                        pw = Math.Max(PreviewSize, Math.Min(PreviewMax, Math.Min(cw / 3, cw - 150 - 12 - 220)));
                        ph = (int)Math.Round(pw * aspect);
                        // ... and short enough to leave the overview a readable
                        // box (or the buttons their row) underneath.
                        int room = ch - 50 - bottomGap - (desc != null ? minBox + 8 : 8);
                        if (ph > room)
                        {
                            ph = Math.Max(room, Math.Min(PreviewSize, ph));
                            pw = (int)Math.Round(ph / aspect);
                        }
                        preview.Bounds = new Rectangle(cw - 16 - pw, 50, pw, ph);
                    }

                    foreach (var v in values)
                    {
                        bool beside = pic && v.Top < 50 + ph + 4;
                        v.Width = Math.Max(40, cw - 150 - (beside ? pw + 12 : 0));
                    }

                    if (desc != null)
                    {
                        int top = Math.Max(factsBottom, pic ? 50 + ph : 0) + 8;
                        desc.Bounds = new Rectangle(16, top, cw - 32, Math.Max(40, ch - top - bottomGap));
                    }
                };

                // Who published it, and its picture - from Steam, after the
                // window is up, so it opens at once. See WorkshopDetails.
                if (!mod.IsLocal)
                {
                    ulong id = mod.WorkshopId;
                    f.Shown += (s, e) => System.Threading.Tasks.Task.Run(() =>
                    {
                        var d = WorkshopDetails.Get(id);
                        try
                        {
                            f.BeginInvoke((Action)(() =>
                            {
                                if (f.IsDisposed) return;
                                if (creatorValue != null)
                                {
                                    creatorValue.Text = d.CreatorId.Length == 0 ? "(Steam didn't say)"
                                        : (d.CreatorName.Length > 0 ? d.CreatorName + "   " : "") + "(" + d.CreatorId + ")";
                                    tips.SetToolTip(creatorValue, d.CreatorId.Length > 0 ? "Open the creator's Steam profile" : "");
                                    if (d.CreatorId.Length > 0)
                                    {
                                        creatorValue.ForeColor = Color.FromArgb(120, 150, 190);
                                        creatorValue.Cursor = Cursors.Hand;
                                        creatorValue.Click += (s2, e2) => { try { Process.Start(d.ProfileUrl); } catch { } };
                                    }
                                }
                                if (preview != null)
                                {
                                    if (d.Preview != null) preview.Image = d.Preview;
                                    else preview.Visible = false;
                                    layout();
                                }
                            }));
                        }
                        catch (InvalidOperationException) { }      // closed meanwhile
                    });
                }

                string modCpp = ModCpp(mod, steamPath);
                string overview = ReadKey(modCpp, "overview");
                if (overview.Length > 0)
                {
                    // Fills everything between the last row and the buttons, and
                    // grows with the window. It used to be a fixed 376 - y high,
                    // which shrank to a single unreadable line once the list of
                    // facts got longer. The window is made taller first if that
                    // would leave less than a readable box.
                    int top = y + 8;
                    int need = top + minBox + bottomGap;
                    if (f.ClientSize.Height < need)
                        f.ClientSize = new Size(f.ClientSize.Width, need);

                    desc = new TextBox
                    {
                        Text = overview.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                        Bounds = new Rectangle(16, top, f.ClientSize.Width - 32,
                                               f.ClientSize.Height - top - bottomGap),
                        Multiline = true,
                        WordWrap = true,
                        ReadOnly = true,
                        ScrollBars = ScrollBars.Vertical,
                        BackColor = Panel2,
                        ForeColor = Color.Gainsboro,
                        BorderStyle = BorderStyle.FixedSingle,
                        TabStop = false,                     // no select-all on open
                        Anchor = AnchorStyles.Top | AnchorStyles.Left
                    };
                    f.Controls.Add(desc);
                    f.Shown += (s, e) => { desc.SelectionStart = 0; desc.SelectionLength = 0; };
                }

                int by = f.ClientSize.Height - 44;
                // A local mod has no workshop item, so there is no page to open.
                var workshop = MakeBtn("Workshop page", new Rectangle(16, by, 130, 30));
                workshop.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                workshop.Enabled = !mod.IsLocal;
                workshop.Click += (s, e) => SteamWorkshop.OpenWorkshopPage(mod.WorkshopId);
                f.Controls.Add(workshop);

                // The copy that will really be loaded - the player's choice if
                // they made one - not always the workshop copy.
                // Where the mod is now, or null. Asked again and again, since it
                // may be installed or removed while this window is open. A local
                // mod is looked up once: finding it can mean a rescan.
                bool workshopMod = !mod.IsLocal && mod.WorkshopId != 0;
                string localFolder = workshopMod ? null : ModCopies.InUseFolder(mod, steamPath) ?? ModFolder(mod, steamPath);
                Func<string> findFolder = () =>
                {
                    string at = workshopMod ? ModCopies.InUseFolder(mod, steamPath) : localFolder;
                    return WorkshopLinks.IsLive(at) ? at : null;
                };

                var openFolder = MakeBtn("Explorer", new Rectangle(154, by, 120, 30));
                openFolder.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                f.Controls.Add(openFolder);

                // A Workshop mod that isn't here has no folder to open, so the
                // button subscribes instead, shows the download, and turns into
                // Explorer once Steam has put the mod in place - and back into
                // Subscribe if the mod is removed.
                bool canSubscribe = workshopMod && steamPath != null && subscribe != null;
                bool here = findFolder() != null;
                int waitLeft = 0;                    // seconds to go on waiting for Steam to start

                Action showButton = () =>
                {
                    bool busy = canSubscribe && SteamWorkshop.IsBusy(mod.WorkshopId);
                    string text = "Explorer";
                    bool enabled = here;
                    if (!here && canSubscribe)
                    {
                        if (busy || waitLeft > 0)
                        {
                            long done, total;
                            text = busy && SteamWorkshop.TryGetProgress(mod.WorkshopId, out done, out total)
                                ? "Downloading " + Math.Min(100, done * 100 / total) + "%"
                                : "Downloading...";
                        }
                        else { text = "Subscribe"; enabled = true; }
                    }
                    if (openFolder.Text != text) openFolder.Text = text;
                    if (openFolder.Enabled != enabled) openFolder.Enabled = enabled;
                };

                Action check = () =>
                {
                    bool now = findFolder() != null;
                    if (now != here)
                    {
                        here = now;
                        waitLeft = 0;
                        var fresh = Gather(mod, steamPath).ToDictionary(kv => kv.Key, kv => kv.Value);
                        foreach (var row in byName)
                        {
                            if (row.Key == CreatorRow) continue;
                            string text;
                            if (!fresh.TryGetValue(row.Key, out text)) text = "(not installed)";
                            row.Value.Text = text;
                            tips.SetToolTip(row.Value, text);
                        }
                    }
                    showButton();
                };
                showButton();

                var watch = new System.Windows.Forms.Timer { Interval = 1000 };
                watch.Tick += (s, e) => { if (waitLeft > 0) waitLeft--; check(); };
                watch.Start();
                f.FormClosed += (s, e) => watch.Dispose();

                openFolder.Click += (s, e) =>
                {
                    bool was = here;
                    check();
                    if (here != was) return;         // it just changed: the button now says what it does

                    if (!here)
                    {
                        if (canSubscribe && subscribe()) { waitLeft = 30; showButton(); }
                        return;
                    }
                    string folder = findFolder();
                    if (folder == null) return;

                    // The Workshop copy opens through DayZ's own "@Name" junction
                    // when there is one, not the numeric folder it points to. A
                    // copy the player chose opens where it really is.
                    if (workshopMod && steamPath != null
                        && string.Equals(folder, SteamWorkshop.ItemPath(steamPath, mod.WorkshopId), StringComparison.OrdinalIgnoreCase))
                    {
                        string link = WorkshopLinks.LinkFolder(steamPath, mod.WorkshopId);
                        if (WorkshopLinks.IsLive(link)) folder = link;
                    }
                    // GetFullPath, always: explorer cannot read a path with
                    // forward slashes in it and quietly opens Documents instead.
                    try { Process.Start("explorer.exe", Quote(Path.GetFullPath(folder))); }
                    catch { }
                };

                var edit = MakeBtn("Edit", new Rectangle(282, by, 80, 30));
                edit.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                edit.Click += (s, e) =>
                {
                    if (ModChooserDialog.Show(f, mod, steamPath))
                    {
                        // The choice changes what will actually be loaded, so
                        // say so rather than leaving the window looking the same.
                        var ov = ModOverrides.For(mod);
                        MessageBox.Show(f,
                            ov == null
                                ? "This mod will load normally, from the workshop copy."
                                : !ov.Enabled
                                    ? "This mod will NOT be loaded when joining."
                                    : "This mod will load from:\r\n\r\n" + ov.Folder,
                            "Saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                };
                f.Controls.Add(edit);

                string action = ReadKey(modCpp, "action");
                if (action.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    var site = MakeBtn("Mod website", new Rectangle(370, by, 120, 30));
                    site.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                    site.Click += (s, e) => { try { Process.Start(action); } catch { } };
                    f.Controls.Add(site);
                }

                var close = new Button
                {
                    Text = "Close",
                    Bounds = new Rectangle(f.ClientSize.Width - 106, by, 90, 30),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                    DialogResult = DialogResult.OK,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(60, 60, 64),
                    ForeColor = Color.White
                };
                f.Controls.Add(close);
                f.AcceptButton = close;
                f.CancelButton = close;

                layout();
                f.Resize += (s, e) => layout();

                UiCursors.ApplyTo(f);
                f.ShowDialog(owner);
            }
        }

        private static string Quote(string s)
        {
            return "\"" + s + "\"";
        }

        private static Button MakeBtn(string text, Rectangle bounds)
        {
            var b = new Button
            {
                Text = text,
                Bounds = bounds,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(55, 55, 60),
                ForeColor = Color.White
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(75, 75, 82);
            return b;
        }

        // ------------------------------------------------------------ facts --

        private static List<KeyValuePair<string, string>> Gather(Mod mod, string steamPath)
        {
            var list = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) =>
                list.Add(new KeyValuePair<string, string>(k, v));

            if (mod.IsLocal) return GatherLocal(mod, steamPath);

            string modCpp = ModCpp(mod, steamPath);
            string folder = ModFolder(mod, steamPath);
            bool installed = steamPath != null && SteamWorkshop.IsInstalled(steamPath, mod.WorkshopId);

            add("Workshop ID", mod.WorkshopId.ToString());
            // Filled in once Steam answers - see WorkshopDetails and Show.
            add(CreatorRow, "looking it up...");
            add("Source", "Steam Workshop (UGC)");

            string author = ReadKey(modCpp, "author");
            if (author.Length > 0) add("Author", author);

            string version = ReadKey(modCpp, "version");
            if (version.Length > 0) add("Version", version);

            // Two dates, because the interesting thing is the GAP between them:
            // when the copy on this disk was published, out of its own meta.cpp,
            // against what the workshop is serving now.
            // THREE DATES, because two of them are not enough to tell the
            // story and comparing the wrong pair gives the wrong answer.
            //
            //   meta.cpp    what the AUTHOR stamped inside the mod
            //   downloaded  when Steam actually put this copy on disk
            //   workshop    when Steam says the item was last published
            //
            // The honest test is "downloaded" against "workshop". The meta.cpp
            // date is the author's own field and plenty of them never bump it
            // when they republish - measured across 864 mods, seven had a
            // meta.cpp months behind the workshop while the copy on disk had
            // been downloaded AFTER the last publication. Those copies are
            // current; only the label inside is old.
            //
            // Judging by meta.cpp alone marked all seven as needing an update,
            // which is a re-download of something already correct.
            DateTime local = steamPath == null
                ? DateTime.MinValue
                : SteamWorkshop.LocalPublishTime(steamPath, mod.WorkshopId);

            add("Version in meta.cpp", local > DateTime.MinValue
                ? local.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm")
                : installed ? "(no date inside this mod)" : "(not installed)");

            DateTime onDisk = steamPath == null
                ? DateTime.MinValue
                : SteamWorkshop.InstalledAt(steamPath, mod.WorkshopId);

            add("Downloaded", onDisk > DateTime.MinValue
                ? onDisk.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm")
                : "(unknown)");

            // Cache only. Selecting the server fetches this on a background
            // thread; asking again here would run a network round trip on the
            // UI thread and freeze the dialog open.
            DateTime published = SteamWorkshop.WorkshopUpdated(mod.WorkshopId);

            add("Workshop version", published > DateTime.MinValue
                ? published.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm")
                : "(not checked yet - Steam has not answered)");

            // THE SAME FUNCTION THE PANEL AND THE LAUNCH USE.
            //
            // This row used to do its own subtraction, which is how the Info
            // window could say "OUT OF DATE" while the panel showed green and
            // joining repaired nothing. One verdict, one source.
            if (published > DateTime.MinValue && steamPath != null)
            {
                TimeSpan lag = SteamWorkshop.StaleBy(steamPath, mod.WorkshopId);

                string verdict;
                if (!installed)
                    verdict = "(not installed)";
                else if (lag > TimeSpan.Zero)
                    verdict = "OUT OF DATE by " + Age(lag) + " - will update before joining";
                else if (local > DateTime.MinValue
                         && published - local > SteamWorkshop.StaleTolerance)
                    verdict = "up to date - the copy on disk is newer than the workshop "
                            + "release, only the version inside the mod is stale";
                else
                    verdict = "up to date";

                add("Status of this copy", verdict);
            }

            long size = installed ? SteamWorkshop.SizeOnDisk(steamPath, mod.WorkshopId) : 0;
            if (size > 0)
            {
                // Both counts - see ByteSize.
                add("Steam size", ByteSize.Steam(size));
                add("Actual size", ByteSize.Windows(size));
            }

            var state = SteamWorkshop.GetState(mod.WorkshopId);
            TimeSpan behind = steamPath == null
                ? TimeSpan.Zero
                : SteamWorkshop.StaleBy(steamPath, mod.WorkshopId);
            add("Status", DescribeState(state, installed, behind));

            AddContent(add, folder);
            if (folder != null) add("Installed at", WorkshopLinks.IsLive(folder) ? folder : "(not installed)");

            // The copy joining will really load, when the player picked another.
            var ov = ModOverrides.For(mod);
            if (ov != null && !ov.Enabled) add("Loads from", "NOT loaded - your choice");
            else if (ov != null && !string.IsNullOrEmpty(ov.Folder))
                add("Loads from", ov.Folder + (Directory.Exists(ov.Folder) ? "   (your copy)" : "   (MISSING - pick again)"));
            return list;
        }

        /// <summary>
        /// A mod the server loads from its own disk. It has no workshop id -
        /// every Steam lookup above would ask about item 0 and answer "not
        /// installed" for a mod the launch finds and loads perfectly well. So
        /// this asks the same two places the launch does, in the same order:
        /// the folder the player pointed at, then the mod index by name.
        /// </summary>
        private static List<KeyValuePair<string, string>> GatherLocal(Mod mod, string steamPath)
        {
            var list = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) =>
                list.Add(new KeyValuePair<string, string>(k, v));

            string how;
            string folder = LocalFolder(mod, steamPath, out how);
            string modCpp = ModCpp(mod, steamPath);

            add("Workshop ID", "none - local mod");
            add("Source", "Local folder (not from the workshop)");

            string author = ReadKey(modCpp, "author");
            if (author.Length > 0) add("Author", author);

            string version = ReadKey(modCpp, "version");
            if (version.Length > 0) add("Version", version);

            if (folder != null)
            {
                try
                {
                    add("Modified", Directory.GetLastWriteTime(folder)
                        .ToString("dddd d MMMM yyyy, HH:mm"));
                }
                catch { }
            }

            add("Status", folder != null
                ? "Installed (" + how + ")"
                : "NOT FOUND - click the status in the mod list to say where it is");

            AddContent(add, folder);
            add("Installed at", folder ?? "(not found)");
            return list;
        }

        private static void AddContent(Action<string, string> add, string folder)
        {
            if (WorkshopLinks.IsLive(folder))
            {
                int pbos = SafeCount(folder, "*.pbo");
                int signs = SafeCount(folder, "*.bisign");
                add("Content", pbos + (pbos == 1 ? " pbo" : " pbos"));

                // A server running verifySignatures will reject unsigned
                // content, so this is the field that predicts a kick.
                add("Multiplayer", signs > 0
                    ? "Signed (" + signs + (signs == 1 ? " signature)" : " signatures)")
                    : "NOT SIGNED - some servers will reject it");
            }
        }

        /// <summary>
        /// Steam's flag is checked, but it is NOT trusted on its own: on this
        /// machine every one of the nine genuinely outdated mods has the flag
        /// clear. The timestamp comparison is the signal that actually catches
        /// them, so it is tested first and reported with the size of the gap.
        /// </summary>
        private static string DescribeState(ItemState st, bool onDisk, TimeSpan behind)
        {
            if (st.HasFlag(ItemState.Downloading)) return "Downloading";
            if (st.HasFlag(ItemState.DownloadPending)) return "Queued by Steam";
            if (behind > TimeSpan.Zero)
                return "Out of date by " + Age(behind) + " - needs updating";
            if (st.HasFlag(ItemState.NeedsUpdate)) return "Out of date - needs updating";
            if (st.HasFlag(ItemState.Installed)) return "Ready";
            if (onDisk) return "On disk";
            if (st.HasFlag(ItemState.Subscribed)) return "Subscribed, not downloaded yet";
            return "Not installed";
        }

        /// <summary>A time span in the largest unit that still reads naturally.</summary>
        private static string Age(TimeSpan t)
        {
            if (t.TotalDays >= 365) return string.Format("{0:F1} years", t.TotalDays / 365.0);
            if (t.TotalDays >= 1)   return string.Format("{0:F0} days", t.TotalDays);
            if (t.TotalHours >= 1)  return string.Format("{0:F0} hours", t.TotalHours);
            return string.Format("{0:F0} minutes", t.TotalMinutes);
        }

        private static int SafeCount(string dir, string pattern)
        {
            try { return Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories).Count(); }
            catch { return 0; }
        }

        /// <summary>
        /// Where this mod's files really are. A local mod resolves the way the
        /// launch resolves it; a workshop mod is Steam's item folder.
        /// </summary>
        private static string ModFolder(Mod mod, string steamPath)
        {
            if (mod.IsLocal)
            {
                string how;
                return LocalFolder(mod, steamPath, out how);
            }
            return steamPath == null ? null : SteamWorkshop.ItemPath(steamPath, mod.WorkshopId);
        }

        /// <summary>
        /// Same order as the launch's command-line builder: the folder the
        /// player chose, then a search of the mod folders by name.
        /// </summary>
        private static string LocalFolder(Mod mod, string steamPath, out string how)
        {
            how = null;
            var chosen = ModOverrides.For(mod);
            if (chosen != null && !string.IsNullOrEmpty(chosen.Folder) && Directory.Exists(chosen.Folder))
            {
                how = "the folder you chose";
                return chosen.Folder;
            }

            var found = ModIndex.FindLocalByName(mod.BareName, steamPath);
            if (found != null && !string.IsNullOrEmpty(found.Folder))
            {
                how = "found by name";
                return found.Folder;
            }
            return null;
        }

        private static string ModCpp(Mod mod, string steamPath)
        {
            try
            {
                string folder = ModFolder(mod, steamPath);
                if (folder == null) return null;
                string path = Path.Combine(folder, "mod.cpp");
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// Pulls one quoted value out of a mod.cpp. Not every mod ships one -
        /// MotoX does not - so a missing file simply yields an empty string.
        /// </summary>
        private static string ReadKey(string modCpp, string key)
        {
            if (string.IsNullOrEmpty(modCpp)) return "";
            foreach (string raw in modCpp.Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq < 0) continue;

                // Compare the whole left-hand side, or a request for "author"
                // would match "authorID" as well.
                string lhs = line.Substring(0, eq).Trim();
                if (!lhs.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;

                string v = line.Substring(eq + 1).Trim().TrimEnd(';').Trim();
                if (v.StartsWith("\"")) v = v.Trim('"');
                return v;
            }
            return "";
        }
    }
}
