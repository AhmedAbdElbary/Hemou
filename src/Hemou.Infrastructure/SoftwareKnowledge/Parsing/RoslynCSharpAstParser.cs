using System.Text.RegularExpressions;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SymbolKind = Hemou.Domain.SoftwareKnowledge.SymbolKind;

namespace Hemou.Infrastructure.SoftwareKnowledge.Parsing;

public sealed partial class RoslynCSharpAstParser : IAstCodeParser
{
    public bool CanParse(string language) =>
        !string.IsNullOrWhiteSpace(language) &&
        (language.Equals("csharp", StringComparison.OrdinalIgnoreCase) ||
         language.Equals("cs", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".cs", StringComparison.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<SymbolDescriptor>> ParseAsync(
        string relativePath,
        string language,
        string content,
        CancellationToken cancellationToken = default)
    {
        var result = await ParseDetailedAsync(relativePath, language, content, cancellationToken);
        return result.Symbols;
    }

    public Task<AstParseResult> ParseDetailedAsync(
        string relativePath,
        string language,
        string content,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(content))
            return Task.FromResult(new AstParseResult([], HasErrors: false));

        // Syntax-only parse: never compile, emit, or load assemblies from untrusted repositories.
        var tree = CSharpSyntaxTree.ParseText(
            content,
            new CSharpParseOptions(LanguageVersion.Preview),
            path: relativePath,
            cancellationToken: cancellationToken);

        var root = tree.GetCompilationUnitRoot(cancellationToken);
        var hasErrors = root.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error);
        var symbols = new List<SymbolDescriptor>();

        CollectMembers(root.Members, scopePrefix: null, symbols, cancellationToken);

        return Task.FromResult(new AstParseResult(symbols, hasErrors));
    }

