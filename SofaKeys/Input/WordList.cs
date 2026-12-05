using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using SofaKeys.Services;

namespace SofaKeys.Input
{
    /// <summary>
    /// The last two words typed with Sofa Keyboard: Before (the word before last) and Last.
    /// <see cref="WordList.NoWord"/> = not known; <see cref="WordList.SentenceStart"/> = start of a sentence.
    /// </summary>
    internal readonly record struct WordContext(int Before, int Last)
    {
        public static readonly WordContext None = new(WordList.NoWord, WordList.NoWord);
    }

    /// <summary>
    /// The offline English word pack (Assets\en.sofadict): 60,000 words with frequencies, and the likely next words
    /// after each word and after the 100,000 most common word pairs. Read-only and bundled with the app.
    /// Nothing is learned from what the user types.
    ///
    /// Format v2, little-endian. 128-byte header: "SOFADICT", u16 version (2), u16 flags, u32 N (words), u32 P (pair records),
    /// u32 Q (word pairs with triples), u32 R (triple records), then 7 u32 section offsets and 7 u32 section lengths.
    /// Sections: words (N UTF-8 display forms, 0-terminated; id = position, id 0 most frequent); freq (N bytes, round(zipf x 30));
    /// next_index (N + 2 u32; id N = start of a sentence); next_pairs (3-byte records: u16 next id, u8 cost, best first);
    /// tri_keys (Q u32 = before id &lt;&lt; 16 | last id, sorted); tri_index (Q + 1 u32); tri_next (3-byte records, best first).
    /// Cost = round(-log10(probability) x 32): lower is more likely.
    /// </summary>
    internal static class WordList
    {
        public const int NoWord = -1;

        private static string[] _words = Array.Empty<string>();
        private static byte[] _freq = Array.Empty<byte>();
        private static uint[] _nextIndex = Array.Empty<uint>();
        private static byte[] _pairs = Array.Empty<byte>();
        private static uint[] _triKeys = Array.Empty<uint>();
        private static uint[] _triIndex = Array.Empty<uint>();
        private static byte[] _triNext = Array.Empty<byte>();

        // ---- Context scoring (spec 1.3.0, pack v2). Tune here. ----
        /// <summary>Added to a pair cost when the word isn't in the two-word (triple) list: round(-log10(0.4) x 32).</summary>
        public const double PairStep = 13;
        /// <summary>Added to a frequency cost when the word isn't in the pair list either.</summary>
        public const double FrequencyStep = 26;

        // ---- Hand-made fixes to the pack's data. Edit here. ----
        /// <summary>Never offered at the start of a sentence (Tatoeba's sample sentences are full of "Tom").</summary>
        private static readonly string[] BlockedStarters = { "Tom" };
        /// <summary>Word pairs pushed to the top: after the first word, the second is the best next word.</summary>
        private static readonly (string Last, string Next)[] BoostedPairs = { ("sofa", "keyboard") };
        /// <summary>Cost for a boosted pair: as likely as anything gets.</summary>
        public const double BoostCost = 0;

        private static HashSet<int> _blockedStarters = new();
        private static Dictionary<int, List<int>> _boosts = new();
        private static Dictionary<string, int> _byLower = new();
        private static Dictionary<string, int> _byKey = new();
        private static string[] _keys = Array.Empty<string>(); // matching key per id
        private static string[] _sortedKeys = Array.Empty<string>();
        private static int[] _sortedIds = Array.Empty<int>();
        private static volatile bool _ready;
        private static Task? _loading;

        /// <summary>Id meaning "start of a sentence" in the next-word lists.</summary>
        public static int SentenceStart => _words.Length;
        public static bool Ready => _ready;

        /// <summary>Load the pack in the background so the first suggestion is instant.</summary>
        public static void Preload() => _loading ??= Task.Run(Load);

        private static void Load()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Assets", "en.sofadict");
                byte[] b = File.ReadAllBytes(path);
                if (b.Length < 128 || Encoding.ASCII.GetString(b, 0, 8) != "SOFADICT" || BitConverter.ToUInt16(b, 8) != 2)
                    throw new InvalidDataException("Not a version 2 word pack.");

