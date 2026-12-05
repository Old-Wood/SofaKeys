using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using SofaKeys.Layouts;
using SofaKeys.Services;
using SofaKeys.Settings;

namespace SofaKeys.Input
{
    internal enum ModMode { Off, Once, Locked }

    /// <summary>
    /// What happens when an on-screen key is pressed: sticky modifiers, Caps, smart arrows,
    /// hotkeys and the word suggestions.
    ///
    /// Suggestions only use what the user types with Sofa Keyboard: the word being typed and the word before it.
    /// The app never reads the text field. Both live in memory only, are never saved, and are forgotten on a
    /// focus change, Tab, Esc, arrows and other navigation keys, hotkeys, or 30 seconds without typing. When the previous word
    /// isn't known, nothing is guessed.
    /// </summary>
    internal sealed class KeyboardController
    {
        private const int DoubleTapMs = 400;
        private const int SmartArrowMs = 350;

        private readonly AppSettings _settings;
        private readonly ClickSound _sound;
        private readonly StringBuilder _word = new();

        // What came before the word being typed.
        private enum Context { Unknown, Word, AfterSentenceEnd, SentenceStart }
        private Context _context = Context.Unknown;
        private int _previous = WordList.NoWord; // the last word's id when _context is Word
        // The word before that (or SentenceStart). NoWord until the app has seen it: after a reset only the last word counts,
        // so triples (two-word context) are never guessed.
        private int _before = WordList.NoWord;
        /// <summary>The last word was typed with a capital (so "Sofa" is followed by "Keyboard").</summary>
        private bool _previousCapital;

        // ---- Tuning for the suggestion bar (spec 1.4.0) ----
        /// <summary>Phrase in box 3: chance of box 1's word, of its top next word, and of both together.</summary>
        public const double PhraseStep1Min = 0.5, PhraseStep2Min = 0.5, PhraseBothMin = 0.25;
        /// <summary>A spelling fix is "clear" when its cost is at least this much lower than the next fix's (about twice as likely).</summary>
        public const double ClearFixMargin = 10;

        /// <summary>One level of Undo: what the last pick or auto-fix typed, and how to put things back.</summary>
        private sealed record UndoStep(int Backspaces, string Retype, bool IsSwap, string Original,
                                       string RestoreWord, Context RestoreContext, int RestorePrevious, int RestoreBefore);
        private UndoStep? _undo;
        /// <summary>The last thing typed was the space a picked suggestion added. Punctuation next replaces it ("hello, " not "hello , ").</summary>
        private bool _autoSpace;
        /// <summary>Words the user undid an auto-fix for. Never auto-fixed again this session. Memory only.</summary>
        private readonly HashSet<string> _undone = new(StringComparer.OrdinalIgnoreCase);

        // Forget everything after 30 seconds without typing.
        private const int ForgetAfterMs = 30000;
        private readonly DispatcherTimer _forgetTimer = new() { Interval = TimeSpan.FromMilliseconds(ForgetAfterMs) };

        private readonly Dictionary<ushort, ModMode> _mods = new()
        {
            [KeySender.VK_SHIFT] = ModMode.Off,
            [KeySender.VK_CONTROL] = ModMode.Off,
            [KeySender.VK_MENU] = ModMode.Off,
            [KeySender.VK_LWIN] = ModMode.Off
        };
        private readonly Dictionary<ushort, DateTime> _lastModTap = new();

        private ushort _lastArrow;
        private DateTime _lastArrowTime = DateTime.MinValue;

        /// <summary>Modifier or Caps state changed: redraw labels and highlights.</summary>
        public event Action? StateChanged;
        /// <summary>New suggestions to show, best first (empty list clears the boxes).</summary>
        public event Action<IReadOnlyList<Suggestion>>? SuggestionsChanged;
        /// <summary>Undo became available (true) or expired (false).</summary>
        public event Action<bool>? UndoChanged;
        /// <summary>The target window is running as administrator, so input is being blocked by Windows.</summary>
        public event Action? BlockedByAdmin;

