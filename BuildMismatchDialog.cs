// ---------------------------------------------------------------------------
//  "SERVER CLIENT BUILD MISMATCH" - shown before launching when the server
//  runs a different build of the game than the one installed.
//
//  It replaced a Windows message box that was easy to click through without
//  reading (2026-12-09: clicked twice before noticing the server was still
//  on the old build). The warning is large, red and bold; the two builds are
//  side by side with the older one marked; the safe choice - not joining -
//  is the default for Enter and Esc, and joining anyway takes a click on the
//  smaller button.
// ---------------------------------------------------------------------------

using System;
using System.Drawing;
using System.Media;
using System.Windows.Forms;

namespace ABeautifulPotatoLauncher
{
    internal sealed class BuildMismatchDialog : Form
    {
        private static readonly Color Ink = Color.FromArgb(24, 24, 27);
        private static readonly Color Panel2 = Color.FromArgb(38, 38, 42);
        private static readonly Color Dim = Color.FromArgb(150, 150, 158);
        private static readonly Color Warn = Color.FromArgb(235, 95, 95);
        private static readonly Color Old = Color.FromArgb(230, 160, 80);

        /// <param name="game">"DayZ" or "Project Zomboid".</param>
        /// <param name="serverName">Already streamer-safe.</param>
        /// <param name="serverBuild">The build the server runs.</param>
        /// <param name="yourBuild">The build installed here.</param>
        /// <param name="serverOlder">True when the server is behind; null when it can't be told.</param>
        /// <param name="advice">What to do about it, one or two sentences.</param>
        private BuildMismatchDialog(string game, string serverName, string serverBuild, string yourBuild,
                                    bool? serverOlder, string advice)
        {
            Text = "Server client build mismatch";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 300);
            BackColor = Ink;
            ForeColor = Color.Gainsboro;
            Font = new Font("Segoe UI", 9f);

            // A red band across the top, so it can't pass for any other popup.
            Controls.Add(new Panel { Bounds = new Rectangle(0, 0, 560, 6), BackColor = Warn });

            Controls.Add(new Label
            {
                Text = "⚠  SERVER CLIENT BUILD MISMATCH",
                Bounds = new Rectangle(8, 16, 544, 44),
                ForeColor = Warn,
                Font = new Font("Segoe UI", 18f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
            });
            Controls.Add(new Label
            {
                Text = serverName,
                Bounds = new Rectangle(16, 64, 528, 20),
                ForeColor = Color.White,
                AutoEllipsis = true,
                UseMnemonic = false,           // a "&" in a server name is not a shortcut
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            });

            // The two builds, side by side, the older one marked.
            var box = new Panel { Bounds = new Rectangle(16, 94, 528, 70), BackColor = Panel2 };
            AddBuild(box, 0, "SERVER", serverBuild, serverOlder == true);
            AddBuild(box, 264, "YOUR GAME", yourBuild, serverOlder == false);
            Controls.Add(box);

            Controls.Add(new Label
            {
                Text = game + " will refuse to connect. " + advice,
                Bounds = new Rectangle(16, 174, 528, 54),
                ForeColor = Color.Gainsboro,
                Font = new Font("Segoe UI", 9.5f),
            });

            var dont = MakeButton("Don't join", new Rectangle(16, 244, 200, 40), Color.FromArgb(60, 95, 60), Color.FromArgb(80, 120, 80));
            dont.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            dont.DialogResult = DialogResult.Cancel;
            Controls.Add(dont);

            var anyway = MakeButton("Join anyway", new Rectangle(424, 252, 120, 30), Color.FromArgb(70, 55, 55), Color.FromArgb(100, 70, 70));
            anyway.ForeColor = Color.FromArgb(220, 200, 200);
            anyway.DialogResult = DialogResult.Yes;
            Controls.Add(anyway);

            AcceptButton = dont;
            CancelButton = dont;
            ActiveControl = dont;
            Shown += (s, e) => SystemSounds.Exclamation.Play();
            UiCursors.ApplyTo(this);
        }

        private static void AddBuild(Panel box, int x, string title, string build, bool older)
        {
            box.Controls.Add(new Label
            {
                Text = title + (older ? "  (OLDER)" : ""),
                Bounds = new Rectangle(x, 8, 264, 18),
                ForeColor = older ? Old : Dim,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            });
            box.Controls.Add(new Label
            {
                Text = build,
                Bounds = new Rectangle(x, 28, 264, 34),
                ForeColor = older ? Old : Color.White,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            });
        }

        private static Button MakeButton(string text, Rectangle bounds, Color back, Color border)
        {
            var b = new Button { Text = text, Bounds = bounds, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = Color.White };
            b.FlatAppearance.BorderColor = border;
            return b;
        }

        /// <summary>Shows the warning. True only when the player clicked "Join anyway".</summary>
        internal static bool JoinAnyway(IWin32Window owner, string game, string serverName, string serverBuild,
                                        string yourBuild, bool? serverOlder, string advice)
        {
            using (var dlg = new BuildMismatchDialog(game, serverName, serverBuild, yourBuild, serverOlder, advice))
                return dlg.ShowDialog(owner) == DialogResult.Yes;
        }
    }
}
