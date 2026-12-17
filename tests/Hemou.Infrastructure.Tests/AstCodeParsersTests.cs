using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.SoftwareKnowledge.Parsing;
using Hemou.Infrastructure.SoftwareKnowledge.Persistence;

namespace Hemou.Infrastructure.Tests;

public sealed class AstCodeParsersTests
{
    [Fact]
    public async Task RoslynCSharpAstParser_ExtractsSymbols_Fqns_Signatures_XmlDocs_AndLineRanges()
    {
        const string source = """
            namespace Hemou.Sample;

            /// <summary>Represents an order.</summary>
            public sealed record OrderDto(Guid Id);

            /// <summary>Order contract.</summary>
            public interface IOrderService
            {
                /// <summary>Places an order.</summary>
                Task PlaceAsync(OrderDto dto);
            }

            public enum OrderStatus
            {
                Pending,
                Confirmed
            }

            public struct Money
            {
                public decimal Amount { get; set; }
            }

            /// <summary>Handles orders.</summary>
            public sealed class OrderService : IOrderService
            {
                /// <summary>Initializes the service.</summary>
                public OrderService()
                {
                }

                /// <summary>Gets the service name.</summary>
                public string Name { get; } = "orders";

                /// <summary>Places an order asynchronously.</summary>
                public Task PlaceAsync(OrderDto dto)
                {
                    return Task.CompletedTask;
                }
            }
            """;

        var parser = new RoslynCSharpAstParser();
        Assert.True(parser.CanParse("csharp"));

        var result = await parser.ParseDetailedAsync("src/OrderService.cs", "csharp", source);
        Assert.False(result.HasErrors);

        var ns = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Namespace);
        Assert.Equal("Hemou.Sample", ns.FullyQualifiedName);

