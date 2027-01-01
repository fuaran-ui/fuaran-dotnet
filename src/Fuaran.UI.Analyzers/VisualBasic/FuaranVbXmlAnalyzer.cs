using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace Fuaran.UI.Analyzers.VisualBasic;

/// <summary>
/// The VB XML-literal compile-time gate. VB's baseline authoring surface is
/// runtime-translated (<c>FuaranXml.Translate</c>), so a typo'd element/attribute is
/// otherwise a runtime error — but Roslyn parses VB XML literals into syntax, so this
/// analyzer restores the safety at compile time:
///
///   * FUARAN150 — unknown element name (with a nearest-match suggestion);
///   * FUARAN151 — unknown attribute for the element's kind;
///   * FUARAN001 — duplicate NodeId across an XML-literal tree;
///   * FUARAN010 — a "$name" binding resolves against the manifest queries list;
///   * FUARAN117 — a "$state" value carries no state key;
///   * FUARAN223 — constant-string NodeId literal inside a VB loop or LINQ projection;
///   * FUARAN224 — unnamed interactive Button / Link control lacking visible label and Accessibility.Label.
///
/// Only literals whose OUTERMOST element is a Fuaran kind are analysed, so a non-Fuaran
/// VB XML literal is never touched.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.VisualBasic)]
public sealed class FuaranVbXmlAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(
            DiagnosticDescriptors.UnknownElement,
            DiagnosticDescriptors.UnknownAttribute,
            DiagnosticDescriptors.NodeIdUniqueness,
            DiagnosticDescriptors.QueryResolution,
            DiagnosticDescriptors.MalformedStateBinding,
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

            compStart.RegisterSyntaxNodeAction(
                ctx => AnalyzeElement(ctx, manifest),
                SyntaxKind.XmlElement,
                SyntaxKind.XmlEmptyElement);

            compStart.RegisterCodeBlockAction(AnalyzeBlockForDuplicateIds);
        });
    }

    private static void AnalyzeElement(SyntaxNodeAnalysisContext ctx, Manifest manifest)
    {
        if (!IsInsideFuaranLiteral(ctx.Node))
        {
            return;
        }

        var (nameNode, name) = ElementName(ctx.Node);
        if (name is null)
        {
            return;
        }

        // FUARAN150 — unknown element.
        if (!Vocabulary.IsKnownElement(name))
        {
            var suggestion = Vocabulary.Nearest(name);
            var hint = suggestion is null ? "" : $" — did you mean <{suggestion}>?";
            ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.UnknownElement, nameNode!.GetLocation(), name, hint));
            return; // no point attribute-checking an unknown element
        }

        var allowed = Vocabulary.Attributes.TryGetValue(name, out var set) ? set : null;
        var attrs = Attributes(ctx.Node).ToArray();
        string? constantId = null;
        XmlAttributeSyntax? idAttr = null;
        XmlAttributeSyntax? labelAttr = null;
        XmlAttributeSyntax? a11yLabelAttr = null;

        foreach (var attr in attrs)
        {
            var attrName = AttributeName(attr);
            if (attrName is null)
            {
                continue;
            }

            if (attrName == "id")
            {
                idAttr = attr;
                constantId = ConstantAttributeValue(attr);
            }
            else if (attrName == "label")
            {
                labelAttr = attr;
            }
            else if (attrName == "aria-label" || attrName == "accessibility-label")
            {
                a11yLabelAttr = attr;
            }

            // FUARAN151 — unknown attribute (only for enumerated elements, to avoid false positives).
            if (allowed is not null && !allowed.Contains(attrName))
            {
                ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.UnknownAttribute, attr.GetLocation(), attrName, name));
            }

            var value = AttributeValue(attr);

            // FUARAN117 / FUARAN010 — the two `$` binding spellings, discriminated
            // BEFORE the query check. A state binding names a StateStore key, which no
            // manifest lists, so running the query check over it would report every
            // valid state binding as an unresolved query.
            if (Vocabulary.IsStateBinding(value))
            {
                if (Vocabulary.StateBindingKey(value) is null)
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.MalformedStateBinding, attr.GetLocation(), value));
                }

                continue;
            }

            // FUARAN010 — a "$query" binding resolves against the manifest.
            if (manifest.Present && value is not null && value.StartsWith("$") && value.Length > 1)
            {
                var query = value.Substring(1);
                if (!manifest.Queries.Contains(query))
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.QueryResolution, attr.GetLocation(), query));
                }
            }
        }

        // FUARAN223 — constant-string NodeId literal inside a VB loop or LINQ projection.
        if (Vocabulary.Kinds.Contains(name)
            && idAttr is not null
            && constantId is { Length: > 0 }
            && IsInsideVbLoopOrProjection(ctx.Node))
        {
            ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.LoopConstantNodeId, idAttr.GetLocation(), constantId));
        }

        // FUARAN224 — unnamed interactive Button / Link control (Tooltip maps to aria-describedby, never aria-label).
        if (name == "Button" || name == "Link")
        {
            var labelMissingOrEmpty = labelAttr is null || IsStaticallyEmptyXmlAttribute(labelAttr);
            var hasA11yLabel = a11yLabelAttr is not null && !IsStaticallyEmptyXmlAttribute(a11yLabelAttr);
            if (labelMissingOrEmpty && !hasA11yLabel)
            {
                var displayId = constantId is { Length: > 0 } ? constantId : name;
                var loc = labelAttr is not null ? labelAttr.GetLocation() : nameNode!.GetLocation();
                ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.UnnamedInteractiveControl, loc, name, displayId));
            }
        }
    }

    private static void AnalyzeBlockForDuplicateIds(CodeBlockAnalysisContext ctx)
    {
        // Group id occurrences per outermost Fuaran XML literal in this block.
        var roots = ctx.CodeBlock.DescendantNodesAndSelf()
            .Where(n => n.IsKind(SyntaxKind.XmlElement) || n.IsKind(SyntaxKind.XmlEmptyElement))
            .Where(IsFuaranRoot);

        foreach (var root in roots)
        {
            var ids = new List<(string Id, Location Loc)>();
            foreach (var el in root.DescendantNodesAndSelf().Where(n => n.IsKind(SyntaxKind.XmlElement) || n.IsKind(SyntaxKind.XmlEmptyElement)))
            {
                var (_, name) = ElementName(el);
                if (name is null || !Vocabulary.Kinds.Contains(name))
                {
                    continue;
                }

                foreach (var attr in Attributes(el))
                {
                    if (AttributeName(attr) == "id" && AttributeValue(attr) is { Length: > 0 } id)
                    {
                        ids.Add((id, attr.GetLocation()));
                    }
                }
            }

            foreach (var group in ids.GroupBy(x => x.Id, System.StringComparer.Ordinal))
            {
                foreach (var dup in group.Skip(1))
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.NodeIdUniqueness, dup.Loc, dup.Id));
                }
            }
        }
    }

    // ── Syntax helpers (handle both <X>…</X> and self-closing <X/>) ─────────────

    private static bool IsFuaranRoot(SyntaxNode el)
    {
        // A Fuaran root is an XML element whose parent is not itself an XML element and whose name is a kind.
        if (el.Parent is not null && (el.Parent.IsKind(SyntaxKind.XmlElement) || el.Parent.IsKind(SyntaxKind.XmlEmptyElement)))
        {
            return false;
        }

        var (_, name) = ElementName(el);
        return name is not null && Vocabulary.Kinds.Contains(name);
    }

    private static bool IsInsideFuaranLiteral(SyntaxNode el)
    {
        SyntaxNode? current = el;
        while (current is not null)
        {
            if ((current.IsKind(SyntaxKind.XmlElement) || current.IsKind(SyntaxKind.XmlEmptyElement)) && IsFuaranRoot(current))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    private static (XmlNodeSyntax? NameNode, string? Name) ElementName(SyntaxNode el)
    {
        XmlNodeSyntax? nameNode = el switch
        {
            XmlElementSyntax e => e.StartTag.Name,
            XmlEmptyElementSyntax e => e.Name,
            _ => null,
        };
        return (nameNode, (nameNode as XmlNameSyntax)?.LocalName.ValueText);
    }

    private static IEnumerable<XmlAttributeSyntax> Attributes(SyntaxNode el)
    {
        var list = el switch
        {
            XmlElementSyntax e => e.StartTag.Attributes,
            XmlEmptyElementSyntax e => e.Attributes,
            _ => default,
        };
        return list.OfType<XmlAttributeSyntax>();
    }

    private static string? AttributeName(XmlAttributeSyntax attr) =>
        (attr.Name as XmlNameSyntax)?.LocalName.ValueText;

    private static string? AttributeValue(XmlAttributeSyntax attr) =>
        attr.Value is XmlStringSyntax s ? string.Concat(s.TextTokens.Select(t => t.ValueText)) : null;

    /// <summary>
    /// Constant string value of an XML attribute — either a literal <c>attr="…"</c> or
    /// an embedded expression containing a single string literal (<c>attr=&lt;%= "…" %&gt;</c>).
    /// Dynamic expressions (concatenation, interpolation, variables) return <c>null</c>.
    /// </summary>
    private static string? ConstantAttributeValue(XmlAttributeSyntax attr)
    {
        if (attr.Value is XmlStringSyntax s)
        {
            return string.Concat(s.TextTokens.Select(t => t.ValueText));
        }

        if (attr.Value is XmlEmbeddedExpressionSyntax embedded)
        {
            var expr = UnwrapParentheses(embedded.Expression);
            if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
            {
                return lit.Token.ValueText;
            }
        }

        return null;
    }

    private static bool IsStaticallyEmptyXmlAttribute(XmlAttributeSyntax attr)
    {
        if (attr.Value is XmlStringSyntax s)
        {
            var text = string.Concat(s.TextTokens.Select(t => t.ValueText));
            return string.IsNullOrWhiteSpace(text);
        }

        if (attr.Value is XmlEmbeddedExpressionSyntax embedded)
        {
            var expr = UnwrapParentheses(embedded.Expression);
            if (expr is LiteralExpressionSyntax lit)
            {
                if (lit.IsKind(SyntaxKind.NothingLiteralExpression))
                {
                    return true;
                }

                if (lit.IsKind(SyntaxKind.StringLiteralExpression))
                {
                    return string.IsNullOrWhiteSpace(lit.Token.ValueText);
                }
            }

            if (expr is MemberAccessExpressionSyntax member
                && string.Equals(member.Name.Identifier.ValueText, "Empty", System.StringComparison.OrdinalIgnoreCase)
                && member.Expression is IdentifierNameSyntax idName
                && string.Equals(idName.Identifier.ValueText, "String", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax p)
        {
            expr = p.Expression;
        }

        return expr;
    }

    private static bool IsInsideVbLoopOrProjection(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is ForBlockSyntax
                or ForEachBlockSyntax
                or WhileBlockSyntax
                or DoLoopBlockSyntax
                or QueryExpressionSyntax)
            {
                return true;
            }

            if (current is LambdaExpressionSyntax lambda && IsVbProjectionLambda(lambda))
            {
                return true;
            }

            if (current is MethodBlockBaseSyntax or TypeBlockSyntax)
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsVbProjectionLambda(LambdaExpressionSyntax lambda)
    {
        SyntaxNode? current = lambda.Parent;
        while (current is ParenthesizedExpressionSyntax)
        {
            current = current.Parent;
        }

        if (current is ArgumentSyntax arg
            && arg.Parent is ArgumentListSyntax argList
            && argList.Parent is InvocationExpressionSyntax inv)
        {
            var targetName = inv.Expression switch
            {
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                IdentifierNameSyntax id => id.Identifier.ValueText,
                _ => null,
            };

            return string.Equals(targetName, "Select", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(targetName, "SelectMany", System.StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