                int n = (int)BitConverter.ToUInt32(b, 12);
                int p = (int)BitConverter.ToUInt32(b, 16);
                int q = (int)BitConverter.ToUInt32(b, 20);
                int r = (int)BitConverter.ToUInt32(b, 24);
                int Off(int section) => (int)BitConverter.ToUInt32(b, 28 + section * 4);
                int Len(int section) => (int)BitConverter.ToUInt32(b, 56 + section * 4);
                int oWords = Off(0), oFreq = Off(1), oIndex = Off(2), oPairs = Off(3), oTriKeys = Off(4), oTriIndex = Off(5), oTriNext = Off(6);
                int lWords = Len(0);
                if (n > 65535) throw new InvalidDataException("Too many words for 16-bit ids.");

                // Words: split on the 0 bytes.
                var words = new string[n];
                int start = oWords, id = 0;
                for (int i = oWords; i < oWords + lWords && id < n; i++)
                {
                    if (b[i] != 0) continue;
                    words[id++] = Encoding.UTF8.GetString(b, start, i - start);
                    start = i + 1;
                }
                if (id != n) throw new InvalidDataException("Word count doesn't match.");

                var freq = new byte[n];
                Buffer.BlockCopy(b, oFreq, freq, 0, n);
                var index = new uint[n + 2];
                Buffer.BlockCopy(b, oIndex, index, 0, (n + 2) * 4);
                var pairs = new byte[p * 3];
                Buffer.BlockCopy(b, oPairs, pairs, 0, p * 3);
                var triKeys = new uint[q];
                Buffer.BlockCopy(b, oTriKeys, triKeys, 0, q * 4);
                var triIndex = new uint[q + 1];
                Buffer.BlockCopy(b, oTriIndex, triIndex, 0, (q + 1) * 4);
                var triNext = new byte[r * 3];
                Buffer.BlockCopy(b, oTriNext, triNext, 0, r * 3);

                // Lookups. Ids run most frequent first, so the first id seen for a key is the commonest.
                var byLower = new Dictionary<string, int>(n);
                var byKey = new Dictionary<string, int>(n);
                var keys = new string[n];
                var ids = new int[n];
                for (int i = 0; i < n; i++)
                {
                    string lower = words[i].ToLowerInvariant();
                    string key = Key(lower);
                    byLower.TryAdd(lower, i);
                    byKey.TryAdd(key, i);
                    keys[i] = key;
                    ids[i] = i;
                }
                var keysById = (string[])keys.Clone();
                Array.Sort(keys, ids, StringComparer.Ordinal); // prefix index for binary search

                _words = words; _freq = freq; _nextIndex = index; _pairs = pairs;
                _triKeys = triKeys; _triIndex = triIndex; _triNext = triNext;
                _byLower = byLower; _byKey = byKey; _sortedKeys = keys; _sortedIds = ids; _keys = keysById;
                // Hand-made fixes, by id.
                var blocked = new HashSet<int>();
                foreach (var w in BlockedStarters) if (byLower.TryGetValue(w.ToLowerInvariant(), out int bid)) blocked.Add(bid);
                var boosts = new Dictionary<int, List<int>>();
                foreach (var (last, next) in BoostedPairs)
                    if (byLower.TryGetValue(last, out int lid) && byLower.TryGetValue(next, out int nid))
                    {
                        if (!boosts.TryGetValue(lid, out var list)) boosts[lid] = list = new List<int>();
                        list.Add(nid);
                    }
                _blockedStarters = blocked;
                _boosts = boosts;

