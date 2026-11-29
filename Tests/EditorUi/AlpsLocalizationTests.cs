using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Holds the translation tables to the English base: every language defines exactly the
    /// same keys, with no missing translations and no orphans, and no value is left blank.
    /// </summary>
    public class AlpsLocalizationTests
    {
        private static readonly AlpsLanguage[] Translations = { AlpsLanguage.Japanese, AlpsLanguage.Korean };

        [Test]
        public void EveryLanguageDefinesTheSameKeysAsEnglish()
        {
            var baseKeys = new HashSet<string>(AlpsStrings.Keys());

            foreach (var language in Translations)
            {
                var keys = new HashSet<string>(AlpsStrings.Keys(language));

                var missing = baseKeys.Except(keys).OrderBy(k => k).ToArray();
                Assert.IsEmpty(missing, $"{language} is missing: {string.Join(", ", missing)}");

                var orphans = keys.Except(baseKeys).OrderBy(k => k).ToArray();
                Assert.IsEmpty(orphans, $"{language} has keys English lacks: {string.Join(", ", orphans)}");
            }
        }

        [Test]
        public void EveryValueIsNonEmpty()
        {
            foreach (var language in new[] { AlpsLanguage.English }.Concat(Translations))
            {
                var saved = AlpsStrings.Language;
                try
                {
                    AlpsStrings.Language = language;
                    foreach (var key in AlpsStrings.Keys(language))
                    {
                        Assert.IsFalse(string.IsNullOrEmpty(AlpsStrings.Tr(key)), $"{language}:{key} is empty.");
                    }
                }
                finally
                {
                    AlpsStrings.Language = saved;
                }
            }
        }

        [Test]
        public void UnknownKeyFallsBackToTheKeyItself()
        {
            var saved = AlpsStrings.Language;
            try
            {
                AlpsStrings.Language = AlpsLanguage.Korean;
                Assert.AreEqual("this.key.does.not.exist", AlpsStrings.Tr("this.key.does.not.exist"));
            }
            finally
            {
                AlpsStrings.Language = saved;
            }
        }

        /// <summary>
        /// Every key the package's code names as a literal (<c>AlpsStrings.Tr("...")</c>, a
        /// conversion report's key, a label's) is in every table, so a key that was never added
        /// shows as its own name nowhere. A literal counts as a key when it is dotted words and
        /// starts the way some key of the English table does. Keys made up at run time
        /// (<c>"seq.effect." + kind</c>) are not found this way.
        /// </summary>
        [Test]
        public void EveryKeyTheCodeNames_IsInEveryTable()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/me.adzuki.live-performance-system/package.json");
            Assert.NotNull(package, "The package is found.");
            var prefixes = new HashSet<string>(AlpsStrings.Keys().Select(key => key.Split('.')[0]));
            var literal = new Regex(@"""([a-z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)+)""");
            var used = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var folder in new[] { "Editor", "Runtime" })
            {
                foreach (var file in Directory.GetFiles(Path.Combine(package.resolvedPath, folder), "*.cs", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileName(file);
                    if (name.StartsWith("AlpsStrings.", StringComparison.Ordinal) || file.Replace('\\', '/').Contains("/Runtime/VRSL/"))
                    {
                        continue;
                    }

                    foreach (Match match in literal.Matches(File.ReadAllText(file)))
                    {
                        var key = match.Groups[1].Value;
                        if (prefixes.Contains(key.Split('.')[0]) && !used.ContainsKey(key))
                        {
                            used.Add(key, name);
                        }
                    }
                }
            }

            Assert.Greater(used.Count, 300, "The keys of the code were found.");
            foreach (var language in new[] { AlpsLanguage.English }.Concat(Translations))
            {
                var keys = new HashSet<string>(AlpsStrings.Keys(language));
                var missing = used.Where(pair => !keys.Contains(pair.Key)).Select(pair => $"{pair.Key} ({pair.Value})").ToArray();
                Assert.IsEmpty(missing, $"{language} lacks keys the code names: {string.Join(", ", missing)}");
            }
        }
    }
}
