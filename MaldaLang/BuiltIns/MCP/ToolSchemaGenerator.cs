// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns.MCP;

using System.Text.Json;
using System.Reflection;
using MaldaLang.Interpreter;
using MaldaLang.Parser.AST.Declarations;
using MaldaLang.Parser.AST.Expressions;
using ValueType = MaldaLang.Interpreter.ValueType;

public class MCPToolDefinition
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public FunctionValue? Function { get; set; } // Null for transpiled tools
    public string FunctionName { get; set; } = "";
    public JsonElement? CustomSchema { get; set; }
    public bool HasAttachedSchema { get; set; }
    public JsonElement? OutputSchema { get; set; }
    /// <summary>True only when the function has no <c>@effects</c> decorator.</summary>
    public bool? ReadOnlyHint { get; set; }
    /// <summary>True when an <c>@effects</c> name leaves the host (io, http, shell, …).</summary>
    public bool? OpenWorldHint { get; set; }
    public MethodInfo? TranspiledMethod { get; set; } // For transpiled tools
}

public static class ToolSchemaGenerator
{
    public static MCPToolDefinition? CreateToolDefinition(
        FunctionValue function,
        string functionName,
        Interpreter interpreter)
    {
        if (function.Declaration == null)
            return null;

        var decorator = function.Decorators?.FirstOrDefault(d => d.Name == "MCPTool");
        if (decorator == null || decorator.Arguments == null || decorator.Arguments.Count < 2)
            return null;

        // Extract tool name (first argument)
        var toolNameValue = EvaluateDecoratorArgument(decorator.Arguments[0], interpreter);
        if (toolNameValue.Type != ValueType.String)
            return null;
        var toolName = toolNameValue.AsString();

        // Extract description (second argument)
        var descriptionValue = EvaluateDecoratorArgument(decorator.Arguments[1], interpreter);
        if (descriptionValue.Type != ValueType.String)
            return null;
        var description = descriptionValue.AsString();

        // Extract optional custom schema (third argument): schema/sum-type name, JSON string, or object.
        JsonElement? customSchema = null;
        if (decorator.Arguments.Count >= 3)
        {
            var schemaValue = EvaluateDecoratorArgument(decorator.Arguments[2], interpreter);
            var resolved = ToolSchemaResolver.Resolve(schemaValue);
            if (resolved != null)
                customSchema = ToolSchemaResolver.ToJsonElement(resolved);
        }

        JsonElement? outputSchema = null;
        if (decorator.Arguments.Count >= 4)
        {
            var outputValue = EvaluateDecoratorArgument(decorator.Arguments[3], interpreter);
            var resolvedOutput = ToolSchemaResolver.Resolve(outputValue);
            if (resolvedOutput != null)
                outputSchema = ToolSchemaResolver.ToJsonElement(resolvedOutput);
        }

        var definition = new MCPToolDefinition
        {
            Name = toolName,
            Description = description,
            Function = function,
            FunctionName = functionName,
            CustomSchema = customSchema,
            HasAttachedSchema = customSchema.HasValue,
            OutputSchema = outputSchema
        };
        ApplyEffectAnnotations(definition, function.Decorators, interpreter);
        return definition;
    }

    public static void ApplyTranspiledExtras(MCPToolDefinition definition, MethodInfo method)
    {
        var sawEffects = false;
        foreach (var attr in method.GetCustomAttributes(false))
        {
            var typeName = attr.GetType().Name;
            var args = attr.GetType().GetProperty("Arguments")?.GetValue(attr) as object[];
            if (args == null)
                continue;

            if ((typeName == "MCPToolAttribute" || typeName.EndsWith("Attribute") &&
                    typeName.Substring(0, typeName.Length - 9) == "MCPTool") &&
                args.Length >= 4 && args[3] != null)
            {
                var resolved = ToolSchemaResolver.Resolve(RuntimeValue.String(args[3].ToString() ?? ""));
                if (resolved != null)
                    definition.OutputSchema = ToolSchemaResolver.ToJsonElement(resolved);
            }

            if (typeName.Equals("effectsAttribute", StringComparison.OrdinalIgnoreCase))
            {
                sawEffects = true;
                foreach (var arg in args)
                {
                    if (McpProtocol.IsOpenWorldEffect(arg?.ToString()))
                        definition.OpenWorldHint = true;
                }
            }
        }

        if (!sawEffects)
            definition.ReadOnlyHint = true;
    }

