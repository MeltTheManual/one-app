using System.Text;

namespace OneApp;

/// <summary>The writing system that most letters of some lyrics use.</summary>
internal enum LyricsScript { None, Latin, Arabic, Hebrew, Devanagari, Gurmukhi, Other }

/// <summary>
/// One App prefers Urdu script and Roman letters to Hindi or Gurmukhi script. LRCLIB often has the
/// same Hindi, Urdu or Punjabi song in several scripts, so these helpers find the script of some
/// lyrics, tell when Roman letters are Hindustani, and write Hindi or Gurmukhi script in Roman
/// letters when nothing else exists.
/// </summary>
internal static class LyricsScripts
{
    public static LyricsScript Of(char c) => c switch
    {
        >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\u08A0' and <= '\u08FF'
            or >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF' => LyricsScript.Arabic,
        >= '\u0590' and <= '\u05FF' or >= '\uFB1D' and <= '\uFB4F' => LyricsScript.Hebrew,
        >= '\u0900' and <= '\u097F' or >= '\uA8E0' and <= '\uA8FF' => LyricsScript.Devanagari,
        >= '\u0A00' and <= '\u0A7F' => LyricsScript.Gurmukhi,
        _ when char.IsLetter(c) && (c < '\u0250' || c is >= '\u1E00' and <= '\u1EFF') => LyricsScript.Latin,
        _ when char.IsLetter(c) => LyricsScript.Other,
        _ => LyricsScript.None,
    };

    /// <summary>The script with the most letters; None when there are no letters.</summary>
    public static LyricsScript Dominant(IEnumerable<string> texts)
    {
        Span<int> counts = stackalloc int[7];
        foreach (var text in texts)
            foreach (var c in text)
                counts[(int)Of(c)]++;
        // Spaces, digits and marks count as None; they never outvote a script.
        var best = LyricsScript.None;
        var most = 0;
        for (var script = 1; script < counts.Length; script++)
        {
            if (counts[script] <= most) continue;
            best = (LyricsScript)script;
            most = counts[script];
        }
        return best;
    }

    public static LyricsScript Dominant(string text) => Dominant(new[] { text });

    public static bool IsRightToLeft(LyricsScript script) => script is LyricsScript.Arabic or LyricsScript.Hebrew;

    /// <summary>Hindi and Gurmukhi script, which have a Roman form.</summary>
    public static bool IsIndic(LyricsScript script) => script is LyricsScript.Devanagari or LyricsScript.Gurmukhi;

    /// <summary>True when the text has any Hindi or Gurmukhi letter.</summary>
    // Bengali and other scripts share the full stops U+0964 and U+0965 with Hindi.
    public static bool HasIndic(string text) => text.Any(c => c is not ('\u0964' or '\u0965') && IsIndic(Of(c)));

    // Very common Hindi, Urdu and Punjabi words in Roman letters that English and Spanish
    // lyrics do not use. Short words that those languages share ("se", "de", "na", "to") are left out.
    private static readonly HashSet<string> HindustaniWords = new(StringComparer.Ordinal)
    {
        "hai", "hain", "hoon", "hun", "nahi", "nahin", "mein", "mujhe", "tujhe", "mujhko", "tujhko",
        "mera", "meri", "mere", "tera", "teri", "tere", "tum", "tumhe", "tumhein", "tumhara", "tumhari",
        "hum", "humko", "hamko", "kya", "kyun", "kyon", "bhi", "yeh", "woh", "aur", "koi", "kabhi", "kuch",
        "kuchh", "pyaar", "pyar", "ishq", "dil", "jaan", "yaar", "kar", "karo", "karna", "raha", "rahi",
        "rahe", "gaya", "gayi", "gaye", "diya", "liya", "toh", "tha", "thi", "phir", "saath", "zindagi",
        "dard", "dua", "mohabbat", "khuda", "rab", "ke", "ki", "ka", "ko", "tenu", "mainu", "menu", "tainu",
        "vich", "kithe", "tusi", "assi", "sajna", "sajan", "akhiyan", "ankhiyan", "naal", "kaise", "kahin",
        "yahan", "wahan", "jab", "tab", "hoke", "baat", "baatein", "sapne", "chain", "raat", "aankhon",
    };

