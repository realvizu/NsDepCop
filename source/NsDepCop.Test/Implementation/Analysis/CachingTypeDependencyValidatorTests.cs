using Codartis.NsDepCop.Analysis.Implementation;
using Codartis.NsDepCop.Config;
using FluentAssertions;
using Xunit;

namespace Codartis.NsDepCop.Test.Implementation.Analysis
{
    public class CachingTypeDependencyValidatorTests
    {
        [Fact]
        public void NoRule_SameNamespaceIsAlwaysAllowed()
        {
            var ruleConfig = new DependencyRulesBuilder();

            var cachingTypeDependencyValidator = CreateCachingTypeDependencyValidator(ruleConfig);
            cachingTypeDependencyValidator.IsAllowedDependency("N", "C1", "N", "C2").Should().BeTrue();
        }

        [Fact]
        public void ValidatingATypeDependencyTwice_FirstCacheMissThenCacheHit()
        {
            var ruleConfig = new DependencyRulesBuilder();

            var cachingTypeDependencyValidator = CreateCachingTypeDependencyValidator(ruleConfig);

            cachingTypeDependencyValidator.IsAllowedDependency("N1", "C1", "N2", "C2").Should().BeFalse();
            cachingTypeDependencyValidator.MissCount.Should().Be(1);
            cachingTypeDependencyValidator.HitCount.Should().Be(0);

            cachingTypeDependencyValidator.IsAllowedDependency("N1", "C1", "N2", "C2").Should().BeFalse();
            cachingTypeDependencyValidator.MissCount.Should().Be(1);
            cachingTypeDependencyValidator.HitCount.Should().Be(1);
        }

        [Fact]
        public void RegexTimeout_IsNotCached_SameDependencyIsEvaluatedAgain()
        {
            var timesOutOnce = new TimeoutDomainSpecification(timeoutCount: 1);
            var ruleConfig = new DependencyRulesBuilder().AddAllowed(DomainSpecificationParser.Parse("*"), timesOutOnce);

            var cachingTypeDependencyValidator = CreateCachingTypeDependencyValidator(ruleConfig);

            var validate = () => cachingTypeDependencyValidator.IsAllowedDependency("N1", "C1", "N2", "C2");
            validate.Should().Throw<RegexDomainTimeoutException>();
            cachingTypeDependencyValidator.MissCount.Should().Be(0);
            cachingTypeDependencyValidator.HitCount.Should().Be(0);

            // The timeout was not stored as a verdict, so the rule is evaluated again and this time it gives the real result.
            var evaluationCountAfterTimeout = timesOutOnce.EvaluationCount;
            cachingTypeDependencyValidator.IsAllowedDependency("N1", "C1", "N2", "C2").Should().BeTrue();
            timesOutOnce.EvaluationCount.Should().BeGreaterThan(evaluationCountAfterTimeout);
            cachingTypeDependencyValidator.MissCount.Should().Be(1);
            cachingTypeDependencyValidator.HitCount.Should().Be(0);

            cachingTypeDependencyValidator.IsAllowedDependency("N1", "C1", "N2", "C2").Should().BeTrue();
            cachingTypeDependencyValidator.MissCount.Should().Be(1);
            cachingTypeDependencyValidator.HitCount.Should().Be(1);
        }

        private static CachingTypeDependencyValidator CreateCachingTypeDependencyValidator(IDependencyRules ruleConfig)
            => new CachingTypeDependencyValidator(ruleConfig, traceMessageHandler: null);
    }
}
