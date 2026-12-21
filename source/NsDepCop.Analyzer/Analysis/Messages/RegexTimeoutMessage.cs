using System;

namespace Codartis.NsDepCop.Analysis.Messages
{
    /// <summary>
    /// A message saying that a dependency could not be checked because evaluating a regex rule timed out.
    /// </summary>
    public sealed class RegexTimeoutMessage : AnalyzerMessageBase
    {
        /// <summary>
        /// The regex pattern as written in the config.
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

        public RegexTimeoutMessage(string pattern, string input, TimeSpan timeout)
        {
            Pattern = pattern;
            Input = input;
            Timeout = timeout;
        }
    }
}
