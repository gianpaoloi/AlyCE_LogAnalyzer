using LogAnalyzer.Services.Ai;
using Xunit;

namespace LogAnalyzer.Tests;

public class AiSearchQueryTests
{
    [Theory]
    [InlineData("level:ERROR AND timeout", "level:ERROR AND timeout")]
    [InlineData("```\nlevel:ERROR -logger:Health\n```", "level:ERROR -logger:Health")]
    [InlineData("`msg:/ERR-\\d{4}/`", "msg:/ERR-\\d{4}/")]
    public void Reply_is_cleaned_to_the_bare_query(string reply, string expected) =>
        Assert.Equal(expected, AiFeatures.ParseSearchQuery(reply));

    [Theory]
    [InlineData("")]
    [InlineData("colour:red")]
    [InlineData("(timeout AND")]
    public void Reply_that_the_search_box_would_reject_is_refused(string reply) =>
        Assert.Throws<AiException>(() => AiFeatures.ParseSearchQuery(reply));

    [Fact]
    public void Rule_reply_gives_text_and_regex_flag_and_refuses_a_broken_pattern()
    {
        Assert.Equal(new AiRuleSuggestion("Job executed", false), AiFeatures.ParseSearchRule("{\"text\":\"Job executed\",\"regex\":false}"));
        Assert.Equal(new AiRuleSuggestion("ERR-\\d{4}", true), AiFeatures.ParseSearchRule("{\"text\":\"ERR-\\\\d{4}\",\"regex\":true}"));
        Assert.Throws<AiException>(() => AiFeatures.ParseSearchRule("{\"text\":\"(oops\",\"regex\":true}"));
    }

    [Fact]
    public void Preview_carries_the_request_and_names_but_masks_values()
    {
        var preview = AiFeatures.BuildSearchQueryPreview("errors for mario@example.com", ["ERROR"], ["prod"]);
        Assert.Contains("Levels: ERROR", preview.User);
        Assert.DoesNotContain("mario@example.com", preview.User);
    }
}