        // "Switch app (hold Alt)" hotkey state
        private const int SwitchReleaseMs = 1500;
        private readonly DispatcherTimer _switchTimer = new() { Interval = TimeSpan.FromMilliseconds(SwitchReleaseMs) };
        private bool _switchAltDown;

        public KeyboardController(AppSettings settings, ClickSound sound)
        {
            _settings = settings;
            _sound = sound;
            _switchTimer.Tick += (_, _) => EndSwitch();
            _forgetTimer.Tick += (_, _) => ResetWord();
        }

        /// <summary>
        /// One click of the Switch app hotkey. First click holds Alt and presses Tab (the switcher opens);
        /// each further click within 1.5 s presses Tab again to move along. After 1.5 s with no click,
        /// Alt is released and Windows switches to the highlighted window.
        /// </summary>
        public void SwitchAppStep()
        {
            Click();
            CheckBlocked();
            if (!_switchAltDown)
            {
                KeySender.Down(KeySender.VK_MENU);
                _switchAltDown = true;
            }
            KeySender.Press(KeySender.VK_TAB);
            _switchTimer.Stop();
            _switchTimer.Start();
            ResetWord();
        }

        /// <summary>Let go of Alt if a Switch app sequence is in progress. Safe to call any time.</summary>
        public void EndSwitch()
        {
            _switchTimer.Stop();
            if (!_switchAltDown) return;
            _switchAltDown = false;
            KeySender.Up(KeySender.VK_MENU);
        }

        public ModMode Mode(ushort vk) => _mods.TryGetValue(vk, out var m) ? m : ModMode.Off;
        public bool ShiftActive => _mods[KeySender.VK_SHIFT] != ModMode.Off;
        public bool CapsOn => KeySender.CapsLockOn;

        /// <summary>Letters display in capitals when typing would produce capitals.</summary>
        public bool ShowUpper => ShiftActive ^ CapsOn;

        public void Press(KeyDef key, bool isRepeat)
        {
            EndSwitch();
            if (!isRepeat) Click();
            if (key.Role != KeyRole.Modifier && key.Role != KeyRole.Caps) TouchForgetTimer();
            if (key.Role != KeyRole.Modifier) CheckBlocked();

            // Backspace straight after an auto-fix puts the word back, like a phone.
            if (key.Role == KeyRole.Function && key.Vk == KeySender.VK_BACK && _undo?.IsSwap == true && !HasNonShiftModifier())
            {
                DoUndo();
                ReleaseOneShots();
                return;
            }
            ClearUndo(); // anything else pressed ends the chance to undo
            bool autoSpace = _autoSpace;
            if (key.Role != KeyRole.Modifier) _autoSpace = false; // Shift for ! or ? keeps it

            switch (key.Role)
            {
                case KeyRole.Modifier:
                    TapModifier(key.Vk);
                    return;

                case KeyRole.Caps:
                    KeySender.Press(KeySender.VK_CAPITAL);
                    StateChanged?.Invoke();
                    return;

                case KeyRole.Snippet:
                    KeySender.Snippet(key.Snippet);
                    ResetWord();
                    break;

                case KeyRole.Char:
                    TypeChar(key, autoSpace);
                    break;

                case KeyRole.Function:
                {
                    var mods = ActiveModifiers(includeShift: true);
                    bool plain = mods.Count == 0 || (mods.Count == 1 && mods[0] == KeySender.VK_SHIFT);
                    if (plain && key.Vk == KeySender.VK_SPACE && TryAutoFix(" ")) break; // typed the fix and the space
                    KeySender.Press(key.Vk, mods);
                    if (!plain) ResetWord();
                    else if (key.Vk == KeySender.VK_BACK) Backspace();
                    else if (key.Vk == KeySender.VK_SPACE) Space();
                    else if (key.Vk == KeySender.VK_RETURN) NewSentence(Context.SentenceStart);
                    else ResetWord(); // Tab, Esc, Delete and the rest: lost track of where we are
                    break;
                }
            }

            ReleaseOneShots();
        }

