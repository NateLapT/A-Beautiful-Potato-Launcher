// ---------------------------------------------------------------------------
//  What the server list says about the game right now: players on servers,
//  players waiting in queues, servers by kind - Official against Community,
//  Stable against Experimental - for the bottom bar and the STATS window.
//
//  Added up from the list the launcher already has (the service's download,
//  or the copy kept last time); nothing more is asked for. The QUEUE is each
//  server's "lqs" tag - see BrowserServer.Queue. Queued players are not in a
//  server's player count: DayZ reports only those in the game, and a server
//  with a queue reads exactly full.
// ---------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;

namespace ABeautifulPotatoLauncher
{
    internal sealed class ServerStats
    {
        public DateTime BuiltUtc;

        public int Servers, Official, Community, Stable, Experimental;
        public int WithPlayers, Full, Empty, WithQueue, Passworded, Modded;
        public long Slots;

        public long Players, PlayersOfficial, PlayersCommunity;
        public long Queue, QueueOfficial, QueueCommunity;

        /// <summary>The maps with the most players on them, busiest first.</summary>
        public List<KeyValuePair<string, long>> TopMaps = new List<KeyValuePair<string, long>>();

        /// <summary>The FULL server with the longest queue: its name and how many wait.</summary>
        public string LongestQueueName = "", LongestQueueEndpoint = "";
        public int LongestQueue;
        public bool LongestQueueOfficial;

        public static ServerStats From(IEnumerable<BrowserServer> list, DateTime builtUtc)
        {
            var st = new ServerStats { BuiltUtc = builtUtc };
            var byMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in list)
            {
                if (s == null) continue;
                st.Servers++;
                bool official = !Games.IsZomboid && BrowserFilters.IsOfficial(s);
                if (official) st.Official++; else st.Community++;
                if (s.AppId == A2S.ExperimentalAppId) st.Experimental++; else st.Stable++;

                int p = Math.Max(0, s.Players);
                int q = Games.IsZomboid ? 0 : s.Queue;
                st.Players += p;
                st.Queue += q;
                if (official) { st.PlayersOfficial += p; st.QueueOfficial += q; }
                else { st.PlayersCommunity += p; st.QueueCommunity += q; }

                if (s.MaxPlayers > 0) st.Slots += s.MaxPlayers;
                if (p > 0) st.WithPlayers++; else st.Empty++;
                if (s.MaxPlayers > 0 && p >= s.MaxPlayers) st.Full++;
                if (q > 0) st.WithQueue++;
                if (s.Password) st.Passworded++;
                if (s.HasMods) st.Modded++;

                // Only a FULL server's queue: one that isn't full has most likely
                // just restarted and is letting players in as they log in.
                bool full = s.MaxPlayers > 0 && p >= s.MaxPlayers;
                if (full && q > st.LongestQueue) { st.LongestQueue = q; st.LongestQueueName = s.Name ?? ""; st.LongestQueueEndpoint = s.Endpoint; st.LongestQueueOfficial = official; }

                string map = (s.Map ?? "").Trim();
                if (p > 0 && map.Length > 0)
                {
                    long had;
                    byMap.TryGetValue(map, out had);
                    byMap[map] = had + p;
                }
            }
            st.TopMaps = byMap.OrderByDescending(kv => kv.Value).Take(8).ToList();
            return st;
        }
    }
}
