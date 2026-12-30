// ---------------------------------------------------------------------------
//  The player's saved servers, in the order they keep them.
//
//  A plain HashSet was enough while the list was always sorted for the player.
//  It has no order of its own (a server added after another was removed can
//  take the removed one's place), so the order lives in a list beside it.
//
//  The full order is kept, whatever is on screen: a server that is offline is
//  SHOWN at the bottom but keeps its place here, and goes back to it when it
//  answers again.
// ---------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;

namespace ABeautifulPotatoLauncher
{
    internal sealed class FavouriteList : IEnumerable<string>
    {
        private readonly List<string> _order = new List<string>();
        private readonly HashSet<string> _set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where a server removed this session was, so un-starring one by mistake does not lose its place.</summary>
        private readonly Dictionary<string, int> _was = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The player has dragged their servers into an order of their own.
        /// Until then the list shows the busiest first, as it always has.
        /// </summary>
        public bool Arranged;

        public int Count { get { return _order.Count; } }

        public bool Contains(string endpoint) { return endpoint != null && _set.Contains(endpoint); }

        public void Add(string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint) || !_set.Add(endpoint)) return;
            int at;
            if (_was.TryGetValue(endpoint, out at)) _order.Insert(Math.Min(at, _order.Count), endpoint);
            else _order.Add(endpoint);
            _was.Remove(endpoint);
        }

        public void Remove(string endpoint)
        {
            if (endpoint == null || !_set.Remove(endpoint)) return;
            int at = IndexOf(endpoint);
            _order.RemoveAt(at);
            _was[endpoint] = at;
        }

        private int IndexOf(string endpoint)
        {
            return _order.FindIndex(x => string.Equals(x, endpoint, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Each server's place, for sorting many rows by it.</summary>
        public Dictionary<string, int> Places()
        {
            var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _order.Count; i++) places[_order[i]] = i;
            return places;
        }

        /// <summary>
        /// Takes the order on screen as the player's own. Servers that are not
        /// on screen (LAN addresses, hidden ones) keep their places.
        /// </summary>
        public void TakeOrder(IEnumerable<string> shown)
        {
            var next = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string ep in shown)
                if (Contains(ep) && seen.Add(ep)) next.Add(ep);

            int n = 0;
            for (int i = 0; i < _order.Count; i++)
                if (seen.Contains(_order[i])) _order[i] = next[n++];
            Arranged = true;
        }

        /// <summary>Puts a server right before or right after another one. False when nothing moved.</summary>
        public bool MoveBeside(string endpoint, string neighbour, bool after)
        {
            if (!Contains(endpoint) || !Contains(neighbour)
                || string.Equals(endpoint, neighbour, StringComparison.OrdinalIgnoreCase)) return false;

            int from = IndexOf(endpoint);
            string kept = _order[from];
            _order.RemoveAt(from);
            _order.Insert(IndexOf(neighbour) + (after ? 1 : 0), kept);
            Arranged = true;
            return true;
        }

        public IEnumerator<string> GetEnumerator() { return _order.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
    }
}