        /// <summary>
        /// Long-press Backspace: select from the cursor to the start of the line (Shift+Home), then delete it.
        /// Deliberately not Ctrl+A, which would select a whole document in apps like Word.
        /// </summary>
        public void ClearLine()
        {
            EndSwitch();
            Click();
            CheckBlocked();
            KeySender.Press(KeySender.VK_HOME, new[] { KeySender.VK_SHIFT });
            KeySender.Press(KeySender.VK_BACK);
            ResetWord();
            ReleaseOneShots();
        }

        public void PressArrow(ushort vk, bool isRepeat)
        {
            EndSwitch();
            if (!isRepeat) Click();
            CheckBlocked();
            var mods = ActiveModifiers(includeShift: true);

            bool horizontal = vk == KeySender.VK_LEFT || vk == KeySender.VK_RIGHT;
            var now = DateTime.UtcNow;
            bool isDouble = !isRepeat && _settings.SmartArrows && horizontal && vk == _lastArrow &&
                            (now - _lastArrowTime).TotalMilliseconds < SmartArrowMs && !mods.Contains(KeySender.VK_CONTROL);

            if (isDouble)
            {
                // Second click: jump to the next/previous word (Windows' standard Ctrl+Arrow).
                var withCtrl = new List<ushort>(mods) { KeySender.VK_CONTROL };
                KeySender.Press(vk, withCtrl);
                _lastArrowTime = DateTime.MinValue; // a third quick click starts fresh
            }
            else
            {
                KeySender.Press(vk, mods);
                if (!isRepeat) { _lastArrow = vk; _lastArrowTime = now; }
            }

            ResetWord();
            if (!isRepeat) ReleaseOneShots();
        }

        public void PressHotkey(HotkeyDef hotkey) => PressKeys(hotkey.Keys);

        /// <summary>Sends one hotkey action: a chord of up to three keys, or the App switcher.</summary>
        public void PressKeys(IReadOnlyList<int> combo)
        {
            if (combo.Contains(HotkeyDef.SwitchAppHold))
            {
                SwitchAppStep();
                return;
            }
            EndSwitch();
            Click();
            CheckBlocked();
            var keys = new List<ushort>();
            foreach (var k in combo) if (k > 0 && k <= 0xFF) keys.Add((ushort)k);
            KeySender.Chord(keys);
            ResetWord();
        }

        /// <summary>Opens the Windows emoji panel in the focused app (Win + .).</summary>
        public void OpenEmojiPanel()
        {
            EndSwitch();
            Click();
            KeySender.Press(KeySender.VK_OEM_PERIOD, new[] { KeySender.VK_LWIN });
            ResetWord();
        }

        /// <summary>
        /// Picking a suggestion (a word or a two-word phrase), then a space.
        /// When it just finishes what was typed, only the missing letters are typed. Otherwise (a fix, "dont" to "don't",
        /// a capital change) the typed letters are Backspaced first. Either way it goes as real key presses in one batch,
        /// because some apps (Notepad) drop Unicode characters that arrive straight after other input.
        /// </summary>
        public void AcceptSuggestion(Suggestion pick)
        {
            EndSwitch();
            Click();
            CheckBlocked();
            TouchForgetTimer();
            ClearUndo();

            string typed = _word.ToString();
            string text = pick.Text;
            UndoStep undo;
            if (text.Length >= typed.Length && text.StartsWith(typed, StringComparison.Ordinal))
            {
                string rest = text.Substring(typed.Length) + " ";
                KeySender.Retype(0, rest);
                undo = new UndoStep(rest.Length, "", false, typed, typed, _context, _previous, _before);
            }
            else
            {
                KeySender.Retype(typed.Length, text + " ");
                undo = new UndoStep(text.Length + 1, typed, false, typed, typed, _context, _previous, _before);
            }
            ReleaseOneShots();

            _word.Clear();
            foreach (string w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries)) PushWord(WordList.Find(w), char.IsUpper(w[0])); // a phrase moves on two words
            SetUndo(undo);
            _autoSpace = true;
            PublishSuggestions();
        }

