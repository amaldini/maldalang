// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System.Text.RegularExpressions;
using MaldaLang.Interpreter;
using ValueType = MaldaLang.Interpreter.ValueType;

/// <summary>
/// Lists skill files and loads one skill into the agent when the model asks.
/// </summary>
public class SkillCatalogToolInstance : ToolInstance
{
    private readonly AgentInstance _agent;
    private readonly Interpreter? _interpreter;
    private readonly string _skillsDirectory;
    private readonly bool _isListTool;

    private SkillCatalogToolInstance(
        AgentInstance agent,
        Interpreter? interpreter,
        string skillsDirectory,
        string name,
        string description,
        RuntimeValue parameters,
        bool isListTool)
    {
        _agent = agent;
        _interpreter = interpreter;
        _skillsDirectory = skillsDirectory;
        _isListTool = isListTool;
        Initialize(name, description, parameters, null);
    }

    public static string DefaultSkillsDirectory()
    {
        var userProfile = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(userProfile))
            return Path.Combine(Directory.GetCurrentDirectory(), ".malda", "skills");
        return Path.Combine(userProfile, ".malda", "skills");
    }

    public static SkillCatalogToolInstance CreateListTool(AgentInstance agent, string skillsDirectory)
    {
        var parameters = new JsonObject();
        parameters.Set("type", RuntimeValue.String("object"));
        parameters.Set("properties", RuntimeValue.Object(new JsonObject()));
        return new SkillCatalogToolInstance(
            agent,
            null,
            skillsDirectory,
            "list_skills",
            "List installed skills by name and description. Does not load them.",
            RuntimeValue.Object(parameters),
            isListTool: true);
    }

    public static SkillCatalogToolInstance CreateActivateTool(
        AgentInstance agent,
        Interpreter interpreter,
        string skillsDirectory)
    {
        var parameters = new JsonObject();
        var properties = new JsonObject();
        var nameProp = new JsonObject();
        nameProp.Set("type", RuntimeValue.String("string"));
        nameProp.Set("description", RuntimeValue.String("Skill name from list_skills, without the .malda extension."));
        properties.Set("name", RuntimeValue.Object(nameProp));
        parameters.Set("type", RuntimeValue.String("object"));
        parameters.Set("properties", RuntimeValue.Object(properties));
        parameters.Set("required", RuntimeValue.Array(new List<RuntimeValue> { RuntimeValue.String("name") }));
        return new SkillCatalogToolInstance(
            agent,
            interpreter,
            skillsDirectory,
            "activate_skill",
            "Load one skill's tools and specialist into this agent. Call only when the request needs that skill.",
            RuntimeValue.Object(parameters),
            isListTool: false);
    }

    public RuntimeValue ExecuteSkillTool(RuntimeValue arguments)
    {
        if (_isListTool)
            return RuntimeValue.String(ListSkills(_skillsDirectory));

        if (arguments.Type != ValueType.Object)
            return RuntimeValue.String("Error: activate_skill arguments must be an object");
        var nameVal = arguments.AsObject().Get("name", null);
        if (nameVal == null || nameVal.Type != ValueType.String || string.IsNullOrWhiteSpace(nameVal.AsString()))
            return RuntimeValue.String("Error: activate_skill requires a non-empty name");
        return RuntimeValue.String(ActivateSkill(_agent, _interpreter, _skillsDirectory, nameVal.AsString().Trim()));
    }

    internal static string ListSkills(string skillsDirectory)
    {
        if (string.IsNullOrWhiteSpace(skillsDirectory) || !Directory.Exists(skillsDirectory))
            return "No skills directory.";

        var files = Directory.GetFiles(skillsDirectory, "*.malda").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
            return "No skills installed.";

        var lines = new List<string>();
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var description = DescribeSkillFile(file);
            lines.Add(name + ": " + description);
        }

        return string.Join("\n", lines);
    }

    internal static string DescribeSkillFile(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex)
        {
            return "Unreadable skill file (" + ex.Message + ").";
        }

        var described = Regex.Match(text, @"agentDescription\s*=\s*""([^""]*)""");
        if (!described.Success)
            described = Regex.Match(text, @"\bdescription\s*=\s*""([^""]*)""");
        if (described.Success && !string.IsNullOrWhiteSpace(described.Groups[1].Value))
        {
            var value = described.Groups[1].Value.Trim();
            return value.Length > 160 ? value.Substring(0, 160) + "..." : value;
        }

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            if (!line.StartsWith("//", StringComparison.Ordinal))
                break;
            var comment = line.TrimStart('/').Trim();
            if (comment.Length == 0)
                continue;
            return comment.Length > 160 ? comment.Substring(0, 160) + "..." : comment;
        }

        return "No description.";
    }

    internal static string ActivateSkill(AgentInstance agent, Interpreter? interpreter, string skillsDirectory, string name)
    {
        if (interpreter == null)
            return "Error: Interpreter not set for Agent";
        if (agent.IsSkillActivated(name))
            return "Skill '" + name + "' is already active.";

        var fileName = name.EndsWith(".malda", StringComparison.OrdinalIgnoreCase) ? name : name + ".malda";
        var path = Path.Combine(skillsDirectory, Path.GetFileName(fileName));
        if (!File.Exists(path))
            return "Error: Skill '" + name + "' was not found in " + skillsDirectory;

        RuntimeValue skill;
        try
        {
            skill = interpreter.LoadSkillModule(path);
        }
        catch (Exception ex)
        {
            return "Error: Skill '" + name + "' failed to load: " + ex.Message;
        }

        if (skill.Type != ValueType.Object)
            return "Error: Skill '" + name + "' did not export an object.";

        var skillObj = skill.AsObject();
        var toolNames = new List<string>();
        var toolsVal = skillObj.Get("tools", null);
        if (toolsVal != null && toolsVal.Type == ValueType.Array)
        {
            foreach (var item in toolsVal.AsArray())
            {
                if (item.Type == ValueType.String && !string.IsNullOrWhiteSpace(item.AsString()))
                {
                    try
                    {
                        agent.AddToolByName(item.AsString());
                        toolNames.Add(item.AsString());
                    }
                    catch (Exception ex)
                    {
                        toolNames.Add(item.AsString() + " (not registered: " + ex.Message + ")");
                    }
                }
                else if (item.Type == ValueType.Object && item.AsObject() is ToolInstance tool)
                {
                    agent.AddTool(tool);
                    toolNames.Add(tool.Name);
                }
            }
        }

        string? specialist = null;
        var agentVal = skillObj.Get("agent", null);
        if (agentVal != null && agentVal.Type == ValueType.Object && agentVal.AsObject() is AgentInstance specialistAgent)
        {
            var skillDesc = ReadSkillString(skillObj, "agentDescription")
                ?? ReadSkillString(skillObj, "description")
                ?? ("Delegates to the " + name + " skill specialist.");
            agent.AddSubAgent(specialistAgent, skillDesc);
            specialist = specialistAgent.Name;
        }

        agent.MarkSkillActivated(name);
        var summary = "Activated skill '" + name + "'.";
        if (toolNames.Count > 0)
            summary += " Tools: " + string.Join(", ", toolNames) + ".";
        if (!string.IsNullOrEmpty(specialist))
            summary += " Specialist: " + specialist + ".";
        if (toolNames.Count == 0 && string.IsNullOrEmpty(specialist))
            summary += " It exports no tools or specialist.";
        return summary;
    }

    private static string? ReadSkillString(ObjectInstance skillObj, string key)
    {
        var value = skillObj.Get(key, null);
        if (value == null || value.Type != ValueType.String || string.IsNullOrWhiteSpace(value.AsString()))
            return null;
        return value.AsString().Trim();
    }
}
