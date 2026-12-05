// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns.MCP;

using System.Text;
using System.Text.Json;

public readonly record struct McpToolRow(string Server, string Name, string Description, string? SchemaText);

/// <summary>
/// Host-side catalog for <c>search_mcp_tools</c> / <c>enable_mcp_server</c> / <c>call_mcp_tool</c>.
/// Search text lists names and descriptions. Schemas are included only when requested.
/// </summary>
public sealed class McpDiscoveryCatalog
{
    private readonly Dictionary<string, MCPClient> _clients = new(StringComparer.Ordinal);

    public Func<string, string?>? Elicit { get; set; }

    public IReadOnlyCollection<string> Servers => _clients.Keys;

    public string Search(string query, bool includeSchema)
    {
        var rows = new List<McpToolRow>();
        foreach (var pair in _clients)
        {
            foreach (var tool in pair.Value.Tools)
            {
                rows.Add(new McpToolRow(
                    pair.Key,
                    tool.Name,
                    tool.Description,
                    includeSchema && tool.InputSchema.ValueKind != JsonValueKind.Undefined
                        ? tool.InputSchema.GetRawText()
                        : null));
            }
        }

        return FormatSearch(rows, query, includeSchema);
    }

    public static string FormatSearch(IReadOnlyList<McpToolRow> rows, string query, bool includeSchema)
    {
        var matches = new List<McpToolRow>();
        foreach (var row in rows)
        {
            if (Matches(row, query))
                matches.Add(row);
        }

        if (matches.Count == 0)
            return rows.Count == 0 ? "No MCP servers enabled." : "No matching MCP tools.";

        var sb = new StringBuilder();
        foreach (var row in matches.OrderBy(r => r.Server, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal))
        {
            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append(row.Server);
            sb.Append('/');
            sb.Append(row.Name);
            sb.Append(" — ");
            sb.Append(row.Description);
            if (includeSchema && !string.IsNullOrEmpty(row.SchemaText))
            {
                sb.Append('\n');
                sb.Append(row.SchemaText);
            }
        }

        return sb.ToString();
    }

    public async Task<string> EnableAsync(string name, string command, IReadOnlyList<string> args, bool trusted)
    {
        if (_clients.TryGetValue(name, out var existing))
        {
            if (!existing.IsToolsListFresh)
                await existing.DiscoverToolsAsync(force: true);
            return "enabled " + name;
        }

        var client = new MCPClient(name) { Elicit = Elicit };
        if (trusted)
            client.MarkTrusted();
        var connected = await client.ConnectAsync(command, args.ToList(), null);
        if (!connected)
            return "Error: failed to connect MCP server '" + name + "'.";
        _clients[name] = client;
        return "enabled " + name;
    }

    public async Task<JsonElement> CallAsync(string name, JsonElement? arguments)
    {
        var (server, tool) = Resolve(name);
        return await server.CallToolAsync(tool, arguments);
    }

    private (MCPClient Client, string Tool) Resolve(string name)
    {
        var slash = name.IndexOf('/');
        if (slash > 0 && slash < name.Length - 1)
        {
            var serverName = name.Substring(0, slash);
            var toolName = name.Substring(slash + 1);
            if (!_clients.TryGetValue(serverName, out var client))
                throw new McpToolFailedException($"MCP server '{serverName}' is not enabled.");
            return (client, toolName);
        }

        MCPClient? found = null;
        foreach (var client in _clients.Values)
        {
            if (client.Tools.Any(t => t.Name == name))
            {
                if (found != null)
                    throw new McpToolFailedException($"MCP tool '{name}' is on more than one server. Use server/tool.");
                found = client;
            }
        }

        if (found == null)
            throw new McpToolFailedException($"MCP tool '{name}' is not enabled. Call enable_mcp_server and search_mcp_tools first.");
        return (found, name);
    }

    private static bool Matches(McpToolRow row, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;
        return row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               row.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               row.Server.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}
