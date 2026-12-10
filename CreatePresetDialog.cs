// ---------------------------------------------------------------------------
//  CREATE PRESET: a Mod Manager preset made from a list of mods instead of
//  the ticked ones.
//
//  Two steps. First the player pastes the mods - workshop ids are easiest
//  (CFTools can list a server's, separated by ";"), but workshop links and
//  mod names work too. Then every mod found is listed with a tick, under a
//  "Preset Name:" box, for the player to keep or drop before ACCEPT.
//
//  Made for DayZ Editor: a preset of the mods whose objects a server has
//  placed. Not every mod on a server is one of those - scripts, sounds and
//  admin tools place nothing - so each row says how many 3D models the mod
//  carries (read from its PBO headers, see ModAssets), and one button keeps
//  only the mods that have some. Mods not on this PC are named by Steam.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ABeautifulPotatoLauncher
{
    internal static class CreatePresetDialog
    {
        private static readonly Color Ink = Color.FromArgb(24, 24, 27);
        private static readonly Color Panel = Color.FromArgb(28, 28, 30);
        private static readonly Color Panel2 = Color.FromArgb(38, 38, 42);
        private static readonly Color Dim = Color.FromArgb(150, 150, 158);
        private static readonly Color Good = Color.FromArgb(140, 200, 140);
        private static readonly Color Warn = Color.FromArgb(225, 175, 90);
        private static readonly Color Bad = Color.FromArgb(230, 130, 130);

        private const int ColName = 0, ColId = 1, ColHere = 2, ColModels = 3, ColSize = 4, ColTags = 5;

        /// <summary>One mod of the pasted list.</summary>
        internal sealed class Row
        {
            public string Key;              // as LoadedMods keeps it
            public ulong Id;                // 0 for a local mod
            public string Name = "";
            public ModEntry Entry;          // null when not on this PC
            public bool Malware;
            public ModAssets.Count Assets;  // null until counted, or when not on this PC
            public ListViewItem Item;

            // The tick, kept here rather than read back from Item: the list
            // raises ItemChecked while its window is being made and torn down,
            // when asking an item for its tick throws (index -1, once per row).
            public bool Ticked;
        }

        /// <summary>What ACCEPT gave: the preset's name and the mods kept.</summary>
        internal sealed class Result
        {
            public string Name;
            public List<Row> Mods;
        }

        /// <summary>Both steps. Null when cancelled.</summary>
        public static Result Show(IWin32Window owner, List<ModEntry> library, string steamPath, string suggestedName)
        {
            string text = AskList(owner);
            if (text == null) return null;

            List<string> unknownNames;
            var rows = Parse(text, library, out unknownNames);
            if (rows.Count == 0)
            {
                MessageBox.Show(owner,
                    unknownNames.Count > 0
                        ? "None of those matched a mod. Names have to match a mod on this PC - workshop IDs always work."
                        : "No workshop IDs or mod names were found in that.",
                    "Create preset", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            return Approve(owner, rows, unknownNames, steamPath, suggestedName);
        }

        // ------------------------------------------------------- step 1 --

        private static string AskList(IWin32Window owner)
        {
            using (var f = NewForm("Create preset", new Size(560, 330), false))
            {
                f.Controls.Add(new Label
                {
                    Text = "Mods for the preset",
                    Bounds = new Rectangle(14, 12, 520, 20),
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    ForeColor = Color.Gainsboro
                });
                f.Controls.Add(new Label
                {
                    Text = "Paste workshop IDs (easiest - CFTools can list a server's), workshop links or mod names, "
                         + "separated by ; , spaces or new lines. You pick which to keep next.",
                    Bounds = new Rectangle(14, 34, 530, 36),
                    ForeColor = Dim
                });

                var box = new TextBox
                {
                    Bounds = new Rectangle(14, 74, 530, 196),
                    Multiline = true,
                    WordWrap = true,
                    ScrollBars = ScrollBars.Vertical,
                    AcceptsReturn = true,
                    MaxLength = 200000,
                    BackColor = Panel2,
                    ForeColor = Color.Gainsboro,
                    BorderStyle = BorderStyle.FixedSingle,
                    Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
                };
                f.Controls.Add(box);

                int by = f.ClientSize.Height - 44;
                var next = MakeButton("Next", new Rectangle(f.ClientSize.Width - 200, by, 90, 30), Color.FromArgb(55, 85, 55));
                var cancel = MakeButton("Cancel", new Rectangle(f.ClientSize.Width - 104, by, 90, 30), Panel2);
                next.Anchor = cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                next.Click += (s, e) =>
                {
                    if (box.Text.Trim().Length == 0) { box.Focus(); return; }
                    f.DialogResult = DialogResult.OK;
                };
                cancel.DialogResult = DialogResult.Cancel;
                f.Controls.Add(next);
                f.Controls.Add(cancel);
                f.CancelButton = cancel;      // no AcceptButton: Enter is a new line here

                f.Shown += (s, e) => box.Focus();
                UiCursors.ApplyTo(f);
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }

        /// <summary>
        /// The mods in what was pasted, in its order, each once. A number is a
        /// workshop id; "...?id=123" is one too; anything else is looked up by
        /// name among the mods on this PC.
        /// </summary>
        internal static List<Row> Parse(string text, List<ModEntry> library, out List<string> unknownNames)
        {
            var rows = new List<Row>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            unknownNames = new List<string>();

            foreach (string piece in Regex.Split(text ?? "", @"[;,\r\n\t]+"))
            {
                string p = piece.Trim().Trim('"', '\'');
                if (p.Length == 0) continue;

                var link = Regex.Match(p, @"[?&]id=(\d+)");
                if (link.Success) { AddId(link.Groups[1].Value, rows, seen, library); continue; }
                if (Regex.IsMatch(p, @"^[\d\s]+$"))
                {
                    foreach (string id in p.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        AddId(id, rows, seen, library);
                    continue;
                }

                // A name: the mod's own, the name in its mod.cpp, or its folder.
                string want = p.TrimStart('@');
                var m = library.FirstOrDefault(x => Same(x.Name, want) || Same(x.ModCppName, want)
                                                 || Same(System.IO.Path.GetFileName((x.Folder ?? "").TrimEnd('\\')).TrimStart('@'), want));
                if (m == null) { unknownNames.Add(p); continue; }
                string key = LoadedMods.KeyOf(m);
                if (!seen.Add(key)) continue;
                rows.Add(new Row { Key = key, Id = m.WorkshopId, Name = m.Name, Entry = m });
            }
            return rows;
        }

        private static void AddId(string s, List<Row> rows, HashSet<string> seen, List<ModEntry> library)
        {
            ulong id;
            if (!ulong.TryParse(s, out id) || id == 0) return;
            string key = id.ToString();
            if (!seen.Add(key)) return;
            var m = library.FirstOrDefault(x => x.WorkshopId == id);
            rows.Add(new Row { Key = key, Id = id, Name = m != null ? m.Name : "", Entry = m });
        }

        private static bool Same(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(a.Trim(), b, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------- step 2 --

        private static Result Approve(IWin32Window owner, List<Row> rows, List<string> unknownNames,
                                      string steamPath, string suggestedName)
        {
            var main = MainForm.Active;
            foreach (var r in rows)
                r.Malware = main != null && main.Malware.IsFlagged(r.Id, r.Name);

            using (var f = NewForm("Create preset", new Size(900, 620), true))
            {
                f.MinimumSize = new Size(640, 420);

                f.Controls.Add(new Label
                {
                    Text = "Preset Name:",
                    Bounds = new Rectangle(14, 16, 90, 20),
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    ForeColor = Color.Gainsboro
                });
                var nameBox = new TextBox
                {
                    Text = suggestedName ?? "",
                    Bounds = new Rectangle(106, 13, f.ClientSize.Width - 120, 24),
                    MaxLength = 60,
                    BackColor = Panel2,
                    ForeColor = Color.Gainsboro,
                    BorderStyle = BorderStyle.FixedSingle,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };
                f.Controls.Add(nameBox);

                var all = MakeButton("Select all", new Rectangle(14, 48, 90, 26), Panel2);
                var none = MakeButton("Deselect all", new Rectangle(110, 48, 100, 26), Panel2);
                var models = MakeButton("Only mods with 3D models", new Rectangle(216, 48, 180, 26), Panel2);
                f.Controls.AddRange(new Control[] { all, none, models });

                var count = new Label
                {
                    Bounds = new Rectangle(408, 52, f.ClientSize.Width - 422, 20),
                    ForeColor = Good,
                    AutoEllipsis = true,
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
                };
                f.Controls.Add(count);

                var list = new ListView
                {
                    Bounds = new Rectangle(14, 82, f.ClientSize.Width - 28, f.ClientSize.Height - 82 - 78),
                    View = View.Details,
                    CheckBoxes = true,
                    FullRowSelect = true,
                    HideSelection = false,
                    ShowItemToolTips = true,
                    BackColor = Panel,
                    ForeColor = Color.Gainsboro,
                    BorderStyle = BorderStyle.FixedSingle,
                    Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
                };
                list.Columns.Add("Mod", 290);
                list.Columns.Add("Workshop ID", 100);
                list.Columns.Add("On this PC", 80);
                list.Columns.Add("3D models", 80);
                list.Columns.Add("Size", 70);
                list.Columns.Add("Tags", 220);
                ListViewTweaks.Smooth(list);
                f.Controls.Add(list);

                // Below the list: what is still being looked up, and names
                // that matched nothing.
                var note = new Label
                {
                    Bounds = new Rectangle(14, f.ClientSize.Height - 70, f.ClientSize.Width - 28, 20),
                    ForeColor = Dim,
                    AutoEllipsis = true,
                    UseMnemonic = false,
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
                };
                f.Controls.Add(note);

                var tips = new ToolTip { AutoPopDelay = 20000 };
                tips.SetToolTip(models, "Keeps the mods that carry 3D models - the ones whose objects a server can place "
                                      + "(what DayZ Editor needs). Mods not on this PC, or encrypted, stay as they are.");

                bool filling = true;
                list.BeginUpdate();
                foreach (var r in rows)
                {
                    var it = new ListViewItem(new[]
                    {
                        r.Name.Length > 0 ? r.Name : "Workshop item " + r.Id,
                        r.Id != 0 ? r.Id.ToString() : "Local",
                        r.Entry != null ? "Yes" : "No",
                        r.Entry != null ? "..." : "",
                        "", ""
                    })
                    { UseItemStyleForSubItems = false, Checked = !r.Malware, Tag = r };
                    r.Ticked = !r.Malware;
                    it.SubItems[ColHere].ForeColor = r.Entry != null ? Good : Warn;
                    foreach (int c in new[] { ColId, ColModels, ColSize, ColTags }) it.SubItems[c].ForeColor = Dim;
                    if (r.Malware)
                    {
                        it.SubItems[ColName].ForeColor = Bad;
                        it.SubItems[ColHere].Text = "MALWARE";
                        it.SubItems[ColHere].ForeColor = Bad;
                        it.ToolTipText = "Flagged as malware - it can't go in a preset.";
                    }
                    r.Item = it;
                    list.Items.Add(it);
                }
                list.EndUpdate();
                filling = false;

                Action showCount = () =>
                {
                    int ticked = rows.Count(r => r.Ticked);
                    int missing = rows.Count(r => r.Ticked && r.Entry == null);
                    count.Text = ticked + " of " + rows.Count + " ticked"
                               + (missing > 0 ? "  -  " + missing + " not on this PC (you can download them after)" : "");
                };

                // A flagged mod stays unticked.
                // Only a click or Space from the player changes a tick, so only
                // while the list is up and not being filled.
                bool live = false;
                f.Shown += (s, e) => live = true;
                f.FormClosing += (s, e) => live = false;

                list.ItemCheck += (s, e) =>
                {
                    if (filling || !live || e.Index < 0 || e.Index >= list.Items.Count) return;
                    var r = (Row)list.Items[e.Index].Tag;
                    if (r.Malware && e.NewValue == CheckState.Checked) e.NewValue = CheckState.Unchecked;
                };
                list.ItemChecked += (s, e) =>
                {
                    if (filling || !live) return;
                    var r = e.Item == null ? null : e.Item.Tag as Row;
                    if (r == null || e.Item.ListView == null || e.Item.Index < 0) return;
                    r.Ticked = e.Item.Checked && !r.Malware;
                    showCount();
                };

                Action<Func<Row, bool>> tickWhere = want =>
                {
                    filling = true;
                    list.BeginUpdate();
                    foreach (var r in rows)
                    {
                        r.Ticked = !r.Malware && want(r);
                        r.Item.Checked = r.Ticked;
                    }
                    list.EndUpdate();
                    filling = false;
                    showCount();
                };
                all.Click += (s, e) => tickWhere(r => true);
                none.Click += (s, e) => tickWhere(r => false);
                // Ticks the mods with models and unticks those without; a mod
                // that couldn't be looked into keeps its tick.
                models.Click += (s, e) => tickWhere(r =>
                    r.Assets == null ? r.Ticked : r.Assets.Models > 0 || r.Assets.Encrypted > 0);

                string unknown = unknownNames.Count == 0 ? ""
                    : "Not found on this PC (left out): " + string.Join(", ", unknownNames);
                note.Text = unknown;
                tips.SetToolTip(note, unknown);
                showCount();

                int by = f.ClientSize.Height - 44;
                var accept = MakeButton("Accept", new Rectangle(f.ClientSize.Width - 200, by, 90, 30), Color.FromArgb(55, 85, 55));
                var cancel = MakeButton("Cancel", new Rectangle(f.ClientSize.Width - 104, by, 90, 30), Panel2);
                accept.Anchor = cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                cancel.DialogResult = DialogResult.Cancel;
                accept.Click += (s, e) =>
                {
                    if (LoadedMods.CleanName(nameBox.Text).Length == 0)
                    {
                        MessageBox.Show(f, "Give the preset a name first.", "Create preset",
                                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                        nameBox.Focus();
                        return;
                    }
                    if (!rows.Any(r => r.Ticked))
                    {
                        MessageBox.Show(f, "Tick at least one mod.", "Create preset",
                                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    f.DialogResult = DialogResult.OK;
                };
                f.Controls.Add(accept);
                f.Controls.Add(cancel);
                f.AcceptButton = accept;
                f.CancelButton = cancel;

                // Names from Steam for mods not on this PC (and tags and sizes
                // for all), and the models in those that are - off the UI
                // thread, filled in as they come.
                f.Shown += (s, e) =>
                {
                    nameBox.Focus();
                    nameBox.SelectAll();
                    var ids = rows.Where(r => r.Id != 0).Select(r => r.Id).ToList();
                    note.Text = "Looking the mods up on Steam..." + (unknown.Length > 0 ? "   " + unknown : "");
                    Task.Run(() =>
                    {
                        var briefs = WorkshopDetails.Briefs(ids);
                        Post(f, () =>
                        {
                            list.BeginUpdate();
                            foreach (var r in rows)
                            {
                                WorkshopDetails.Brief b;
                                if (r.Id == 0 || !briefs.TryGetValue(r.Id, out b)) continue;
                                if (b.Found)
                                {
                                    if (r.Name.Length == 0) { r.Name = b.Title; r.Item.Text = b.Title; }
                                    if (b.Size >= 0) r.Item.SubItems[ColSize].Text = Mb(b.Size);
                                    r.Item.SubItems[ColTags].Text = b.Tags;
                                }
                                else if (r.Entry == null)
                                {
                                    r.Item.SubItems[ColName].ForeColor = Warn;
                                    r.Item.Text = "Workshop item " + r.Id + " - not on Steam (removed or private)";
                                }
                            }
                            list.EndUpdate();
                            note.Text = unknown;
                        });
                    });
                    Task.Run(() =>
                    {
                        foreach (var r in rows)
                        {
                            if (r.Entry == null) continue;
                            var c = ModAssets.Of(r.Entry.Folder);
                            var row = r;
                            Post(f, () =>
                            {
                                row.Assets = c;
                                var cell = row.Item.SubItems[ColModels];
                                if (c == null) { cell.Text = "?"; return; }
                                cell.Text = c.Models > 0 ? c.Models.ToString()
                                          : c.Encrypted > 0 ? "encrypted" : "none";
                                cell.ForeColor = c.Models > 0 ? Good : c.Encrypted > 0 ? Dim : Warn;
                            });
                        }
                    });
                };

                UiCursors.ApplyTo(f);
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                return new Result
                {
                    Name = LoadedMods.CleanName(nameBox.Text),
                    Mods = rows.Where(r => r.Ticked && !r.Malware).ToList()
                };
            }
        }

        // ------------------------------------------------------ helpers --

        private static void Post(Form f, Action a)
        {
            try { if (!f.IsDisposed) f.BeginInvoke((Action)(() => { if (!f.IsDisposed) a(); })); }
            catch (InvalidOperationException) { }          // closed meanwhile
        }

        private static string Mb(long bytes)
        {
            if (bytes < 1024 * 1024) return Math.Max(1, bytes / 1024) + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / (1024 * 1024)) + " MB";
            return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0") + " GB";
        }

        private static Form NewForm(string title, Size size, bool sizable)
        {
            var f = new Form
            {
                Text = title,
                FormBorderStyle = sizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = sizable,
                ShowInTaskbar = false,
                ClientSize = size,
                BackColor = Ink,
                ForeColor = Color.Gainsboro,
                Font = new Font("Segoe UI", 9f)
            };
            return f;
        }

        private static Button MakeButton(string text, Rectangle bounds, Color back)
        {
            var b = new Button { Text = text, Bounds = bounds, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = Color.White };
            b.FlatAppearance.BorderColor = Color.FromArgb(75, 75, 82);
            return b;
        }
    }
}