        /// <summary>
        /// A choice from the accents pop-up (é, ñ, ¿, €...), already in the right case. Typed as Unicode.
        /// An accented letter carries on the word being typed; other symbols act like punctuation.
        /// </summary>
        public void TypeAccent(string text)
        {
            EndSwitch();
            Click();
            CheckBlocked();
            TouchForgetTimer();
            ClearUndo();
            _autoSpace = false;
            KeySender.Text(text);
            if (text.Length == 1 && char.IsLetter(text[0]))
            {
                _word.Append(text);
                PublishSuggestions();
            }
            else if (text is "." or "!" or "?" or "…") NewSentence(Context.AfterSentenceEnd);
            else ResetWord();
            ReleaseOneShots(); // one-shot Shift clears, as with any letter
        }

        /// <summary>The Undo button: put back what was there before the last pick or auto-fix.</summary>
        public void Undo()
        {
            EndSwitch();
            Click();
            CheckBlocked();
            TouchForgetTimer();
            if (_undo != null) DoUndo();
            ReleaseOneShots();
        }

        private void DoUndo()
        {
            var u = _undo!;
            _autoSpace = false;
            KeySender.Retype(u.Backspaces, u.Retype);
            if (u.IsSwap) _undone.Add(u.Original); // never auto-fix this word again this session
            _word.Clear();
            _word.Append(u.RestoreWord);
            _context = u.RestoreContext;
            _previous = u.RestorePrevious;
            _before = u.RestoreBefore;
            ClearUndo();
            PublishSuggestions();
        }

        private void SetUndo(UndoStep step)
        {
            _undo = step;
            UndoChanged?.Invoke(true);
        }

        private void ClearUndo()
        {
            if (_undo == null) return;
            _undo = null;
            UndoChanged?.Invoke(false);
        }

        private bool HasNonShiftModifier() =>
            _mods[KeySender.VK_CONTROL] != ModMode.Off || _mods[KeySender.VK_MENU] != ModMode.Off || _mods[KeySender.VK_LWIN] != ModMode.Off;

        /// <summary>Forget the current and previous word (focus moved, keyboard hidden, navigation keys, etc.).</summary>
        public void ResetWord()
        {
            _word.Clear();
            _context = Context.Unknown;
            _previous = WordList.NoWord;
            _before = WordList.NoWord;
            _autoSpace = false;
            _forgetTimer.Stop();
            ClearUndo();
            SuggestionsChanged?.Invoke(Array.Empty<Suggestion>());
        }

        // ============================================================ Spelling fix

        /// <summary>3+ letters (apostrophes allowed), not typed in capitals, and not a word in the pack.</summary>
        private static bool IsMisspelt(string typed)
        {
            int letters = 0;
            foreach (char c in typed)
            {
                if (c > 127) return false; // accented words are never auto-fixed
                if (char.IsLetter(c)) letters++;
                else if (c != '\'') return false;
            }
            if (letters < 3) return false;
            if (typed.ToUpperInvariant() == typed) return false; // all capitals: probably an acronym
            return WordList.Find(typed) == WordList.NoWord;
        }

        /// <summary>Fixes for the word being typed, and whether the best one is clear (about twice as likely as the next).</summary>
        private (List<(int Id, double Cost)> Fixes, bool Clear) FixesFor(string typed)
        {
            var fixes = WordList.Fixes(typed, Ctx());
            bool clear = fixes.Count == 1 || (fixes.Count > 1 && fixes[1].Cost - fixes[0].Cost >= ClearFixMargin);
            return (fixes, clear);
        }

