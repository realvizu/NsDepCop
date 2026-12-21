using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Codartis.NsDepCop.RoslynAnalyzer;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Codartis.NsDepCop.Test.RoslynAnalyzer
{
    /// <summary>
    /// End-to-end tests: run the analyzer in a real Roslyn compilation with a real config file and check the reported diagnostics.
    /// </summary>
    public sealed class NsDepCopAnalyzerTests : IDisposable
    {
        /// <summary>
        /// Evaluating the pattern "^(a+)+$" on this name needs about 2^60 backtracking steps,
        /// so it runs into the time limit no matter how fast the machine is.
        /// </summary>
        private static readonly string TooSlowToMatchName = new string('a', 60) + "X";

        private readonly string _projectFolder = Path.Combine(Path.GetTempPath(), "NsDepCopAnalyzerTests", Guid.NewGuid().ToString("N"));

        public NsDepCopAnalyzerTests() => Directory.CreateDirectory(_projectFolder);

        public void Dispose() => Directory.Delete(_projectFolder, recursive: true);

        [Fact]
        public void IllegalNamespaceDependency_ReportsNsDepCop01()
        {
            const string config = """<NsDepCopConfig InheritanceDepth="0" />""";
            const string source = "namespace A { class C1 { B.C2 _f; } } namespace B { class C2 { } }";

            var diagnostics = GetAnalyzerDiagnostics(config, source);

            diagnostics.Should().ContainSingle().Which.Id.Should().Be("NSDEPCOP01");
        }

        [Fact]
        public void RegexTimeoutInNamespaceRule_ReportsNsDepCop08_InsteadOfIllegalDependency()
        {
            const string config = """<NsDepCopConfig InheritanceDepth="0"><Allowed From="A" To="/^(a+)+$/" /></NsDepCopConfig>""";
            var source = $"namespace A {{ class C1 {{ {TooSlowToMatchName}.C2 _f; }} }} namespace {TooSlowToMatchName} {{ class C2 {{ }} }}";

            var diagnostics = GetAnalyzerDiagnostics(config, source);

            // Neither an illegal dependency (NSDEPCOP01) nor an analyzer crash (AD0001) is reported.
            var diagnostic = diagnostics.Should().ContainSingle().Which;
            diagnostic.Id.Should().Be("NSDEPCOP08");
            diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
            diagnostic.GetMessage().Should().Be(
                $"Regex pattern '/^(a+)+$/' timed out after 1000 ms when matching '{TooSlowToMatchName}', the dependency was not checked");
            diagnostic.Location.SourceSpan.Should().Be(new TextSpan(source.IndexOf("C2", StringComparison.Ordinal), 2));
        }

        [Fact]
        public void RegexTimeoutInAssemblyRule_ReportsNsDepCop08_InsteadOfIllegalAssemblyDependency()
        {
            const string config =
                """
                <NsDepCopConfig InheritanceDepth="0" CheckAssemblyDependencies="true">
                    <AllowedAssembly From="*" To="System.*" />
                    <AllowedAssembly From="*" To="/^(a+)+$/" />
                </NsDepCopConfig>
                """;
            var referencedAssembly = CSharpCompilation.Create(TooSlowToMatchName).ToMetadataReference();

            var diagnostics = GetAnalyzerDiagnostics(config, source: "", referencedAssembly);

            var diagnostic = diagnostics.Should().ContainSingle().Which;
            diagnostic.Id.Should().Be("NSDEPCOP08");
            diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
            diagnostic.GetMessage().Should().Contain("'/^(a+)+$/'").And.Contain($"'{TooSlowToMatchName}'");
            diagnostic.Location.Should().Be(Location.None);
        }

        private List<Diagnostic> GetAnalyzerDiagnostics(string config, string source, params MetadataReference[] references)
        {
            var configFilePath = Path.Combine(_projectFolder, "config.nsdepcop");
            File.WriteAllText(configFilePath, config);

            var compilation = CSharpCompilation.Create(
                "MyAssembly",
                [CSharpSyntaxTree.ParseText(source, path: Path.Combine(_projectFolder, "Source.cs"))],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), ..references],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            compilation.GetDiagnostics().Where(i => i.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

            var analyzerOptions = new AnalyzerOptions([new FileAdditionalText(configFilePath)]);

            return compilation
                .WithAnalyzers([new NsDepCopAnalyzer()], analyzerOptions)
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter().GetResult()
                .ToList();
        }

        private sealed class FileAdditionalText(string path) : AdditionalText
        {
            public override string Path { get; } = path;

            public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(File.ReadAllText(Path));
        }
    }
}
