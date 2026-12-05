// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using System.Text.Json;
using MaldaLang.BuiltIns;
using MaldaLang.BuiltIns.MCP;
using MaldaLang.Compiler;
using MaldaLang.Interpreter;
using MaldaLang.Parser.AST.Statements;
using Xunit;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class McpProtocol2026Tests : TestBase
{
    private const string ModernMeta =
        "{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"," +
        "\"io.modelcontextprotocol/clientInfo\":{\"name\":\"probe\",\"version\":\"1\"}," +
        "\"io.modelcontextprotocol/clientCapabilities\":{}}}";

    [Fact]
    public void Discover_AdvertisesModernAndLegacyVersions()
    {
        var handler = Handler("""
            @MCPTool("add", "Adds")
            function add(a, b) { return a; }
            """);
        var response = handler.HandleRequest(Request("server/discover", ModernMeta));
        Assert.Null(response.Error);
        var result = response.Result!.Value;
        Assert.Equal("complete", result.GetProperty("resultType").GetString());
        Assert.Equal("malda", result.GetProperty("_meta").GetProperty("io.modelcontextprotocol/serverInfo").GetProperty("name").GetString());
        var versions = result.GetProperty("supportedVersions").EnumerateArray().Select(v => v.GetString()).ToList();
        Assert.Contains("2026-07-28", versions);
        Assert.Contains("2024-11-05", versions);
        Assert.Equal(McpProtocol.ListTtlMs, result.GetProperty("ttlMs").GetInt32());
        Assert.Equal("public", result.GetProperty("cacheScope").GetString());
    }

    [Fact]
    public void ToolsList_WithoutInitialize_IsEmptyUntilDiscoverRuns()
    {
        var handler = Handler("""
            @MCPTool("zeta", "Z")
            function zeta() { return "z"; }
            @MCPTool("alpha", "A")
            function alpha() { return "a"; }
            """);
        var response = handler.HandleRequest(Request("tools/list", ModernMeta));
        var tools = response.Result!.Value.GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal(2, tools.Count);
        Assert.Equal("alpha", tools[0].GetProperty("name").GetString());
        Assert.Equal("zeta", tools[1].GetProperty("name").GetString());
        Assert.Equal("complete", response.Result.Value.GetProperty("resultType").GetString());
        Assert.True(response.Result.Value.TryGetProperty("ttlMs", out _));

        var again = handler.HandleRequest(Request("tools/list", ModernMeta));
        var names = again.Result!.Value.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
        Assert.Equal(new[] { "alpha", "zeta" }, names);
    }

    [Fact]
    public void Initialize_LegacyEchoesVersionWithoutResultType()
    {
        var handler = Handler("""
            @MCPTool("add", "Adds")
            function add(a, b) { return a; }
            """);
        var response = handler.HandleRequest(Request("initialize", "{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{},\"clientInfo\":{\"name\":\"c\",\"version\":\"1\"}}"));
        Assert.Null(response.Error);
        var result = response.Result!.Value;
        Assert.Equal("2024-11-05", result.GetProperty("protocolVersion").GetString());
        Assert.Equal("malda", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.False(result.TryGetProperty("resultType", out _));

        var list = handler.HandleRequest(Request("tools/list", null));
        Assert.False(list.Result!.Value.TryGetProperty("resultType", out _));
        Assert.Equal("add", list.Result.Value.GetProperty("tools")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void Initialize_ModernVersionIsRejected()
    {
        var handler = Handler("""
            @MCPTool("add", "Adds")
            function add(a, b) { return a; }
            """);
        var response = handler.HandleRequest(Request("initialize", "{\"protocolVersion\":\"2026-07-28\"}"));
        Assert.NotNull(response.Error);
        Assert.Equal(McpProtocol.UnsupportedProtocolVersion, response.Error!.Code);
        Assert.Equal("2026-07-28", response.Error.Data!.Value.GetProperty("requested").GetString());
        Assert.Contains("2025-11-25", response.Error.Data.Value.GetProperty("supported").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public void UnknownVersion_ReturnsSupportedList()
    {
        var handler = Handler("""
            @MCPTool("add", "Adds")
            function add(a, b) { return a; }
            """);
        var response = handler.HandleRequest(Request("tools/list", "{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"1900-01-01\"}}"));
        Assert.Equal(McpProtocol.UnsupportedProtocolVersion, response.Error!.Code);
        Assert.Equal("1900-01-01", response.Error.Data!.Value.GetProperty("requested").GetString());
    }

    [Fact]
    public void EmptyTool_SetsAdditionalPropertiesFalse()
    {
        var handler = Handler("""
            @MCPTool("ping", "P")
            function ping() { return "ok"; }
            """);
        var list = handler.HandleRequest(Request("tools/list", ModernMeta));
        var schema = list.Result!.Value.GetProperty("tools")[0].GetProperty("inputSchema");
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void ToolsCall_ModernIncludesStructuredContent()
    {
        var handler = Handler("""
            schema AddArgs { a: int; b: int; }
            schema AddResult { sum: int; }
            @MCPTool("add", "Adds", "AddArgs", "AddResult")
            function add(a, b) {
                return dict { "sum": int(a) + int(b) };
            }
            """);
        var response = handler.HandleRequest(Request("tools/call", CallArgs("add")));
        Assert.Null(response.Error);
        var result = response.Result!.Value;
        Assert.Equal("complete", result.GetProperty("resultType").GetString());
        Assert.False(result.GetProperty("isError").GetBoolean());
        Assert.Equal(3, result.GetProperty("structuredContent").GetProperty("sum").GetInt32());
    }

    [Fact]
    public void ToolsCall_OutputSchemaMismatch_IsError()
    {
        var handler = Handler("""
            schema AddArgs { a: int; b: int; }
            schema AddResult { sum: int; }
            @MCPTool("add", "Adds", "AddArgs", "AddResult")
            function add(a, b) { return "nope"; }
            """);
        var response = handler.HandleRequest(Request("tools/call", CallArgs("add")));
        Assert.True(response.Result!.Value.GetProperty("isError").GetBoolean());
        Assert.False(response.Result.Value.TryGetProperty("structuredContent", out _));
    }

    [Fact]
    public void IsError_IsNotSuccess_AndMissingResultTypeIsComplete()
    {
        using var errorDoc = JsonDocument.Parse("{\"content\":[{\"type\":\"text\",\"text\":\"bad args\"}],\"isError\":true}");
        var error = McpCallResults.Parse(errorDoc.RootElement);
        Assert.True(error.IsError);
        Assert.Equal("bad args", error.ErrorText);
        Assert.Throws<McpToolFailedException>(() => McpCallResults.EnsureComplete(error, "add", hasUser: true));

        using var oldDoc = JsonDocument.Parse("{\"content\":[{\"type\":\"text\",\"text\":\"ok\"}]}");
        var old = McpCallResults.Parse(oldDoc.RootElement);
        Assert.Equal("complete", old.ResultType);
        Assert.False(old.IsError);
    }

    [Fact]
    public void InputRequired_WithoutUser_Fails()
    {
        using var doc = JsonDocument.Parse("{\"resultType\":\"input_required\",\"inputRequests\":{\"confirm\":{\"method\":\"elicitation/create\",\"params\":{\"message\":\"Go on?\"}}}}");
        var call = McpCallResults.Parse(doc.RootElement);
        var ex = Assert.Throws<McpInputRequiredException>(() => McpCallResults.EnsureComplete(call, "add", hasUser: false));
        Assert.Contains("no user", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DestructiveHint_IsIgnoredUnlessTheServerIsTrusted()
    {
        McpCallResults.EnsureDestructiveAllowed(trusted: false, destructiveHint: true, "drop", elicit: null);
        var ex = Assert.Throws<McpInputRequiredException>(() =>
            McpCallResults.EnsureDestructiveAllowed(trusted: true, destructiveHint: true, "drop", elicit: null));
        Assert.Contains("destructive", ex.Message, StringComparison.Ordinal);
        McpCallResults.EnsureDestructiveAllowed(trusted: true, destructiveHint: null, "drop", elicit: null);
    }

    [Fact]
    public void Search_OmitsSchemaUntilRequested()
    {
        var rows = new List<McpToolRow>
        {
            new("notes", "read_note", "Reads a note", "{\"type\":\"object\",\"properties\":{\"path\":{\"type\":\"string\"}}}")
        };
        var brief = McpDiscoveryCatalog.FormatSearch(rows, "note", includeSchema: false);
        Assert.Contains("notes/read_note", brief, StringComparison.Ordinal);
        Assert.Contains("Reads a note", brief, StringComparison.Ordinal);
        Assert.DoesNotContain("inputSchema", brief, StringComparison.Ordinal);
        Assert.DoesNotContain("properties", brief, StringComparison.Ordinal);

        var full = McpDiscoveryCatalog.FormatSearch(rows, "note", includeSchema: true);
        Assert.Contains("properties", full, StringComparison.Ordinal);
    }

    [Fact]
    public void AddMcpDiscoveryTools_RegistersStableNamesOnly()
    {
        var agent = new AgentInstance();
        agent.Initialize("Host", "host", "You connect MCP servers.", null, null, null, null);
        agent.AddMcpDiscoveryTools();
        var names = agent.RegisteredToolNames();
        Assert.Equal(new[] { "search_mcp_tools", "enable_mcp_server", "call_mcp_tool" }, names);
        agent.AddMcpDiscoveryTools();
        Assert.Equal(3, agent.RegisteredToolNames().Count);
    }

    [Fact]
    public void FourthArgument_IsQuotedInCsharpEmit()
    {
        var statements = Parse("""
            schema AddArgs { a: int; b: int; }
            schema AddResult { sum: int; }
            @MCPTool("add", "Adds", AddArgs, AddResult)
            function add(a, b) { return a; }
            """);
        var csharp = new CSharpTranspiler().Transpile(statements);
        Assert.Contains("\"AddResult\"", csharp, StringComparison.Ordinal);
        Assert.Contains("MCPToolAttribute", csharp, StringComparison.Ordinal);
    }

    private static MCPProtocolHandler Handler(string source)
    {
        SchemaRegistry.ClearForTesting();
        SumTypeRegistry.ClearForTesting();
        ToolRegistry.Instance.ClearUserDefinedTools();
        var statements = Parse(source);
        var interpreter = new Interpreter.Interpreter();
        interpreter.InterpretAsync(statements).GetAwaiter().GetResult();
        return new MCPProtocolHandler(interpreter);
    }

    private static List<Statement> Parse(string source)
    {
        var lexer = new Lexer(source);
        var parser = new Parser.Parser(lexer.Tokenize());
        var statements = parser.Parse();
        if (parser.Errors.Count > 0)
            throw new Exception(string.Join(System.Environment.NewLine, parser.Errors.Select(e => e.Message)));
        return statements;
    }

    private static string CallArgs(string name) =>
        "{\"name\":\"" + name + "\",\"arguments\":{\"a\":1,\"b\":2}," +
        "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"," +
        "\"io.modelcontextprotocol/clientInfo\":{\"name\":\"probe\",\"version\":\"1\"}," +
        "\"io.modelcontextprotocol/clientCapabilities\":{}}}";

    private static JsonRpcRequest Request(string method, string? paramsJson)
    {
        JsonElement? parameters = null;
        if (paramsJson != null)
        {
            using var doc = JsonDocument.Parse(paramsJson);
            parameters = doc.RootElement.Clone();
        }

        return new JsonRpcRequest
        {
            Method = method,
            Id = "1",
            Params = parameters
        };
    }
}