        /// <summary>
        /// Space (or . , ? !) after a clearly misspelt word swaps in the fix, when "Fix spelling when I press Space" is on.
        /// Only when the app saw the start of the word (never the first word after a reset, which could be inside
        /// existing text), and never for a word the user has undone this session.
        /// </summary>
        private bool TryAutoFix(string trailing)
        {
            if (!_settings.Autocorrect || !_settings.FixSpelling || _word.Length == 0) return false;
            if (_context == Context.Unknown) return false; // didn't see what came before this word
            string typed = _word.ToString();
            if (!IsMisspelt(typed) || _undone.Contains(typed)) return false;
            var (fixes, clear) = FixesFor(typed);
            if (fixes.Count == 0 || !clear) return false;

            string fix = Shown(WordList.Display(fixes[0].Id), typed);
            KeySender.Retype(typed.Length, fix + trailing);

            // Undo goes back to where the user's own word (not a pack word) followed by the trailing key leaves things.
            _word.Clear();
            var undoContext = trailing is "." or "!" or "?" ? Context.AfterSentenceEnd : Context.Unknown;
            var undo = new UndoStep(fix.Length + trailing.Length, typed + trailing, true, typed, "", undoContext, WordList.NoWord, WordList.NoWord);

            // State after the swap.
            if (trailing == " ") PushWord(fixes[0].Id, char.IsUpper(fix[0]));
            else if (trailing is "." or "!" or "?") { _context = Context.AfterSentenceEnd; _previous = _before = WordList.NoWord; }
            else { _context = Context.Unknown; _previous = _before = WordList.NoWord; }
            SetUndo(undo);
            PublishSuggestions();
            return true;
        }

        /// <summary>
        /// A finished word moves the context on: it becomes the last word, and the old last word (or the sentence start)
        /// becomes the word before. A word the pack doesn't know means we've lost track, so nothing is guessed after it.
        /// </summary>
        private void PushWord(int id, bool capital = false)
        {
            _previousCapital = capital;
            int before = _context switch
            {
                Context.Word => _previous,
                Context.SentenceStart => WordList.SentenceStart,
                _ => WordList.NoWord // after a reset: last word only, no triples
            };
            if (id == WordList.NoWord)
            {
                _context = Context.Unknown;
                _previous = _before = WordList.NoWord;
                return;
            }
            _context = Context.Word;
            _previous = id;
            _before = before;
        }

        private void TouchForgetTimer()
        {
            _forgetTimer.Stop();
            _forgetTimer.Start();
        }

        /// <summary>Space ends the word being typed: it becomes the previous word, and the next-word list shows.</summary>
        private void Space()
        {
            if (_word.Length > 0)
            {
                string done = _word.ToString();
                _word.Clear();
                PushWord(WordList.Find(done), char.IsUpper(done[0]));
            }
            else if (_context == Context.AfterSentenceEnd) _context = Context.SentenceStart; // ". " starts a sentence
            else if (_context != Context.SentenceStart) { _context = Context.Unknown; _previous = _before = WordList.NoWord; }
            PublishSuggestions();
        }

        /// <summary>Backspace removes a typed letter. With no word in progress it has just deleted something we can't see, so forget.</summary>
        private void Backspace()
        {
            if (_word.Length == 0) { ResetWord(); return; }
            _word.Length--;
            PublishSuggestions();
        }

        /// <summary>After . ! ? (sentence starters show once a space follows), or straight away after Enter.</summary>
        private void NewSentence(Context context)
        {
            _word.Clear();
            _context = context;
            _previous = _before = WordList.NoWord;
            PublishSuggestions();
        }

        private void TypeChar(KeyDef key, bool autoSpace = false)
        {
            var mods = ActiveModifiers(includeShift: false);
            if (mods.Count > 0)
            {
                // A shortcut such as Ctrl+C: send real virtual keys so apps recognise it.
                if (ShiftActive) mods.Insert(0, KeySender.VK_SHIFT);
                KeySender.CharWithModifiers(key.Char, mods);
                ResetWord();
                return;
            }

            char c = ShiftActive ? key.ShiftChar : key.Char;
            if (char.IsLetter(key.Char))
                c = (ShiftActive ^ CapsOn) ? char.ToUpperInvariant(key.Char) : char.ToLowerInvariant(key.Char);

            // . , ? ! after a clearly misspelt word: fix it first (types the fix and the punctuation).
            if ((c is '.' or ',' or '?' or '!') && TryAutoFix(c.ToString())) return;

            // Punctuation straight after a picked suggestion takes the place of the space it added.
            if (autoSpace && (c is '.' or ',' or '?' or '!' or ';' or ':')) KeySender.Retype(1, c.ToString());
            else KeySender.Text(c.ToString());

            if (char.IsLetter(c) || (c == '\'' && _word.Length > 0))
            {
                _word.Append(c);
                PublishSuggestions();
            }
            else if (c is '.' or '!' or '?') NewSentence(Context.AfterSentenceEnd);
            else ResetWord(); // commas, numbers, symbols: don't guess what comes next
        }

