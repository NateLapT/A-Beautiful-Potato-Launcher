// ---------------------------------------------------------------------------
//  DayZ's crash reporter, left open.
//
//  After DayZ crashes it leaves CrashReporter.exe running from its own
//  folder, often behind other windows where the player never sees it. A
//  stuck one gets in the way of the next start, so (2026-12-23):
//
//    - Joining a DayZ server force-closes it, in the background.
//    - Closing the launcher brings it to the front and asks whether to
//      force-close it.
//
//  Only a CrashReporter.exe that sits next to DayZ_x64.exe counts, so another
//  game's reporter of the same name is never touched.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ABeautifulPotatoLauncher
{
    internal static class DayZCrashReporter
    {
        /// <summary>DayZ's crash reporters that are running now. Dispose each.</summary>
        public static List<Process> Running()
        {
            var found = new List<Process>();
            foreach (var p in Process.GetProcessesByName("CrashReporter"))
            {
                bool keep = false;
                try
                {
                    string path = ImagePath(p.Id);
                    string dir = path == null ? null : Path.GetDirectoryName(path);
                    keep = dir != null && File.Exists(Path.Combine(dir, "DayZ_x64.exe"));
                }
                catch { }
                if (keep) found.Add(p); else p.Dispose();
            }
            return found;
        }

        /// <summary>
        /// Force-closes every DayZ crash reporter, off the UI thread. For a
        /// join: the player is starting DayZ again, so the old crash is done.
        /// </summary>
        public static void CloseInBackground(Action<string> log)
        {
            Task.Run(() =>
            {
                foreach (var p in Running())
                {
                    using (p)
                    {
                        try
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                            log("Closed DayZ's CrashReporter.exe (pid " + p.Id + ") left open by an earlier crash.");
                        }
                        catch (Exception ex)
                        {
                            log("Could not close DayZ's CrashReporter.exe (pid " + p.Id + "): " + ex.Message);
                        }
                    }
                }
            });
        }

        /// <summary>
        /// For closing the launcher: if a DayZ crash reporter is open, bring
        /// it onto the launcher's desktop and monitor, centered, and ask
        /// whether to force-close it.
        /// </summary>
        public static void OfferToCloseOnExit(Form launcher, Action<string> log)
        {
            var running = Running();
            if (running.Count == 0) return;
            try
            {
                // The monitor the launcher is on - where the player is looking.
                Rectangle area = launcher != null && launcher.IsHandleCreated
                    ? Screen.FromHandle(launcher.Handle).WorkingArea
                    : Screen.PrimaryScreen.WorkingArea;

                Rectangle shown = Rectangle.Empty;
                foreach (var p in running)
                {
                    Rectangle r = BringToFront(p, launcher, area, log);
                    if (!r.IsEmpty) shown = r;
                }

                // The question goes just below the reporter (or low on the
                // monitor if it does not fit), from a topmost owner so it shows
                // above the window that was just brought forward. A message box
                // centers itself on its owner, so the owner is put where the
                // box should be.
                int y = shown.IsEmpty ? area.Top + area.Height * 2 / 3
                                      : Math.Min(shown.Bottom + 110, area.Bottom - 110);
                using (var owner = new Form
                {
                    TopMost = true,
                    ShowInTaskbar = false,
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Location = new Point(area.Left + area.Width / 2, y),
                    Size = new Size(1, 1),
                    Opacity = 0
                })
                {
                    owner.Show();
                    var answer = MessageBox.Show(owner,
                        "CrashReporter.exe from DayZ is loaded due to a detected crash, "
                        + "do you want to force close it?",
                        "A Beautiful Potato Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (answer != DialogResult.Yes) return;
                }

                foreach (var p in running)
                {
                    try
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                        log("Closed DayZ's CrashReporter.exe (pid " + p.Id + ") on exit, as asked.");
                    }
                    catch (Exception ex)
                    {
                        log("Could not close DayZ's CrashReporter.exe (pid " + p.Id + "): " + ex.Message);
                    }
                }
            }
            finally
            {
                foreach (var p in running) p.Dispose();
            }
        }

        /// <summary>
        /// Puts the reporter's window on the launcher's virtual desktop (where
        /// Windows allows it), restores it if minimized, centers it on the
        /// given monitor area and brings it forward. Returns where it went,
        /// or empty when it has no window or could not be brought over.
        /// </summary>
        private static Rectangle BringToFront(Process p, Form launcher, Rectangle area, Action<string> log)
        {
            try
            {
                p.Refresh();
                IntPtr w = p.MainWindowHandle;
                if (w == IntPtr.Zero) return Rectangle.Empty;

                // ANOTHER VIRTUAL DESKTOP. Windows' public API moves only a
                // program's own windows between desktops; for another
                // program's it usually refuses. Try it, and if it is still
                // elsewhere, leave it there: activating it would switch the
                // player away to that desktop.
                if (!OnCurrentDesktop(w))
                {
                    MoveToDesktopOf(w, launcher);
                    if (!OnCurrentDesktop(w))
                    {
                        log("DayZ's CrashReporter.exe is on another virtual desktop; Windows would not move it here.");
                        return Rectangle.Empty;
                    }
                }

                if (IsIconic(w)) ShowWindow(w, SW_RESTORE);

                RECT rc;
                if (GetWindowRect(w, out rc))
                {
                    int width = rc.right - rc.left, height = rc.bottom - rc.top;
                    int x = area.Left + Math.Max(0, (area.Width - width) / 2);
                    int y = area.Top + Math.Max(0, (area.Height - height) / 3);
                    SetWindowPos(w, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                    if (GetForegroundWindow() != w) SetForegroundWindow(w);
                    return new Rectangle(x, y, width, height);
                }

                if (GetForegroundWindow() != w) SetForegroundWindow(w);
            }
            catch { }
            return Rectangle.Empty;
        }

        // ------------------------------------------------ virtual desktops --

        [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManager
        {
            [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, out bool onCurrentDesktop);
            [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
            [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
        }

        private static IVirtualDesktopManager Desktops()
        {
            try
            {
                var type = Type.GetTypeFromCLSID(new Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a"));
                return type == null ? null : (IVirtualDesktopManager)Activator.CreateInstance(type);
            }
            catch { return null; }
        }

        /// <summary>True unless Windows says the window is on another virtual desktop.</summary>
        private static bool OnCurrentDesktop(IntPtr w)
        {
            var m = Desktops();
            if (m == null) return true;
            try
            {
                bool on;
                return m.IsWindowOnCurrentVirtualDesktop(w, out on) != 0 || on;
            }
            finally { Marshal.ReleaseComObject(m); }
        }

        private static void MoveToDesktopOf(IntPtr w, Form launcher)
        {
            if (launcher == null || !launcher.IsHandleCreated) return;
            var m = Desktops();
            if (m == null) return;
            try
            {
                Guid id;
                if (m.GetWindowDesktopId(launcher.Handle, out id) == 0 && id != Guid.Empty)
                    m.MoveWindowToDesktop(w, ref id);
            }
            catch { }
            finally { Marshal.ReleaseComObject(m); }
        }
        /// <summary>A process's exe path; works where Process.MainModule is refused.</summary>
        private static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        private const int SW_RESTORE = 9;
        private const int SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, int flags);
        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    }
}