        var rec = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Record);
        Assert.Equal("Hemou.Sample.OrderDto", rec.FullyQualifiedName);
        Assert.Equal("Represents an order.", rec.DocComment);

        var iface = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Interface);
        Assert.Equal("Hemou.Sample.IOrderService", iface.FullyQualifiedName);

        var enumSym = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Enum);
        Assert.Equal("Hemou.Sample.OrderStatus", enumSym.FullyQualifiedName);

        var structSym = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Struct);
        Assert.Equal("Hemou.Sample.Money", structSym.FullyQualifiedName);

        var cls = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Class);
        Assert.Equal("Hemou.Sample.OrderService", cls.FullyQualifiedName);
        Assert.Equal("Handles orders.", cls.DocComment);
        Assert.Equal(25, cls.LineRange.StartLine);
        Assert.Equal(40, cls.LineRange.EndLine);

        var ctor = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Constructor);
        Assert.Equal("Hemou.Sample.OrderService.OrderService", ctor.FullyQualifiedName);
        Assert.Equal("public OrderService()", ctor.Signature);
        Assert.Equal("Initializes the service.", ctor.DocComment);

        var prop = result.Symbols.Single(s => s.FullyQualifiedName == "Hemou.Sample.OrderService.Name");
        Assert.Equal(SymbolKind.Property, prop.Kind);
        Assert.Equal("Gets the service name.", prop.DocComment);

        var method = result.Symbols.Single(s => s.FullyQualifiedName == "Hemou.Sample.OrderService.PlaceAsync");
        Assert.Equal(SymbolKind.Method, method.Kind);
        Assert.Equal("public Task PlaceAsync(OrderDto dto)", method.Signature);
        Assert.Equal("Places an order asynchronously.", method.DocComment);
        Assert.Equal(36, method.LineRange.StartLine);
        Assert.Equal(39, method.LineRange.EndLine);
    }

    [Fact]
    public async Task RoslynCSharpAstParser_MarksErrors_WhenSyntaxInvalid_WithoutThrowing()
    {
        const string invalidSource = """
            public class Broken
            {
                public void ValidMethod() { }
                public void BrokenMethod(
            }
            """;

        var parser = new RoslynCSharpAstParser();
        var result = await parser.ParseDetailedAsync("Broken.cs", "csharp", invalidSource);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Symbols, s => s.FullyQualifiedName == "Broken.ValidMethod");
    }

    [Fact]
    public async Task TreeSitterAstParser_ParsesTypeScript_AndTsx_WithJSDocAndExactLineRanges()
    {
        const string tsSource = """
            /** Billing interface */
            export interface IBilling {
              charge(amount: number): void;
            }

            /** Handles billing charges */
            export class BillingService {
              /** Charges the customer */
              charge(amount: number): boolean {
                return amount > 0;
              }
            }

            /** Helper function */
            export function formatCents(cents: number): string {
              return `${cents}`;
            }
            """;

        var parser = new TreeSitterAstParser();
        Assert.True(parser.CanParse("typescript"));

        var result = await parser.ParseDetailedAsync("src/billing.ts", "typescript", tsSource);
        Assert.False(result.HasErrors);

        var iface = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Interface);
        Assert.Equal("IBilling", iface.FullyQualifiedName);
        Assert.Equal("Billing interface", iface.DocComment);

        var cls = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Class);
        Assert.Equal("BillingService", cls.FullyQualifiedName);
        Assert.Equal("Handles billing charges", cls.DocComment);
        Assert.Equal(7, cls.LineRange.StartLine);
        Assert.Equal(12, cls.LineRange.EndLine);

        var method = result.Symbols.Single(s => s.FullyQualifiedName == "BillingService.charge");
        Assert.Equal(SymbolKind.Method, method.Kind);
        Assert.Equal("Charges the customer", method.DocComment);
        Assert.Contains("charge(amount: number): boolean", method.Signature, StringComparison.Ordinal);

        var fn = Assert.Single(result.Symbols, s => s.Kind == SymbolKind.Function);
        Assert.Equal("formatCents", fn.FullyQualifiedName);
        Assert.Equal("Helper function", fn.DocComment);

        const string tsxSource = "export function Badge() { return <span>ok</span>; }";
        var tsxResult = await parser.ParseDetailedAsync("src/Badge.tsx", "typescript", tsxSource);
        Assert.False(tsxResult.HasErrors);
        Assert.Contains(tsxResult.Symbols, s => s.Kind == SymbolKind.Function && s.FullyQualifiedName == "Badge");
    }

    [Fact]
    public async Task TreeSitterAstParser_ParsesJavaScript_Python_AndGo()
    {
        var parser = new TreeSitterAstParser();

        const string jsSource = """
            /** Sends a notification */
            function notify(user) {
              return user;
            }
            class Notifier {
              send(msg) { return msg; }
            }
            """;
        var jsResult = await parser.ParseDetailedAsync("notify.mjs", "javascript", jsSource);
        Assert.False(jsResult.HasErrors);
        Assert.Contains(jsResult.Symbols, s => s.Kind == SymbolKind.Function && s.FullyQualifiedName == "notify" && s.DocComment == "Sends a notification");
        Assert.Contains(jsResult.Symbols, s => s.Kind == SymbolKind.Method && s.FullyQualifiedName == "Notifier.send");

        const string pySource = """
            class Worker:
                '''Processes jobs.'''
                def run(self, job_id):
                    '''Runs a single job.'''
                    return job_id

            def health():
                return True
            """;
        var pyResult = await parser.ParseDetailedAsync("worker.py", "python", pySource);
        Assert.False(pyResult.HasErrors);
        var pyClass = Assert.Single(pyResult.Symbols, s => s.Kind == SymbolKind.Class);
        Assert.Equal("Worker", pyClass.FullyQualifiedName);
        Assert.Equal("Processes jobs.", pyClass.DocComment);

        var pyMethod = Assert.Single(pyResult.Symbols, s => s.Kind == SymbolKind.Method);
        Assert.Equal("Worker.run", pyMethod.FullyQualifiedName);
        Assert.Equal("Runs a single job.", pyMethod.DocComment);
        Assert.Equal(3, pyMethod.LineRange.StartLine);
        Assert.Equal(5, pyMethod.LineRange.EndLine);

        var pyFunc = Assert.Single(pyResult.Symbols, s => s.Kind == SymbolKind.Function);
        Assert.Equal("health", pyFunc.FullyQualifiedName);

        const string goSource = """
            package billing

            // Invoice represents a bill.
            type Invoice struct {
                ID string
            }

            // Total computes the total.
            func (inv *Invoice) Total() int {
                return 42
            }

            // Handle processes a request.
            func Handle(id int) error {
                return nil
            }
            """;
        var goResult = await parser.ParseDetailedAsync("invoice.go", "go", goSource);
        Assert.False(goResult.HasErrors);

        var goStruct = Assert.Single(goResult.Symbols, s => s.Kind == SymbolKind.Struct);
        Assert.Equal("billing.Invoice", goStruct.FullyQualifiedName);
        Assert.Equal("Invoice represents a bill.", goStruct.DocComment);

        var goMethod = Assert.Single(goResult.Symbols, s => s.Kind == SymbolKind.Method);
        Assert.Equal("billing.Invoice.Total", goMethod.FullyQualifiedName);
        Assert.Equal("Total computes the total.", goMethod.DocComment);

        var goFunc = Assert.Single(goResult.Symbols, s => s.Kind == SymbolKind.Function);
        Assert.Equal("billing.Handle", goFunc.FullyQualifiedName);
        Assert.Equal("Handle processes a request.", goFunc.DocComment);
    }

    [Fact]
    public async Task TreeSitterAstParser_MarksErrors_WhenSyntaxInvalid_AndRegistryReturnsNullForUnsupported()
    {
        var parser = new TreeSitterAstParser();
        var broken = await parser.ParseDetailedAsync("broken.ts", "typescript", "export function ok() { return 1; }\nclass Broken {");
        Assert.True(broken.HasErrors);
        Assert.Contains(broken.Symbols, s => s.FullyQualifiedName == "ok");

        var registry = new DefaultAstCodeParserRegistry([new RoslynCSharpAstParser(), parser]);
        Assert.NotNull(registry.Resolve("csharp"));
        Assert.NotNull(registry.Resolve("typescript"));
        Assert.Null(registry.Resolve("sql"));
        Assert.Null(registry.Resolve("xml"));
        Assert.Null(registry.Resolve("dockerfile"));
    }

    [Fact]
    public void CodeChunker_FormatsEmbeddingText_AndSplitsOversizedSymbolBodiesWithOverlap()
    {
        var lines = Enumerable.Range(1, 60).Select(i => $"    var x{i} = {i} * 123456789;").ToArray();
        var content = "public class Big {\n    public void Run() {\n" + string.Join('\n', lines) + "\n    }\n}";
        var symbols = new[]
        {
            new SymbolDescriptor(SymbolKind.Class, "Big", "public class Big", new LineRange(1, 64)),
            new SymbolDescriptor(SymbolKind.Method, "Big.Run", "public void Run()", new LineRange(2, 63))
        };

        var chunks = CodeChunker.Chunk("order-service", "src/Big.cs", content, symbols, targetTokens: 60, maxTokens: 100, overlapTokens: 15);
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c =>
        {
            Assert.StartsWith("order-service · src/Big.cs · public void Run()", c.Content, StringComparison.Ordinal);
            Assert.Equal("Big.Run", c.SymbolName);
            Assert.InRange(c.StartLine, 2, 63);
            Assert.InRange(c.EndLine, c.StartLine, 63);
        });
    }

    [Fact]
    public async Task CodeChunker_SplitsSingleOverlongLine_FromTreeSitterTypeScript_WithinMaxTokens()
    {
        const int maxTokens = 512;
        var source = "export function banner(): string {\n    return \"" + new string('x', 10_000) + "\";\n}\n";

        var parsed = await new TreeSitterAstParser().ParseDetailedAsync("src/banner.ts", "typescript", source);
        Assert.False(parsed.HasErrors);
        Assert.Contains(parsed.Symbols, s => s.FullyQualifiedName == "banner");

        var chunks = CodeChunker.Chunk("billing-service", "src/banner.ts", source, parsed.Symbols, targetTokens: 300, maxTokens: maxTokens, overlapTokens: 40);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c =>
        {
            Assert.InRange(c.TokenCount, 1, maxTokens);
            Assert.True(Math.Ceiling(c.Content.Length / 3.5) <= maxTokens);
            Assert.InRange(c.StartLine, 1, 3);
            Assert.InRange(c.EndLine, c.StartLine, 3);
        });
    }
}
