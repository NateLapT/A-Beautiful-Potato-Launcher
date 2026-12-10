// ---------------------------------------------------------------------------
//  Secrets kept out of sight: server passwords in what the log shows.
//
//  The join line carries the password - DayZ's "-password=..." and Project
//  Zomboid's +password "..." - and the log panel is on screen (and on
//  stream), and the log file is what players attach to feedback. So both
//  show ***** in its place: the file always, the panel unless "Show secrets"
//  under it is ticked.
// ---------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace ABeautifulPotatoLauncher
{
    internal static class Secrets
    {
        public const string Hidden = "*****";

        private static readonly Regex[] Patterns =
        {
            // DayZ's argument, quoted ("-password=secret", which may hold spaces) ...
            new Regex(@"(""-password=)([^""\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            // ... or bare (-password=secret), which ends at the first space
            new Regex(@"((?<!"")-password=)([^\s""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            // Project Zomboid's: +password "secret"
            new Regex(@"(\+password\s+"")([^""\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            // Anything else written as password=... or password: ...
            new Regex(@"(\bpassword\s*[=:]\s*)([^\s"";,]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        };

        /// <summary>The line with every secret in it replaced by *****.</summary>
        public static string Mask(string line)
        {
            if (string.IsNullOrEmpty(line) || line.IndexOf("password", System.StringComparison.OrdinalIgnoreCase) < 0) return line;
            foreach (var p in Patterns)
                line = p.Replace(line, m => m.Groups[1].Value + (m.Groups[2].Value.Length > 0 ? Hidden : ""));
            return line;
        }
    }
}
