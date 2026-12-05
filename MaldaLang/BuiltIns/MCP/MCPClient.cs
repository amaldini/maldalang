// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns.MCP;

using System.Text.Json;
using System.Collections.Generic;

public class MCPToolInfo
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public JsonElement InputSchema { get; set; }
    public JsonElement? OutputSchema { get; set; }
    /// <summary>Explicit <c>destructiveHint</c> from the server. Absent stays null.</summary>
    public bool? DestructiveHint { get; set; }
}

public class MCPClient : IDisposable
{
    private readonly MCPClientStdioTransport _transport;
    private readonly string _serverName;
    private bool _initialized = false;
    private bool _modern = false;
    private readonly List<MCPToolInfo> _tools = new();
    private string? _command;
    private List<string>? _args;
    private Dictionary<string, string>? _env;

    public string ServerName => _serverName;
    public bool IsConnected => _transport.IsRunning && _initialized;
    public bool IsModern => _modern;
    public bool IsTrusted { get; private set; }
    public IReadOnlyList<MCPToolInfo> Tools => _tools.AsReadOnly();
    public int? ToolsListTtlMs { get; private set; }
    public string? ToolsListCacheScope { get; private set; }
    public DateTime? ToolsListedUtc { get; private set; }

    /// <summary>
    /// Host callback for one <c>input_required</c> round and for a trusted
    /// server's explicit <c>destructiveHint</c>. Null means a batch session.
    /// </summary>
    public Func<string, string?>? Elicit { get; set; }

    public bool IsToolsListFresh
    {
        get
        {
            if (!ToolsListedUtc.HasValue || !ToolsListTtlMs.HasValue || ToolsListTtlMs.Value <= 0)
                return false;
            return DateTime.UtcNow - ToolsListedUtc.Value < TimeSpan.FromMilliseconds(ToolsListTtlMs.Value);
        }
    }

    public MCPClient(string serverName)
    {
        _serverName = serverName;
        _transport = new MCPClientStdioTransport();
    }

    public void MarkTrusted() => IsTrusted = true;

    public async Task<bool> ConnectAsync(string command, List<string> args, Dictionary<string, string>? env = null)
    {
        if (IsConnected)
            return true;

        _command = command;
        _args = args;
        _env = env;

        var started = await _transport.StartAsync(command, args, env);
        if (!started)
            return false;

        try
        {
            await NegotiateAsync();
            await DiscoverToolsAsync();
            return true;
        }
        catch (Exception ex)
        {
            throw new Exception($"Failed to connect to MCP server '{_serverName}': {ex.Message}", ex);
        }
    }

    private async Task NegotiateAsync()
    {
        JsonRpcResponse? discover = null;
        try
        {
            discover = await SendAsync("server/discover", new Dictionary<string, object>(), modernMeta: true);
        }
        catch (Exception)
        {
            if (!_transport.IsRunning)
            {
                await RestartLegacyAsync();
                return;
            }
        }

        if (discover == null)
        {
            await InitializeLegacyAsync(null);
            return;
        }

        if (discover.Error != null && discover.Error.Code == McpProtocol.UnsupportedProtocolVersion)
        {
            var supported = ReadStringList(discover.Error.Data, "supported");
            if (supported.Contains(McpProtocol.ModernVersion))
            {
                _modern = true;
                _initialized = true;
                return;
            }

            var legacy = NewestLegacy(supported);
            if (legacy == null)
                throw new Exception("No mutually supported MCP protocol version.");
            await InitializeLegacyAsync(legacy);
            return;
        }

        if (discover.Error == null &&
            discover.Result.HasValue &&
            discover.Result.Value.ValueKind == JsonValueKind.Object &&
            discover.Result.Value.TryGetProperty("supportedVersions", out _))
        {
            var supported = ReadStringList(discover.Result, "supportedVersions");
            if (supported.Contains(McpProtocol.ModernVersion) || supported.Count == 0)
            {
                _modern = true;
                _initialized = true;
                return;
            }

            var legacy = NewestLegacy(supported);
            await InitializeLegacyAsync(legacy);
            return;
        }

        if (!_transport.IsRunning)
        {
            await RestartLegacyAsync();
            return;
        }

        await InitializeLegacyAsync(null);
    }