    /// <summary>
    /// True when Roman-letter lyrics are Hindi, Urdu or Punjabi: at least four different common
    /// words, which make at least a tenth of all words.
    /// </summary>
    public static bool LooksLikeRomanHindustani(IEnumerable<string> texts)
    {
        var words = 0;
        var hits = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            foreach (var raw in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var word = new string(raw.Where(char.IsLetter).ToArray()).ToLowerInvariant();
                if (word.Length == 0) continue;
                words++;
                if (!HindustaniWords.Contains(word)) continue;
                hits++;
                distinct.Add(word);
            }
        }
        return distinct.Count >= 4 && hits * 10 >= words;
    }

    private static readonly Dictionary<char, string> Consonants = new()
    {
        // Hindi (Devanagari)
        ['क'] = "k",
        ['ख'] = "kh",
        ['ग'] = "g",
        ['घ'] = "gh",
        ['ङ'] = "n",
        ['च'] = "ch",
        ['छ'] = "chh",
        ['ज'] = "j",
        ['झ'] = "jh",
        ['ञ'] = "n",
        ['ट'] = "t",
        ['ठ'] = "th",
        ['ड'] = "d",
        ['ढ'] = "dh",
        ['ण'] = "n",
        ['त'] = "t",
        ['थ'] = "th",
        ['द'] = "d",
        ['ध'] = "dh",
        ['न'] = "n",
        ['प'] = "p",
        ['फ'] = "ph",
        ['ब'] = "b",
        ['भ'] = "bh",
        ['म'] = "m",
        ['य'] = "y",
        ['र'] = "r",
        ['ल'] = "l",
        ['व'] = "w",
        ['श'] = "sh",
        ['ष'] = "sh",
        ['स'] = "s",
        ['ह'] = "h",
        ['ळ'] = "l",
        ['ऩ'] = "n",
        ['ऱ'] = "r",
        ['ऴ'] = "l",
        ['\u0958'] = "q",
        ['\u0959'] = "kh",
        ['\u095A'] = "gh",
        ['\u095B'] = "z",
        ['\u095C'] = "r",
        ['\u095D'] = "rh",
        ['\u095E'] = "f",
        ['\u095F'] = "y",
        // Punjabi (Gurmukhi)
        ['ਕ'] = "k",
        ['ਖ'] = "kh",
        ['ਗ'] = "g",
        ['ਘ'] = "gh",
        ['ਙ'] = "n",
        ['ਚ'] = "ch",
        ['ਛ'] = "chh",
        ['ਜ'] = "j",
        ['ਝ'] = "jh",
        ['ਞ'] = "n",
        ['ਟ'] = "t",
        ['ਠ'] = "th",
        ['ਡ'] = "d",
        ['ਢ'] = "dh",
        ['ਣ'] = "n",
        ['ਤ'] = "t",
        ['ਥ'] = "th",
        ['ਦ'] = "d",
        ['ਧ'] = "dh",
        ['ਨ'] = "n",
        ['ਪ'] = "p",
        ['ਫ'] = "ph",
        ['ਬ'] = "b",
        ['ਭ'] = "bh",
        ['ਮ'] = "m",
        ['ਯ'] = "y",
        ['ਰ'] = "r",
        ['ਲ'] = "l",
        ['ਵ'] = "w",
        ['ੜ'] = "r",
        ['ਸ'] = "s",
        ['ਹ'] = "h",
        ['\u0A33'] = "l",
        ['\u0A36'] = "sh",
        ['\u0A59'] = "kh",
        ['\u0A5A'] = "gh",
        ['\u0A5B'] = "z",
        ['\u0A5E'] = "f",
    };

    // A consonant followed by the nukta dot.
    private static readonly Dictionary<char, string> NuktaConsonants = new()
    {
        ['क'] = "q",
        ['ख'] = "kh",
        ['ग'] = "gh",
        ['ज'] = "z",
        ['ड'] = "r",
        ['ढ'] = "rh",
        ['फ'] = "f",
        ['य'] = "y",
        ['ਸ'] = "sh",
        ['ਖ'] = "kh",
        ['ਗ'] = "gh",
        ['ਜ'] = "z",
        ['ਫ'] = "f",
        ['ਲ'] = "l",
    };

    private static readonly Dictionary<char, string> IndependentVowels = new()
    {
        ['अ'] = "a",
        ['आ'] = "aa",
        ['इ'] = "i",
        ['ई'] = "ee",
        ['उ'] = "u",
        ['ऊ'] = "oo",
        ['ऋ'] = "ri",
        ['ए'] = "e",
        ['ऐ'] = "ai",
        ['ओ'] = "o",
        ['औ'] = "au",
        ['ऑ'] = "o",
        ['ऍ'] = "e",
        ['ॲ'] = "a",
        ['ਅ'] = "a",
        ['ਆ'] = "aa",
        ['ਇ'] = "i",
        ['ਈ'] = "ee",
        ['ਉ'] = "u",
        ['ਊ'] = "oo",
        ['ਏ'] = "e",
        ['ਐ'] = "ai",
        ['ਓ'] = "o",
        ['ਔ'] = "au",
    };

    private static readonly Dictionary<char, string> VowelSigns = new()
    {
        ['\u093E'] = "aa",
        ['\u093F'] = "i",
        ['\u0940'] = "ee",
        ['\u0941'] = "u",
        ['\u0942'] = "oo",
        ['\u0943'] = "ri",
        ['\u0947'] = "e",
        ['\u0948'] = "ai",
        ['\u094B'] = "o",
        ['\u094C'] = "au",
        ['\u0949'] = "o",
        ['\u0945'] = "e",
        ['\u0A3E'] = "aa",
        ['\u0A3F'] = "i",
        ['\u0A40'] = "ee",
        ['\u0A41'] = "u",
        ['\u0A42'] = "oo",
        ['\u0A47'] = "e",
        ['\u0A48'] = "ai",
        ['\u0A4B'] = "o",
        ['\u0A4C'] = "au",
    };

    private sealed class Syllable
    {
        public string Consonant = "";
        public string? Vowel;
        public bool Inherent;
        public bool Doubled;
        public string Nasal = "";
        public string After = "";
    }

    /// <summary>
    /// Writes Hindi (Devanagari) and Punjabi (Gurmukhi) script in Roman letters, the way people
    /// write Roman Urdu: "उनसे ज़्यादा कसम से हमको" becomes "Unse zyaada kasam se hamko".
    /// Other text stays as it is.
    /// </summary>
    public static string Romanize(string text)
    {
        if (!HasIndic(text)) return text;
        var result = new StringBuilder(text.Length + 8);
        var word = new StringBuilder();
        foreach (var c in text)
        {
            // Hindi and Gurmukhi digits become 0-9 where they are.
            var digit = c is >= '\u0966' and <= '\u096F' ? c - '\u0966' : c is >= '\u0A66' and <= '\u0A6F' ? c - '\u0A66' : -1;
            // A joiner belongs to a word only inside one; elsewhere it joins emoji.
            if (digit < 0 && (IsIndic(Of(c)) || (word.Length > 0 && c is '\u200C' or '\u200D')))
            {
                word.Append(c);
                continue;
            }
            if (word.Length > 0) { result.Append(RomanizeWord(word.ToString())); word.Clear(); }
            result.Append(digit >= 0 ? (char)('0' + digit) : c);
        }
        if (word.Length > 0) result.Append(RomanizeWord(word.ToString()));
        var line = string.Join(' ', result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();
        // A line that starts in Hindi or Gurmukhi script starts with a capital, like other lyrics.
        var startsIndic = text.FirstOrDefault(c => Of(c) != LyricsScript.None) is var start && IsIndic(Of(start));
        var first = line.ToList().FindIndex(char.IsLetter);
        return !startsIndic || first < 0 ? line : line[..first] + char.ToUpperInvariant(line[first]) + line[(first + 1)..];
    }

    private static string RomanizeWord(string word)
    {
        var syllables = new List<Syllable>();
        var doubleNext = false;
        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            Syllable? last = syllables.Count > 0 ? syllables[^1] : null;
            if (Consonants.TryGetValue(c, out var consonant))
            {
                if (i + 1 < word.Length && word[i + 1] is '\u093C' or '\u0A3C' && NuktaConsonants.TryGetValue(c, out var withDot))
                {
                    consonant = withDot;
                    i++;
                }
                syllables.Add(new Syllable { Consonant = consonant, Vowel = "a", Inherent = true, Doubled = doubleNext });
                doubleNext = false;
            }
            else if (c is '\u0A72' or '\u0A73')
            {
                // Gurmukhi vowel bearers: the vowel sign that follows gives the sound.
                syllables.Add(new Syllable { Vowel = "a" });
            }
            else if (IndependentVowels.TryGetValue(c, out var vowel))
            {
                // "गए" and "गई" read as "gaye" and "gayi".
                if (last is { Vowel: { } before } && before.EndsWith('a') && last.Nasal.Length == 0
                    && (vowel == "e" || (vowel == "ee" && last.Inherent)))
                    vowel = "y" + (vowel == "e" ? "e" : "i");
                syllables.Add(new Syllable { Vowel = vowel });
            }
            else if (VowelSigns.TryGetValue(c, out var sign) && last is not null)
            {
                last.Vowel = sign;
                last.Inherent = false;
            }
            else if (c is '\u094D' or '\u0A4D' && last is not null)
            {
                last.Vowel = null;
                last.Inherent = false;
            }
            else if (c is '\u0901' or '\u0902' or '\u0A01' or '\u0A02' or '\u0A70' && last is not null)
            {
                last.Nasal = "n";
            }
            else if (c is '\u0903' or '\u0A03' && last is not null)
            {
                last.After = "h";
            }
            else if (c == '\u0A71')
            {
                doubleNext = true;
            }
            else if (c == '\u0950')
            {
                syllables.Add(new Syllable { Vowel = "om" });
            }
            // Danda, avagraha, joiners and other marks have no sound.
        }

        DropSilentVowels(syllables);
        var text = new StringBuilder();
        for (var i = 0; i < syllables.Count; i++)
        {
            var syllable = syllables[i];
            var isLast = i == syllables.Count - 1;
            if (syllable.Doubled && syllable.Consonant.Length > 0) text.Append(syllable.Consonant[0]);
            text.Append(syllable.Consonant);
            var vowel = syllable.Vowel ?? "";
            if (isLast)
            {
                // A long vowel at the end of a word is written short: "mera", "teri", "tu".
                if (vowel == "ee") vowel = "i";
                else if (vowel == "oo") vowel = "u";
                else if (vowel == "aa" && syllable.Consonant.Length > 0 && syllable.Nasal.Length == 0) vowel = "a";
                else if (vowel == "e" && syllable.Nasal.Length > 0) vowel = "ei";
            }
            text.Append(vowel);
            if (syllable.Nasal.Length > 0)
            {
                var next = i + 1 < syllables.Count ? syllables[i + 1].Consonant : "";
                text.Append(next.Length > 0 && next[0] is 'p' or 'b' or 'm' ? "m" : "n");
            }
            text.Append(syllable.After);
        }
        return text.ToString();
    }

    // Hindi and Punjabi do not say every written "a": "कसम" is "kasam" and "समझना" is "samajhna".
    // The last one goes, and one between a vowel and a consonant that has its own vowel, unless
    // the vowel before it ends in a nasal: "ज़िंदगी" is "zindagi", not "zindgi".
    private static void DropSilentVowels(List<Syllable> syllables)
    {
        static bool Voiced(Syllable s) => s.Vowel is not null;
        if (syllables.Count > 1 && syllables[^1] is { Inherent: true, Nasal.Length: 0 } end && end.Consonant.Length > 0)
        {
            end.Vowel = null;
            end.Inherent = false;
        }
        for (var i = syllables.Count - 2; i >= 1; i--)
        {
            var syllable = syllables[i];
            if (!syllable.Inherent || syllable.Nasal.Length > 0 || syllable.Consonant.Length == 0) continue;
            var next = syllables[i + 1];
            var before = syllables[i - 1];
            if (Voiced(before) && before.Nasal.Length == 0 && next.Consonant.Length > 0 && Voiced(next))
            {
                syllable.Vowel = null;
                syllable.Inherent = false;
            }
        }
    }
}
