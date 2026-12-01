using System.Text;
using System.Text.RegularExpressions;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Guards against two slips that went unnoticed before: a UI string that has no Korean entry, and source text whose
// characters were damaged by saving it in the wrong encoding (a "×" that turned into "횞").
internal static class TranslationTests
{
    // Literal text passed straight to UiLanguage.Get(...) or to a notice that translates it. Interpolated strings,
    // variables and expressions are not literals and are left to the code that builds them.
    private static readonly Regex Literal = new(
        @"(?:UiLanguage\.Get|\bShow(?:Info|Success|Error))\(\s*""((?:[^""\\]|\\.)*)""\s*[,)]",
        RegexOptions.Compiled);

    // Key -> reason. Strings that are meant to stay as they are in every language.
    private static readonly Dictionary<string, string> Untranslated = new(StringComparer.Ordinal)
    {
        ["action"] = "the first argument of ShowError(context, exception) is a log context, not text for the person",
        ["beautify"] = "log context of ShowError(context, exception)",
        ["pin copy"] = "log context of ShowError(context, exception)",
    };

    private static string[] SourceFiles(params string[] extensions)
    {
        var folder = Path.Combine(RepositoryFiles.Root, "src.Avalonia");
        var separator = Path.DirectorySeparatorChar;
        return [.. Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(file => extensions.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
            .Where(file => !file.Contains(separator + "obj" + separator) && !file.Contains(separator + "bin" + separator))
            .Order(StringComparer.Ordinal)];
    }

    internal static void Run()
    {
        PatternSamples();
        EveryLiteralHasKorean();
        NoDamagedCharacters();
    }

    private static string Unescape(string literal) => Regex.Unescape(literal.Replace("\\\"", "\""));

    private static void PatternSamples()
    {
        var found = Literal.Matches("UiLanguage.Get(\"Open image\"); ShowInfo(\"Saved\"); ShowError(\"Could not {0}\", x); UiLanguage.Get(name); UiLanguage.Get($\"x {y}\"); ShowInfo(text);")
            .Select(match => match.Groups[1].Value).ToArray();
        Check.That(found.SequenceEqual(["Open image", "Saved", "Could not {0}"]), "Translations: the literal pattern finds plain strings only (" + string.Join(" | ", found) + ")");
        Check.That(Unescape("Say \\\"hi\\\"\\u00d7") == "Say \"hi\"×", "Translations: escapes are resolved before the lookup");
        Check.That(UiLanguage.HasTranslation("Open image") && !UiLanguage.HasTranslation("There is no such text"), "Translations: the dictionary can be asked for a key");
    }

    private static void EveryLiteralHasKorean()
    {
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var file in SourceFiles(".cs"))
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            foreach (Match match in Literal.Matches(text))
            {
                var key = Unescape(match.Groups[1].Value);
                count++;
                if (key.Length == 0 || Untranslated.ContainsKey(key) || UiLanguage.HasTranslation(key))
                    continue;
                var line = text.AsSpan(0, match.Index).Count('\n') + 1;
                missing.Add($"{Path.GetFileName(file)}:{line}: \"{key}\"");
            }
        }
        Check.That(count > 100, "Translations: the scan finds the UI literals in the sources (" + count + ")");
        Check.That(missing.Count == 0, "Translations: every UI string literal has a Korean entry" +
            (missing.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, missing)));
        foreach (var (key, reason) in Untranslated)
            Check.That(reason.Length > 0 && !UiLanguage.HasTranslation(key), "Translations: the exception \"" + key + "\" has a reason");
    }

    // Characters that appear when UTF-8 text is read as the Korean Windows code page and saved again.
    private static readonly char[] Damage = ['횞', '占', '筌'];

    private static void NoDamagedCharacters()
    {
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var problems = new List<string>();
        var files = SourceFiles(".cs", ".axaml");
        foreach (var file in files)
        {
            string text;
            try
            {
                text = strict.GetString(File.ReadAllBytes(file));
            }
            catch (DecoderFallbackException)
            {
                problems.Add(Path.GetFileName(file) + ": not valid UTF-8");
                continue;
            }
            var lines = text.Split('\n');
            for (var line = 0; line < lines.Length; line++)
            {
                var content = lines[line];
                if (content.Contains('�'))
                    problems.Add($"{Path.GetFileName(file)}:{line + 1}: replacement character");
                var bad = content.IndexOfAny(Damage);
                if (bad >= 0)
                    problems.Add($"{Path.GetFileName(file)}:{line + 1}: damaged character U+{(int)content[bad]:X4}");
            }
        }
        Check.That(files.Length > 60, "Characters: the scan covers the sources (" + files.Length + " files)");
        Check.That(problems.Count == 0, "Characters: every source file is valid UTF-8 without damaged characters" +
            (problems.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, problems)));
        Check.That(strict.GetString(Encoding.UTF8.GetBytes("×")) == "×" && Encoding.UTF8.GetBytes("×").SequenceEqual(new byte[] { 0xC3, 0x97 }), "Characters: × is the two bytes C3 97 in UTF-8");
        Check.Throws<DecoderFallbackException>(() => strict.GetString([0xED, 0x9A]), "Characters: the strict decoder rejects a broken byte sequence");
    }
}
