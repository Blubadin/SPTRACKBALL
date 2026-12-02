// Adapted from SportScout v2 tests/SportScout.Foundation.Tests/Shell/TextResourceTests.cs (read-only reference, C:\dev\SportScout); namespace and file set changed.
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Sptb.Desktop.Resources;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Acceptance 3 and AGENTS.md rule 10 / MASTER §3 invariant 9: every UI text is in <c>Strings.resx</c> (English) and <c>Strings.th.resx</c> (Thai) with the same keys and
/// placeholders, Thai text is Thai, no key is unused, and no text is typed into XAML.
/// </summary>
public sealed partial class TextResourceTests
{
    /// <summary>Keys whose Thai value is deliberately the same as (or not Thai like) the English one. Checked both ways.</summary>
    private static readonly Dictionary<string, string> ThaiKeptAsEnglish = new(StringComparer.Ordinal)
    {
        ["App_Title"] = "product name (F-18)",
        ["Shell_Language_Other"] = "a language is named in its own language: the Thai UI offers \"English\"",
        ["Nav_Shortcut"] = "key name and a placeholder: Ctrl+{0}",
        ["Nav_Page_Help"] = "only placeholders and the key name: {0} (Ctrl+{1})",
    };

    private static readonly Regex ThaiLetter = ThaiLetterPattern();
    private static readonly Regex Placeholder = PlaceholderPattern();

    private static string English => Path.Combine(Repo.Desktop, "Resources", "Strings.resx");

    private static string Thai => Path.Combine(Repo.Desktop, "Resources", "Strings.th.resx");

    [Fact]
    public void Both_languages_have_the_same_keys()
    {
        var english = Load(English);
        var thai = Load(Thai);
        var missingInThai = english.Keys.Except(thai.Keys).Order(StringComparer.Ordinal).ToList();
        var onlyInThai = thai.Keys.Except(english.Keys).Order(StringComparer.Ordinal).ToList();
        Assert.True(missingInThai.Count == 0, "Strings.th.resx lacks: " + string.Join(", ", missingInThai));
        Assert.True(onlyInThai.Count == 0, "Strings.th.resx has keys the neutral file does not: " + string.Join(", ", onlyInThai));
        Assert.True(english.Count >= 60, $"only {english.Count} keys: did the file load?");
    }

    [Fact]
    public void No_key_is_empty_padded_or_defined_twice()
    {
        foreach (var file in new[] { English, Thai })
        {
            var elements = XDocument.Load(file).Descendants("data").ToList();
            var duplicates = elements.GroupBy(e => (string?)e.Attribute("name")).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.True(duplicates.Count == 0, $"{Path.GetFileName(file)} defines a key twice: {string.Join(", ", duplicates)}");
            var bad = elements.Where(e => string.IsNullOrWhiteSpace((string?)e.Element("value")) || (string?)e.Element("value") != ((string?)e.Element("value"))?.Trim())
                .Select(e => (string?)e.Attribute("name")).ToList();
            Assert.True(bad.Count == 0, $"{Path.GetFileName(file)}: empty or space-padded text: {string.Join(", ", bad)}");
            Assert.All(elements, e => Assert.Single(e.Elements("value")));
        }
    }

    [Fact]
    public void Placeholders_are_the_same_in_both_languages()
    {
        var english = Load(English);
        var thai = Load(Thai);
        var mismatches = english.Where(e => thai.TryGetValue(e.Key, out var t) && !Tokens(e.Value).SetEquals(Tokens(t))).Select(e => e.Key).ToList();
        Assert.True(mismatches.Count == 0, "{0} placeholders differ between English and Thai: " + string.Join(", ", mismatches));
    }

    [Fact]
    public void Thai_text_is_thai_except_the_listed_terms()
    {
        var thai = Load(Thai);
        var untranslated = thai.Where(t => !ThaiLetter.IsMatch(t.Value) && !ThaiKeptAsEnglish.ContainsKey(t.Key)).Select(t => t.Key).ToList();
        Assert.True(untranslated.Count == 0, "Strings.th.resx has text with no Thai in it: " + string.Join(", ", untranslated));
        foreach (var key in ThaiKeptAsEnglish.Keys)
        {
            Assert.True(thai.TryGetValue(key, out var value), $"{key} is no longer in Strings.th.resx: remove it from the list.");
            Assert.False(ThaiLetter.IsMatch(value!), $"{key} is translated now: remove it from ThaiKeptAsEnglish.");
        }
    }

