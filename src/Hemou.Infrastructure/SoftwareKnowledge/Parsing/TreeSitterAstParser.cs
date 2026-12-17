using System.Text.RegularExpressions;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using TreeSitter;

namespace Hemou.Infrastructure.SoftwareKnowledge.Parsing;

public sealed partial class TreeSitterAstParser : IAstCodeParser
{
    public bool CanParse(string language) =>
        !string.IsNullOrWhiteSpace(language) &&
        (language.Equals("typescript", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".ts", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".tsx", StringComparison.OrdinalIgnoreCase) ||
         language.Equals("javascript", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".js", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".jsx", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".mjs", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".cjs", StringComparison.OrdinalIgnoreCase) ||
         language.Equals("python", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".py", StringComparison.OrdinalIgnoreCase) ||
         language.Equals("go", StringComparison.OrdinalIgnoreCase) ||
         language.Equals(".go", StringComparison.OrdinalIgnoreCase));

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
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(content))
            return Task.FromResult(new AstParseResult([], HasErrors: false));

        var grammarName = ResolveGrammarName(relativePath, language);
        if (grammarName is null)
            return Task.FromResult(new AstParseResult([], HasErrors: false));

        using var tsLanguage = new Language(grammarName);
        using var parser = new Parser(tsLanguage);
        using var tree = parser.Parse(content);

        if (tree is null)
            return Task.FromResult(new AstParseResult([], HasErrors: true));

        var root = tree.RootNode;
        var hasErrors = root.HasError;
        var symbols = new List<SymbolDescriptor>();

        switch (grammarName)
        {
            case "TypeScript":
            case "TSX":
            case "JavaScript":
                ExtractTsJs(root, scopePrefix: null, symbols, cancellationToken);
                break;
            case "Python":
                ExtractPython(root, scopePrefix: null, isInsideClass: false, symbols, cancellationToken);
                break;
            case "Go":
                var pkg = FindGoPackageName(root);
                ExtractGo(root, pkg, symbols, cancellationToken);
                break;
        }

        return Task.FromResult(new AstParseResult(symbols, hasErrors));
    }

    private static string? ResolveGrammarName(string relativePath, string language)
    {
        if (language.Equals(".tsx", StringComparison.OrdinalIgnoreCase) ||
            (language.Equals("typescript", StringComparison.OrdinalIgnoreCase) &&
             relativePath.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)))
        {
            return "TSX";
        }

        if (language.Equals("typescript", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".ts", StringComparison.OrdinalIgnoreCase))
        {
            return "TypeScript";
        }

        if (language.Equals("javascript", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".js", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".jsx", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".mjs", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".cjs", StringComparison.OrdinalIgnoreCase))
        {
            return "JavaScript";
        }

        if (language.Equals("python", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".py", StringComparison.OrdinalIgnoreCase))
        {
            return "Python";
        }

        if (language.Equals("go", StringComparison.OrdinalIgnoreCase) ||
            language.Equals(".go", StringComparison.OrdinalIgnoreCase))
        {
            return "Go";
        }

        return null;
    }

    private static void ExtractTsJs(
        Node node,
        string? scopePrefix,
        List<SymbolDescriptor> symbols,
        CancellationToken cancellationToken)
    {
        foreach (var child in node.NamedChildren)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (child.Type)
            {
                case "export_statement":
                    ExtractTsJs(child, scopePrefix, symbols, cancellationToken);
                    break;

                case "class_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Class,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));

                    if (body is not null)
                        ExtractTsJs(body, fqn, symbols, cancellationToken);
                    break;
                }

                case "interface_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Interface,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));

                    if (body is not null)
                        ExtractTsJs(body, fqn, symbols, cancellationToken);
                    break;
                }

                case "enum_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Enum,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }

                case "type_alias_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(scopePrefix, name);
                    var sig = CollapseWhitespace(child.Text);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.TypeAlias,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }

                case "function_declaration":
                case "generator_function_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Function,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }

                case "method_definition":
                case "method_signature":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var kind = string.Equals(name, "constructor", StringComparison.Ordinal)
                        ? SymbolKind.Constructor
                        : SymbolKind.Method;
                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        kind,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }
            }
        }
    }

    private static void ExtractPython(
        Node node,
        string? scopePrefix,
        bool isInsideClass,
        List<SymbolDescriptor> symbols,
        CancellationToken cancellationToken)
    {
        foreach (var child in node.NamedChildren)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (child.Type)
            {
                case "decorated_definition":
                    ExtractPython(child, scopePrefix, isInsideClass, symbols, cancellationToken);
                    break;

                case "class_definition":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body).TrimEnd(':').Trim();
                    var doc = ExtractPythonDocstring(body);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Class,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));

                    if (body is not null)
                        ExtractPython(body, fqn, isInsideClass: true, symbols, cancellationToken);
                    break;
                }

                case "function_definition":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var kind = isInsideClass ? SymbolKind.Method : SymbolKind.Function;
                    var fqn = CombineFqn(scopePrefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body).TrimEnd(':').Trim();
                    var doc = ExtractPythonDocstring(body);
                    symbols.Add(new SymbolDescriptor(
                        kind,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }
            }
        }
    }

    private static void ExtractGo(
        Node root,
        string? packageName,
        List<SymbolDescriptor> symbols,
        CancellationToken cancellationToken)
    {
        foreach (var child in root.NamedChildren)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (child.Type)
            {
                case "function_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var fqn = CombineFqn(packageName, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Function,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }

                case "method_declaration":
                {
                    var name = GetIdentifierName(child);
                    if (string.IsNullOrWhiteSpace(name))
                        break;

                    var receiverType = ExtractGoReceiverType(child.GetChildForField("receiver"));
                    var prefix = string.IsNullOrWhiteSpace(receiverType)
                        ? packageName
                        : CombineFqn(packageName, receiverType);
                    var fqn = CombineFqn(prefix, name);
                    var body = child.GetChildForField("body");
                    var sig = ExtractSignature(child, body);
                    var doc = ExtractPrecedingSlashComment(child);
                    symbols.Add(new SymbolDescriptor(
                        SymbolKind.Method,
                        fqn,
                        sig,
                        GetLineRange(child),
                        doc));
                    break;
                }

                case "type_declaration":
                {
                    var doc = ExtractPrecedingSlashComment(child);
                    foreach (var spec in child.NamedChildren.Where(c => c.Type == "type_spec"))
                    {
                        var name = GetIdentifierName(spec);
                        if (string.IsNullOrWhiteSpace(name))
                            continue;

                        var typeNode = spec.GetChildForField("type");
                        var kind = typeNode?.Type switch
                        {
                            "struct_type" => SymbolKind.Struct,
                            "interface_type" => SymbolKind.Interface,
                            _ => SymbolKind.TypeAlias
                        };

                        var fqn = CombineFqn(packageName, name);
                        var sig = ExtractSignature(spec, typeNode);
                        if (string.IsNullOrWhiteSpace(sig))
                            sig = $"type {name}";
                        else if (!sig.StartsWith("type ", StringComparison.Ordinal))
                            sig = $"type {sig}";

                        symbols.Add(new SymbolDescriptor(
                            kind,
                            fqn,
                            sig,
                            GetLineRange(spec),
                            doc ?? ExtractPrecedingSlashComment(spec)));
                    }
                    break;
                }
            }
        }
    }

    private static string? FindGoPackageName(Node root)
    {
        var pkgClause = root.NamedChildren.FirstOrDefault(c => c.Type == "package_clause");
        if (pkgClause is null)
            return null;

        var pkgId = pkgClause.NamedChildren.FirstOrDefault(c => c.Type == "package_identifier");
        return pkgId?.Text.Trim();
    }

    private static string? ExtractGoReceiverType(Node? receiver)
    {
        if (receiver is null)
            return null;

        var text = receiver.Text;
        var match = GoReceiverTypeRegex().Match(text);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? GetIdentifierName(Node node)
    {
        var nameNode = node.GetChildForField("name");
        if (nameNode is not null && !string.IsNullOrWhiteSpace(nameNode.Text))
            return nameNode.Text.Trim();

        return node.NamedChildren
            .FirstOrDefault(c => c.Type is "identifier" or "type_identifier" or "property_identifier" or "field_identifier")
            ?.Text.Trim();
    }

    private static string ExtractSignature(Node declNode, Node? bodyNode)
    {
        var raw = declNode.Text;
        if (bodyNode is not null)
        {
            var offset = bodyNode.StartIndex - declNode.StartIndex;
            if (offset > 0 && offset <= raw.Length)
                raw = raw[..offset];
        }

        var collapsed = CollapseWhitespace(raw);
        return string.IsNullOrEmpty(collapsed) ? declNode.Type : collapsed;
    }

    private static string CollapseWhitespace(string value) =>
        WhitespaceRegex().Replace(value, " ").Trim();

    private static string CombineFqn(string? prefix, string name) =>
        string.IsNullOrWhiteSpace(prefix) ? name : $"{prefix}.{name}";

    private static LineRange GetLineRange(Node node)
    {
        var start = Math.Max(1, node.StartPosition.Row + 1);
        var end = Math.Max(start, node.EndPosition.Row + 1);
        return new LineRange(start, end);
    }

    private static string? ExtractPrecedingSlashComment(Node node)
    {
        var target = node.Parent?.Type == "export_statement" ? node.Parent : node;
        var parent = target.Parent;
        if (parent is null)
            return null;

        var siblings = parent.NamedChildren;
        var targetIndex = -1;
        for (var i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].StartIndex == target.StartIndex && siblings[i].EndIndex == target.EndIndex)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex <= 0)
            return null;

        var comments = new List<string>();
        var currentTarget = target;
        for (var i = targetIndex - 1; i >= 0; i--)
        {
            var prev = siblings[i];
            if (prev.Type != "comment")
                break;

            if (prev.EndPosition.Row + 1 < currentTarget.StartPosition.Row && comments.Count == 0)
                break;

            comments.Add(CleanSlashComment(prev.Text));
            currentTarget = prev;
        }

        if (comments.Count == 0)
            return null;

        comments.Reverse();
        var joined = CollapseWhitespace(string.Join(" ", comments.Where(c => !string.IsNullOrWhiteSpace(c))));
        return string.IsNullOrEmpty(joined) ? null : joined;
    }

    private static string CleanSlashComment(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("/**", StringComparison.Ordinal))
        {
            trimmed = trimmed[3..];
            if (trimmed.EndsWith("*/", StringComparison.Ordinal))
                trimmed = trimmed[..^2];

            var lines = trimmed.Split('\n')
                .Select(l => l.Trim().TrimStart('*').Trim())
                .Where(l => !string.IsNullOrEmpty(l));
            return string.Join(" ", lines);
        }

        if (trimmed.StartsWith("/*", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..];
            if (trimmed.EndsWith("*/", StringComparison.Ordinal))
                trimmed = trimmed[..^2];
            return trimmed.Trim();
        }

        return trimmed.TrimStart('/').Trim();
    }

    private static string? ExtractPythonDocstring(Node? bodyNode)
    {
        if (bodyNode is null)
            return null;

        var firstStmt = bodyNode.NamedChildren.FirstOrDefault();
        if (firstStmt is null)
            return null;

        var strNode = firstStmt.Type == "string"
            ? firstStmt
            : firstStmt.Type == "expression_statement"
                ? firstStmt.NamedChildren.FirstOrDefault(c => c.Type == "string")
                : null;
        if (strNode is null)
            return null;

        var raw = strNode.Text.Trim();
        if (raw.StartsWith("\"\"\"", StringComparison.Ordinal) && raw.EndsWith("\"\"\"", StringComparison.Ordinal) && raw.Length >= 6)
            raw = raw[3..^3];
        else if (raw.StartsWith("'''", StringComparison.Ordinal) && raw.EndsWith("'''", StringComparison.Ordinal) && raw.Length >= 6)
            raw = raw[3..^3];
        else if ((raw.StartsWith('"') && raw.EndsWith('"')) || (raw.StartsWith('\'') && raw.EndsWith('\'')))
            raw = raw[1..^1];

        var cleaned = CollapseWhitespace(raw);
        return string.IsNullOrEmpty(cleaned) ? null : cleaned;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_]*)\s*\)$")]
    private static partial Regex GoReceiverTypeRegex();
}
