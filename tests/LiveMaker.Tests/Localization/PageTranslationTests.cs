using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Localization;

namespace LiveMaker.Tests.Localization;

public sealed class PageTranslationTests
{
    [Fact]
    public void IdentityRetainsEveryGlyphAndAllOriginalBytes()
    {
        var script = LocalizationFixtures.Script();
        var original = script.Write();
        var word = script.Commands[0].Text!;
        var glyphs = word.Glyphs.ToArray();
        var catalog = ScriptLocalization.Export(script, "dir/a.lsb", LocalizationFixtures.Names());
        Assert.Equal(2, catalog.Entries.Count);
        Assert.Equal("勇者", catalog.Entries[0].Name);
        Assert.Contains("{{LV:Event:0}}", catalog.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("{{LV:Ruby:1}}よみ{{LV:EndRuby:1}}", catalog.Entries[0].Message, StringComparison.Ordinal);
        var result = ScriptLocalization.Apply(script, "DIR\\a.lsb", catalog);
        Assert.Equal((2, 0, 0), (result.Accepted, result.Changed, result.Rejected));
        Assert.Equal(original, script.Write());
        Assert.True(glyphs.Zip(word.Glyphs).All(pair => ReferenceEquals(pair.First, pair.Second)));
        var restored = LsbScript.Read(script.Write(LsbFileFormat.Utf8), LocalizationFixtures.Encoding);
        Assert.Equal(word.Write(true), restored.Commands[0].Text!.Write());
    }

    [Fact]
    public void EditedTextPreservesPrefixSuffixControlsAndAllStyleAttributes()
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        var original = word.Glyphs.ToArray();
        var catalog = ScriptLocalization.Export(script, "a.lsb", LocalizationFixtures.Names());
        catalog.Entries[0] = catalog.Entries[0] with { Message = catalog.Entries[0].Message.Replace("AB", "甲𠀀乙", StringComparison.Ordinal) };
        var result = ScriptLocalization.Apply(script, "a.lsb", catalog);
        Assert.Equal((2, 1, 0), (result.Accepted, result.Changed, result.Rejected));
        Assert.Same(original[0], word.Glyphs[0]);
        Assert.Same(original[1], word.Glyphs[1]);
        Assert.Same(original[4], word.Glyphs[6]);
        Assert.Same(original[11], word.Glyphs[13]);
        Assert.Same(original[12], word.Glyphs[14]);
        Assert.Same(original[13], word.Glyphs[15]);
        Assert.All(word.Glyphs.Skip(2).Take(4).Cast<CharacterGlyph>(), c =>
        {
            Assert.Equal((0, 7U, -1, -1), (c.Decorator, c.TextSpeed, c.Condition, c.Link));
        });
        var rubyCharacter = Assert.IsType<CharacterGlyph>(word.Glyphs[7]);
        Assert.Equal((1, 17U, 0, 0), (rubyCharacter.Decorator, rubyCharacter.TextSpeed, rubyCharacter.Condition, rubyCharacter.Link));
        Assert.Equal("よみ", word.Decorators[1].Ruby.Text);
        var restored = LsbScript.Read(script.Write(), LocalizationFixtures.Encoding);
        Assert.Equal(word.Write(), restored.Commands[0].Text!.Write());
    }

