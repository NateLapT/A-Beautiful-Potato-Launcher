// ---------------------------------------------------------------------------
//  Alternating row backgrounds, shared by every list: the server list, the
//  mod panel, the Mod Manager and the settings' folder rows.
//
//  The two shades differ in BRIGHTNESS, not in hue, and by enough to see:
//  brightness is what every kind of color blindness still sees, where a hue
//  difference (green against red especially) can vanish. They used to be
//  (28,28,30) and (34,34,38) - too close to tell apart on many screens
//  (2026-12-03).
// ---------------------------------------------------------------------------

using System.Drawing;
using System.Windows.Forms;

namespace ABeautifulPotatoLauncher
{
    internal static class RowBands
    {
        public static readonly Color A = Color.FromArgb(26, 26, 28);
        public static readonly Color B = Color.FromArgb(40, 40, 45);

        public static Color For(int index) { return (index & 1) == 0 ? A : B; }

        /// <summary>
        /// Gives a row its band. Every cell, because a row drawn with
        /// UseItemStyleForSubItems off takes each cell's own background.
        /// </summary>
        public static void Paint(ListViewItem it, int index)
        {
            Color c = For(index);
            it.BackColor = c;
            foreach (ListViewItem.ListViewSubItem sub in it.SubItems) sub.BackColor = c;
        }
    }
}
