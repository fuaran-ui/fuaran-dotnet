using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Fuaran.UI.Analyzers;

/// <summary>
/// The compile-time gate for the Fuaran authoring veneer. Analyses the
/// language-neutral <see cref="IOperation"/> tree (so the same analyzer serves C#
/// and — once Phase 315 adds <c>LanguageNames.VisualBasic</c> below — VB), porting
/// the high-value F# validator rules to veneer call sites:
///
///   * FUARAN001 — NodeId uniqueness across a code block (op-target stability).
///   * FUARAN010 — Binding.Query names resolve against the manifest queries list.
///   * FUARAN223 — constant-string NodeId literal inside a loop or LINQ Select/SelectMany body.
///   * FUARAN224 — unnamed interactive Button / Link control lacking visible Label and Accessibility.Label.
///
/// Rules whose author-facing slot the veneer does not surface (FUARAN020
/// Action.Dispatch, FUARAN042 LocalBinding, FUARAN047/048 Tab headers/tags) have
/// no C# call site to walk — the veneer's handlers are wire-opaque no-ops and it
/// surfaces no local-binding / tab-header authoring — so they are intentionally
/// not emitted here (they would fire on nothing). They activate if/when those
/// slots gain an author surface; the manifest reader already carries MsgCases for
/// FUARAN020's future.
/// </summary>
// Phase 315 — LanguageNames.VisualBasic added: the IOperation rules are language-
// neutral by design, so they now serve a VB author who calls the C# FACTORIES
// directly (the VB XML-literal surface is checked separately by FuaranVbXmlAnalyzer).
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class FuaranVeneerAnalyzer : DiagnosticAnalyzer
{
    private const string FactoryContainer = "Fuaran.UI.CSharp.Fuaran";
    private const string NodeReturnType = "Fuaran.UI.CSharp.FuaranNode";
    private const string BindingContainer = "Fuaran.UI.CSharp.Binding";
    private const string TextContainer = "Fuaran.UI.CSharp.Text";

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(
            DiagnosticDescriptors.NodeIdUniqueness,
            DiagnosticDescriptors.QueryResolution,
            DiagnosticDescriptors.LoopConstantNodeId,
            DiagnosticDescriptors.UnnamedInteractiveControl);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

        context.RegisterCompilationStartAction(compStart =>
        {
            var manifest = Manifest.Load(compStart.Options);

            // FUARAN010 — Binding.Query name resolution (compilation-wide).
            // FUARAN223 — constant-string NodeId inside loop or LINQ Select/SelectMany projection.
            // FUARAN224 — unnamed interactive Button / Link controls (empty Label and unset Accessibility.Label).
            compStart.RegisterOperationAction(
                ctx =>
                {
                    var inv = (IInvocationOperation)ctx.Operation;
                    AnalyzeQuery(ctx, inv, manifest);
                    AnalyzeLoopConstantNodeId(ctx, inv);
                    AnalyzeUnnamedInteractiveControl(ctx, inv);
                },
                OperationKind.Invocation);

            // FUARAN001 — NodeId uniqueness, scoped to each code block (a tree proxy).
            compStart.RegisterOperationBlockStartAction(blockStart =>
            {
                var ids = new ConcurrentBag<(string Id, Location Loc)>();

                blockStart.RegisterOperationAction(
                    ctx =>
                    {
                        if (TryGetFactoryNodeId((IInvocationOperation)ctx.Operation, out var id, out var loc))
                        {
                            ids.Add((id, loc));
                        }
                    },
                    OperationKind.Invocation);

                blockStart.RegisterOperationBlockEndAction(blockEnd =>
                {
                    foreach (var group in ids.GroupBy(x => x.Id, System.StringComparer.Ordinal))
                    {
                        // The first occurrence is the "original"; every later one is a duplicate.
                        foreach (var dup in group.Skip(1))
                        {
                            blockEnd.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.NodeIdUniqueness, dup.Loc, dup.Id));
                        }
                    }
                });
            });
        });
    }

    private static void AnalyzeQuery(OperationAnalysisContext ctx, IInvocationOperation inv, Manifest manifest)
    {
        if (!manifest.Present)
        {
            return; // silent when no manifest is wired (matches the F# validator)
        }

        var m = inv.TargetMethod;
        if (m.Name != "Query" || m.ContainingType?.ToDisplayString() != BindingContainer)
        {
            return;
        }

        var nameArg = inv.Arguments.FirstOrDefault(a => a.Parameter?.Name == "name");
        if (nameArg?.Value.ConstantValue is { HasValue: true, Value: string qname }
            && !manifest.Queries.Contains(qname))
        {
            ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.QueryResolution, nameArg.Value.Syntax.GetLocation(), qname));
        }
    }

    private static void AnalyzeLoopConstantNodeId(OperationAnalysisContext ctx, IInvocationOperation inv)
    {
        if (!TryGetFactoryNodeId(inv, out var id, out var loc))
        {
            return;
        }

        if (IsInsideLoopOrProjection(inv))
        {
            ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.LoopConstantNodeId, loc, id));
        }
    }

    private static void AnalyzeUnnamedInteractiveControl(OperationAnalysisContext ctx, IInvocationOperation inv)
    {
        var m = inv.TargetMethod;
        if (m.ContainingType?.ToDisplayString() != FactoryContainer
            || m.ReturnType?.ToDisplayString() != NodeReturnType)
        {
            return;
        }

        string? controlKind = m.Name switch
        {
            "Button" or "PrimaryButton" or "SecondaryButton" or "TertiaryButton" or "DestructiveButton" => "Button",
            "Link" => "Link",
            _ => null,
        };

        if (controlKind is null)
        {
            return;
        }

        var creation = inv.Arguments
            .Select(a => Unwrap(a.Value))
            .OfType<IObjectCreationOperation>()
            .FirstOrDefault();

        if (creation is null)
        {
            return;
        }

        var initializers = creation.Initializer?.Initializers
            .OfType<ISimpleAssignmentOperation>()
            .ToArray()
            ?? System.Array.Empty<ISimpleAssignmentOperation>();

        var labelAssignment = initializers
            .FirstOrDefault(a => a.Target is IPropertyReferenceOperation { Property.Name: "Label" });

        // Missing Label (possible in VB object initializers) or statically empty/whitespace Label.
        if (labelAssignment is not null && !IsStaticallyEmptyText(labelAssignment.Value))
        {
            return;
        }

        // Honour explicit Accessibility.Label if present on the options object or fluent chain.
        // Tooltip (`WithTooltip`) maps to aria-describedby and NEVER satisfies an accessible name.
        if (HasExplicitAccessibilityLabel(initializers, inv))
        {
            return;
        }

        var idAssignment = initializers
            .FirstOrDefault(a => a.Target is IPropertyReferenceOperation { Property.Name: "Id" });

        var displayId = idAssignment?.Value.ConstantValue is { HasValue: true, Value: string idVal } && idVal.Length > 0
            ? idVal
            : m.Name;

        var reportLoc = labelAssignment?.Value.Syntax.GetLocation() ?? inv.Syntax.GetLocation();
        ctx.ReportDiagnostic(
            Diagnostic.Create(DiagnosticDescriptors.UnnamedInteractiveControl, reportLoc, controlKind, displayId));
    }

    /// <summary>
    /// True when <paramref name="op"/> is lexically enclosed in an <see cref="ILoopOperation"/>
    /// (<c>for</c>/<c>foreach</c>/<c>while</c>/<c>do</c>) or in a delegate passed to
    /// <c>Enumerable.Select</c> / <c>SelectMany</c> (including C#/VB query syntax).
    /// </summary>
    private static bool IsInsideLoopOrProjection(IOperation op)
    {
        for (var current = op.Parent; current is not null; current = current.Parent)
        {
            if (current is ILoopOperation)
            {
                return true;
            }

            if (current is IAnonymousFunctionOperation anon && IsProjectionDelegate(anon))
            {
                return true;
            }

            if (current is ILocalFunctionOperation)
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsProjectionDelegate(IAnonymousFunctionOperation anon)
    {
        var current = anon.Parent;
        while (current is IConversionOperation or IDelegateCreationOperation or IParenthesizedOperation)
        {
            current = current.Parent;
        }

        if (current is IArgumentOperation { Parent: IInvocationOperation call })
        {
            var name = call.TargetMethod.Name;
            return name == "Select" || name == "SelectMany";
        }

        return false;
    }

    private static bool IsStaticallyEmptyText(IOperation value)
    {
        var unwrapped = Unwrap(value);

        if (unwrapped is IDefaultValueOperation)
        {
            return true;
        }

        if (unwrapped.ConstantValue is { HasValue: true, Value: null })
        {
            return true;
        }

        if (unwrapped.ConstantValue is { HasValue: true, Value: string s })
        {
            return string.IsNullOrWhiteSpace(s);
        }

        if (unwrapped is IFieldReferenceOperation { Field: { Name: "Empty", ContainingType.SpecialType: SpecialType.System_String } })
        {
            return true;
        }

        if (unwrapped is IInvocationOperation inv
            && inv.TargetMethod.Name == "Literal"
            && inv.TargetMethod.ContainingType?.ToDisplayString() == TextContainer
            && inv.Arguments.Length == 1)
        {
            return IsStaticallyEmptyText(inv.Arguments[0].Value);
        }

        return false;
    }

    private static bool HasExplicitAccessibilityLabel(ISimpleAssignmentOperation[] initializers, IInvocationOperation factoryInv)
    {
        // Check options-level Accessibility.Label or AriaLabel if a surface exposes it.
        foreach (var assign in initializers)
        {
            if (assign.Target is not IPropertyReferenceOperation prop)
            {
                continue;
            }

            if (prop.Property.Name == "AriaLabel" && !IsStaticallyEmptyText(assign.Value))
            {
                return true;
            }

            if (prop.Property.Name == "Accessibility"
                && Unwrap(assign.Value) is IObjectCreationOperation a11yCreate
                && a11yCreate.Initializer is not null)
            {
                var a11yLabel = a11yCreate.Initializer.Initializers
                    .OfType<ISimpleAssignmentOperation>()
                    .FirstOrDefault(a => a.Target is IPropertyReferenceOperation { Property.Name: "Label" });

                if (a11yLabel is not null && !IsStaticallyEmptyText(a11yLabel.Value))
                {
                    return true;
                }
            }
        }

        // Walk fluent decorator calls on the returned FuaranNode (e.g. .WithTooltip(...) does NOT qualify).
        IOperation current = factoryInv;
        while (current.Parent is not null)
        {
            var parent = current.Parent;
            while (parent is IConversionOperation or IParenthesizedOperation)
            {
                current = parent;
                parent = parent.Parent;
            }

            if (parent is IInvocationOperation fluent
                && fluent.Instance is not null
                && ReferenceEquals(Unwrap(fluent.Instance), Unwrap(current))
                && fluent.TargetMethod.ReturnType?.ToDisplayString() == NodeReturnType)
            {
                var fluentName = fluent.TargetMethod.Name;
                if ((fluentName == "WithAccessibilityLabel" || fluentName == "WithAriaLabel")
                    && fluent.Arguments.Length >= 1
                    && !IsStaticallyEmptyText(fluent.Arguments[0].Value))
                {
                    return true;
                }

                if (fluentName == "WithAccessibility" && fluent.Arguments.Length >= 1)
                {
                    var arg = Unwrap(fluent.Arguments[0].Value);
                    if (arg is IObjectCreationOperation a11yCreate && a11yCreate.Initializer is not null)
                    {
                        var a11yLabel = a11yCreate.Initializer.Initializers
                            .OfType<ISimpleAssignmentOperation>()
                            .FirstOrDefault(a => a.Target is IPropertyReferenceOperation { Property.Name: "Label" });

                        if (a11yLabel is not null && !IsStaticallyEmptyText(a11yLabel.Value))
                        {
                            return true;
                        }
                    }
                }

                current = fluent;
                continue;
            }

            break;
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="op"/> is a veneer factory call (<c>Fuaran.X(new() { Id = "…" })</c>)
    /// with a constant-string <c>Id</c>; yields that id + the location of its literal.
    /// </summary>
    private static bool TryGetFactoryNodeId(IInvocationOperation op, out string id, out Location loc)
    {
        id = string.Empty;
        loc = Location.None;

        var m = op.TargetMethod;
        if (m.ContainingType?.ToDisplayString() != FactoryContainer
            || m.ReturnType?.ToDisplayString() != NodeReturnType)
        {
            return false;
        }

        // The single options argument carries the Id in its object initializer.
        var creation = op.Arguments
            .Select(a => Unwrap(a.Value))
            .OfType<IObjectCreationOperation>()
            .FirstOrDefault();

        var assignment = creation?.Initializer?.Initializers
            .OfType<ISimpleAssignmentOperation>()
            .FirstOrDefault(a => a.Target is IPropertyReferenceOperation { Property.Name: "Id" });

        if (assignment?.Value.ConstantValue is { HasValue: true, Value: string s })
        {
            id = s;
            loc = assignment.Value.Syntax.GetLocation();
            return true;
        }

        return false;
    }

    private static IOperation Unwrap(IOperation op)
    {
        while (op is IConversionOperation or IParenthesizedOperation)
        {
            op = op is IConversionOperation c ? c.Operand : ((IParenthesizedOperation)op).Operand;
        }

        return op;
    }
}
