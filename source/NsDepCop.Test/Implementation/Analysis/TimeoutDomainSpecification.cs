using System;
using Codartis.NsDepCop.Config;

namespace Codartis.NsDepCop.Test.Implementation.Analysis
{
    /// <summary>
    /// A domain specification for unit testing that matches every domain
    /// but its first few evaluations fail with a timeout, like a regex that could not be evaluated in time.
    /// </summary>
    public sealed class TimeoutDomainSpecification : DomainSpecification
    {
        public const string Pattern = "/timeout/";
        public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

        private int _remainingTimeoutCount;

        public TimeoutDomainSpecification(int timeoutCount = int.MaxValue)
            : base(Pattern, validate: false, validator: null)
        {
            _remainingTimeoutCount = timeoutCount;
        }

        public int EvaluationCount { get; private set; }

        public override int GetMatchRelevance(Domain domain)
        {
            EvaluationCount++;

            if (_remainingTimeoutCount > 0)
            {
                _remainingTimeoutCount--;
                throw new RegexDomainTimeoutException(Pattern, domain.ToString(), Timeout);
            }

            return 1;
        }
    }
}
