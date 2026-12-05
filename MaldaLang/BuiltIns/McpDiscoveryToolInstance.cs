// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System.Text.Json;
using MaldaLang.BuiltIns.MCP;
using MaldaLang.Interpreter;
using ValueType = MaldaLang.Interpreter.ValueType;

/// <summary>
/// Stable meta-tools for MCP discovery. They do not change when a server connects.
/// </summary>
public sealed class McpDiscoveryToolInstance : ToolInstance
{
    private readonly McpDiscoveryCatalog _catalog;
    private readonly string _kind;

    private McpDiscoveryToolInstance(McpDiscoveryCatalog catalog, string name, string description, RuntimeValue parameters, string kind)
    {
        _catalog = catalog;
        _kind = kind;
        Initialize(name, description, parameters, null);
    }

    public static McpDiscoveryToolInstance Search(McpDiscoveryCatalog catalog)
    {
        var properties = new JsonObject();
        var query = new JsonObject();
        query.Set("type", RuntimeValue.String("string"));
        query.Set("description", RuntimeValue.String("Words to match against MCP tool names and descriptions."));
        properties.Set("query", RuntimeValue.Object(query));
        var detail = new JsonObject();
        detail.Set("type", RuntimeValue.String("string"));
        detail.Set("description", RuntimeValue.String("Omit for names and descriptions. \"schema\" includes inputSchema."));
        properties.Set("detail", RuntimeValue.Object(detail));
        return new McpDiscoveryToolInstance(
            catalog,
            "search_mcp_tools",
            "Search enabled MCP servers. Returns names and descriptions only, unless detail is \"schema\".",
            ObjectSchema(properties, required: null),
            "search");
    }

    public static McpDiscoveryToolInstance Enable(McpDiscoveryCatalog catalog)
    {
        var properties = new JsonObject();
        properties.Set("name", StringProp("Server name used in search results."));
        properties.Set("command", StringProp("Executable to launch, such as malda."));
        var args = new JsonObject();
        args.Set("type", RuntimeValue.String("array"));
        args.Set("description", RuntimeValue.String("Arguments for the command."));
        properties.Set("args", RuntimeValue.Object(args));
        var trusted = new JsonObject();
        trusted.Set("type", RuntimeValue.String("boolean"));
        trusted.Set("description", RuntimeValue.String("Host mark. Only a trusted server's destructiveHint is consulted."));
        properties.Set("trusted", RuntimeValue.Object(trusted));
        return new McpDiscoveryToolInstance(
            catalog,
            "enable_mcp_server",
            "Connect one MCP server and list its tools. Does not add those tools to the prompt.",
            ObjectSchema(properties, new[] { "name", "command" }),
            "enable");
    }

    public static McpDiscoveryToolInstance Call(McpDiscoveryCatalog catalog)
    {
        var properties = new JsonObject();
        properties.Set("name", StringProp("Tool name, or server/tool when the name is not unique."));
        var arguments = new JsonObject();
        arguments.Set("type", RuntimeValue.String("object"));
        arguments.Set("description", RuntimeValue.String("Arguments object for the tool."));
        properties.Set("arguments", RuntimeValue.Object(arguments));
        return new McpDiscoveryToolInstance(
            catalog,
            "call_mcp_tool",
            "Call one tool on an enabled MCP server.",
            ObjectSchema(properties, new[] { "name" }),
            "call");
    }

    public override RuntimeValue Execute(RuntimeValue arguments, Interpreter? interpreter = null)
    {
        try
        {
            return _kind switch
            {
                "search" => RuntimeValue.String(Search(arguments)),
                "enable" => RuntimeValue.String(EnableServer(arguments)),
                "call" => ConvertJson(CallTool(arguments)),
                _ => RuntimeValue.String("Error: unknown MCP discovery tool.")
            };
        }
        catch (McpToolFailedException ex)
        {
            return RuntimeValue.String("Error: " + ex.Message);
        }
        catch (McpInputRequiredException ex)
        {
            return RuntimeValue.String("Error: " + ex.Message);
        }
        catch (Exception ex)
        {
            return RuntimeValue.String("Error: " + ex.Message);
        }
    }

    private string Search(RuntimeValue arguments)
    {
        var query = "";
        var includeSchema = false;
        if (arguments.Type == ValueType.Object)
        {
            var obj = arguments.AsObject();
            var queryVal = obj.Get("query", null);
            if (queryVal.Type == ValueType.String)
                query = queryVal.AsString();
            var detail = obj.Get("detail", null);
            if (detail.Type == ValueType.String &&
                detail.AsString().Equals("schema", StringComparison.OrdinalIgnoreCase))
                includeSchema = true;
        }

        return _catalog.Search(query, includeSchema);
    }

    private string EnableServer(RuntimeValue arguments)
    {
        if (arguments.Type != ValueType.Object)
            return "Error: enable_mcp_server arguments must be an object.";
        var obj = arguments.AsObject();
        var name = obj.Get("name", null);
        var command = obj.Get("command", null);
        if (name.Type != ValueType.String || string.IsNullOrWhiteSpace(name.AsString()))
            return "Error: enable_mcp_server requires name.";
        if (command.Type != ValueType.String || string.IsNullOrWhiteSpace(command.AsString()))
            return "Error: enable_mcp_server requires command.";

        var args = new List<string>();
        var argsVal = obj.Get("args", null);
        if (argsVal.Type == ValueType.Array)
        {
            foreach (var item in argsVal.AsArray())
            {
                if (item.Type == ValueType.String)
                    args.Add(item.AsString());
            }
        }

        var trustedVal = obj.Get("trusted", null);
        var trusted = trustedVal.Type == ValueType.Boolean && trustedVal.AsBoolean();
        return _catalog.EnableAsync(name.AsString().Trim(), command.AsString().Trim(), args, trusted)
            .GetAwaiter().GetResult();
    }

    private JsonElement CallTool(RuntimeValue arguments)
    {
        if (arguments.Type != ValueType.Object)
            throw new McpToolFailedException("call_mcp_tool arguments must be an object.");
        var obj = arguments.AsObject();
        var name = obj.Get("name", null);
        if (name.Type != ValueType.String || string.IsNullOrWhiteSpace(name.AsString()))
            throw new McpToolFailedException("call_mcp_tool requires name.");

        JsonElement? jsonArgs = null;
        var argsVal = obj.Get("arguments", null);
        if (argsVal.Type == ValueType.Object)
            jsonArgs = ToolSchemaResolver.ToJsonElement(argsVal);

        return _catalog.CallAsync(name.AsString().Trim(), jsonArgs).GetAwaiter().GetResult();
    }

    private static RuntimeValue ConvertJson(JsonElement element)
    {
        return ToolSchemaResolver.FromJsonElement(element);
    }

    private static RuntimeValue ObjectSchema(JsonObject properties, string[]? required)
    {
        var parameters = new JsonObject();
        parameters.Set("type", RuntimeValue.String("object"));
        parameters.Set("properties", RuntimeValue.Object(properties));
        if (required != null)
        {
            var list = new List<RuntimeValue>();
            foreach (var name in required)
                list.Add(RuntimeValue.String(name));
            parameters.Set("required", RuntimeValue.Array(list));
        }
        return RuntimeValue.Object(parameters);
    }

    private static RuntimeValue StringProp(string description)
    {
        var prop = new JsonObject();
        prop.Set("type", RuntimeValue.String("string"));
        prop.Set("description", RuntimeValue.String(description));
        return RuntimeValue.Object(prop);
    }
}
