using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Fuaran.UI.Analyzers.Tests;

// Phase 314 — analyzer tests. Drives FuaranVeneerAnalyzer over source snippets and
// asserts the resulting diagnostics: positive + negative per rule.
internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    private static async Task<int> Main()
    {
        // ── FUARAN001 — NodeId uniqueness. ─────────────────────────────────────
        await ExpectDiagnostics(
            "FUARAN001 positive: duplicate id across a block",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M() {
                var a = Heading(new() { Id = "dup", Text = "x" });
                var b = Metric(new() { Id = "dup", Label = "y", Value = 1.0 });
            } }
            """,
            expected: new[] { "FUARAN001" });

        await ExpectDiagnostics(
            "FUARAN001 negative: unique ids",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M() {
                var a = Heading(new() { Id = "one", Text = "x" });
                var b = Metric(new() { Id = "two", Label = "y", Value = 1.0 });
            } }
            """,
            expected: Array.Empty<string>());

        // ── FUARAN010 — Binding.Query name resolution. ─────────────────────────
        const string manifest = """{ "queries": ["knownQuery"], "msgCases": [] }""";

        await ExpectDiagnostics(
            "FUARAN010 positive: query not in manifest",
            """
            using Fuaran.UI.CSharp;
            class C { void M() {
                var b = Binding.Query<double>("unknownQuery");
            } }
            """,
            expected: new[] { "FUARAN010" },
            manifestJson: manifest);

        await ExpectDiagnostics(
            "FUARAN010 negative: query in manifest",
            """
            using Fuaran.UI.CSharp;
            class C { void M() {
                var b = Binding.Query<double>("knownQuery");
            } }
            """,
            expected: Array.Empty<string>(),
            manifestJson: manifest);

        await ExpectDiagnostics(
            "FUARAN010 silent: no manifest wired",
            """
            using Fuaran.UI.CSharp;
            class C { void M() {
                var b = Binding.Query<double>("anythingGoes");
            } }
            """,
            expected: Array.Empty<string>());

        // ── FUARAN223 — constant-string NodeId inside loops / projections. ─────
        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside foreach loop",
            """
            using System.Collections.Generic;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(IEnumerable<string> rows) {
                var items = new List<FuaranNode>();
                foreach (var row in rows) {
                    items.Add(Button(new() { Id = "row-btn", Label = row }));
                }
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside for loop",
            """
            using System.Collections.Generic;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(int n) {
                var items = new List<FuaranNode>();
                for (int i = 0; i < n; i++) {
                    items.Add(Heading(new() { Id = "row-heading", Text = $"Item {i}" }));
                }
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside while loop",
            """
            using System.Collections.Generic;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(int n) {
                var items = new List<FuaranNode>();
                int i = 0;
                while (i < n) {
                    items.Add(Text(new() { Id = "row-text", Text = $"Line {i}" }));
                    i++;
                }
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside do-while loop",
            """
            using System.Collections.Generic;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(int n) {
                var items = new List<FuaranNode>();
                int i = 0;
                do {
                    items.Add(Text(new() { Id = "row-do", Text = $"Line {i}" }));
                    i++;
                } while (i < n);
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside Enumerable.Select lambda",
            """
            using System.Collections.Generic;
            using System.Linq;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(IEnumerable<string> rows) {
                var nodes = rows.Select(r => Button(new() { Id = "row-btn", Label = r })).ToList();
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside Enumerable.SelectMany lambda",
            """
            using System.Collections.Generic;
            using System.Linq;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(IEnumerable<string> rows) {
                var nodes = rows.SelectMany(r => new[] { Button(new() { Id = "row-btn", Label = r }) }).ToList();
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 positive: constant Id inside LINQ query expression",
            """
            using System.Collections.Generic;
            using System.Linq;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(IEnumerable<string> rows) {
                var nodes = (from r in rows select Button(new() { Id = "row-btn", Label = r })).ToList();
            } }
            """,
            expected: new[] { "FUARAN223" });

        await ExpectDiagnostics(
            "FUARAN223 negative: interpolated Id inside foreach / for / Select compiles cleanly",
            """
            using System.Collections.Generic;
            using System.Linq;
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(IReadOnlyList<string> rows) {
                var a = new List<FuaranNode>();
                foreach (var row in rows) {
                    a.Add(Button(new() { Id = $"row-btn-{row}", Label = row }));
                }
                for (int i = 0; i < rows.Count; i++) {
                    a.Add(Heading(new() { Id = "row-heading-" + i, Text = rows[i] }));
                }
                var b = rows.Select((r, idx) => Button(new() { Id = $"sel-btn-{idx}", Label = r })).ToList();
            } }
            """,
            expected: Array.Empty<string>());

        // ── FUARAN224 — unnamed interactive controls (Button / Link). ──────────
        await ExpectDiagnostics(
            "FUARAN224 positive: icon-only button with empty Label",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M() {
                var b = Button(new() { Id = "del-btn", Icon = "trash", Label = "" });
            } }
            """,
            expected: new[] { "FUARAN224" });

        await ExpectDiagnostics(
            "FUARAN224 positive: icon-only button with empty Label and Tooltip still raises FUARAN224",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M() {
                var b = Button(new() { Id = "del-btn", Icon = "trash", Label = "" }).WithTooltip("Delete item");
            } }
            """,
            expected: new[] { "FUARAN224" });

        await ExpectDiagnostics(
            "FUARAN224 positive: whitespace Label on PrimaryButton and Text.Literal(\"\") on Button",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M() {
                var a = PrimaryButton(new() { Id = "p-btn", Label = "   " });
                var b = Button(new() { Id = "lit-btn", Label = Fuaran.UI.CSharp.Text.Literal("") });
            } }
            """,
            expected: new[] { "FUARAN224", "FUARAN224" });

        await ExpectDiagnostics(
            "FUARAN224 positive: Link with empty Label even with Tooltip",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M() {
                var l = Link(new() { Id = "docs-link", Href = "https://example.com", Label = "" }).WithTooltip("Open docs");
            } }
            """,
            expected: new[] { "FUARAN224" });

        await ExpectDiagnostics(
            "FUARAN224 negative: named Button, bound Label, I18n Label, and named Link compile cleanly",
            """
            using Fuaran.UI.CSharp;
            using static Fuaran.UI.CSharp.Fuaran;
            class C { void M(string dynamicLabel) {
                var a = Button(new() { Id = "b1", Label = "Save" });
                var b = Button(new() { Id = "b2", Label = Fuaran.UI.CSharp.Text.I18n("action.save") });
                var c = Button(new() { Id = "b3", Label = Binding.Query<string>("saveLabel") });
                var d = Button(new() { Id = "b4", Label = dynamicLabel });
                var e = Link(new() { Id = "l1", Href = "https://example.com", Label = "Documentation" });
            } }
            """,
            expected: Array.Empty<string>());

        Console.WriteLine($"[analyzer-tests] {_passed} passed, {Failures.Count} failed.");
        foreach (var f in Failures)
        {
            Console.WriteLine($"  FAIL {f}");
        }

        return Failures.Count == 0 ? 0 : 1;
    }

    private static async Task ExpectDiagnostics(string name, string source, string[] expected, string? manifestJson = null)
    {
        var diagnostics = await RunAnalyzer(source, manifestJson);
        var ids = diagnostics.Select(d => d.Id).OrderBy(x => x).ToArray();
        var want = expected.OrderBy(x => x).ToArray();

        if (ids.SequenceEqual(want))
        {
            _passed++;
        }
        else
        {
            Failures.Add($"{name}: expected [{string.Join(",", want)}], got [{string.Join(",", ids)}]");
        }
    }

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzer(string source, string? manifestJson)
    {
        var references = ReferencePaths()
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToImmutableArray();

        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        // Guard: the snippet itself must compile, else the analysis is meaningless.
        var compileErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (compileErrors.Length > 0)
        {
            throw new InvalidOperationException("Test snippet failed to compile: " + string.Join("; ", compileErrors.Select(e => e.ToString())));
        }

        var additionalFiles = manifestJson is null
            ? ImmutableArray<AdditionalText>.Empty
            : ImmutableArray.Create<AdditionalText>(new InMemoryAdditionalText("fuaran-validator.manifest.json", manifestJson));

        var options = new AnalyzerOptions(additionalFiles);
        var withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new FuaranVeneerAnalyzer()),
            options);

        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
    }

    // Reference the whole trusted-platform-assembly set (framework) plus the veneer
    // + its F# deps, so a snippet using `Fuaran.UI.CSharp` resolves fully.
    private static IEnumerable<string> ReferencePaths()
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "";
        var paths = new HashSet<string>(tpa.Split(Path.PathSeparator).Where(p => p.Length > 0), StringComparer.OrdinalIgnoreCase)
        {
            typeof(global::Fuaran.UI.CSharp.FuaranNode).Assembly.Location,          // Fuaran.UI.CSharp
            typeof(global::Fuaran.UI.Types.NodeId).Assembly.Location,              // Fuaran.UI
            typeof(global::Microsoft.FSharp.Core.FSharpOption<int>).Assembly.Location, // FSharp.Core
        };

        return paths.Where(File.Exists);
    }
}

/// <summary>An in-memory <see cref="AdditionalText"/> for feeding the manifest to the analyzer.</summary>
internal sealed class InMemoryAdditionalText : AdditionalText
{
    private readonly SourceText _text;

    public InMemoryAdditionalText(string path, string content)
    {
        Path = path;
        _text = SourceText.From(content);
    }

    public override string Path { get; }

    public override SourceText GetText(System.Threading.CancellationToken cancellationToken = default) => _text;
}
