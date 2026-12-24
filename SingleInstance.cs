// ---------------------------------------------------------------------------
//  One launcher per exe.
//
//  Starting the launcher while it is already open (most likely forgotten,
//  minimized) brings the open one to the front instead of opening a second
//  window - there is no reason to run two (2026-12-19).
//
//  Keyed by the exe's full path, so the installed launcher and a copy in
//  another folder do not stop each other. Beta builds are left out entirely:
//  more than one of them may be open while a beta is being tested.
//
//  A copy the launcher starts in its own place - after an update, or again as
//  administrator - waits for the old one to close instead of deferring to it.
// ---------------------------------------------------------------------------

using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ABeautifulPotatoLauncher
{
    internal static class SingleInstance
    {
        /// <summary>Passed to a copy started to replace this one (see MainForm.RestartElevated).</summary>
        public const string RestartedSwitch = "--restarted";

        // Held for the life of the process; Windows lets go of it on exit.
        private static Mutex _mutex;

        /// <summary>
        /// True when another copy of this exe is already open - it has been
        /// brought to the front and this one should exit.
        /// </summary>
        public static bool AnotherIsOpen(string[] args)
        {
            if (Program.IsBeta) return false;

            string exe = ExePath();
            if (exe == null) return false;

            bool replacing = args.Any(a => a.Equals(RestartedSwitch, StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--started-signal", StringComparison.OrdinalIgnoreCase));
            try
            {
                bool created;
                _mutex = new Mutex(true, MutexName(exe), out created);
                if (created) return false;

                // The old copy is on its way out: wait for it to go.
                if (replacing)
                {
                    try { if (_mutex.WaitOne(TimeSpan.FromSeconds(30))) return false; }
                    catch (AbandonedMutexException) { return false; }
                    return false;      // still there - open anyway rather than not at all
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Made by an elevated copy, which this one may not open: it
                // exists all the same. A replacement opens regardless.
                if (replacing) return false;
            }
            catch
            {
                return false;          // never keep the launcher from opening
            }

            BringToFront(exe);
            Program.LogLine("Already open - brought the open launcher to the front.");
            return true;
        }

        private static string ExePath()
        {
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch { return null; }
        }

        private static string MutexName(string exe)
        {
            using (var sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(exe.ToLowerInvariant()));
                return @"Local\ABeautifulPotatoLauncher-" + BitConverter.ToString(h).Replace("-", "");
            }
        }

        /// <summary>Restores and focuses the open launcher's window, if it has one.</summary>
        private static void BringToFront(string exe)
        {
            int me = Process.GetCurrentProcess().Id;
            // The window may still be appearing, if both were started together.
            for (int attempt = 0; attempt < 20; attempt++)
            {
                foreach (var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                {
                    try
                    {
                        if (p.Id == me) continue;
                        if (!string.Equals(ImagePath(p.Id), exe, StringComparison.OrdinalIgnoreCase)) continue;
                        IntPtr w = p.MainWindowHandle;     // the Steam helper has none
                        if (w == IntPtr.Zero) continue;

                        if (IsIconic(w)) ShowWindowAsync(w, SW_RESTORE);
                        SetForegroundWindow(w);
                        return;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                Thread.Sleep(250);
            }
        }

        /// <summary>
        /// A process's exe path. Works on an elevated copy too, where
        /// Process.MainModule is refused.
        /// </summary>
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
        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    }
}