                _ready = true;
                Log.Info($"Word pack loaded: {n} words, {p} pairs, {q} word pairs with {r} triples in {sw.ElapsedMilliseconds} ms.");
            }
            catch (Exception ex)
            {
                Log.Error("Word pack", ex);
            }
        }

        /// <summary>Matching key: lower case, apostrophes ignored, so "dont" finds "don't".</summary>
        private static string Key(string lower) => lower.IndexOf('\'') < 0 ? lower : lower.Replace("'", "");

        public static string Display(int id) => id >= 0 && id < _words.Length ? _words[id] : "";

        /// <summary>The pack's id for a typed word ("dont" finds "don't"), or NoWord.</summary>
        public static int Find(string typed)
        {
            if (!_ready || string.IsNullOrEmpty(typed)) return NoWord;
            string lower = typed.ToLowerInvariant();
            if (_byLower.TryGetValue(lower, out int id)) return id;
            return _byKey.TryGetValue(Key(lower), out id) ? id : NoWord;
        }

        /// <summary>Probability from a cost: p = 10^(-cost / 32).</summary>
        public static double P(double cost) => Math.Pow(10, -cost / 32.0);

        /// <summary>Triple records (start, end) for a word pair, or (0, 0) if the pack has none.</summary>
        private static (uint Start, uint End) TripleRange(WordContext ctx)
        {
            if (ctx.Before < 0 || ctx.Last < 0) return (0, 0); // the word before last isn't known: pairs only
            uint key = ((uint)ctx.Before << 16) | (uint)ctx.Last;
            int i = Array.BinarySearch(_triKeys, key);
            return i >= 0 ? (_triIndex[i], _triIndex[i + 1]) : (0, 0);
        }

        private static (uint Start, uint End) PairRange(WordContext ctx) =>
            ctx.Last >= 0 && ctx.Last <= _words.Length ? (_nextIndex[ctx.Last], _nextIndex[ctx.Last + 1]) : (0, 0);

        private static int IdAt(byte[] records, uint r) => records[r * 3] | (records[r * 3 + 1] << 8);

        /// <summary>
        /// Context costs for the words the pack lists after this context: the triple cost for (Before, Last),
        /// else the pair cost for Last + <see cref="PairStep"/>. Words not listed use <see cref="FrequencyCost"/>.
        /// </summary>
        private static Dictionary<int, double> ContextCosts(WordContext ctx)
        {
            var costs = new Dictionary<int, double>();
            if (!_ready) return costs;
            if (_boosts.TryGetValue(ctx.Last, out var boosted)) foreach (int id in boosted) costs.TryAdd(id, BoostCost);
            var (ts, te) = TripleRange(ctx);
            for (uint r = ts; r < te; r++) costs.TryAdd(IdAt(_triNext, r), _triNext[r * 3 + 2]);
            var (ps, pe) = PairRange(ctx);
            for (uint r = ps; r < pe; r++) costs.TryAdd(IdAt(_pairs, r), _pairs[r * 3 + 2] + PairStep);
            if (ctx.Last == SentenceStart) foreach (int id in _blockedStarters) costs.Remove(id); // falls back to its frequency
            return costs;
        }

        private static double CostOf(int id, Dictionary<int, double> costs) => costs.TryGetValue(id, out double c) ? c : FrequencyCost(id);

        /// <summary>
        /// The best next words after this context, best first: the triple list, then the pair list (+ PairStep), no repeats.
        /// Empty when the pack has neither for it (nothing is guessed).
        /// </summary>
        public static List<(int Id, double Cost)> Next(WordContext ctx, int count = 3)
        {
            var result = new List<(int Id, double Cost)>(count);
            if (!_ready) return result;
            bool start = ctx.Last == SentenceStart;
            void Add(int id, double cost)
            {
                if (result.Count >= count || (start && _blockedStarters.Contains(id)) || result.Exists(x => x.Id == id)) return;
                result.Add((id, cost));
            }
            if (_boosts.TryGetValue(ctx.Last, out var boosted)) foreach (int id in boosted) Add(id, BoostCost);
            var (ts, te) = TripleRange(ctx);
            for (uint r = ts; r < te; r++) Add(IdAt(_triNext, r), _triNext[r * 3 + 2]);
            var (ps, pe) = PairRange(ctx);
            for (uint r = ps; r < pe; r++) Add(IdAt(_pairs, r), _pairs[r * 3 + 2] + PairStep);
            return result;
        }

        /// <summary>A hand-boosted pair (like sofa then keyboard): the next word follows the last word's capital ("Sofa Keyboard").</summary>
        public static bool IsBoosted(int last, int next) => _boosts.TryGetValue(last, out var list) && list.Contains(next);

        /// <summary>True when the pack lists next words for this context (a triple or pair list).</summary>
        public static bool HasNextList(WordContext ctx)
        {
            if (!_ready) return false;
            var (ts, te) = TripleRange(ctx);
            var (ps, pe) = PairRange(ctx);
            return te > ts || pe > ps;
        }

        /// <summary>
        /// Words starting with the typed letters, ranked by context cost (triple, else pair + PairStep, else frequency + FrequencyStep).
        /// Includes a word equal to what's typed (the caller decides what to do with it).
        /// SumP is the total probability of every match, for the phrase rule.
        /// </summary>
        public static (List<(int Id, double Cost)> Top, double SumP) Complete(string typed, WordContext ctx, int count = 4)
        {
            var top = new List<(int, double)>(count);
            if (!_ready || string.IsNullOrEmpty(typed)) return (top, 0);
            string key = Key(typed.ToLowerInvariant());
            if (key.Length == 0) return (top, 0);
            var costs = ContextCosts(ctx);

            var all = new List<(double Cost, int Id)>();
            double sumP = 0;
            for (int i = FirstWithPrefix(key); i < _sortedKeys.Length && _sortedKeys[i].StartsWith(key, StringComparison.Ordinal); i++)
            {
                int id = _sortedIds[i];
                double cost = CostOf(id, costs);
                all.Add((cost, id));
                sumP += P(cost);
            }
            all.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : a.Id.CompareTo(b.Id));
            for (int i = 0; i < all.Count && top.Count < count; i++) top.Add((all[i].Id, all[i].Cost));
            return (top, sumP);
        }

        /// <summary>Some pack word starts with these letters (so it may be an unfinished word, not a misspelling).</summary>
        public static bool HasPrefix(string typed)
        {
            if (!_ready || string.IsNullOrEmpty(typed)) return false;
            string key = Key(typed.ToLowerInvariant());
            int i = FirstWithPrefix(key);
            return i < _sortedKeys.Length && _sortedKeys[i].StartsWith(key, StringComparison.Ordinal);
        }

        private static int FirstWithPrefix(string key)
        {
            int lo = 0, hi = _sortedKeys.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (string.CompareOrdinal(_sortedKeys[mid], key) < 0) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        /// <summary>Extra cost for each edit beyond the first, so a 1-edit fix beats a 2-edit one unless it's much rarer.</summary>
        public const double ExtraEditCost = 16;

        /// <summary>
        /// Spelling fixes: pack words within 1 edit (insert, delete, replace, swap of neighbours), or 2 for words of 6+ letters.
        /// Ranked like completions, plus <see cref="ExtraEditCost"/> per edit beyond the first. Best first.
        /// Only words starting with the typed first or second letter are compared (the second covers "hte" to "the").
        /// </summary>
        public static List<(int Id, double Cost)> Fixes(string typed, WordContext ctx, int count = 3)
        {
            var result = new List<(int, double)>(count);
            if (!_ready || string.IsNullOrEmpty(typed)) return result;
            string t = Key(typed.ToLowerInvariant());
            if (t.Length < 2) return result;
            int maxEdits = t.Length >= 6 ? 2 : 1;
            var costs = ContextCosts(ctx);

            var found = new List<(double Cost, int Id)>();
            for (int id = 0; id < _keys.Length; id++)
            {
                string k = _keys[id];
                if (k.Length == 0 || Math.Abs(k.Length - t.Length) > maxEdits) continue;
                if (k[0] != t[0] && k[0] != t[1]) continue;
                int d = Distance(t, k, maxEdits);
                if (d < 1 || d > maxEdits) continue;
                double cost = CostOf(id, costs) + ExtraEditCost * (d - 1);
                found.Add((cost, id));
            }
            found.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : a.Id.CompareTo(b.Id));
            var seen = new HashSet<string>();
            foreach (var f in found)
            {
                if (!seen.Add(_words[f.Id].ToLowerInvariant())) continue;
                result.Add((f.Id, f.Cost));
                if (result.Count == count) break;
            }
            return result;
        }

        /// <summary>Edit distance with neighbour swaps (optimal string alignment). Stops early past maxEdits.</summary>
        private static int Distance(string a, string b, int maxEdits)
        {
            int n = a.Length, m = b.Length;
            var d = new int[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
            {
                int rowMin = int.MaxValue;
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                    d[i, j] = v;
                    if (v < rowMin) rowMin = v;
                }
                if (rowMin > maxEdits) return maxEdits + 1;
            }
            return d[n, m];
        }

        /// <summary>Cost for a word the context doesn't list: -(zipf - 9) x 32 from its frequency, plus <see cref="FrequencyStep"/>.</summary>
        private static double FrequencyCost(int id)
        {
            double zipf = _freq[id] / 30.0;
            return -(zipf - 9) * 32 + FrequencyStep;
        }
    }
}
