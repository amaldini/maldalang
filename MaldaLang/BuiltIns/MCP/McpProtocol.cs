// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns.MCP;

using System.Text.Json;

/// <summary>
/// Wire constants for MCP <c>2026-07-28</c> and the legacy initialize revisions
/// this server still answers. Shapes follow the 2026-07-28 schema.
/// </summary>
public static class McpProtocol
{
    public const string ModernVersion = "2026-07-28";
    public const string Legacy20251125 = "2025-11-25";
    public const string Legacy20250618 = "2025-06-18";
    public const string Legacy20250326 = "2025-03-26";
    public const string Legacy20241105 = "2024-11-05";

    public const string ServerName = "malda";
    public const string ServerVersion = "1.0.0";
    public const string ClientName = "malda";
    public const string ClientVersion = "1.0.0";

    public const int UnsupportedProtocolVersion = -32022;
    public const string UnsupportedProtocolVersionMessage = "Unsupported protocol version";

    public const string MetaProtocolVersion = "io.modelcontextprotocol/protocolVersion";
    public const string MetaClientInfo = "io.modelcontextprotocol/clientInfo";
    public const string MetaClientCapabilities = "io.modelcontextprotocol/clientCapabilities";
    public const string MetaServerInfo = "io.modelcontextprotocol/serverInfo";

    public const int ListTtlMs = 3_600_000;
    public const string CacheScopePublic = "public";

    public static readonly string[] SupportedVersions =
    {
        ModernVersion,
        Legacy20251125,
        Legacy20250618,
        Legacy20250326,
        Legacy20241105
    };

    public static readonly string[] LegacyVersions =
    {
        Legacy20251125,
        Legacy20250618,
        Legacy20250326,
        Legacy20241105
    };

    private static readonly HashSet<string> OpenWorldEffects = new(StringComparer.OrdinalIgnoreCase)
    {
        "io", "file", "http", "web", "network", "shell", "cap", "mcp",
        "runCommand", "webFetch", "webSearch",
        "httpGet", "httpPost", "httpPut", "httpDelete", "httpPatch",
        "spawn", "gitPush", "gitPull"
    };

    public static bool IsSupported(string version) =>
        string.Equals(version, ModernVersion, StringComparison.Ordinal) || IsLegacy(version);

    public static bool IsLegacy(string version)
    {
        foreach (var legacy in LegacyVersions)
        {
            if (string.Equals(legacy, version, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static bool IsOpenWorldEffect(string? name) =>
        !string.IsNullOrWhiteSpace(name) && OpenWorldEffects.Contains(name.Trim());

    public static bool TryGetRequestedVersion(JsonElement? parameters, out string version)
    {
        version = "";
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            return false;
        if (!parameters.Value.TryGetProperty("_meta", out var meta) || meta.ValueKind != JsonValueKind.Object)
            return false;
        if (!meta.TryGetProperty(MetaProtocolVersion, out var versionProp) || versionProp.ValueKind != JsonValueKind.String)
            return false;
        version = versionProp.GetString() ?? "";
        return version.Length > 0;
    }

    /// <summary>
    /// <c>server/discover</c> is a modern method. Other methods are modern only when
    /// <c>_meta</c> names <see cref="ModernVersion"/>.
    /// </summary>
    public static bool ResponseIsModern(JsonElement? parameters, string method)
    {
        if (string.Equals(method, "server/discover", StringComparison.Ordinal))
            return true;
        return TryGetRequestedVersion(parameters, out var version) &&
               string.Equals(version, ModernVersion, StringComparison.Ordinal);
    }

    public static Dictionary<string, object> ClientMeta()
    {
        return new Dictionary<string, object>
        {
            [MetaProtocolVersion] = ModernVersion,
            [MetaClientInfo] = new Dictionary<string, object>
            {
                ["name"] = ClientName,
                ["version"] = ClientVersion
            },
            [MetaClientCapabilities] = new Dictionary<string, object>()
        };
    }

    public static Dictionary<string, object> ServerInfoMeta()
    {
        return new Dictionary<string, object>
        {
            [MetaServerInfo] = new Dictionary<string, object>
            {
                ["name"] = ServerName,
                ["version"] = ServerVersion
            }
        };
    }

    public static JsonElement CloneJson(object value)
    {
        var json = JsonSerializer.Serialize(value);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
