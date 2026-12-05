using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SofaKeys.Layouts;

namespace SofaKeys.Input
{
    /// <summary>
    /// Accented letters and extra symbols offered when a key is held (or after the Accent key).
    /// Sets are data: edit <see cref="Sets"/> and <see cref="SymbolExtras"/> to change what's offered.
    /// </summary>
    internal static class Accents
    {
        /// <summary>One set of accents. Order matters: it's the pop-up order (after the Windows language's set).</summary>
        internal sealed record AccentSet(string Id, string Name, string Letters, string Sample);

        public static readonly IReadOnlyList<AccentSet> Sets = new[]
        {
            new AccentSet("common", "Common", "é è à ç ñ ü ö á í ó ú", "é ñ ü"),
            new AccentSet("fr", "French", "à â æ ç é è ê ë î ï ô œ ù û ü ÿ", "é è ç"),
            new AccentSet("es", "Spanish", "á é í ó ú ü ñ", "á ñ ü"),
            new AccentSet("pt", "Portuguese", "á à â ã ç é ê í ó ô õ ú", "ã ç õ"),
            new AccentSet("it", "Italian", "à è é ì ò ù", "à è ò"),
            new AccentSet("de", "German", "ä ö ü ß", "ä ö ß"),
            new AccentSet("nordic", "Nordic", "å ä æ ö ø", "å æ ø"),
            new AccentSet("pl", "Polish", "ą ć ę ł ń ó ś ź ż", "ą ł ż"),
            new AccentSet("cs", "Czech and Slovak", "á č ď é ě í ň ó ř š ť ú ů ý ž", "č ř ů"),
            new AccentSet("hr", "Croatian, Serbian, Bosnian (Latin)", "č ć đ š ž", "č đ š"),
            new AccentSet("ro", "Romanian", "ă â î ș ț", "ă ș ț"),
            new AccentSet("hu", "Hungarian", "á é í ó ö ő ú ü ű", "ő ű ö"),
            new AccentSet("tr", "Turkish", "ç ğ ı ö ş ü", "ğ ı ş")
        };

        /// <summary>Extra symbols by the key's own character (its unshifted character).</summary>
        private static readonly Dictionary<char, string> SymbolExtras = new()
        {
            ['1'] = "¡",
            ['3'] = "£€",
            ['4'] = "€£¥¢",
            ['0'] = "°",
            ['-'] = "–—",
            ['='] = "±×÷",
            ['/'] = "¿",
            ['\''] = "‘’“”«»„",
            ['.'] = "…"
        };

        /// <summary>Letters that don't decompose to their base letter.</summary>
        private static readonly Dictionary<char, char> BaseExceptions = new()
        {
            ['æ'] = 'a', ['œ'] = 'o', ['ø'] = 'o', ['ß'] = 's', ['ł'] = 'l', ['đ'] = 'd', ['ı'] = 'i'
        };

        /// <summary>The plain letter an accented letter lives on (é on e, æ on a).</summary>
        public static char BaseOf(char c)
        {
            if (BaseExceptions.TryGetValue(c, out char b)) return b;
            string d = c.ToString().Normalize(NormalizationForm.FormD);
            return char.ToLowerInvariant(d[0]);
        }

        /// <summary>Set id for a two-letter language code (fr, es, sv...), or null.</summary>
        private static string? SetForLanguage(string twoLetter, string cultureName = "") => twoLetter switch
        {
            "fr" => "fr",
            "es" => "es",
            "pt" => "pt",
            "it" => "it",
            "de" => "de",
            "sv" or "da" or "nb" or "nn" or "no" or "fi" or "is" => "nordic",
            "pl" => "pl",
            "cs" or "sk" => "cs",
            "hr" or "bs" => "hr",
            "sr" => cultureName.Contains("Cyrl", StringComparison.OrdinalIgnoreCase) ? null : "hr",
            "ro" => "ro",
            "hu" => "hu",
            "tr" => "tr",
            _ => null
        };

        /// <summary>
        /// First run only: tick the sets for the keyboard languages installed in Windows. English only (or nothing that
        /// matches) gives Common. The caller saves the result and never asks again.
        /// </summary>
        public static List<string> DetectSets()
        {
            var found = new List<string>();
            try
            {
                int count = Native.NativeMethods.GetKeyboardLayoutList(0, null);
                var layouts = new IntPtr[Math.Max(count, 0)];
                if (count > 0) Native.NativeMethods.GetKeyboardLayoutList(count, layouts);
                foreach (var hkl in layouts)
                {
                    int langId = (int)(hkl.ToInt64() & 0xFFFF);
                    try
                    {
                        var culture = new CultureInfo(langId);
                        string? set = SetForLanguage(culture.TwoLetterISOLanguageName, culture.Name);
                        if (set != null && !found.Contains(set)) found.Add(set);
                    }
                    catch (CultureNotFoundException)
                    {
                        // Unknown language id: skip it.
                    }
                }
            }
            catch (Exception ex)
            {
                Services.Log.Error("Accent set detection", ex);
            }
            if (found.Count == 0) found.Add("common");
            // Keep table order.
            return Sets.Select(s => s.Id).Where(found.Contains).ToList();
        }

        /// <summary>"French, Spanish" or "French, Spanish +2".</summary>
        public static string Summary(IReadOnlyCollection<string> ids)
        {
            var names = Sets.Where(s => ids.Contains(s.Id)).Select(s => s.Name).ToList();
            if (names.Count <= 2) return string.Join(", ", names);
            return $"{names[0]}, {names[1]} +{names.Count - 2}";
        }

        /// <summary>
        /// What a key's pop-up offers, in lower case (the caller shows and types capitals when Shift or Caps is on).
        /// Letters: accents from the ticked sets, the Windows display language's set first, no repeats.
        /// Symbol keys: the key's own characters (on this layout), then the extras. Empty = nothing to offer.
        /// </summary>
        public static List<string> ChoicesFor(KeyDef key, IReadOnlyCollection<string> ticked, bool capitals = false)
        {
            var result = new List<string>();
            if (key.Role != KeyRole.Char) return result;

            if (char.IsLetter(key.Char))
            {
                char letter = char.ToLowerInvariant(key.Char);
                string? first = SetForLanguage(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, CultureInfo.CurrentUICulture.Name);
                var order = Sets.Where(s => ticked.Contains(s.Id)).OrderBy(s => s.Id == first ? 0 : 1); // stable: table order otherwise
                foreach (var set in order)
                    foreach (var part in set.Letters.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        if (BaseOf(part[0]) == letter && !result.Contains(part)) result.Add(part);
                // Turkish capital dotted I, offered on i when capitals are on.
                if (letter == 'i' && capitals && ticked.Contains("tr") && !result.Contains("İ")) result.Add("İ");
                return result;
            }

            if (SymbolExtras.TryGetValue(key.Char, out string? extras))
            {
                void Add(string s) { if (s.Length > 0 && s != "\0" && !result.Contains(s)) result.Add(s); }
                Add(key.Char.ToString());
                if (key.ShiftChar != '\0') Add(key.ShiftChar.ToString());
                foreach (char c in extras) Add(c.ToString());
            }
            return result;
        }

        /// <summary>A pop-up choice as it will be typed: capitals when Shift or Caps is on (ß stays ß, ı becomes I).</summary>
        public static string Cased(string choice, bool capitals)
        {
            if (!capitals || choice.Length == 0 || !char.IsLetter(choice[0])) return choice;
            if (choice == "ß") return "ß";
            if (choice == "ı") return "I";
            return choice.ToUpper(CultureInfo.InvariantCulture);
        }
    }
}