    private async Task RestartLegacyAsync()
    {
        _transport.Stop();
        if (_command == null || _args == null)
            throw new InvalidOperationException("MCP client has no command to restart.");
        var started = await _transport.StartAsync(_command, _args, _env);
        if (!started)
            throw new Exception($"Failed to restart MCP server '{_serverName}'.");
        await InitializeLegacyAsync(null);
    }

    private async Task InitializeLegacyAsync(string? onlyVersion)
    {
        var versions = onlyVersion != null
            ? new[] { onlyVersion }
            : new[] { McpProtocol.Legacy20251125, McpProtocol.Legacy20241105 };

        JsonRpcResponse? last = null;
        foreach (var version in versions)
        {
            var initParams = new Dictionary<string, object>
            {
                ["protocolVersion"] = version,
                ["capabilities"] = new Dictionary<string, object>
                {
                    ["tools"] = new Dictionary<string, object>
                    {
                        ["listChanged"] = false
                    }
                },
                ["clientInfo"] = new Dictionary<string, object>
                {
                    ["name"] = McpProtocol.ClientName,
                    ["version"] = McpProtocol.ClientVersion
                }
            };

            last = await SendAsync("initialize", initParams, modernMeta: false);
            if (last.Error != null)
                continue;

            await _transport.SendNotificationAsync(new JsonRpcRequest
            {
                Method = "notifications/initialized"
            });
            _modern = false;
            _initialized = true;
            return;
        }

        var message = last?.Error?.Message ?? "no response";
        throw new Exception($"MCP initialization failed: {message}");
    }

