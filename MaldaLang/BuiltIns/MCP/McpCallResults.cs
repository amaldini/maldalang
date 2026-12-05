// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns.MCP;

using System.Text.Json;
using MaldaLang.BuiltIns;

public sealed class McpToolFailedException : Exception
{
    public McpToolFailedException(string message) : base(message) { }
}

public sealed class McpInputRequiredException : Exception
{
    public McpInputRequiredException(string message) : base(message) { }
}

/// <summary>
/// One <c>tools/call</c> result. A missing <c>resultType</c> is <c>complete</c>.
/// </summary>
public sealed class McpToolCall
{
    public string ResultType { get; init; } = "complete";
    public bool IsError { get; init; }
    public string? ErrorText { get; init; }
    public JsonElement? Value { get; init; }
    public JsonElement? InputRequests { get; init; }
    public string? RequestState { get; init; }
}

public static class McpCallResults
{
    public static McpToolCall Parse(JsonElement result, JsonElement? outputSchema = null)
    {
        var resultType = "complete";
        if (result.ValueKind == JsonValueKind.Object &&
            result.TryGetProperty("resultType", out var typeProp) &&
            typeProp.ValueKind == JsonValueKind.String)
        {
            var text = typeProp.GetString();
            if (!string.IsNullOrEmpty(text))
                resultType = text;
        }

        if (string.Equals(resultType, "input_required", StringComparison.Ordinal))
        {
            JsonElement? requests = null;
            string? requestState = null;
            if (result.ValueKind == JsonValueKind.Object)
            {
                if (result.TryGetProperty("inputRequests", out var inputRequests) &&
                    inputRequests.ValueKind == JsonValueKind.Object)
                    requests = inputRequests.Clone();
                if (result.TryGetProperty("requestState", out var stateProp) &&
                    stateProp.ValueKind == JsonValueKind.String)
                    requestState = stateProp.GetString();
            }

            return new McpToolCall
            {
                ResultType = "input_required",
                InputRequests = requests,
                RequestState = requestState
            };
        }

        var isError = result.ValueKind == JsonValueKind.Object &&
                      result.TryGetProperty("isError", out var errorProp) &&
                      errorProp.ValueKind == JsonValueKind.True;
        if (isError)
        {
            return new McpToolCall
            {
                ResultType = resultType,
                IsError = true,
                ErrorText = FirstText(result) ?? "MCP tool call failed."
            };
        }

        if (outputSchema.HasValue && outputSchema.Value.ValueKind == JsonValueKind.Object)
        {
            if (result.ValueKind != JsonValueKind.Object ||
                !result.TryGetProperty("structuredContent", out var structured))
            {
                return new McpToolCall
                {
                    ResultType = resultType,
                    IsError = true,
                    ErrorText = "MCP tool result is missing structuredContent required by outputSchema."
                };
            }

            var structuredValue = ToolSchemaResolver.FromJsonElement(structured.Clone());
            var schemaValue = ToolSchemaResolver.FromJsonElement(outputSchema.Value);
            if (!ToolSchemaResolver.TryValidateArgs(schemaValue, structuredValue, out var schemaError))
            {
                return new McpToolCall
                {
                    ResultType = resultType,
                    IsError = true,
                    ErrorText = "structuredContent does not match outputSchema: " + schemaError
                };
            }

            return new McpToolCall
            {
                ResultType = resultType,
                Value = structured.Clone()
            };
        }

        return new McpToolCall
        {
            ResultType = resultType,
            Value = ExtractPayload(result)
        };
    }

    public static void EnsureComplete(McpToolCall call, string toolName, bool hasUser)
    {
        if (call.IsError)
            throw new McpToolFailedException(call.ErrorText ?? "MCP tool call failed.");

        if (string.Equals(call.ResultType, "input_required", StringComparison.Ordinal) && !hasUser)
        {
            throw new McpInputRequiredException(
                $"MCP tool '{toolName}' requires user input and this session has no user to ask.");
        }
    }

    /// <summary>
    /// <c>destructiveHint</c> is consulted only when the host marked the server trusted.
    /// An untrusted server's annotations do not authorize or block the call.
    /// </summary>
    public static void EnsureDestructiveAllowed(
        bool trusted,
        bool? destructiveHint,
        string toolName,
        Func<string, string?>? elicit)
    {
        if (!trusted || destructiveHint != true)
            return;

        if (elicit == null)
        {
            throw new McpInputRequiredException(
                $"MCP tool '{toolName}' is marked destructive and this session has no user to ask.");
        }

        var answer = elicit($"Confirm destructive MCP tool '{toolName}'?");
        if (string.IsNullOrWhiteSpace(answer) || IsDecline(answer))
        {
            throw new McpToolFailedException($"User declined destructive MCP tool '{toolName}'.");
        }
    }

    public static bool IsDecline(string answer)
    {
        var trimmed = answer.Trim();
        return trimmed.Equals("no", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("decline", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("cancel", StringComparison.OrdinalIgnoreCase);
    }

    public static string? FirstText(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty("content", out var content) ||
            content.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("text", out var text) &&
                text.ValueKind == JsonValueKind.String)
                return text.GetString();
        }

        return null;
    }

    private static JsonElement ExtractPayload(JsonElement result)
    {
        if (result.ValueKind == JsonValueKind.Object &&
            result.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.Array &&
            content.GetArrayLength() > 0)
        {
            var first = content[0];
            if (first.ValueKind == JsonValueKind.Object &&
                first.TryGetProperty("text", out var text))
                return text.Clone();
            return first.Clone();
        }

        return result.Clone();
    }
}
