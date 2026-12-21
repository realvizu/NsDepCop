using System;
using System.Collections.Generic;
using Codartis.NsDepCop.Analysis.Messages;
using Codartis.NsDepCop.Config;
using Codartis.NsDepCop.Util;
using Microsoft.CodeAnalysis;

namespace Codartis.NsDepCop.Analysis.Implementation
{
    public sealed class AssemblyDependencyAnalyzer : IAssemblyDependencyAnalyzer
    {
        private readonly IUpdateableConfigProvider _configProvider;
        private readonly object _configRefreshLock = new();

        private IAssemblyDependencyValidator _assemblyDependencyValidator;
        private IAnalyzerConfig _config;

        public AssemblyDependencyAnalyzer(
            IUpdateableConfigProvider configProvider)
        {
            _configProvider = configProvider ?? throw new ArgumentNullException(nameof(configProvider));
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
            AssemblyIdentity sourceAssembly,
            IReadOnlyList<AssemblyIdentity> referencedAssemblies)
        {
            if (sourceAssembly == null) throw new ArgumentNullException(nameof(sourceAssembly));
            if (referencedAssemblies == null) throw new ArgumentNullException(nameof(referencedAssemblies));

            if (GlobalSettings.IsToolDisabled())
                return [new ToolDisabledMessage()];

            lock (_configRefreshLock)
            {
                var assemblyDependencyEnumerable = GetAssemblyDependencies(sourceAssembly, referencedAssemblies);
                return AnalyzeCore(ValidateAssemblyDependencies(assemblyDependencyEnumerable));
            }
        }

        private IEnumerable<AssemblyDependency> GetAssemblyDependencies(AssemblyIdentity sourceAssembly, IReadOnlyList<AssemblyIdentity> referencedAssemblies)
        {
            foreach (AssemblyIdentity referencedAssembly in referencedAssemblies)
            {
                yield return new AssemblyDependency(sourceAssembly, referencedAssembly);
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

            _assemblyDependencyValidator = CreateTypeDependencyValidator();
        }

        private AssemblyDependencyValidator CreateTypeDependencyValidator()
        {
            return _configProvider.ConfigState == AnalyzerConfigState.Enabled
                ? new AssemblyDependencyValidator(_configProvider.Config)
                : null;
        }

        private IEnumerable<AnalyzerMessageBase> AnalyzeCore(IEnumerable<AnalyzerMessageBase> assemblyDependencyMessages)
        {
            return _configProvider.ConfigState switch
            {
                AnalyzerConfigState.NoConfig => new NoConfigFileMessage().ToEnumerable<AnalyzerMessageBase>(),
                AnalyzerConfigState.Disabled => new ConfigDisabledMessage().ToEnumerable<AnalyzerMessageBase>(),
                AnalyzerConfigState.ConfigError => new ConfigErrorMessage(_configProvider.ConfigException).ToEnumerable<AnalyzerMessageBase>(),
                AnalyzerConfigState.Enabled => _configProvider.Config.CheckAssemblyDependencies
                    ? assemblyDependencyMessages
                    : new ConfigDisabledMessage().ToEnumerable<AnalyzerMessageBase>(),
                _ => throw new Exception($"Unexpected ConfigState: {_configProvider.ConfigState}")
            };
        }

        /// <summary>
        /// Returns a message for every dependency that is illegal or could not be checked.
        /// </summary>
        private IEnumerable<AnalyzerMessageBase> ValidateAssemblyDependencies(IEnumerable<AssemblyDependency> assemblyDependencies)
        {
            foreach (AssemblyDependency assemblyDependency in assemblyDependencies)
            {
                var message = ValidateAssemblyDependency(assemblyDependency);
                if (message != null)
                    yield return message;
            }
        }

        /// <summary>
        /// Returns null if the dependency is allowed.
        /// </summary>
        private AnalyzerMessageBase ValidateAssemblyDependency(AssemblyDependency assemblyDependency)
        {
            try
            {
                DependencyStatus dependencyStatus = _assemblyDependencyValidator.IsDependencyAllowed(assemblyDependency);

                return dependencyStatus.IsAllowed
                    ? null
                    : new IllegalAssemblyDependencyMessage(assemblyDependency);
            }
            catch (RegexDomainTimeoutException e)
            {
                // Not known whether the dependency is allowed, so it is reported as not checked instead of guessing a verdict.
                return new RegexTimeoutMessage(e.Pattern, e.Input, e.Timeout);
            }
        }
    }
}