    [Fact]
    public void PlaceholderMayMoveAndRubyChangesCloneOnlyItsDecorator()
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        var eventGlyph = word.Glyphs[4];
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        var message = catalog.Entries[0].Message.Replace("{{LV:Event:0}}", "", StringComparison.Ordinal)
            .Replace("AB", "A{{LV:Event:0}}B", StringComparison.Ordinal).Replace("よみ", "中文注音", StringComparison.Ordinal);
        catalog.Entries[0] = catalog.Entries[0] with { Message = message };
        Assert.Equal(0, ScriptLocalization.Apply(script, "a.lsb", catalog).Rejected);
        Assert.Same(eventGlyph, word.Glyphs[3]);
        Assert.Equal("よみ", word.Decorators[1].Ruby.Text);
        Assert.Equal("中文注音", word.Decorators[2].Ruby.Text);
        Assert.Equal(2, Assert.IsType<CharacterGlyph>(word.Glyphs[5]).Decorator);
        Assert.Equal(17U, Assert.IsType<CharacterGlyph>(word.Glyphs[5]).TextSpeed);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("unknown")]
    [InlineData("escape")]
    [InlineData("style")]
    [InlineData("hash")]
    [InlineData("line")]
    public void InvalidEntryIsRejectedWhileOtherEntriesAreApplied(string failure)
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        var original = word.Glyphs.ToArray();
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        var message = catalog.Entries[0].Message;
        catalog.Entries[0] = catalog.Entries[0] with { Message = failure switch
        {
            "missing" => message.Replace("{{LV:Event:0}}", "", StringComparison.Ordinal),
            "duplicate" => message.Replace("{{LV:Event:0}}", "{{LV:Event:0}}{{LV:Event:0}}", StringComparison.Ordinal),
            "unknown" => message + "{{LV:Event:99}}",
            "escape" => message + @"\像",
            "style" => message.Replace("{{LV:EndStyle:1}}", "", StringComparison.Ordinal),
            _ => message
        } };
        if (failure == "hash") catalog.Metadata.Entries[0] = catalog.Metadata.Entries[0] with { OriginalHash = "sha256:bad" };
        if (failure == "line") catalog.Metadata.Entries[0] = catalog.Metadata.Entries[0] with { LineNumber = 100 };
        catalog.Entries[1] = catalog.Entries[1] with { Message = "通过" };
        var report = ScriptLocalization.Apply(script, "a.lsb", catalog);
        Assert.Equal((1, 1, 1), (report.Accepted, report.Changed, report.Rejected));
        Assert.Single(report.Diagnostics);
        Assert.True(original.Take(14).Zip(word.Glyphs.Take(14)).All(pair => ReferenceEquals(pair.First, pair.Second)));
        Assert.Equal("通过", string.Concat(word.Glyphs.Skip(14).OfType<CharacterGlyph>().Select(c => c.Character.Text)));
    }

    [Fact]
    public void CountMismatchRejectsAmbiguousCatalogWithoutMutation()
    {
        var script = LocalizationFixtures.Script();
        var bytes = script.Write();
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        catalog.Entries.RemoveAt(0);
        var report = ScriptLocalization.Apply(script, "a.lsb", catalog);
        Assert.Equal(0, report.Accepted);
        Assert.Equal("entry-count", Assert.Single(report.Diagnostics).Code);
        Assert.Equal(bytes, script.Write());
    }

    [Fact]
    public void UnrelatedPageStyleChangesDoNotInvalidateOtherPageAnchors()
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        word.Decorators[1].Ruby.Text = "changed source";
        word.Decorators[0].Count = 999;
        catalog.Entries[1] = catalog.Entries[1] with { Message = "有效译文" };
        var result = ScriptLocalization.Apply(script, "a.lsb", catalog);
        Assert.Equal((1, 1, 1), (result.Accepted, result.Changed, result.Rejected));
        Assert.Equal("changed source", word.Decorators[1].Ruby.Text);
    }

    [Fact]
    public void Native102CharacterLinksAndSpeedAreInheritedByNewUnicodeCharacters()
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        word.Version = 102;
        foreach (var c in word.Glyphs.OfType<CharacterGlyph>()) c.LinkName = LocalizationFixtures.S("LINK\r\narg");
        script = LsbScript.Read(script.Write(), LocalizationFixtures.Encoding);
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        catalog.Entries[1] = catalog.Entries[1] with { Message = "汉𠀀" };
        Assert.Equal(0, ScriptLocalization.Apply(script, "a.lsb", catalog).Rejected);
        var restored = LsbScript.Read(script.Write(), LocalizationFixtures.Encoding);
        Assert.All(restored.Commands[0].Text!.Glyphs.Skip(14).OfType<CharacterGlyph>(), c =>
        {
            Assert.Equal("LINK\r\narg", c.LinkName!.Text);
            Assert.Equal(7U, c.TextSpeed);
            Assert.Equal(0, c.Decorator);
        });
    }

    [Fact]
    public void PageEscapesConsumeOneSequenceAndReuseTheLineGlyphForEitherNewlineSpelling()
    {
        var script = LocalizationFixtures.Script(); var word = script.Commands[0].Text!;
        var line = Assert.Single(word.Glyphs.OfType<ReturnGlyph>(), g => g.Kind == TextBreak.Line);
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        catalog.Entries[0] = catalog.Entries[0] with { Message = catalog.Entries[0].Message.Replace("\n", @"\n", StringComparison.Ordinal) };
        Assert.Equal(0, ScriptLocalization.Apply(script, "a.lsb", catalog).Changed);
        catalog.Entries[0] = catalog.Entries[0] with { Message = catalog.Entries[0].Message.Replace(@"\n", @"\n\\n\{", StringComparison.Ordinal) };
        Assert.Equal(0, ScriptLocalization.Apply(script, "a.lsb", catalog).Rejected);
        Assert.Same(line, Assert.Single(word.Glyphs.OfType<ReturnGlyph>(), g => g.Kind == TextBreak.Line));
        Assert.Contains("C\n\\\\n\\{D", ScriptLocalization.Export(script, "a.lsb").Entries[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LiteralMarkerSpellingAndBackslashesAreEscapedReversibly()
    {
        var script = LocalizationFixtures.Script();
        var word = script.Commands[0].Text!;
        word.Glyphs.Clear();
        foreach (var c in "a\\b{{LV:Event:0}}") word.Glyphs.Add(LocalizationFixtures.Char(c));
        var catalog = ScriptLocalization.Export(script, "a.lsb");
        Assert.Equal("a\\\\b\\{\\{LV:Event:0}}", catalog.Entries[0].Message);
        catalog.Entries[0] = catalog.Entries[0] with { Message = catalog.Entries[0].Message + "!" };
        Assert.Equal(0, ScriptLocalization.Apply(script, "a.lsb", catalog).Rejected);
        Assert.Equal("a\\b{{LV:Event:0}}!", string.Concat(word.Glyphs.OfType<CharacterGlyph>().Select(c => c.Character.Text)));
    }
}