    public async Task DiscoverToolsAsync(bool force = false)
    {
        if (!IsConnected)
            throw new InvalidOperationException("Not connected to MCP server");

        if (!force && IsToolsListFresh)
            return;

        var response = await SendAsync("tools/list", new Dictionary<string, object>(), _modern);

        if (response.Error != null)
            throw new Exception($"Failed to list tools: {response.Error.Message}");

        _tools.Clear();
        if (!response.Result.HasValue || response.Result.Value.ValueKind != JsonValueKind.Object)
            return;

        var result = response.Result.Value;
        RememberCache(result);
        ToolsListedUtc = DateTime.UtcNow;

        if (result.TryGetProperty("tools", out var toolsProp) && toolsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var toolElement in toolsProp.EnumerateArray())
            {
                var tool = new MCPToolInfo();
                if (toolElement.TryGetProperty("name", out var nameProp))
                    tool.Name = nameProp.GetString() ?? "";
                if (toolElement.TryGetProperty("description", out var descProp))
                    tool.Description = descProp.GetString() ?? "";
                if (toolElement.TryGetProperty("inputSchema", out var schemaProp))
                    tool.InputSchema = schemaProp.Clone();
                if (toolElement.TryGetProperty("outputSchema", out var outputProp))
                    tool.OutputSchema = outputProp.Clone();
                if (toolElement.TryGetProperty("annotations", out var annotations) &&
                    annotations.ValueKind == JsonValueKind.Object &&
                    annotations.TryGetProperty("destructiveHint", out var destructive) &&
                    (destructive.ValueKind == JsonValueKind.True || destructive.ValueKind == JsonValueKind.False))
                    tool.DestructiveHint = destructive.GetBoolean();

                if (!string.IsNullOrEmpty(tool.Name))
                    _tools.Add(tool);
            }
        }
    }

    public async Task<JsonElement> CallToolAsync(string toolName, JsonElement? arguments = null)
    {
        if (!IsConnected)
            throw new InvalidOperationException("Not connected to MCP server");

        var info = _tools.FirstOrDefault(t => t.Name == toolName);
        McpCallResults.EnsureDestructiveAllowed(IsTrusted, info?.DestructiveHint, toolName, Elicit);

        var callParams = new Dictionary<string, object> { ["name"] = toolName };
        if (arguments.HasValue)
            callParams["arguments"] = arguments.Value;

        var response = await SendAsync("tools/call", callParams, _modern);
        if (response.Error != null)
            throw new Exception($"Tool call failed: {response.Error.Message}");
        if (!response.Result.HasValue)
            return JsonDocument.Parse("null").RootElement.Clone();

        var call = McpCallResults.Parse(response.Result.Value, info?.OutputSchema);
        if (string.Equals(call.ResultType, "input_required", StringComparison.Ordinal))
        {
            if (Elicit == null || !call.InputRequests.HasValue)
                throw new McpInputRequiredException(
                    $"MCP tool '{toolName}' requires user input and this session has no user to ask.");

            callParams["inputResponses"] = BuildInputResponses(call.InputRequests.Value);
            if (!string.IsNullOrEmpty(call.RequestState))
                callParams["requestState"] = call.RequestState!;

            response = await SendAsync("tools/call", callParams, _modern);
            if (response.Error != null)
                throw new Exception($"Tool call failed: {response.Error.Message}");
            if (!response.Result.HasValue)
                return JsonDocument.Parse("null").RootElement.Clone();

            call = McpCallResults.Parse(response.Result.Value, info?.OutputSchema);
            if (string.Equals(call.ResultType, "input_required", StringComparison.Ordinal))
            {
                throw new McpInputRequiredException(
                    $"MCP tool '{toolName}' required user input again after one reply.");
            }
        }

        McpCallResults.EnsureComplete(call, toolName, hasUser: true);
        return call.Value ?? JsonDocument.Parse("null").RootElement.Clone();
    }

    private Dictionary<string, object> BuildInputResponses(JsonElement inputRequests)
    {
        var responses = new Dictionary<string, object>();
        foreach (var prop in inputRequests.EnumerateObject())
        {
            var message = ExtractElicitMessage(prop.Value) ?? $"MCP server '{_serverName}' needs input.";
            var answer = Elicit!(message);
            if (string.IsNullOrWhiteSpace(answer) || McpCallResults.IsDecline(answer))
            {
                throw new McpInputRequiredException(
                    $"MCP tool input was not provided for '{prop.Name}'.");
            }

            responses[prop.Name] = new Dictionary<string, object>
            {
                ["action"] = "accept",
                ["content"] = new Dictionary<string, object> { ["answer"] = answer }
            };
        }

        if (responses.Count == 0)
        {
            throw new McpInputRequiredException(
                "MCP tool requires user input and this session has no user to ask.");
        }

        return responses;
    }

    private static string? ExtractElicitMessage(JsonElement request)
    {
        if (request.ValueKind == JsonValueKind.Object &&
            request.TryGetProperty("params", out var parameters) &&
            parameters.ValueKind == JsonValueKind.Object &&
            parameters.TryGetProperty("message", out var message) &&
            message.ValueKind == JsonValueKind.String)
            return message.GetString();
        if (request.ValueKind == JsonValueKind.String)
            return request.GetString();
        return request.GetRawText();
    }

    private async Task<JsonRpcResponse> SendAsync(string method, Dictionary<string, object> parameters, bool modernMeta)
    {
        if (modernMeta)
            parameters["_meta"] = McpProtocol.ClientMeta();
        var request = new JsonRpcRequest
        {
            Method = method,
            Params = McpProtocol.CloneJson(parameters)
        };
        return await _transport.SendRequestAsync(request);
    }

    private void RememberCache(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object)
            return;
        if (result.TryGetProperty("ttlMs", out var ttl) && ttl.TryGetInt32(out var ttlMs))
            ToolsListTtlMs = ttlMs;
        if (result.TryGetProperty("cacheScope", out var scope) && scope.ValueKind == JsonValueKind.String)
            ToolsListCacheScope = scope.GetString();
    }

    private static List<string> ReadStringList(JsonElement? element, string property)
    {
        var list = new List<string>();
        if (!element.HasValue || element.Value.ValueKind != JsonValueKind.Object)
            return list;
        if (!element.Value.TryGetProperty(property, out var array) || array.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text)
                list.Add(text);
        }
        return list;
    }

    private static string? NewestLegacy(IReadOnlyList<string> supported)
    {
        foreach (var version in McpProtocol.LegacyVersions)
        {
            if (supported.Contains(version))
                return version;
        }
        return null;
    }

    public void Disconnect()
    {
        _transport.Stop();
        _initialized = false;
        _modern = false;
        _tools.Clear();
        ToolsListedUtc = null;
    }

    public void Dispose()
    {
        Disconnect();
        _transport.Dispose();
    }
}