    [Fact]
    public void Thai_text_stays_within_the_length_the_layout_was_built_for()
    {
        var english = Load(English);
        var tooLong = Load(Thai)
            .Where(t => english.TryGetValue(t.Key, out var en) && t.Value.Length > Math.Max((int)Math.Ceiling(en.Length * 1.6), en.Length + 20))
            .Select(t => t.Key).ToList();
        Assert.True(tooLong.Count == 0, "Thai text much longer than the English one: " + string.Join(", ", tooLong));
    }

    [Fact]
    public void Page_bar_labels_fit_their_button()
    {
        var over = new[] { English, Thai }.SelectMany(f => Load(f)).Where(e => e.Key.StartsWith("Nav_Page_", StringComparison.Ordinal) && e.Key != "Nav_Page_Help" && e.Value.Length > 14)
            .Select(e => $"{e.Key}={e.Value}").ToList();
        Assert.True(over.Count == 0, "Page-bar label longer than 14 characters: " + string.Join(", ", over));
    }

    [Fact]
    public void Every_key_constant_has_text_and_every_text_has_a_constant()
    {
        var english = Load(English);
        var constants = typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true, IsInitOnly: false } && f.FieldType == typeof(string))
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!, StringComparer.Ordinal);
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), constants.Values.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_key_is_used_by_code_or_xaml()
    {
        var source = string.Join("\n", Repo.DesktopFiles("*.cs").Concat(Repo.DesktopFiles("*.xaml"))
            .Where(f => !f.EndsWith("Strings.cs", StringComparison.Ordinal))
            .Select(File.ReadAllText));
        var constants = typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).ToDictionary(f => (string)f.GetRawConstantValue()!, f => f.Name, StringComparer.Ordinal);
        var unused = Load(English).Keys
            .Where(k => !source.Contains("Strings." + constants[k], StringComparison.Ordinal) && !TrUse(k).IsMatch(source))
            .Order(StringComparer.Ordinal).ToList();
        Assert.True(unused.Count == 0, "Keys no code or XAML uses: " + string.Join(", ", unused));
    }

    [Fact]
    public void Every_tr_key_in_xaml_exists()
    {
        var english = Load(English);
        var missing = Repo.DesktopFiles("*.xaml")
            .SelectMany(f => TrKey().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Key: m.Groups[1].Value)))
            .Where(x => !english.ContainsKey(x.Key)).Select(x => $"{x.File}: {x.Key}").ToList();
        Assert.True(missing.Count == 0, "{loc:Tr} keys missing from Strings.resx: " + string.Join(", ", missing));
    }

    [Fact]
    public void Xaml_has_no_text_typed_into_it()
    {
        // Every visible string is a binding or {loc:Tr}: a literal Content="Save" would stay English in Thai.
        var textAttributes = new HashSet<string>(StringComparer.Ordinal) { "Content", "Text", "Header", "ToolTip", "Title", "Label", "AutomationProperties.Name", "AutomationProperties.HelpText" };
        var offenders = new List<string>();
        foreach (var file in Repo.DesktopFiles("*.xaml"))
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                foreach (var attribute in element.Attributes().Where(a => textAttributes.Contains(a.Name.LocalName)))
                {
                    var value = attribute.Value;
                    if (value.StartsWith('{') || !value.Any(char.IsLetter))
                    {
                        continue;
                    }

                    offenders.Add($"{Path.GetFileName(file)}: <{element.Name.LocalName} {attribute.Name.LocalName}=\"{value}\">");
                }

                // Text content of a TextBlock / Run element.
                if (element.Name.LocalName is "TextBlock" or "Run" && !element.HasElements && element.Value.Any(char.IsLetter))
                {
                    offenders.Add($"{Path.GetFileName(file)}: <{element.Name.LocalName}>{element.Value}</...>");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Text typed into XAML (move it to Strings.resx + Strings.th.resx):\n" + string.Join("\n", offenders));
    }

    private static Regex TrUse(string key) => new(@"\{loc:Tr\s+(Key=)?" + Regex.Escape(key) + @"\}", RegexOptions.CultureInvariant);

    private static HashSet<string> Tokens(string text) => Placeholder.Matches(text).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    private static Dictionary<string, string> Load(string file) =>
        XDocument.Load(file).Descendants("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? string.Empty, StringComparer.Ordinal);

    [GeneratedRegex("[\u0E00-\u0E7F]")]
    private static partial Regex ThaiLetterPattern();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\{loc:Tr\s+(?:Key=)?([A-Za-z0-9_]+)\}")]
    private static partial Regex TrKey();
}
