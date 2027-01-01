using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ImageTranslate
{
    /// <summary>Improves translations by looking at the picture they belong to.</summary>
    public interface IReworder
    {
        /// <summary>What a saved result depends on, such as the name of the model.</summary>
        string Id { get; }
        /// <returns>The new wording of each text, or null where there is none.</returns>
        Task<List<string>> RewordAsync(byte[] image, IList<TextBlock> blocks, IList<string> drafts, TargetLanguage target, CancellationToken cancel);
    }

    /// <summary>Lets the local model put the service's translation into words that suit the scene. What it may not change is checked here.</summary>
    public static class Rewording
    {
        const string Mark = ", reworded by ";

        /// <summary>What reworded translations are saved under.</summary>
        public static string SavedAs(string translatedWith, string id) => translatedWith + Mark + id;

        /// <summary>What the translation was saved under before it was reworded.</summary>
        public static string Draft(string savedAs)
        {
            int at = savedAs == null ? -1 : savedAs.IndexOf(Mark, StringComparison.Ordinal);
            return at < 0 ? savedAs : savedAs.Substring(0, at);
        }

        /// <exception cref="EffectsException">The local model could not do it. The draft is still good to show.</exception>
        public static async Task<List<string>> ApplyAsync(IReworder reworder, byte[] image, IList<TextBlock> blocks, IList<string> drafts, TargetLanguage target, CancellationToken cancel)
        {
            var result = drafts.ToList();
            // Sound effects have their own translation, and text that stays as it is needs none.
            var speech = Enumerable.Range(0, blocks.Count).Where(i => !blocks[i].Effect && drafts[i].Any(char.IsLetter)
                && (drafts[i].Trim() != blocks[i].Text.Trim() || OtherLanguage.Untranslated(blocks[i].Text, drafts[i], target))).ToList();
            // One that was read as ordinary text. Models tend to spell these out.
            if (target.Code == "en") speech.RemoveAll(i => { string usual = SoundEffects.English(blocks[i].Text); if (usual != null) result[i] = usual; return usual != null; });
            if (speech.Count == 0) return result;
            var better = await reworder.RewordAsync(image, speech.Select(i => blocks[i]).ToList(), speech.Select(i => drafts[i]).ToList(), target, cancel).ConfigureAwait(false);
            for (int n = 0; n < speech.Count; n++)
                if (IsUsable(better[n], drafts[speech[n]], blocks[speech[n]].Text, target)) result[speech[n]] = better[n].Trim();
            return result;
        }

        /// <summary>About the most characters that fit where the original was.</summary>
        public static int Longest(string draft, string original) =>
            Math.Max(24, Math.Max((int)(draft.Length * 1.4), original.Count(c => TextTools.IsCjk(c) || TextTools.IsHangul(c)) * 5) + 8);

        /// <summary>Whether a new wording can take the place of the draft.</summary>
        public static bool IsUsable(string text, string draft, string original, TargetLanguage target)
        {
            if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetter) || text.Length > Longest(draft, original) || text.Contains("\n")) return false;
            if (text.Trim() == original.Trim()) return false;
            // In the script of the language that was asked for.
            if (TextTools.HasOwnScript(target.Code) ? TextTools.NativeLetters(text, target.Code) == 0 : text.Any(c => TextTools.IsCjk(c) || TextTools.IsHangul(c))) return false;
            // A number that both the original and the draft have is right.
            return Numbers(draft).Where(n => Numbers(original).Contains(n)).All(n => Numbers(text).Contains(n) || target.Code == "en" && InWords(n, text));
        }

        static readonly string[] Words = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };
        static bool InWords(string number, string text) => number.Length < 3 && int.Parse(number) < Words.Length && text.IndexOf(Words[int.Parse(number)], StringComparison.OrdinalIgnoreCase) >= 0;

        static List<string> Numbers(string text) =>
            new string(text.Normalize(System.Text.NormalizationForm.FormKC).Select(c => c >= '0' && c <= '9' ? c : ' ').ToArray()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
    }
}