        private void TapModifier(ushort vk)
        {
            var now = DateTime.UtcNow;
            bool quick = _lastModTap.TryGetValue(vk, out var last) && (now - last).TotalMilliseconds < DoubleTapMs;
            _lastModTap[vk] = now;

            _mods[vk] = _mods[vk] switch
            {
                ModMode.Off => ModMode.Once,
                ModMode.Once => quick ? ModMode.Locked : ModMode.Off,
                _ => ModMode.Off
            };
            StateChanged?.Invoke();
            ClearUndo();
            if (vk == KeySender.VK_SHIFT) PublishSuggestions(); // suggestions follow Shift's capitals
        }

        private List<ushort> ActiveModifiers(bool includeShift)
        {
            var list = new List<ushort>();
            if (_mods[KeySender.VK_CONTROL] != ModMode.Off) list.Add(KeySender.VK_CONTROL);
            if (_mods[KeySender.VK_MENU] != ModMode.Off) list.Add(KeySender.VK_MENU);
            if (_mods[KeySender.VK_LWIN] != ModMode.Off) list.Add(KeySender.VK_LWIN);
            if (includeShift && ShiftActive) list.Insert(0, KeySender.VK_SHIFT);
            return list;
        }

        private void ReleaseOneShots()
        {
            bool changed = false;
            foreach (var vk in new List<ushort>(_mods.Keys))
                if (_mods[vk] == ModMode.Once) { _mods[vk] = ModMode.Off; changed = true; }
            if (changed) StateChanged?.Invoke();
        }

        /// <summary>Turn off all modifiers, e.g. when hidden or when an extra key is switched off in settings.</summary>
        public void ClearModifiers()
        {
            EndSwitch();
            foreach (var vk in new List<ushort>(_mods.Keys)) _mods[vk] = ModMode.Off;
            StateChanged?.Invoke();
        }

        /// <summary>The last two words as the pack sees them. Sentence start counts as a "last word"; unknown means nothing is guessed.</summary>
        private WordContext Ctx() => _context switch
        {
            Context.Word => new WordContext(_before, _previous),
            Context.SentenceStart => new WordContext(WordList.NoWord, WordList.SentenceStart),
            _ => WordContext.None
        };

        /// <summary>Phrases ending in these are correct but rarely worth a click.</summary>
        private static readonly HashSet<string> PhraseSkipEndings = new(StringComparer.OrdinalIgnoreCase) { "the", "a", "an" };

        /// <summary>A pack word with the capitals it will be typed with (sentence start, Shift, Caps, or the user's own capitals).</summary>
        private string Shown(string word, string typed)
        {
            if (word.Length == 0) return word;
            bool allCaps = typed.Length > 1 && typed.ToUpperInvariant() == typed && typed.ToLowerInvariant() != typed;
            if (allCaps) return word.ToUpperInvariant();
            bool capital = _context == Context.SentenceStart || ShiftActive || CapsOn || (typed.Length > 0 && char.IsUpper(typed[0]));
            return capital ? char.ToUpperInvariant(word[0]) + word.Substring(1) : word;
        }

