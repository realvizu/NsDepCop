using System;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Codartis.NsDepCop.Config;

/// <summary>
/// Represents a domain specification with a regular expression pattern.
/// The given pattern must follow the dotnet regex specification found at:
/// https://learn.microsoft.com/en-us/dotnet/standard/base-types/regular-expression-language-quick-reference
/// </summary>
/// <remarks>
/// This class provides functionality to define a domain using a regular expression
/// and supports validation and matching of other domains against the specified pattern.
/// </remarks>
public sealed class RegexDomain : DomainSpecification
{
    public const string Delimiter = "/";

    private static readonly TimeSpan DefaultRegexTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The time limit of the second attempt that is made when the first one times out.
    /// </summary>
    /// <remarks>
    /// The regex timeout measures wall-clock time, so the first, short limit can be exceeded by a pattern that is cheap to evaluate
    /// if the thread is stalled (eg. garbage collection or a starved build machine). The second, long limit tells those apart
    /// from the patterns that are really too slow.
    /// </remarks>
    private static readonly TimeSpan DefaultRegexRetryTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// After a pattern timed out this many times for an input (each time with a retry) it is not evaluated for that input anymore.
    /// </summary>
    /// <remarks>
    /// A timeout is not cached as a result, so without this limit a pattern that is really too slow for an input
    /// would use up its whole time limit at every occurrence of that input.
    /// </remarks>
    private const int MaxTimeoutCountPerInput = 2;

    private readonly Regex _regex;
    private readonly RegexOptions _regexOptions;
    private readonly TimeSpan _regexTimeout;
    private readonly TimeSpan _regexRetryTimeout;
    private readonly ConcurrentDictionary<string, int> _timeoutCountByInput = new();

    /// <summary>
    /// Tells whether the pattern matches an input, evaluated with the given time limit.
    /// Throws <see cref="RegexMatchTimeoutException"/> if the time limit is exceeded.
    /// </summary>
    /// <remarks>
    /// Replaced only in unit tests, to simulate timeouts without depending on how fast the machine is.
    /// </remarks>
    private readonly Func<string, TimeSpan, bool> _isMatch;

    public RegexDomain(
        string value,
        bool validate = true,
        RegexUsageMode regexUsageMode = RegexUsageMode.Instance,
        RegexCompilationMode regexCompilationMode = RegexCompilationMode.Interpreted,
        TimeSpan? regexTimeout = null,
        TimeSpan? regexRetryTimeout = null)
        : base(value, validate, IsValid)
    {
        _regexTimeout = regexTimeout ?? DefaultRegexTimeout;
        _regexRetryTimeout = regexRetryTimeout ?? DefaultRegexRetryTimeout;
        if (_regexRetryTimeout < _regexTimeout)
            _regexRetryTimeout = _regexTimeout;

        _regexOptions = RegexOptions.Singleline;

        if (regexCompilationMode == RegexCompilationMode.Compiled)
            _regexOptions |= RegexOptions.Compiled;

        if (regexUsageMode == RegexUsageMode.Instance)
            _regex = new Regex(Normalize(Value), _regexOptions, _regexTimeout);

        _isMatch = IsMatchByRegex;
    }

    /// <summary>
    /// Initializes a new instance that evaluates the pattern with the given delegate instead of the regex engine. For unit tests.
    /// </summary>
    internal RegexDomain(string value, Func<string, TimeSpan, bool> isMatch, TimeSpan? regexTimeout = null, TimeSpan? regexRetryTimeout = null)
        : this(value, regexTimeout: regexTimeout, regexRetryTimeout: regexRetryTimeout)
    {
        _isMatch = isMatch ?? throw new ArgumentNullException(nameof(isMatch));
    }

    /// <inheritdoc />
    /// <exception cref="RegexDomainTimeoutException">
    /// The pattern could not be evaluated within the time limit, so it is not known whether it matches.
    /// </exception>
    public override int GetMatchRelevance(Domain domain)
    {
        var input = domain.ToString();

        if (_timeoutCountByInput.TryGetValue(input, out var timeoutCount) && timeoutCount >= MaxTimeoutCountPerInput)
            throw new RegexDomainTimeoutException(Value, input, _regexRetryTimeout);

        try
        {
            return _isMatch(input, _regexTimeout) ? 1 : 0;
        }
        catch (RegexMatchTimeoutException)
        {
            return IsMatchWithRetryTimeout(input) ? 1 : 0;
        }
    }

    private bool IsMatchWithRetryTimeout(string input)
    {
        try
        {
            return _isMatch(input, _regexRetryTimeout);
        }
        catch (RegexMatchTimeoutException e)
        {
            _timeoutCountByInput.AddOrUpdate(input, 1, (_, count) => count + 1);
            throw new RegexDomainTimeoutException(Value, input, _regexRetryTimeout, e);
        }
    }

    private bool IsMatchByRegex(string input, TimeSpan timeout)
    {
        // The regex instance can be used only with the timeout that it was created with.
        return _regex != null && timeout == _regexTimeout
            ? _regex.IsMatch(input)
            : Regex.IsMatch(input, Normalize(Value), _regexOptions, timeout);
    }

    private static bool IsValid(string domainAsString)
    {
        if (!domainAsString.StartsWith(Delimiter, StringComparison.Ordinal)
            || !domainAsString.EndsWith(Delimiter, StringComparison.Ordinal))
        {
            return false;
        }

        var normalizedDomainAsString = Normalize(domainAsString);
        if (string.IsNullOrWhiteSpace(normalizedDomainAsString))
            return false;

        try
        {
            _ = new Regex(normalizedDomainAsString);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string Normalize(string domainAsString)
        => domainAsString.Trim(Delimiter.ToCharArray());
}
