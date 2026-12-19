using TinyVoice.Core.Models;
using TinyVoice.Core.Services;
using Xunit;

namespace TinyVoice.Tests;

public sealed class TextFormatterTests
{
    [Fact]
    public void JoinWords_FormatsStandardEnglishWithPunctuation()
    {
        var words = new[]
        {
            new WordToken("Hello,", 0.1, 0.4),
            new WordToken("world!", 0.5, 0.9)
        };
        Assert.Equal("Hello, world!", TextFormatter.JoinWords(words));
    }

    [Fact]
    public void JoinWords_RespectsJoinFlagForChineseCharacters()
    {
        var words = new[]
        {
            new WordToken("你", 0.0, 0.2, Join: true),
            new WordToken("好", 0.2, 0.4, Join: true),
            new WordToken("。", 0.4, 0.5, Join: true)
        };
        Assert.Equal("你好。", TextFormatter.JoinWords(words));
    }

    [Fact]
    public void JoinWords_HandlesTinyParParagraphNewlines()
    {
        var words = new[]
        {
            new WordToken("First", 0.0, 0.2),
            new WordToken("sentence.", 0.2, 0.5),
            new WordToken("\n\n", 0.5, 0.5, Join: true),
            new WordToken("Second", 0.6, 0.9),
            new WordToken("paragraph.", 0.9, 1.3)
        };
        Assert.Equal("First sentence.\n\nSecond paragraph.", TextFormatter.JoinWords(words));
    }

    [Fact]
    public void AppendSegment_DoesNotDuplicateSpacesOrBreakNewlines()
    {
        Assert.Equal("Hello world", TextFormatter.AppendSegment("Hello", "world"));
        Assert.Equal("Hello world", TextFormatter.AppendSegment("Hello ", "world"));
        Assert.Equal("Hello.\nNext", TextFormatter.AppendSegment("Hello.", "\nNext"));
        Assert.Equal("Hello, world", TextFormatter.AppendSegment("Hello", ", world"));
    }

    [Theory]
    [InlineData("سلام دنیا", true)]
    [InlineData("مرحبا بالعالم", true)]
    [InlineData("שלום עולם", true)]
    [InlineData("Hello world", false)]
    [InlineData("   123", false)]
    public void IsRightToLeft_DetectsScriptCorrectly(string input, bool expected)
    {
        Assert.Equal(expected, TextFormatter.IsRightToLeft(input));
    }

    [Theory]
    [InlineData("fa", true)]
    [InlineData("ar", true)]
    [InlineData("ku-Sorani", true)]
    [InlineData("en", false)]
    [InlineData("ru", false)]
    public void IsRightToLeftLanguage_DetectsCodes(string code, bool expected)
    {
        Assert.Equal(expected, TextFormatter.IsRightToLeftLanguage(code));
    }
}
