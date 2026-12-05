// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;
using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class AgentP4Tests : TestBase
{
    [Fact]
    public void BuildWorkingMemorySuffix_CapsOversizedFacts()
    {
        var huge = new JsonObject();
        huge.Set("fact", RuntimeValue.String(new string('A', 200_000)));
        huge.Set("nodeId", RuntimeValue.String("n1"));
        huge.Set("type", RuntimeValue.String("episodic"));
        var second = new JsonObject();
        second.Set("fact", RuntimeValue.String(new string('B', 200_000)));
        second.Set("nodeId", RuntimeValue.String("n2"));

        var injected = new List<string>();
        var suffix = AgentInstance.BuildWorkingMemorySuffix(
            new List<RuntimeValue>
            {
                RuntimeValue.Object(huge),
                RuntimeValue.Object(second)
            },
            injected);

        Assert.NotNull(suffix);
        Assert.Contains("Relevant memories", suffix);
        Assert.True(suffix!.Length < AgentInstance.MaxInjectedMemoryChars + 200);
        Assert.DoesNotContain(new string('A', 2000), suffix);
        Assert.Contains("n1", injected);
    }

    [Fact]
    public void IsLlmTransportError_MatchesContextOverflowResponse()
    {
        var content = "Error: API request failed with status BadRequest. Response: {\"error\":{\"message\":\"maximum context length\"}}";
        Assert.True(AgentInstance.IsLlmTransportError(content));
        Assert.False(AgentInstance.IsLlmTransportError("Error: the file was not found"));
        Assert.Equal(1503, AgentInstance.TruncateMemoryText(new string('x', 4000), AgentInstance.MaxInjectedMemoryLineChars).Length);
    }

    [Fact]
    public void LLMClient_BuildRequestBody_AppliesPromptOverrides()
    {
        var client = new LLMClientInstance
        {
            ApiUrl = "https://example.com",
            ApiKey = "test",
            Model = "base-model",
            Temperature = 0.7,
            MaxTokens = 100
        };

        var messages = RuntimeValue.Array(new List<RuntimeValue>
        {
            RuntimeValue.Object(new JsonObject())
        });

        var body = client.BuildRequestBody(
            messages,
            null,
            null,
            new LlmRequestOverrides
            {
                Model = "override-model",
                Temperature = 0.2,
                MaxTokens = 50
            });

        Assert.Equal("override-model", body["model"]);
        Assert.Equal(0.2, body["temperature"]);
        Assert.Equal(50, body["max_tokens"]);
    }

    [Fact]
    public void DevAgent_EnableCodeMemory_SetsScopeAndIndexesFile()
    {
        var tempDir = CreateTempDirectory("devagent_code_");
        try
        {
            var sourcePath = Path.Combine(tempDir, "Sample.cs");
            File.WriteAllText(sourcePath, "class Sample { void Run() {} }");

            var client = new LLMClientInstance
            {
                ApiUrl = "https://example.com",
                ApiKey = "test",
                Model = "test"
            };
            var agent = new DevAgentInstance("Dev", "developer", "Build things", client, tempDir);
            var interpreter = new Interpreter.Interpreter();
            agent.SetInterpreter(interpreter);

            agent.CallMethod("enableCodeMemory", new List<RuntimeValue>());
            var indexed = agent.CallMethod("indexCodebase", new List<RuntimeValue> { RuntimeValue.String(".cs") });
            Assert.Equal(MaldaLang.Interpreter.ValueType.Integer, indexed.Type);
            Assert.True(indexed.AsInteger() >= 1);

            var memoryVal = agent.GetMemory();
            Assert.Equal(MaldaLang.Interpreter.ValueType.Object, memoryVal.Type);
            Assert.IsType<GraphMemoryInstance>(memoryVal.AsObject());
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Agent_SetMemoryScopeParent_AcceptsParentScope()
    {
        var client = new LLMClientInstance
        {
            ApiUrl = "https://example.com",
            ApiKey = "test",
            Model = "test"
        };
        var agent = new AgentInstance();
        var interpreter = new Interpreter.Interpreter();
        agent.SetInterpreter(interpreter);
        agent.Initialize("Test", "assistant", "You help users", client, null, null, null);
        agent.EnableMemory(new List<RuntimeValue>());
        agent.CallMethod("setMemoryScopeParent", new List<RuntimeValue> { RuntimeValue.String("project:app") });
        agent.CallMethod("setMemoryScope", new List<RuntimeValue> { RuntimeValue.String("chat:7") });
        agent.CallMethod("remember", new List<RuntimeValue> { RuntimeValue.String("scoped fact") });

        var memoryVal = agent.GetMemory();
        var memory = memoryVal.AsObject() as GraphMemoryInstance;
        Assert.NotNull(memory);
        var recent = memory!.CallMethod("getRecent", new List<RuntimeValue>
        {
            RuntimeValue.Integer(1),
            RuntimeValue.String(""),
            RuntimeValue.String(""),
            RuntimeValue.String("chat:7")
        }, interpreter);
        var entries = recent.AsArray();
        Assert.Single(entries);
    }

    [Fact]
    public void Agent_SetMemoryScopeHierarchy_PrependsActiveScope()
    {
        var client = new LLMClientInstance
        {
            ApiUrl = "https://example.com",
            ApiKey = "test",
            Model = "test"
        };
        var agent = new AgentInstance();
        var interpreter = new Interpreter.Interpreter();
        agent.SetInterpreter(interpreter);
        agent.Initialize("Test", "assistant", "You help users", client, null, null, null);
        agent.CallMethod("setMemoryScopeHierarchy", new List<RuntimeValue>
        {
            RuntimeValue.Array(new List<RuntimeValue>
            {
                RuntimeValue.String("project:app"),
                RuntimeValue.String("org:acme"),
                RuntimeValue.String("global")
            })
        });
        agent.CallMethod("setMemoryScope", new List<RuntimeValue> { RuntimeValue.String("chat:42") });
        agent.EnableMemory(new List<RuntimeValue>());
        agent.CallMethod("remember", new List<RuntimeValue> { RuntimeValue.String("chat scoped") });
        var projectMeta = new JsonObject();
        projectMeta.Set("scope", RuntimeValue.String("project:app"));
        projectMeta.Set("type", RuntimeValue.String("semantic"));
        agent.CallMethod("remember", new List<RuntimeValue>
        {
            RuntimeValue.String("project scoped"),
            RuntimeValue.String(""),
            RuntimeValue.Object(projectMeta)
        });

        var memoryVal = agent.GetMemory();
        var memory = memoryVal.AsObject() as GraphMemoryInstance;
        Assert.NotNull(memory);
        var queryOpts = new JsonObject();
        queryOpts.Set("minScore", RuntimeValue.Float(0));
        queryOpts.Set("scope", RuntimeValue.String("chat:42"));
        queryOpts.Set("scopeHierarchy", RuntimeValue.Array(new List<RuntimeValue>
        {
            RuntimeValue.String("chat:42"),
            RuntimeValue.String("project:app"),
            RuntimeValue.String("org:acme"),
            RuntimeValue.String("global")
        }));
        var results = memory!.CallMethod("query", new List<RuntimeValue>
        {
            RuntimeValue.String("scoped"),
            RuntimeValue.Integer(10),
            RuntimeValue.Object(queryOpts)
        }, interpreter);
        Assert.Equal(MaldaLang.Interpreter.ValueType.Array, results.Type);
        Assert.True(results.AsArray().Count >= 2);
    }

    [Fact]
    public void DevAgent_EnableCodeMemory_OnExistingMemory_AttachesTools()
    {
        var tempDir = CreateTempDirectory("agent_code_mem_");
        try
        {
            var client = new LLMClientInstance
            {
                ApiUrl = "https://example.com",
                ApiKey = "test",
                Model = "test"
            };
            var interpreter = new Interpreter.Interpreter();
            var memory = new GraphMemoryInstance();
            memory.SetInterpreter(interpreter);
            memory.CallMethod("initialize", new List<RuntimeValue>(), interpreter);

            var agent = new DevAgentInstance("Dev", "developer", "Build", client, tempDir);
            agent.SetInterpreter(interpreter);
            agent.CallMethod("useMemory", new List<RuntimeValue> { RuntimeValue.Object(memory) });
            agent.CallMethod("enableCodeMemory", new List<RuntimeValue>());
            var indexed = agent.CallMethod("indexCodebase", new List<RuntimeValue>());
            Assert.Equal(MaldaLang.Interpreter.ValueType.Integer, indexed.Type);
            Assert.Same(memory, agent.GetMemory().AsObject());
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void Agent_SetMemoryRerank_AcceptsModeAndPath()
    {
        var client = new LLMClientInstance
        {
            ApiUrl = "https://example.com",
            ApiKey = "test",
            Model = "test"
        };
        var agent = new AgentInstance();
        var interpreter = new Interpreter.Interpreter();
        agent.SetInterpreter(interpreter);
        agent.Initialize("Test", "assistant", "Help", client, null, null, null);
        var result = agent.CallMethod("setMemoryRerank", new List<RuntimeValue>
        {
            RuntimeValue.Boolean(true),
            RuntimeValue.String("onnx"),
            RuntimeValue.String("C:/models/cross-encoder"),
            RuntimeValue.Integer(15)
        });
        Assert.Equal(MaldaLang.Interpreter.ValueType.Null, result.Type);
    }

    [Fact]
    public void MultiAgentShared_ScopesIsolateTeamFacts()
    {
        var source = @"
var memory = new GraphMemory();
memory.initialize();
memory.remember(""Alpha prefers TS"", """", { ""type"": ""semantic"", ""scope"": ""team:alpha"" });
memory.remember(""Beta prefers Python"", """", { ""type"": ""semantic"", ""scope"": ""team:beta"" });
memory.remember(""Shared CI rule"", """", { ""type"": ""semantic"", ""scope"": ""global"" });
var alpha = memory.query(""preference"", 10, { ""scope"": ""team:alpha"", ""scopeHierarchy"": [""team:alpha"", ""global""], ""minScore"": 0 });
var beta = memory.query(""preference"", 10, { ""scope"": ""team:beta"", ""scopeHierarchy"": [""team:beta"", ""global""], ""minScore"": 0 });
var alphaHasBeta = false;
for (var i = 0; i < alpha.length; i++) {
    if (indexOf(alpha[i].fact, ""Beta"") >= 0) { alphaHasBeta = true; }
}
var betaHasAlpha = false;
for (var j = 0; j < beta.length; j++) {
    if (indexOf(beta[j].fact, ""Alpha"") >= 0) { betaHasAlpha = true; }
}
print(!alphaHasBeta);
print(!betaHasAlpha);
print(alpha.length >= 1);
print(beta.length >= 1);
";
        var output = RunProgram(source);
        var lines = output.Split('\n', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries);
        Assert.Equal(4, lines.Length);
        Assert.Equal("true", lines[0]);
        Assert.Equal("true", lines[1]);
        Assert.Equal("true", lines[2]);
        Assert.Equal("true", lines[3]);
    }

    [Fact]
    public void SeedAgentMemoryFromInterview_WritesSemanticFacts()
    {
        var tempDir = CreateTempDirectory("interview_seed_");
        try
        {
            var draft = new
            {
                profile = "new",
                mode = "new",
                brief = new
                {
                    title = "DemoApp",
                    vision = "A demo application",
                    constraints = "Must run offline",
                    deliverables = "CLI tool"
                }
            };
            File.WriteAllText(
                Path.Combine(tempDir, ".agent-interview-brief.json"),
                JsonSerializer.Serialize(draft));

            var source = $@"
function envBool(name, defaultValue) {{
    var v = getEnv(name);
    if (v == null || v == """") {{ return defaultValue; }}
    return v == ""1"" || v == ""true"";
}}
function truncateText(text, maxLen) {{
    if (text == null) {{ return """"; }}
    if (length(text) <= maxLen) {{ return text; }}
    return substring(text, 0, maxLen);
}}
function loadAgentInterviewBrief(workDir) {{
    var draftPath = pathJoin(workDir, "".agent-interview-brief.json"");
    if (!hasFile(draftPath)) {{ return null; }}
    return parseJSON(readFile(draftPath));
}}
function seedAgentMemoryFromInterview(memory, workDir, memoryScope) {{
    if (!envBool(""MALDA_AGENT_MEMORY_SEED_INTERVIEW"", true)) {{ return; }}
    var payload = loadAgentInterviewBrief(workDir);
    if (payload == null || payload.brief == null) {{ return; }}
    var brief = payload.brief;
    if (brief.title != null && brief.title != """") {{
        memory.remember(""Project: "" + string(brief.title), string(brief.vision), {{
            ""type"": ""semantic"",
            ""source"": ""interview"",
            ""scope"": memoryScope,
            ""category"": ""project""
        }});
    }}
}}
var memory = new GraphMemory();
memory.initialize();
seedAgentMemoryFromInterview(memory, ""{tempDir.Replace("\\", "\\\\")}"", ""agent:DemoApp"");
var recent = memory.getRecent(5, """", """", ""agent:DemoApp"");
print(recent.length >= 1);
";
            var output = RunProgram(source);
            Assert.Contains("true", output);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void FormatApiFailure_ContextLimitIsOneSentence()
    {
        var body = "{\"error\":{\"message\":\"This endpoint's maximum context length is 1048576 tokens. However, you requested about 1423238 tokens (1421238 of text input, 2000 in the output).\"}}";
        var text = LLMClientInstance.FormatApiFailure(System.Net.HttpStatusCode.BadRequest, body);
        Assert.Contains("about 1423238 tokens requested, limit 1048576", text);
        Assert.StartsWith("Error: The prompt is too long", text);
        Assert.DoesNotContain("provider_name", text);
    }

    [Fact]
    public void LooksLikeMemoryQuestion_MatchesPastReferencesOnly()
    {
        Assert.False(AgentInstance.LooksLikeMemoryQuestion("ciao come stai?"));
        Assert.False(AgentInstance.LooksLikeMemoryQuestion("prima di tutto compila"));
        Assert.True(AgentInstance.LooksLikeMemoryQuestion("come mi chiamo?"));
        Assert.True(AgentInstance.LooksLikeMemoryQuestion("ti ricordi il progetto?"));
        Assert.True(AgentInstance.LooksLikeMemoryQuestion("what is my name?"));
        Assert.True(AgentInstance.LooksLikeMemoryQuestion("l'altra volta avevamo deciso"));
        Assert.True(AgentInstance.LooksLikeMemoryQuestion("chi sono?"));
        Assert.True(AgentInstance.LooksLikeMemoryQuestion("cosa sai di me?"));
        Assert.False(AgentInstance.LooksLikeMemoryQuestion("che ore sono?"));
    }

    [Fact]
    public void ClockFact_UsesTheGivenLocalInstant()
    {
        var guessed = new DateTimeOffset(2025, 7, 2, 15, 0, 0, TimeSpan.FromHours(2));
        var fact = AgentInstance.FormatClockFact(guessed);
        Assert.Contains("Wednesday, 2 July 2025, 15:00", fact);
        Assert.Contains("mercoledì 2 luglio 2025", fact);
        Assert.Contains("2025-07-02", fact);
        Assert.Contains("UTC+02:00", fact);
        Assert.Contains("Do not invent a date.", fact);

        var today = new DateTimeOffset(2026, 12, 5, 11, 17, 0, TimeSpan.FromHours(1));
        var stamped = AgentInstance.WithClock("You are helpful.", today);
        Assert.Contains("Saturday, 5 December 2026, 11:17", stamped);
        Assert.Contains("sabato 5 dicembre 2026", stamped);
        Assert.Contains("2026-12-05", stamped);
        Assert.StartsWith("You are helpful.", stamped);

        var next = AgentInstance.WithClock(stamped + "\n\n## Later note", today.AddDays(1));
        Assert.Contains("Sunday, 6 December 2026", next);
        Assert.DoesNotContain("2026-12-05", next);
        Assert.Contains("## Later note", next);
        Assert.Equal(1, CountOf(next, AgentInstance.ClockPrefix));
    }

    [Fact]
    public void LooksLikeClockQuestion_MatchesDateQuestionsOnly()
    {
        Assert.True(AgentInstance.LooksLikeClockQuestion("che giorno é oggi?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("che giorno è oggi?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("che giorno e' oggi?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("che ore sono?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("che giorno siamo?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("qual'è la data di oggi?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("what day is it?"));
        Assert.True(AgentInstance.LooksLikeClockQuestion("what's the time?"));
        Assert.False(AgentInstance.LooksLikeClockQuestion("ciao, come mi chiamo?"));
        Assert.False(AgentInstance.LooksLikeClockQuestion("ah bene, e qual'é il mio nome?"));
        Assert.False(AgentInstance.LooksLikeClockQuestion("che giorno vieni?"));
    }

    [Fact]
    public void Think_StampsLocalClockAndAttachesItToDateQuestions()
    {
        var client = new LLMClientInstance
        {
            ApiUrl = "https://example.invalid",
            ApiKey = "",
            Model = "test"
        };
        var agent = new AgentInstance();
        agent.Initialize("Assistant", "personal assistant", "Help.", client);

        TryThink(agent, "ciao");
        var system = SystemMessage(agent);
        var before = DateTimeOffset.Now.ToString("yyyy-MM-dd");
        Assert.Contains(AgentInstance.ClockPrefix.Trim(), system);
        Assert.Contains(before, system);
        Assert.Equal("ciao", LastUserMessage(agent));

        TryThink(agent, "che giorno é oggi?");
        var dated = LastUserMessage(agent);
        Assert.StartsWith("che giorno é oggi?", dated);
        Assert.Contains(AgentInstance.ClockPrefix.Trim(), dated);
        Assert.Contains(DateTimeOffset.Now.ToString("yyyy-MM-dd"), dated);
        Assert.Contains("Do not invent a date.", dated);
        Assert.Equal(1, CountOf(SystemMessage(agent), AgentInstance.ClockPrefix));

        TryThink(agent, "Final question");
        Assert.Equal("Final question", LastUserMessage(agent));
    }

    private static void TryThink(AgentInstance agent, string message)
    {
        try
        {
            agent.Think(RuntimeValue.String(message));
        }
        catch
        {
            // The dummy client has no network. The prompt is assembled before the request.
        }
    }

    private static string SystemMessage(AgentInstance agent)
    {
        var conversation = agent.GetConversation().AsObject() as ConversationInstance;
        Assert.NotNull(conversation);
        foreach (var message in conversation!.GetMessages().AsArray())
        {
            var obj = message.AsObject();
            if (obj.Get("role").AsString() == "system")
                return obj.Get("content").AsString();
        }
        throw new System.Exception("missing system message");
    }

    private static string LastUserMessage(AgentInstance agent)
    {
        var conversation = agent.GetConversation().AsObject() as ConversationInstance;
        Assert.NotNull(conversation);
        string? last = null;
        foreach (var message in conversation!.GetMessages().AsArray())
        {
            var obj = message.AsObject();
            if (obj.Get("role").AsString() == "user")
                last = obj.Get("content").AsString();
        }
        Assert.NotNull(last);
        return last!;
    }

    private static int CountOf(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    [Fact]
    public void StatedName_IsSavedAndFoundAfterReload()
    {
        Assert.Null(AgentInstance.TryExtractStatedName("ciao come stai?"));
        Assert.Null(AgentInstance.TryExtractStatedName("come mi chiamo?"));
        Assert.Equal("Andrea", AgentInstance.TryExtractStatedName("mi chiamo Andrea"));
        Assert.Equal("Andrea Maldini", AgentInstance.TryExtractStatedName("mi chiamo Andrea Maldini e ho finito"));
        Assert.Equal("Andrea", AgentInstance.TryExtractStatedName("il mio nome è Andrea"));
        Assert.Equal("Sam", AgentInstance.TryExtractStatedName("my name is Sam, thanks"));
        Assert.Equal("Andrea", AgentInstance.TryExtractStatedName("L'utente si chiama Andrea"));
        Assert.Equal("Andrea", AgentInstance.TryExtractStatedName("The user's name is Andrea."));
        Assert.Equal("Andrea", AgentInstance.TryExtractStatedName("nome: Andrea"));
        Assert.Null(AgentInstance.TryExtractStatedName("questo si chiama parser"));

        var interpreter = new Interpreter.Interpreter();
        var memory = new GraphMemoryInstance();
        memory.SetInterpreter(interpreter);
        memory.CallMethod("initialize", new List<RuntimeValue>(), interpreter);
        var agent = new AgentInstance();
        agent.SetInterpreter(interpreter);
        agent.CallMethod("useMemory", new List<RuntimeValue> { RuntimeValue.Object(memory) });

        agent.CaptureStatedName("ciao, mi chiamo Andrea");
        Assert.Equal("The user's name is Andrea.", agent.LookupUserNameFact("come mi chiamo?"));
        Assert.Null(agent.LookupUserNameFact("ciao come stai?"));

        agent.CaptureStatedName("my name is Bianca");
        Assert.Equal("The user's name is Bianca.", agent.LookupUserNameFact("what is my name?"));
        Assert.DoesNotContain("Andrea", agent.LookupUserNameFact("il mio nome") ?? "");

        var tempDir = CreateTempDirectory("malda_name_");
        var basePath = Path.Combine(tempDir, "assistant");
        try
        {
            memory.CallMethod("save", new List<RuntimeValue> { RuntimeValue.String(basePath) }, interpreter);
            var reloaded = new GraphMemoryInstance();
            reloaded.SetInterpreter(interpreter);
            reloaded.CallMethod("initialize", new List<RuntimeValue>(), interpreter);
            reloaded.CallMethod("load", new List<RuntimeValue> { RuntimeValue.String(basePath) }, interpreter);
            var again = new AgentInstance();
            again.SetInterpreter(interpreter);
            again.CallMethod("useMemory", new List<RuntimeValue> { RuntimeValue.Object(reloaded) });
            Assert.Equal("The user's name is Bianca.", again.LookupUserNameFact("come mi chiamo?"));
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void SaveSessionFacts_StoresNewStatementsAndSkipsKnownOnes()
    {
        Assert.True(AgentInstance.IsSessionSmallTalk("ciao come stai?"));
        Assert.False(AgentInstance.SessionLineStatesFact("che ore sono?"));
        Assert.True(AgentInstance.SessionLineStatesFact("abito a Milano"));
        var parsed = AgentInstance.ParseSessionFacts("{\"facts\":[{\"fact\":\"The user lives in Milan.\",\"confidence\":0.9}]}");
        Assert.Equal("The user lives in Milan.", Assert.Single(parsed));
        Assert.Empty(AgentInstance.ParseSessionFacts("{\"facts\":[]}"));

        var interpreter = new Interpreter.Interpreter();
        var memory = new GraphMemoryInstance();
        memory.SetInterpreter(interpreter);
        memory.CallMethod("initialize", new List<RuntimeValue>(), interpreter);
        var agent = new AgentInstance();
        agent.SetInterpreter(interpreter);
        agent.CallMethod("useMemory", new List<RuntimeValue> { RuntimeValue.Object(memory) });

        agent.NoteSessionLine("ciao");
        agent.NoteSessionLine("che ore sono?");
        Assert.Equal(0, agent.SaveSessionFacts(new List<string> { "ignored" }));

        agent.NoteSessionLine("abito a Milano e lavoro da casa");
        Assert.Equal(1, agent.SaveSessionFacts(new List<string> { "The user lives in Milan and works from home." }));
        agent.NoteSessionLine("abito a Milano e lavoro da casa");
        Assert.Equal(0, agent.SaveSessionFacts(new List<string> { "The user lives in Milan and works from home." }));
        Assert.Equal(-1, agent.SaveSessionFacts(null));

        agent.NoteSessionLine("il mio colore preferito e' il verde");
        var tempDir = CreateTempDirectory("malda_session_");
        var basePath = Path.Combine(tempDir, "assistant");
        try
        {
            memory.CallMethod("save", new List<RuntimeValue> { RuntimeValue.String(basePath) }, interpreter);
            var reloaded = new GraphMemoryInstance();
            reloaded.SetInterpreter(interpreter);
            reloaded.CallMethod("initialize", new List<RuntimeValue>(), interpreter);
            reloaded.CallMethod("load", new List<RuntimeValue> { RuntimeValue.String(basePath) }, interpreter);
            var again = new AgentInstance();
            again.SetInterpreter(interpreter);
            again.CallMethod("useMemory", new List<RuntimeValue> { RuntimeValue.Object(reloaded) });
            Assert.Equal(1, again.SaveSessionFacts(new List<string> { "The user's favorite color is green." }));
            Assert.Null(reloaded.FindCategoryFact(AgentInstance.SessionPendingCategory, null));
            Assert.Contains("green", reloaded.FindCategoryFact("told-by-user", null));
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void ListSkills_ReadsDescriptionWithoutLoading()
    {
        var dir = CreateTempDirectory("malda_skills_");
        try
        {
            File.WriteAllText(
                Path.Combine(dir, "greeting.malda"),
                "var agentDescription = \"Greets users by name.\";\nvar tools = [];\n");
            var listed = SkillCatalogToolInstance.ListSkills(dir);
            Assert.Contains("greeting: Greets users by name.", listed);
        }
        finally
        {
            SafeDeleteDirectory(dir);
        }
    }

    [Fact]
    public void ActivateSkill_LoadsExportedToolsOnce()
    {
        var dir = CreateTempDirectory("malda_skill_activate_");
        try
        {
            File.WriteAllText(
                Path.Combine(dir, "tiny.malda"),
                """
                @Tool("tiny_ping", "Returns pong", "{\"type\":\"object\",\"properties\":{}}")
                function tinyPingTool(args) {
                    return "pong";
                }
                var tools = ["tiny_ping"];
                var agentDescription = "Pings.";
                var agent = null;
                """);

            var client = new LLMClientInstance
            {
                ApiUrl = "https://example.com",
                ApiKey = "test",
                Model = "test"
            };
            var interpreter = new Interpreter.Interpreter();
            var agent = new AgentInstance();
            agent.Initialize("Assistant", "personal assistant", "Help.", client, null, null, null);
            agent.SetInterpreter(interpreter);
            agent.CallMethod("addSkillTools", new List<RuntimeValue> { RuntimeValue.String(dir) });

            var args = new JsonObject();
            args.Set("name", RuntimeValue.String("tiny"));
            var tool = SkillCatalogToolInstance.CreateActivateTool(agent, interpreter, dir);
            var first = tool.ExecuteSkillTool(RuntimeValue.Object(args)).AsString();
            var second = tool.ExecuteSkillTool(RuntimeValue.Object(args)).AsString();
            Assert.Contains("Activated skill 'tiny'", first);
            Assert.Contains("tiny_ping", first);
            Assert.Contains("already active", second);
        }
        finally
        {
            SafeDeleteDirectory(dir);
        }
    }
}