        /// <summary>
        /// Fills the bar. Box 1 is the most likely choice, boxes 2 and 3 the alternatives; box 3 becomes a two-word
        /// phrase when the phrase rule passes. Mid-word: completions (typed letters in bold), or spelling fixes for a
        /// misspelt word. After a space: the next-word list. Nothing known about what comes before: nothing (no guessing).
        /// </summary>
        private void PublishSuggestions()
        {
            if (!_settings.Autocorrect) return;
            var ctx = Ctx();
            string typed = _word.ToString();
            var boxes = new List<Suggestion>(3);
            int box1Id = WordList.NoWord;
            double step1 = 0; // chance of box 1's word, for the phrase rule (0 = no phrase)

            if (typed.Length > 0)
            {
                var (top, sumP) = WordList.Complete(typed, ctx, 4);
                var (fixes, clearFix) = IsMisspelt(typed) ? FixesFor(typed) : (new List<(int Id, double Cost)>(), false);

                // A misspelt word shows its fixes, unless there's no clear fix and it may just be unfinished.
                if (fixes.Count > 0 && (clearFix || top.Count == 0))
                {
                    foreach (var f in fixes) boxes.Add(new Suggestion(Shown(WordList.Display(f.Id), typed)));
                    box1Id = fixes[0].Id;
                }
                else if (top.Count > 0)
                {
                    // A word equal to what's typed only shows if it's the top choice (whole word in bold).
                    bool Exact(int id) => string.Equals(WordList.Display(id), typed, StringComparison.OrdinalIgnoreCase);
                    for (int i = 0; i < top.Count && boxes.Count < 3; i++)
                    {
                        if (i > 0 && Exact(top[i].Id)) continue;
                        string text = Shown(WordList.Display(top[i].Id), typed);
                        boxes.Add(new Suggestion(text, i == 0 ? CommonStart(text, typed) : 0));
                    }
                    box1Id = top[0].Id;
                    if (WordList.HasNextList(ctx) && sumP > 0) step1 = WordList.P(top[0].Cost) / sumP;
                }
            }
            else if (ctx.Last != WordList.NoWord)
            {
                var next = WordList.Next(ctx, 3);
                foreach (var n in next)
                {
                    string w = Shown(WordList.Display(n.Id), "");
                    // A boosted pair follows the last word's capital: "Sofa " offers "Keyboard".
                    if (_previousCapital && WordList.IsBoosted(ctx.Last, n.Id) && w.Length > 0) w = char.ToUpperInvariant(w[0]) + w.Substring(1);
                    boxes.Add(new Suggestion(w));
                }
                if (next.Count > 0)
                {
                    box1Id = next[0].Id;
                    step1 = WordList.P(next[0].Cost);
                }
            }

            // Phrase in box 3: box 1's word plus its own top next word (context: last word, box 1's word), when both
            // are likely enough. Not when the second word is the, a or an.
            if (boxes.Count > 0 && box1Id != WordList.NoWord && step1 >= PhraseStep1Min)
            {
                var then = WordList.Next(new WordContext(ctx.Last, box1Id), 1);
                if (then.Count > 0 && !PhraseSkipEndings.Contains(WordList.Display(then[0].Id)))
                {
                    double step2 = WordList.P(then[0].Cost);
                    if (step2 >= PhraseStep2Min && step1 * step2 >= PhraseBothMin)
                    {
                        var phrase = new Suggestion(boxes[0].Text + " " + WordList.Display(then[0].Id), 0, true);
                        if (boxes.Count >= 3) boxes[2] = phrase; else boxes.Add(phrase);
                    }
                }
            }

            // No word twice across the boxes.
            var unique = new List<Suggestion>(3);
            foreach (var b in boxes)
                if (!unique.Exists(u => string.Equals(u.Text, b.Text, StringComparison.OrdinalIgnoreCase))) unique.Add(b);
            SuggestionsChanged?.Invoke(unique);
        }

        /// <summary>How many leading characters of a suggestion match what was typed (shown in bold).</summary>
        private static int CommonStart(string text, string typed)
        {
            int n = 0;
            while (n < text.Length && n < typed.Length && char.ToLowerInvariant(text[n]) == char.ToLowerInvariant(typed[n])) n++;
            return n;
        }

        private void Click()
        {
            if (_settings.ClickSound) _sound.Play(_settings.Volume);
        }

        private void CheckBlocked()
        {
            if (ElevationChecker.ForegroundIsBlocked(out _)) BlockedByAdmin?.Invoke();
        }
    }
}
