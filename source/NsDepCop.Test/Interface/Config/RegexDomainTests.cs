using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Codartis.NsDepCop.Config;
using FluentAssertions;
using Xunit;

namespace Codartis.NsDepCop.Test.Interface.Config;

public sealed class RegexDomainTests
{
    [Theory]
    [InlineData("/Unit\\.Test/")]
    [InlineData("/^Unit\\.Test(\\.[A-Za-z_][A-Za-z0-9_]*)*$/")]
    public void Create_Works(string regexDomainString)
    {
        new RegexDomain(regexDomainString).ToString().Should().Be(regexDomainString);
    }

    [Fact]
    public void Create_WithNull_ThrowsArgumentNullException()
    {
        var act = () => new RegexDomain(null);
        act.Should().Throw<ArgumentNullException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("//")]
    [InlineData("^Unit\\.Test(\\.[A-Za-z_][A-Za-z0-9_]*)*$")]
    [InlineData("/foo{2,1}/")]
    [InlineData("/(abc\\Kdef)/")]
    [InlineData("/((a|b|)/")]
    public void Create_InvalidRegexDomain_ThrowsFormatException(string regexDomainString)
    {
        var act = () => new RegexDomain(regexDomainString);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    [SuppressMessage("ReSharper", "EqualExpressionComparison")]
    public void Equals_Works()
    {
        (new RegexDomain("/Unit\\.Test/") == new RegexDomain("/Unit\\.Test/")).Should().BeTrue();
        (new RegexDomain("/Unit\\.Test/") == new RegexDomain("/^Unit\\.Test$/")).Should().BeFalse();
    }


    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan RetryTimeout = TimeSpan.FromSeconds(1);

    [Fact]
    public void GetMatchRelevance_WhenTimeoutOccursAtRetryToo_ThrowsInsteadOfReturningNoMatch()
    {
        var matcher = new FakeMatcher(timeoutCount: int.MaxValue);
        var rule = CreateRegexDomain(matcher);

        var action = () => rule.GetMatchRelevance(new Domain("A.B"));

        var exception = action.Should().Throw<RegexDomainTimeoutException>().Which;
        exception.Pattern.Should().Be("/pattern/");
        exception.Input.Should().Be("A.B");
        exception.Timeout.Should().Be(RetryTimeout);
        matcher.Calls.Should().Equal(("A.B", Timeout), ("A.B", RetryTimeout));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void GetMatchRelevance_WhenTimeoutOccursOnlyAtFirstAttempt_ReturnsTheResultOfTheRetry(bool isMatch, int expectedRelevance)
    {
        var matcher = new FakeMatcher(timeoutCount: 1, isMatch);
        var rule = CreateRegexDomain(matcher);

        rule.GetMatchRelevance(new Domain("A.B")).Should().Be(expectedRelevance);
        matcher.Calls.Should().Equal(("A.B", Timeout), ("A.B", RetryTimeout));

        // A timeout that was resolved by the retry leaves no trace: the next evaluation is a single attempt again.
        rule.GetMatchRelevance(new Domain("A.B")).Should().Be(expectedRelevance);
        matcher.Calls.Should().HaveCount(3);
    }

    [Fact]
    public void GetMatchRelevance_WhenTimeoutOccursRepeatedlyForAnInput_StopsEvaluatingThatInput()
    {
        var matcher = new FakeMatcher(timeoutCount: int.MaxValue, timeoutOnlyForInput: "Slow");
        var rule = CreateRegexDomain(matcher);
        var action = () => rule.GetMatchRelevance(new Domain("Slow"));

        // The first two timeouts are both evaluated in full (attempt + retry).
        action.Should().Throw<RegexDomainTimeoutException>();
        action.Should().Throw<RegexDomainTimeoutException>();
        matcher.Calls.Should().HaveCount(4);

        // From then on the timeout is reported without evaluating the pattern again.
        action.Should().Throw<RegexDomainTimeoutException>().Which.Timeout.Should().Be(RetryTimeout);
        matcher.Calls.Should().HaveCount(4);

        // Other inputs are not affected.
        rule.GetMatchRelevance(new Domain("Fast")).Should().Be(1);
        matcher.Calls.Should().HaveCount(5);
    }

    /// <summary>
    /// Uses the real regex engine. Evaluating this pattern on this input needs about 2^100 backtracking steps,
    /// so it runs into any time limit, no matter how fast the machine is.
    /// </summary>
    [Theory]
    [InlineData(RegexUsageMode.Instance)]
    [InlineData(RegexUsageMode.Static)]
    public void GetMatchRelevance_WithRealRegexThatIsTooSlow_Throws(RegexUsageMode regexUsageMode)
    {
        var retryTimeout = TimeSpan.FromMilliseconds(50);
        var rule = new RegexDomain("/^(a+)+$/", regexUsageMode: regexUsageMode, regexTimeout: TimeSpan.FromMilliseconds(1), regexRetryTimeout: retryTimeout);
        var domain = new Domain(new string('a', 100) + "!", validate: false);

        var action = () => rule.GetMatchRelevance(domain);

        action.Should().Throw<RegexDomainTimeoutException>().Which.Timeout.Should().Be(retryTimeout);
    }

    private static RegexDomain CreateRegexDomain(FakeMatcher matcher) => new("/pattern/", matcher.IsMatch, Timeout, RetryTimeout);

    /// <summary>
    /// Stands in for the regex engine: its first few evaluations time out, the rest return a fixed result.
    /// Makes the timeouts deterministic, so the tests do not depend on how fast the machine is.
    /// </summary>
    private sealed class FakeMatcher(int timeoutCount, bool isMatch = true, string timeoutOnlyForInput = null)
    {
        private int _remainingTimeoutCount = timeoutCount;

        public List<(string Input, TimeSpan Timeout)> Calls { get; } = [];

        public bool IsMatch(string input, TimeSpan timeout)
        {
            Calls.Add((input, timeout));

            if (_remainingTimeoutCount > 0 && (timeoutOnlyForInput == null || timeoutOnlyForInput == input))
            {
                _remainingTimeoutCount--;
                throw new RegexMatchTimeoutException(input, "pattern", timeout);
            }

            return isMatch;
        }
    }
}
