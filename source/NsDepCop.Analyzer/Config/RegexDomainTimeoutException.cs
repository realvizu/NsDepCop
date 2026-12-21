using System;

namespace Codartis.NsDepCop.Config
{
    /// <summary>
    /// Thrown when a regex domain specification could not be evaluated within its time limit,
    /// so it is not known whether the pattern matches the input.
    /// </summary>
    /// <remarks>
    /// This is deliberately an exception and not a match result: a timeout is neither a match nor a non-match,
    /// so it must not be turned into an allowed/disallowed verdict (or cached as one).
    /// </remarks>
    public sealed class RegexDomainTimeoutException : Exception
    {
        /// <summary>
        /// The regex domain specification as written in the config, including the delimiters.
        /// </summary>
        public string Pattern { get; }

        /// <summary>
        /// The namespace or assembly name that the pattern was matched against.
        /// </summary>
        public string Input { get; }

        /// <summary>
        /// The time limit that was exceeded.
        /// </summary>
        public TimeSpan Timeout { get; }

        public RegexDomainTimeoutException(string pattern, string input, TimeSpan timeout, Exception innerException = null)
            : base($"Regex pattern '{pattern}' timed out after {timeout.TotalMilliseconds:0} ms when matching '{input}'.", innerException)
        {
            Pattern = pattern;
            Input = input;
            Timeout = timeout;
        }
    }
}