    private static void ApplyEffectAnnotations(
        MCPToolDefinition definition,
        List<Decorator>? decorators,
        Interpreter interpreter)
    {
        var effects = decorators?.FirstOrDefault(d =>
            string.Equals(d.Name, "effects", StringComparison.OrdinalIgnoreCase));
        if (effects == null)
        {
            definition.ReadOnlyHint = true;
            return;
        }

        if (effects.Arguments == null)
            return;

        foreach (var arg in effects.Arguments)
        {
            var value = EvaluateDecoratorArgument(arg, interpreter);
            if (value.Type == ValueType.String && McpProtocol.IsOpenWorldEffect(value.AsString()))
                definition.OpenWorldHint = true;
        }
    }

    public static JsonElement GenerateToolSchema(MCPToolDefinition tool)
    {
        // If custom schema provided, use it
        if (tool.CustomSchema.HasValue)
        {
            return tool.CustomSchema.Value;
        }

        // Otherwise, generate schema from function parameters
        var schema = new Dictionary<string, object>
        {
            ["type"] = "object",
            ["properties"] = new Dictionary<string, object>()
        };

        var properties = (Dictionary<string, object>)schema["properties"]!;
        var required = new List<string>();

        if (tool.TranspiledMethod != null)
        {
            // Generate schema from transpiled method
            foreach (var param in tool.TranspiledMethod.GetParameters())
            {
                var paramName = param.Name ?? "";
                properties[paramName] = new Dictionary<string, object>
                {
                    ["type"] = "string", // Default to string for simplicity
                    ["description"] = $"Parameter {paramName}"
                };
                required.Add(paramName);
            }
        }
        else if (tool.Function?.Declaration != null)
        {
            var decl = tool.Function.Declaration;
            for (var i = 0; i < decl.Parameters.Count; i++)
            {
                var paramName = decl.Parameters[i];
                var hint = decl.ParameterTypeHints != null && i < decl.ParameterTypeHints.Count
                    ? decl.ParameterTypeHints[i]
                    : null;
                properties[paramName] = new Dictionary<string, object>
                {
                    ["type"] = JsonTypeForHint(hint),
                    ["description"] = $"Parameter {paramName}"
                };
                required.Add(paramName);
            }
        }

        if (required.Count > 0)
            schema["required"] = required;
        if (properties.Count == 0)
            schema["additionalProperties"] = false;

        return JsonDocument.Parse(JsonSerializer.Serialize(schema)).RootElement;
    }

    public static JsonElement GenerateMCPToolSchema(MCPToolDefinition tool)
    {
        var parameterSchema = GenerateToolSchema(tool);

        var toolSchema = new Dictionary<string, object>
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["inputSchema"] = parameterSchema
        };

        if (tool.OutputSchema.HasValue)
            toolSchema["outputSchema"] = tool.OutputSchema.Value;

        var annotations = new Dictionary<string, object>();
        if (tool.ReadOnlyHint == true)
            annotations["readOnlyHint"] = true;
        if (tool.OpenWorldHint == true)
            annotations["openWorldHint"] = true;
        if (annotations.Count > 0)
            toolSchema["annotations"] = annotations;

        return JsonDocument.Parse(JsonSerializer.Serialize(toolSchema)).RootElement;
    }

    private static RuntimeValue EvaluateDecoratorArgument(Expression expr, Interpreter interpreter)
    {
        return ToolSchemaResolver.EvaluateNameOrLiteral(expr, interpreter);
    }

    private static string JsonTypeForHint(string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint))
            return "string";
        var trimmed = hint.Trim();
        if (trimmed.EndsWith("[]", StringComparison.Ordinal))
            return "array";
        if (SchemaRegistry.TryMapPrimitiveJsonType(trimmed, out var jsonType))
            return jsonType;
        return "object";
    }
}