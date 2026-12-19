using TinyVoice.Core.Models;
using TinyVoice.Engine.TinyAsr;
using Xunit;

namespace TinyVoice.Tests;

public sealed class TinyAsrEventParserTests
{
    [Fact]
    public void ParseSessionEvents_ParsesAllEventVariants()
    {
        const string json = """
            [
              {"type":"language","lang":"uk"},
              {"type":"commit","words":[{"text":"Привіт,","start":0.10,"end":0.45},{"text":"світе!","start":0.50,"end":0.95}]},
              {"type":"partial","open":[{"text":"Як","start":1.0,"end":1.2}],"tail":[{"text":"справи","start":1.2,"end":1.5,"join":false}]},
              {"type":"eou","at":1.85,"p":0.942},
              {"type":"replace","words":[{"text":"Привіт,","start":0.10,"end":0.45},{"text":"\n\n","start":0.45,"end":0.45,"join":true},{"text":"Світе!","start":0.50,"end":0.95}]}
            ]
            """;

        var events = TinyAsrEventParser.ParseSessionEvents(json);
        Assert.Equal(5, events.Count);

        var lang = Assert.IsType<LanguageChangedEvent>(events[0]);
        Assert.Equal("uk", lang.LanguageCode);

        var commit = Assert.IsType<CommitEvent>(events[1]);
        Assert.Equal(2, commit.Words.Count);
        Assert.Equal("Привіт,", commit.Words[0].Text);

        var partial = Assert.IsType<PartialEvent>(events[2]);
        Assert.Single(partial.Open);
        Assert.Single(partial.Tail);

        var eou = Assert.IsType<EndOfTurnEvent>(events[3]);
        Assert.Equal(1.85, eou.AtSeconds, precision: 3);
        Assert.Equal(0.942, eou.Probability, precision: 3);

        var replace = Assert.IsType<ReplaceEvent>(events[4]);
        Assert.True(replace.Words[1].Join);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    public void ParseSessionEvents_HandlesEmptyInput(string? json)
    {
        Assert.Empty(TinyAsrEventParser.ParseSessionEvents(json));
    }

    [Fact]
    public void ParseWordArray_ParsesFileChunk()
    {
        const string json = """[{"text":"Testing","start":0.00,"end":0.40},{"text":"123.","start":0.45,"end":0.90}]""";
        var words = TinyAsrEventParser.ParseWordArray(json);
        Assert.Equal(2, words.Count);
        Assert.Equal("123.", words[1].Text);
        Assert.Equal(0.90, words[1].End, precision: 2);
    }
}