    private static void CollectMembers(
        SyntaxList<MemberDeclarationSyntax> members,
        string? scopePrefix,
        List<SymbolDescriptor> symbols,
        CancellationToken cancellationToken)
    {
        foreach (var member in members)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (member)
            {
                case FileScopedNamespaceDeclarationSyntax fileNs:
                {
                    var nsName = fileNs.Name.ToString().Trim();
                    if (!string.IsNullOrEmpty(nsName))
                    {
                        var fqn = CombineFqn(scopePrefix, nsName);
                        symbols.Add(new SymbolDescriptor(
                            SymbolKind.Namespace,
                            fqn,
                            $"namespace {nsName}",
                            GetLineRange(fileNs),
                            ExtractXmlDocComment(fileNs)));
                        CollectMembers(fileNs.Members, fqn, symbols, cancellationToken);
                    }
                    break;
                }
                case NamespaceDeclarationSyntax ns:
                {
                    var nsName = ns.Name.ToString().Trim();
                    if (!string.IsNullOrEmpty(nsName))
                    {
                        var fqn = CombineFqn(scopePrefix, nsName);
                        symbols.Add(new SymbolDescriptor(
                            SymbolKind.Namespace,
                            fqn,
                            $"namespace {nsName}",
                            GetLineRange(ns),
                            ExtractXmlDocComment(ns)));
                        CollectMembers(ns.Members, fqn, symbols, cancellationToken);
                    }
                    break;
                }
                case TypeDeclarationSyntax typeDecl:
                {
                    var typeName = typeDecl.Identifier.ValueText;
                    if (string.IsNullOrWhiteSpace(typeName))
                        continue;

                    var kind = typeDecl switch
                    {
                        ClassDeclarationSyntax => SymbolKind.Class,
                        InterfaceDeclarationSyntax => SymbolKind.Interface,
                        StructDeclarationSyntax => SymbolKind.Struct,
                        RecordDeclarationSyntax => SymbolKind.Record,
                        _ => SymbolKind.Other
                    };

                    var fqn = CombineFqn(scopePrefix, typeName);
                    var sig = ExtractHeaderSignature(typeDecl, typeDecl.OpenBraceToken, typeDecl.SemicolonToken);
                    symbols.Add(new SymbolDescriptor(
                        kind,
                        fqn,
                        sig,
                        GetLineRange(typeDecl),
                        ExtractXmlDocComment(typeDecl)));

                    CollectMembers(typeDecl.Members, fqn, symbols, cancellationToken);
                    break;
                }
                case EnumDeclarationSyntax enumDecl:
                {
                    var enumName = enumDecl.Identifier.ValueText;
                    if (string.IsNullOrWhiteSpace(enumName))
                        continue;

                    var fqn = CombineFqn(scopePrefix, enumName);
                    var sig = ExtractHeaderSignature(enumDecl, enumDecl.OpenBraceToken, enumDecl.SemicolonToken);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Enum,
                        fqn,
                        sig,
                        GetLineRange(enumDecl),
                        ExtractXmlDocComment(enumDecl)));
                    break;
                }
                case MethodDeclarationSyntax methodDecl:
                {
                    var methodName = methodDecl.Identifier.ValueText;
                    if (string.IsNullOrWhiteSpace(methodName))
                        continue;

                    var fqn = CombineFqn(scopePrefix, methodName);
                    var bodyStart = methodDecl.Body?.OpenBraceToken
                        ?? methodDecl.ExpressionBody?.ArrowToken
                        ?? methodDecl.SemicolonToken;
                    var sig = ExtractHeaderSignature(methodDecl, bodyStart, methodDecl.SemicolonToken);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Method,
                        fqn,
                        sig,
                        GetLineRange(methodDecl),
                        ExtractXmlDocComment(methodDecl)));
                    break;
                }
                case ConstructorDeclarationSyntax ctorDecl:
                {
                    var ctorName = ctorDecl.Identifier.ValueText;
                    if (string.IsNullOrWhiteSpace(ctorName))
                        continue;

                    var fqn = CombineFqn(scopePrefix, ctorName);
                    var bodyStart = ctorDecl.Body?.OpenBraceToken
                        ?? ctorDecl.ExpressionBody?.ArrowToken
                        ?? ctorDecl.SemicolonToken;
                    var sig = ExtractHeaderSignature(ctorDecl, bodyStart, ctorDecl.SemicolonToken);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Constructor,
                        fqn,
                        sig,
                        GetLineRange(ctorDecl),
                        ExtractXmlDocComment(ctorDecl)));
                    break;
                }
                case PropertyDeclarationSyntax propDecl:
                {
                    var propName = propDecl.Identifier.ValueText;
                    if (string.IsNullOrWhiteSpace(propName))
                        continue;

                    var fqn = CombineFqn(scopePrefix, propName);
                    var bodyStart = propDecl.AccessorList?.OpenBraceToken
                        ?? propDecl.ExpressionBody?.ArrowToken
                        ?? propDecl.SemicolonToken;
                    var sig = ExtractHeaderSignature(propDecl, bodyStart, propDecl.SemicolonToken);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Property,
                        fqn,
                        sig,
                        GetLineRange(propDecl),
                        ExtractXmlDocComment(propDecl)));
                    break;
                }
            }
        }
    }

    private static string CombineFqn(string? prefix, string name) =>
        string.IsNullOrWhiteSpace(prefix) ? name : $"{prefix}.{name}";

    private static LineRange GetLineRange(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        var start = Math.Max(1, span.StartLinePosition.Line + 1);
        var end = Math.Max(start, span.EndLinePosition.Line + 1);
        return new LineRange(start, end);
    }

    private static string ExtractHeaderSignature(
        SyntaxNode node,
        SyntaxToken bodyBoundaryToken,
        SyntaxToken fallbackSemicolon)
    {
        var text = node.SyntaxTree.GetText();
        var start = node.SpanStart;
        var end = bodyBoundaryToken.RawKind != 0 && bodyBoundaryToken.SpanStart > start
            ? bodyBoundaryToken.SpanStart
            : fallbackSemicolon.RawKind != 0 && fallbackSemicolon.SpanStart > start
                ? fallbackSemicolon.SpanStart
                : node.Span.End;

        var raw = text.ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(start, end));
        var normalized = WhitespaceRegex().Replace(raw, " ").Trim();
        return string.IsNullOrEmpty(normalized) ? node.Kind().ToString() : normalized;
    }

    private static string? ExtractXmlDocComment(SyntaxNode node)
    {
        var trivia = node.GetLeadingTrivia();
        var lines = new List<string>();

        foreach (var item in trivia)
        {
            if (item.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                var raw = item.ToFullString();
                var cleaned = XmlTagRegex().Replace(raw, " ");
                foreach (var line in cleaned.Split('\n'))
                {
                    var trimmed = line.Trim().TrimStart('/').Trim();
                    if (!string.IsNullOrEmpty(trimmed))
                        lines.Add(trimmed);
                }
            }
        }

        if (lines.Count == 0)
            return null;

        var result = WhitespaceRegex().Replace(string.Join(" ", lines), " ").Trim();
        return string.IsNullOrEmpty(result) ? null : result;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex XmlTagRegex();
}
