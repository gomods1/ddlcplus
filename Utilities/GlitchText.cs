using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace DDLCPlusAccess
{
    /// <summary>
    /// Detects the random "glitch text" the game generates (RenpyStandardProxyLib.glitchtext),
    /// which a screen reader would otherwise spell out as a stream of odd symbols.
    ///
    /// The generator draws from Latin-1 symbols and Latin Extended-A letters (U+0100-U+017F).
    /// None of the game's languages use Extended-A in normal text (except French 'œ'), so a word
    /// containing several of them - or made mostly of them - is treated as glitched.
    ///
    /// The one exception is the player's chosen name: the game accepts names such as "Jiří" or
    /// "Žižek", and those are kept as typed wherever they appear (speaker name, dialogue, history).
    /// </summary>
    public static class GlitchText
    {
        // Note: '·' is deliberately absent - Chinese uses it inside foreign names.
        private const string RareSymbols = "¢£¤¥¦§¨©¬®¯±²³´¶¸¹¼½¾×÷ÞþÐð";

        private static readonly Regex s_Tokens = new Regex(@"\S+", RegexOptions.Compiled);
        private static readonly string[] s_NoNames = new string[0];

        private static string s_NameSource;
        private static string[] s_NameWords = s_NoNames;

        /// <summary>
        /// Returns the player's chosen name, whose words are never treated as glitch text.
        /// Set once at start-up; may return null or a placeholder before a name is chosen.
        /// </summary>
        public static Func<string> PlayerNameProvider { get; set; }

        private static bool IsRare(char c)
        {
            if (c >= 'Ā' && c <= 'ſ')
                return c != 'œ' && c != 'Œ';
            return RareSymbols.IndexOf(c) >= 0;
        }

        public static bool IsGlitchedWord(string word)
        {
            // The name is only looked up for words that look glitched (rare in normal text).
            return LooksGlitched(word) && IsGlitchedWord(word, PlayerNameWords());
        }

        /// <summary>True if any word of the text looks like generated glitch text.</summary>
        public static bool ContainsGlitch(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            string[] names = null;
            foreach (Match match in s_Tokens.Matches(text))
            {
                if (!LooksGlitched(match.Value))
                    continue;
                if (names == null)
                    names = PlayerNameWords();
                if (IsGlitchedWord(match.Value, names))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Replaces every run of glitched words with <paramref name="marker"/>, e.g.
        /// "But I really appreciate you understanŖ¼ŕ ĳŦ..." -> "But I really appreciate you understan (glitched text)".
        /// Very short leftovers between or next to glitched words (single symbols) are swallowed too.
        /// </summary>
        public static string Clean(string text, string marker)
        {
            if (!ContainsGlitch(text))
                return text;

            string[] names = PlayerNameWords();
            var tokens = new List<string>();
            foreach (Match match in s_Tokens.Matches(text))
                tokens.Add(match.Value);

            var glitched = new bool[tokens.Count];
            for (int i = 0; i < tokens.Count; i++)
                glitched[i] = IsGlitchedWord(tokens[i], names);

            // Absorb tiny fragments ("x", "%", "»") that sit next to glitched words.
            for (int i = 0; i < tokens.Count; i++)
            {
                if (glitched[i] || !IsFragment(tokens[i], names))
                    continue;
                bool left = i > 0 && glitched[i - 1];
                bool right = i + 1 < tokens.Count && glitched[i + 1];
                if (left || right)
                    glitched[i] = true;
            }

            var sb = new StringBuilder();
            bool inRun = false;
            for (int i = 0; i < tokens.Count; i++)
            {
                if (!glitched[i])
                {
                    inRun = false;
                    Append(sb, tokens[i]);
                    continue;
                }

                // A real word may have glitch characters glued to its end ("understanŖ¼ŕ").
                string prefix = CleanPrefix(tokens[i], names);
                if (prefix != null)
                {
                    Append(sb, prefix);
                    inRun = false;
                }
                if (!inRun)
                {
                    Append(sb, marker);
                    inRun = true;
                }
            }
            return sb.ToString();
        }

        private static bool IsGlitchedWord(string word, string[] names)
        {
            if (!LooksGlitched(word))
                return false;
            // "Jiří", "Žižek's" or "Jiří," are the player's name, not glitch text; whatever is
            // left once the name is taken out must still look glitched on its own.
            return names.Length == 0 || LooksGlitched(RemoveNames(word, names));
        }

        private static bool LooksGlitched(string word)
        {
            if (string.IsNullOrEmpty(word))
                return false;

            int rare = 0;
            int nonAscii = 0;
            foreach (char c in word)
            {
                if (IsRare(c))
                    rare++;
                if (c > 0x7F)
                    nonAscii++;
            }
            return rare >= 2 || (rare >= 1 && nonAscii * 2 >= word.Length);
        }

        /// <summary>
        /// The words of the player's name that the detector would otherwise flag (those with a
        /// rare character). Other names need no protection. Cached until the name changes.
        /// </summary>
        private static string[] PlayerNameWords()
        {
            string name = null;
            try
            {
                name = PlayerNameProvider?.Invoke();
            }
            catch (Exception)
            {
                // The name is only a hint; without it detection works as before.
            }

            if (name == s_NameSource)
                return s_NameWords;

            var words = new List<string>();
            if (!string.IsNullOrWhiteSpace(name))
            {
                foreach (string word in name.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                {
                    foreach (char c in word)
                    {
                        if (IsRare(c))
                        {
                            words.Add(word);
                            break;
                        }
                    }
                }
            }
            // Longest first, so "Žižková" is removed whole before a shorter "Žižek" could match inside it.
            words.Sort((a, b) => b.Length.CompareTo(a.Length));
            s_NameWords = words.Count == 0 ? s_NoNames : words.ToArray();
            s_NameSource = name;
            return s_NameWords;
        }

        private static string RemoveNames(string word, string[] names)
        {
            foreach (string name in names)
            {
                int index;
                while ((index = word.IndexOf(name, StringComparison.OrdinalIgnoreCase)) >= 0)
                    word = word.Remove(index, name.Length);
            }
            return word;
        }

        /// <summary>Length of the player-name word that starts at <paramref name="index"/>, or 0.</summary>
        private static int NameAt(string token, int index, string[] names)
        {
            foreach (string name in names)
            {
                if (
                    index + name.Length <= token.Length
                    && string.Compare(token, index, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0
                )
                    return name.Length;
            }
            return 0;
        }

        /// <summary>
        /// The readable start of a glitched word, if it begins with at least 3 plain letters or
        /// with the player's name ("JiříŖ¼ŕ" -> "Jiří").
        /// </summary>
        private static string CleanPrefix(string token, string[] names)
        {
            int length = 0;
            bool hasName = false;
            while (length < token.Length)
            {
                int nameLength = NameAt(token, length, names);
                if (nameLength > 0)
                {
                    length += nameLength;
                    hasName = true;
                    continue;
                }
                char c = token[length];
                if (IsRare(c) || !char.IsLetter(c))
                    break;
                length++;
            }
            return length >= 3 || (hasName && length > 0) ? token.Substring(0, length) : null;
        }

        private static bool IsFragment(string token, string[] names)
        {
            if (token.Length > 2)
                return false;
            // A one- or two-letter name ("Ž") next to glitch text is still the name.
            if (names.Length > 0 && RemoveNames(token, names).Length != token.Length)
                return false;
            foreach (char c in token)
            {
                if (char.IsLetterOrDigit(c) && c <= 0x7F && c != 'x')
                    return false;
            }
            return true;
        }

        private static void Append(StringBuilder sb, string value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append(value);
        }
    }
}
