using System;
using System.Collections.Generic;
using System.Linq;
using Codartis.NsDepCop.Analysis.Messages;
using Codartis.NsDepCop.Config;
using Codartis.NsDepCop.Util;
using DotNet.Globbing;
using Microsoft.CodeAnalysis;

namespace Codartis.NsDepCop.Analysis.Implementation
{
    /// <summary>
    /// Abstract base class for dependency analyzers.
    /// </summary>
    public sealed class DependencyAnalyzer : IDependencyAnalyzer
    {
        private readonly IUpdateableConfigProvider _configProvider;
        private readonly MessageHandler _traceMessageHandler;
        private readonly ITypeDependencyEnumerator _typeDependencyEnumerator;
        private readonly object _configRefreshLock = new();

        private CachingTypeDependencyValidator _typeDependencyValidator;
        private IAnalyzerConfig _config;
        private Glob[] _sourcePathExclusionGlobs;

        public DependencyAnalyzer(
            IUpdateableConfigProvider configProvider,
            ITypeDependencyEnumerator typeDependencyEnumerator,
            MessageHandler traceMessageHandler)
        {
            _configProvider = configProvider ?? throw new ArgumentNullException(nameof(configProvider));
            _traceMessageHandler = traceMessageHandler;
            _typeDependencyEnumerator = typeDependencyEnumerator ?? throw new ArgumentNullException(nameof(typeDependencyEnumerator));
            UpdateConfig();
        }


        public AnalyzerConfigState ConfigState
        {
            get
            {
                lock (_configRefreshLock)
                {
                    return _configProvider.ConfigState;
                }
            }
        }

        public Exception ConfigException
        {
            get
            {
                lock (_configRefreshLock)
                {
                    return _configProvider.ConfigException;
                }
            }
        }

        public IAnalyzerConfig Config
        {
            get
            {
                lock (_configRefreshLock)
                {
                    return _configProvider.Config;
                }
            }
        }

        public IEnumerable<AnalyzerMessageBase> AnalyzeProject(
            IEnumerable<string> sourceFilePaths,
            IEnumerable<string> referencedAssemblyPaths)
        {
            if (sourceFilePaths == null) throw new ArgumentNullException(nameof(sourceFilePaths));
            if (referencedAssemblyPaths == null) throw new ArgumentNullException(nameof(referencedAssemblyPaths));

            if (GlobalSettings.IsToolDisabled())
                return new[] {new ToolDisabledMessage()};

            lock (_configRefreshLock)
            {
                return AnalyzeCore(
                    () => ValidateTypeDependencies(
                        () => _typeDependencyEnumerator.GetTypeDependencies(sourceFilePaths, referencedAssemblyPaths, _sourcePathExclusionGlobs))
                );
            }
        }

        public IEnumerable<AnalyzerMessageBase> AnalyzeSyntaxNode(SyntaxNode syntaxNode, SemanticModel semanticModel)
        {
            if (syntaxNode == null) throw new ArgumentNullException(nameof(syntaxNode));
            if (semanticModel == null) throw new ArgumentNullException(nameof(semanticModel));

            lock (_configRefreshLock)
            {
                return AnalyzeCore(
                    () => ValidateTypeDependencies(
                        () => _typeDependencyEnumerator.GetTypeDependencies(syntaxNode, semanticModel, _sourcePathExclusionGlobs))
                );
            }
        }

        public void RefreshConfig()
        {
            lock (_configRefreshLock)
            {
                _configProvider.RefreshConfig();
                UpdateConfig();
            }
        }

        private void UpdateConfig()
        {
            var oldConfig = _config;
            _config = _configProvider.Config;

            if (oldConfig == _config)
                return;

            _typeDependencyValidator = CreateTypeDependencyValidator();
            _sourcePathExclusionGlobs = _config.SourcePathExclusionPatterns.Select(Glob.Parse).ToArray();
        }

        private CachingTypeDependencyValidator CreateTypeDependencyValidator()
        {
            return _configProvider.ConfigState == AnalyzerConfigState.Enabled
                ? new CachingTypeDependencyValidator(_configProvider.Config, _traceMessageHandler)
                : null;
        }

        private IEnumerable<AnalyzerMessageBase> AnalyzeCore(Func<IEnumerable<AnalyzerMessageBase>> dependencyValidator)
        {
            return _configProvider.ConfigState switch
            {
                AnalyzerConfigState.NoConfig => new NoConfigFileMessage().ToEnumerable<AnalyzerMessageBase>(),
                AnalyzerConfigState.Disabled => new ConfigDisabledMessage().ToEnumerable<AnalyzerMessageBase>(),
                AnalyzerConfigState.ConfigError => new ConfigErrorMessage(_configProvider.ConfigException).ToEnumerable<AnalyzerMessageBase>(),
                AnalyzerConfigState.Enabled => dependencyValidator(),
                _ => throw new Exception($"Unexpected ConfigState: {_configProvider.ConfigState}")
            };

            // TODO: AutoLowerMaxIssueCount logic should be moved to NsDepCopAnalyzer to act at the end of a compilation.
            // This method is called multiple times during a compilation so we don't know the final issue count here
            //var finalIssueCount = GetInterlocked(ref issueCount);
            //if (config.AutoLowerMaxIssueCount && finalIssueCount < maxIssueCount)
            //    ConfigProvider.UpdateMaxIssueCount(finalIssueCount);
        }

        /// <summary>
        /// Returns a message for every dependency that is illegal or could not be checked.
        /// </summary>
        private IEnumerable<AnalyzerMessageBase> ValidateTypeDependencies(Func<IEnumerable<TypeDependency>> typeDependencyEnumerator)
        {
            var illegalDependencyCount = 0;

            foreach (var typeDependency in typeDependencyEnumerator())
            {
                var message = ValidateTypeDependency(typeDependency);
                if (message == null)
                    continue;

                yield return message;

                // One more than the maximum is returned so the caller can tell that the maximum was exceeded.
                if (message is IllegalDependencyMessage && ++illegalDependencyCount > _config.MaxIssueCount)
                    break;
            }

            _traceMessageHandler?.Invoke(GetCacheStatisticsMessage(_typeDependencyValidator));
        }

        /// <summary>
        /// Returns null if the dependency is allowed.
        /// </summary>
        private AnalyzerMessageBase ValidateTypeDependency(TypeDependency typeDependency)
        {
            try
            {
                var status = _typeDependencyValidator.IsAllowedDependency(typeDependency);

                return status.IsAllowed
                    ? null
                    : new IllegalDependencyMessage(typeDependency, status.AllowedTypeNames);
            }
            catch (RegexDomainTimeoutException e)
            {
                // Not known whether the dependency is allowed, so it is reported as not checked instead of guessing a verdict.
                return new RegexTimeoutMessage(e.Pattern, e.Input, e.Timeout);
            }
        }

        private static string GetCacheStatisticsMessage(ICacheStatisticsProvider i) =>
            $"Cache hits: {i.HitCount}, misses: {i.MissCount}, efficiency (hits/all): {i.EfficiencyPercent:P}";
    }
}