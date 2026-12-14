// ---------------------------------------------------------------------------
//  Filter terms in the search box.
//
//  "krasna map:krasna country:US mod:CF" - the words are the name search, the
//  key:value pieces are filters, the same ones the filters panel sets. The
//  panel and the box are kept in step (MainForm.ApplySearchTermsToPanel and
//  WriteFilterTermsToSearch), so the box always says what is being filtered
//  and a filter can be typed without opening the panel.
//
//  A plain value runs to the next space: map:krasna. A quoted one can hold
//  spaces, and for the map means the WHOLE name, as quotes do in the name
//  search: map:"chernarus" is not chernarusplus. Typographic quotes count.
//
//  A plain word is never read as a map. "Outpost" is a map (2 servers) and
//  part of 19 other servers' names on other maps; Moon, Banov, Siberia, Nasdara
//  and Sakhal clash the same way (measured 2026-12-13). A word that IS a map
//  name gets a one-click offer instead - see MainForm.UpdateMapHint.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ABeautifulPotatoLauncher
{
    internal static class SearchQuery
    {
        /// <summary>The keys the box understands. Anything else with a colon is name text.</summary>
        public static readonly string[] Keys = { "map", "country", "region", "mod", "mode", "ping", "players", "ip" };

        private static readonly char[] QuoteChars = { '"', '“', '”' };

        public sealed class Term
        {
            public string Key;      // lower case, one of Keys
            public string Value;    // without its quotes; "" while still being typed
            public bool Quoted;
        }

        private static bool IsQuote(char c) { return Array.IndexOf(QuoteChars, c) >= 0; }

        /// <summary>
        /// Splits the box into the name search (<paramref name="free"/>, quoted
        /// phrases kept as typed, spaces collapsed) and its filter terms.
        /// </summary>
        public static void Parse(string text, out string free, out List<Term> terms)
        {
            terms = new List<Term>();
            var name = new StringBuilder();
            string s = text ?? "";
            int i = 0;
            while (i < s.Length)
            {
                if (char.IsWhiteSpace(s[i])) { i++; continue; }

                // A quoted name phrase: copied whole, so a colon inside it is
                // still name text.
                if (IsQuote(s[i]))
                {
                    int close = IndexOfQuote(s, i + 1);
                    int end = close < 0 ? s.Length : close + 1;
                    Append(name, s.Substring(i, end - i));
                    i = end;
                    continue;
                }

                int wordEnd = i;
                while (wordEnd < s.Length && !char.IsWhiteSpace(s[wordEnd]) && !IsQuote(s[wordEnd])) wordEnd++;
                string word = s.Substring(i, wordEnd - i);

                int colon = word.IndexOf(':');
                string key = colon > 0 ? word.Substring(0, colon).ToLowerInvariant() : null;
                if (key == null || Array.IndexOf(Keys, key) < 0)
                {
                    // Not a term. A quote straight after it ("abc"def) is left
                    // for the next round, as the start of a phrase.
                    Append(name, word);
                    i = wordEnd;
                    continue;
                }

                var t = new Term { Key = key };
                int valueAt = i + colon + 1;
                if (valueAt < s.Length && IsQuote(s[valueAt]))
                {
                    int close = IndexOfQuote(s, valueAt + 1);
                    t.Value = (close < 0 ? s.Substring(valueAt + 1) : s.Substring(valueAt + 1, close - valueAt - 1)).Trim();
                    t.Quoted = true;
                    i = close < 0 ? s.Length : close + 1;
                }
                else
                {
                    t.Value = s.Substring(valueAt, wordEnd - valueAt);
                    i = wordEnd;
                }
                terms.Add(t);
            }
            free = name.ToString();
        }

        private static int IndexOfQuote(string s, int from)
        {
            for (int k = from; k < s.Length; k++) if (IsQuote(s[k])) return k;
            return -1;
        }

        private static void Append(StringBuilder sb, string piece)
        {
            string p = string.Join(" ", piece.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            if (p.Length == 0) return;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(p);
        }

        /// <summary>The name part, then the terms.</summary>
        public static string Compose(string free, IEnumerable<string> terms)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(free)) parts.Add(free.Trim());
            parts.AddRange(terms.Where(t => !string.IsNullOrEmpty(t)));
            return string.Join(" ", parts);
        }

        /// <summary>key:value, quoted when asked to or when the value holds a space.</summary>
        public static string TermText(string key, string value, bool quoted)
        {
            value = (value ?? "").Trim();
            foreach (char q in QuoteChars) value = value.Replace(q.ToString(), "");
            return quoted || value.IndexOf(' ') >= 0 || value.Length == 0
                ? key + ":\"" + value + "\""
                : key + ":" + value;
        }

        /// <summary>A value with its surrounding quotes taken off, and whether it had them.</summary>
        public static string Unquote(string value, out bool quoted)
        {
            string v = (value ?? "").Trim();
            quoted = v.Length >= 1 && IsQuote(v[0]);
            if (!quoted) return v;
            v = v.Substring(1);
            if (v.Length > 0 && IsQuote(v[v.Length - 1])) v = v.Substring(0, v.Length - 1);
            return v.Trim();
        }

        /// <summary>
        /// players:20-60, players:20+ (and up), players:20- (and up),
        /// players:-60 (up to), players:20 (and up). False when unreadable.
        /// </summary>
        public static bool TryPlayers(string value, int ceiling, out int low, out int high)
        {
            low = 0;
            high = ceiling;
            string v = (value ?? "").Trim();
            if (v.Length == 0) return false;
            if (v.EndsWith("+")) v = v.Substring(0, v.Length - 1);

            int dash = v.IndexOf('-');
            int a, b;
            if (dash < 0) { if (!int.TryParse(v, out a)) return false; low = a; }
            else
            {
                string l = v.Substring(0, dash).Trim(), h = v.Substring(dash + 1).Trim();
                if (l.Length > 0) { if (!int.TryParse(l, out a)) return false; low = a; }
                if (h.Length > 0) { if (!int.TryParse(h, out b)) return false; high = b; }
            }
            low = Math.Max(0, Math.Min(low, ceiling));
            high = Math.Max(0, Math.Min(high, ceiling));
            if (low > high) { int t = low; low = high; high = t; }
            return true;
        }

        /// <summary>The players term's value for a range, or null for the full range.</summary>
        public static string PlayersText(int low, int high, int ceiling)
        {
            if (low <= 0 && high >= ceiling) return null;
            if (high >= ceiling) return low + "+";
            return low + "-" + high;
        }
    }
}
