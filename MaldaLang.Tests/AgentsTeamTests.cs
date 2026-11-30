// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using Xunit;
using ValueType = MaldaLang.Interpreter.ValueType;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class AgentsTeamTests : TestBase
{
    [Fact]
    public void Define_CreatesAgentFromSpec_WithoutClient()
    {
        var source = """
            var writer = agents.define({
                name: "Writer",
                role: "programmer",
                instructions: "Write small diffs."
            });
            io.print(writer.name);
            io.print(writer.role);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Writer", lines[0]);
        Assert.Equal("programmer", lines[1]);
    }

    [Fact]
    public void Define_IsNotAFlatAlias()
    {
        var source = """
            var threw = false;
            try {
                define({ name: "X", role: "r", instructions: "i" });
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            io.print(agents != null);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("true", lines[0]);
        Assert.Equal("true", lines[1]);
    }

    [Fact]
    public void Define_KindCodingAgent_UsesSpecializedClass_WithoutClient()
    {
        var source = """
            var coder = agents.define({
                name: "Coder",
                kind: "CodingAgent",
                role: "programmer",
                instructions: "Write small diffs.",
                workingDirectory: "."
            });
            io.print(coder.kind);
            io.print(coder.name);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("CodingAgent", lines[0]);
        Assert.Equal("Coder", lines[1]);
    }

    [Fact]
    public void Define_KindDevAgent_AndHumanAgent()
    {
        var source = """
            var dev = agents.define({
                name: "Dev",
                kind: "DevAgent",
                role: "developer",
                instructions: "Ship one item.",
                workingDirectory: ".",
                includeSymbols: false,
                readOnly: true
            });
            var human = agents.define({
                name: "Human",
                kind: "HumanAgent",
                role: "approver",
                instructions: "Approve or reject."
            });
            io.print(dev.kind);
            io.print(human.kind);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("DevAgent", lines[0]);
        Assert.Equal("HumanAgent", lines[1]);
    }

    [Fact]
    public void Define_AllSpecializedKinds_SetKindProperty()
    {
        foreach (var kind in new[] { "Agent", "CodingAgent", "GitAgent", "HumanAgent", "DevAgent", "MALDACodingAgent" })
        {
            var spec = new JsonObject();
            spec.Set("name", RuntimeValue.String(kind));
            spec.Set("role", RuntimeValue.String("role"));
            spec.Set("instructions", RuntimeValue.String("instructions"));
            spec.Set("kind", RuntimeValue.String(kind));
            if (kind != "Agent")
                spec.Set("workingDirectory", RuntimeValue.String("."));

            var value = AgentsStdLib.Define(new List<RuntimeValue> { RuntimeValue.Object(spec) }, null);
            var agent = Assert.IsAssignableFrom<AgentInstance>(value.AsObject());
            Assert.Equal(kind, agent.Kind);
            Assert.Equal(kind, agent.Get("kind", null).AsString());
            Assert.Equal(ExpectedType(kind), agent.GetType());
            if (kind == "CodingAgent")
                Assert.Contains("read_file", AgentToolNames(agent));
            if (kind == "HumanAgent")
                Assert.Contains("ask_user", AgentToolNames(agent));
            if (kind == "GitAgent")
                Assert.Contains("git_status", AgentToolNames(agent));
            if (kind == "MALDACodingAgent")
                Assert.Contains("read_file", AgentToolNames(agent));
            if (kind == "DevAgent")
                Assert.Contains("check_malda", AgentToolNames(agent));
        }
    }

    [Fact]
    public void Define_RejectsUnknownKind()
    {
        var source = """
            var threw = false;
            try {
                agents.define({ name: "X", role: "r", instructions: "i", kind: "Wizard" });
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        Assert.Equal("true", RunProgram(source).Trim());
    }

    [Fact]
    public void Define_RejectsDevFlagsOnCodingAgent()
    {
        var source = """
            var threw = false;
            try {
                agents.define({
                    name: "Coder",
                    kind: "CodingAgent",
                    role: "programmer",
                    instructions: "Write.",
                    readOnly: true
                });
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        Assert.Equal("true", RunProgram(source).Trim());
    }

    [Fact]
    public void Define_RejectsWorkingDirectoryOnBaseAgent()
    {
        var source = """
            var threw = false;
            try {
                agents.define({
                    name: "Writer",
                    role: "programmer",
                    instructions: "Write.",
                    workingDirectory: "."
                });
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        Assert.Equal("true", RunProgram(source).Trim());
    }

    [Fact]
    public void Team_MixedKinds_DelegateInstallsSubAgent()
    {
        var source = """
            var team = agents.team(
                [
                    { name: "Lead", kind: "DevAgent", role: "lead", instructions: "Coordinate." },
                    { name: "Human", kind: "HumanAgent", role: "approver", instructions: "Approve." }
                ],
                graph directed {
                    nodes: ["Lead", "Human"],
                    edges: [{ from: "Lead", to: "Human", rel: "delegate" }]
                }
            );
            io.print(team.get("Lead").kind);
            io.print(team.get("Human").kind);
            io.print(team.relations()[0].rel);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("DevAgent", lines[0]);
        Assert.Equal("HumanAgent", lines[1]);
        Assert.Equal("delegate", lines[2]);
    }

    [Fact]
    public void Define_RejectsMissingName()
    {
        var source = """
            var threw = false;
            try {
                agents.define({ role: "r", instructions: "i" });
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        Assert.Equal("true", RunProgram(source).Trim());
    }

    [Fact]
    public void Team_BindsGraphAndListsMembers()
    {
        var source = """
            schema DraftCode { path: string; summary: string; }

            var specs = [
                { name: "Writer", role: "programmer", instructions: "Write diffs." },
                { name: "Reviewer", role: "reviewer", instructions: "Find bugs." }
            ];
            var topology = graph directed {
                nodes: ["Writer", "Reviewer"],
                edges: [
                    { from: "Writer", to: "Reviewer", rel: "handoff", contract: "DraftCode" }
                ]
            };
            var team = agents.team(specs, topology);
            io.print(team.members().length);
            io.print(team.get("Writer").name);
            io.print(team.relations()[0].from);
            io.print(team.relations()[0].to);
            io.print(team.relations()[0].rel);
            io.print(team.relations()[0].contract);
            io.print(team.graph.nodeCount());
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("2", lines[0]);
        Assert.Equal("Writer", lines[1]);
        Assert.Equal("Writer", lines[2]);
        Assert.Equal("Reviewer", lines[3]);
        Assert.Equal("handoff", lines[4]);
        Assert.Equal("DraftCode", lines[5]);
        Assert.Equal("2", lines[6]);
    }

    [Fact]
    public void Team_RejectsUnknownGraphNode()
    {
        var source = """
            var threw = false;
            try {
                agents.team(
                    [{ name: "Writer", role: "programmer", instructions: "Write." }],
                    graph directed {
                        nodes: ["Writer", "Reviewer"],
                        edges: []
                    }
                );
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        Assert.Equal("true", RunProgram(source).Trim());
    }

    [Fact]
    public void Team_RejectsUnknownRel()
    {
        var source = """
            var threw = false;
            try {
                agents.team(
                    [
                        { name: "A", role: "a", instructions: "a" },
                        { name: "B", role: "b", instructions: "b" }
                    ],
                    graph directed {
                        nodes: ["A", "B"],
                        edges: [{ from: "A", to: "B", rel: "teleport" }]
                    }
                );
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        Assert.Equal("true", RunProgram(source).Trim());
    }

    [Fact]
    public void Handoff_ValidatesContract()
    {
        var source = """
            schema DraftCode { path: string; summary: string; }

            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." },
                    { name: "Reviewer", role: "reviewer", instructions: "Review." }
                ],
                graph directed {
                    nodes: ["Writer", "Reviewer"],
                    edges: [
                        { from: "Writer", to: "Reviewer", rel: "handoff", contract: "DraftCode" }
                    ]
                }
            );

            var ok = team.handoff("Writer", "Reviewer", { path: "a.malda", summary: "add comments" });
            io.print(ok.ok);
            io.print(ok.data.path);

            var bad = team.handoff("Writer", "Reviewer", { path: 1, summary: "nope" });
            io.print(bad.ok);

            var missing = team.handoff("Reviewer", "Writer", { path: "a.malda", summary: "back" });
            io.print(missing.ok);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("true", lines[0]);
        Assert.Equal("a.malda", lines[1]);
        Assert.Equal("false", lines[2]);
        Assert.Equal("false", lines[3]);
    }

    [Fact]
    public void ExecutePlan_RoutesStepsByRole()
    {
        var specs = new List<RuntimeValue>
        {
            Spec("Writer", "programmer", "Write."),
            Spec("Reviewer", "reviewer", "Review.")
        };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Reviewer") }, null!);
        var props = new DictionaryInstance();
        props.SetEntry("rel", RuntimeValue.String("handoff"));
        graph.CallMethod("addEdge", new List<RuntimeValue>
        {
            RuntimeValue.String("Writer"),
            RuntimeValue.String("Reviewer"),
            RuntimeValue.Null(),
            RuntimeValue.Object(props)
        }, null!);

        var teamVal = AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);
        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        NullConversation(team.Members["Writer"]);
        NullConversation(team.Members["Reviewer"]);

        var plan = new JsonObject();
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("write", "Write comments", "Writer"),
            Step("review", "Review the draft", "Reviewer", new[] { "write" })
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        Assert.Equal(ValueType.Object, result.Type);
        var obj = result.AsObject();
        var err = obj.Get("error", null);
        if (err.Type == ValueType.String)
            Assert.Fail("executePlan failed: " + err.AsString());

        Assert.Equal(2, obj.Get("completed", null).AsArray().Count);
        var results = obj.Get("results", null).AsArray();
        Assert.Equal("Writer", results[0].AsObject().Get("role", null).AsString());
        Assert.Equal("Reviewer", results[1].AsObject().Get("role", null).AsString());
        Assert.Equal("handoff", results[1].AsObject().Get("rel", null).AsString());
        Assert.Contains("Prior step write", results[1].AsObject().Get("prompt", null).AsString());
    }

    [Fact]
    public void Handoff_ThinkTrue_CallsTargetAfterValidate()
    {
        var teamVal = TwoMemberTeam(withEdge: true, contract: null);
        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        NullConversation(team.Members["Writer"]);
        NullConversation(team.Members["Reviewer"]);

        var payload = new JsonObject();
        payload.Set("path", RuntimeValue.String("a.malda"));
        payload.Set("summary", RuntimeValue.String("add comments"));
        var result = AgentsStdLib.Handoff(
            team,
            new List<RuntimeValue>
            {
                RuntimeValue.String("Writer"),
                RuntimeValue.String("Reviewer"),
                RuntimeValue.Object(payload),
                RuntimeValue.Boolean(true)
            },
            null);
        Assert.Equal(ValueType.Object, result.Type);
        var obj = result.AsObject();
        Assert.True(obj.Get("ok", null).AsBoolean());
        Assert.Equal(ValueType.Null, obj.Get("response", null).Type);
    }

    [Fact]
    public void Review_AndReject_RequireMatchingRel()
    {
        var source = """
            schema DraftCode { path: string; summary: string; }
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." },
                    { name: "Reviewer", role: "reviewer", instructions: "Review." }
                ],
                graph directed {
                    nodes: ["Writer", "Reviewer"],
                    edges: [
                        { from: "Writer", to: "Reviewer", rel: "review", contract: "DraftCode" },
                        { from: "Reviewer", to: "Writer", rel: "reject", contract: "DraftCode" }
                    ]
                }
            );
            var ok = team.review("Writer", "Reviewer", { path: "a.malda", summary: "add" });
            io.print(ok.ok);
            io.print(ok.approved);
            var no = team.review("Writer", "Reviewer", { path: "a.malda", summary: "add" }, { approved: false });
            io.print(no.ok);
            io.print(no.approved);
            var back = team.reject("Reviewer", "Writer", { path: "a.malda", summary: "needs tests" });
            io.print(back.ok);
            io.print(back.rejected);
            var bad = team.review("Reviewer", "Writer", { path: "a.malda", summary: "nope" });
            io.print(bad.ok);
            var wrong = team.handoff("Writer", "Reviewer", { path: "a.malda", summary: "add" });
            io.print(wrong.ok);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("true", lines[0]);
        Assert.Equal("true", lines[1]);
        Assert.Equal("true", lines[2]);
        Assert.Equal("false", lines[3]);
        Assert.Equal("true", lines[4]);
        Assert.Equal("true", lines[5]);
        Assert.Equal("false", lines[6]);
        Assert.Equal("false", lines[7]);
    }

    [Fact]
    public void Review_ThinkTrue_CallsTargetAfterValidate()
    {
        var teamVal = ReviewRejectTeam();
        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        NullConversation(team.Members["Writer"]);
        NullConversation(team.Members["Reviewer"]);

        var payload = new JsonObject();
        payload.Set("path", RuntimeValue.String("a.malda"));
        payload.Set("summary", RuntimeValue.String("add comments"));
        var result = AgentsStdLib.Review(
            team,
            new List<RuntimeValue>
            {
                RuntimeValue.String("Writer"),
                RuntimeValue.String("Reviewer"),
                RuntimeValue.Object(payload),
                RuntimeValue.Boolean(true)
            },
            null);
        var obj = result.AsObject();
        Assert.True(obj.Get("ok", null).AsBoolean());
        Assert.True(obj.Get("approved", null).AsBoolean());
        Assert.Equal(ValueType.Null, obj.Get("response", null).Type);
    }

    [Fact]
    public void ExecutePlan_RecordsIncomingReviewRel()
    {
        var teamVal = ReviewRejectTeam();
        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        NullConversation(team.Members["Writer"]);
        NullConversation(team.Members["Reviewer"]);

        var plan = new JsonObject();
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("write", "Write comments", "Writer"),
            Step("review", "Review the draft", "Reviewer", new[] { "write" })
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var obj = result.AsObject();
        var err = obj.Get("error", null);
        if (err.Type == ValueType.String)
            Assert.Fail("executePlan failed: " + err.AsString());
        var results = obj.Get("results", null).AsArray();
        Assert.Equal("review", results[1].AsObject().Get("rel", null).AsString());
    }

    [Fact]
    public void ExecutePlan_RejectedReview_RunsRejectHop_WithoutThink()
    {
        var teamVal = ReviewRejectTeam();
        var plan = new JsonObject();
        plan.Set("think", RuntimeValue.Boolean(false));
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("write", "Write comments", "Writer"),
            Step("review", "Review the draft", "Reviewer", new[] { "write" }, approved: false),
            Step("rewrite", "Fix the draft", "Writer", new[] { "review" })
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var obj = result.AsObject();
        var err = obj.Get("error", null);
        if (err.Type == ValueType.String)
            Assert.Fail("executePlan failed: " + err.AsString());

        var completed = obj.Get("completed", null).AsArray().Select(v => v.AsString()).ToList();
        var skipped = obj.Get("skipped", null).AsArray();
        Assert.Equal(new[] { "write", "review", "rewrite" }, completed);
        Assert.Empty(skipped);
        var results = obj.Get("results", null).AsArray();
        Assert.False(results[1].AsObject().Get("approved", null).AsBoolean());
        Assert.Equal("reject", results[2].AsObject().Get("rel", null).AsString());
    }

    [Fact]
    public void ExecutePlan_ApprovedReview_SkipsRejectHop_WithoutThink()
    {
        var teamVal = ReviewRejectTeam();
        var plan = new JsonObject();
        plan.Set("think", RuntimeValue.Boolean(false));
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("write", "Write comments", "Writer"),
            Step("review", "Review the draft", "Reviewer", new[] { "write" }),
            Step("rewrite", "Fix the draft", "Writer", new[] { "review" })
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var obj = result.AsObject();
        var err = obj.Get("error", null);
        if (err.Type == ValueType.String)
            Assert.Fail("executePlan failed: " + err.AsString());

        var completed = obj.Get("completed", null).AsArray().Select(v => v.AsString()).ToList();
        var skipped = obj.Get("skipped", null).AsArray().Select(v => v.AsString()).ToList();
        Assert.Equal(new[] { "write", "review" }, completed);
        Assert.Equal(new[] { "rewrite" }, skipped);
        var results = obj.Get("results", null).AsArray();
        Assert.True(results[1].AsObject().Get("approved", null).AsBoolean());
        Assert.True(results[2].AsObject().Get("skipped", null).AsBoolean());
        Assert.Contains("approved", results[2].AsObject().Get("reason", null).AsString());
    }

    [Fact]
    public void Consult_RequiresMatchingRel()
    {
        var source = """
            schema Ask { question: string; }
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." },
                    { name: "Researcher", role: "researcher", instructions: "Look things up." }
                ],
                graph directed {
                    nodes: ["Writer", "Researcher"],
                    edges: [
                        { from: "Writer", to: "Researcher", rel: "consult", contract: "Ask" }
                    ]
                }
            );
            var ok = team.consult("Writer", "Researcher", { question: "which API?" });
            io.print(ok.ok);
            io.print(ok.data.question);
            var bad = team.consult("Researcher", "Writer", { question: "nope" });
            io.print(bad.ok);
            var wrong = team.handoff("Writer", "Researcher", { question: "which API?" });
            io.print(wrong.ok);
            var invalid = team.consult("Writer", "Researcher", { question: 1 });
            io.print(invalid.ok);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("true", lines[0]);
        Assert.Equal("which API?", lines[1]);
        Assert.Equal("false", lines[2]);
        Assert.Equal("false", lines[3]);
        Assert.Equal("false", lines[4]);
    }

    [Fact]
    public void Consult_ThinkTrue_CallsTargetAfterValidate()
    {
        var teamVal = ConsultTeam();
        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        NullConversation(team.Members["Writer"]);
        NullConversation(team.Members["Researcher"]);

        var payload = new JsonObject();
        payload.Set("question", RuntimeValue.String("which API?"));
        var result = AgentsStdLib.Consult(
            team,
            new List<RuntimeValue>
            {
                RuntimeValue.String("Writer"),
                RuntimeValue.String("Researcher"),
                RuntimeValue.Object(payload),
                RuntimeValue.Boolean(true)
            },
            null);
        var obj = result.AsObject();
        Assert.True(obj.Get("ok", null).AsBoolean());
        Assert.Equal(ValueType.Null, obj.Get("response", null).Type);
    }

    [Fact]
    public void BuildStepThinkPrompt_IncludesPriorOutputs()
    {
        var step = Step("review", "Review the draft", "Reviewer", new[] { "write" }).AsObject();
        var prompt = AgentsStdLib.BuildStepThinkPrompt(
            "Review the draft",
            step,
            new Dictionary<string, string> { ["write"] = "added comments" });
        Assert.Contains("Review the draft", prompt);
        Assert.Contains("Prior step write", prompt);
        Assert.Contains("added comments", prompt);
    }

    [Fact]
    public void ExecutePlan_UnknownRole_ReturnsError()
    {
        var specs = new List<RuntimeValue> { Spec("Writer", "programmer", "Write.") };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        var teamVal = AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);
        NullConversation(((AgentTeamInstance)teamVal.AsObject()).Members["Writer"]);

        var plan = new JsonObject();
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("write", "Write comments", "Missing")
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var err = result.AsObject().Get("error", null);
        Assert.Equal(ValueType.String, err.Type);
        Assert.Contains("unknown role", err.AsString());
    }

    [Fact]
    public void ExecutePlan_MissingRoleOnTeam_ReturnsError()
    {
        var specs = new List<RuntimeValue> { Spec("Writer", "programmer", "Write.") };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        var teamVal = AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);

        var plan = new JsonObject();
        var step = new JsonObject();
        step.Set("id", RuntimeValue.String("write"));
        step.Set("description", RuntimeValue.String("Write"));
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue> { RuntimeValue.Object(step) }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var err = result.AsObject().Get("error", null);
        Assert.Equal(ValueType.String, err.Type);
        Assert.Contains("missing role", err.AsString());
    }

    [Fact]
    public void ExecutePlan_MissingHop_ReturnsError()
    {
        var teamVal = TwoMemberTeam(withEdge: false);
        var plan = new JsonObject();
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("write", "Write comments", "Writer"),
            Step("review", "Review the draft", "Reviewer", new[] { "write" })
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var err = result.AsObject().Get("error", null);
        Assert.Equal(ValueType.String, err.Type);
        Assert.Contains("no relation", err.AsString());
        Assert.Contains("Writer", err.AsString());
        Assert.Contains("Reviewer", err.AsString());
    }

    [Fact]
    public void ExecutePlan_SameRoleContinuation_DoesNotNeedSelfEdge()
    {
        var specs = new List<RuntimeValue> { Spec("Writer", "programmer", "Write.") };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        var teamVal = AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);
        NullConversation(((AgentTeamInstance)teamVal.AsObject()).Members["Writer"]);

        var plan = new JsonObject();
        plan.Set("steps", RuntimeValue.Array(new List<RuntimeValue>
        {
            Step("draft", "Draft", "Writer"),
            Step("polish", "Polish", "Writer", new[] { "draft" })
        }));

        var result = BuiltInFunctions.CallBuiltIn(
            "executePlan",
            new List<RuntimeValue> { RuntimeValue.Object(plan), teamVal },
            null);
        var err = result.AsObject().Get("error", null);
        if (err.Type == ValueType.String)
            Assert.Fail("executePlan failed: " + err.AsString());
        Assert.Equal(2, result.AsObject().Get("completed", null).AsArray().Count);
    }

    [Fact]
    public void DecomposePrompt_IncludesMembersAndRelations()
    {
        var teamVal = TwoMemberTeam(withEdge: true);
        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        var prompt = AgentsStdLib.BuildDecomposeSystemPrompt(team);
        Assert.Contains("\"role\"", prompt);
        Assert.Contains("Writer", prompt);
        Assert.Contains("Reviewer", prompt);
        Assert.Contains("handoff", prompt);
        Assert.Contains("DraftCode", prompt);
        Assert.DoesNotContain("You are a task decomposer. Given a task description", prompt);
    }

    [Fact]
    public void DecomposePrompt_WithoutTeam_KeepsOriginalShape()
    {
        var prompt = AgentsStdLib.BuildDecomposeSystemPrompt(null);
        Assert.Contains("\"steps\"", prompt);
        Assert.DoesNotContain("\"role\"", prompt);
    }

    [Fact]
    public void ExecutePlan_StepOut_FixtureCoercesSchema_AndFeedsPriorJson()
    {
        var source = """
            schema DraftCode { path: string; summary: string; }
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." },
                    { name: "Reviewer", role: "reviewer", instructions: "Review." }
                ],
                graph directed {
                    nodes: ["Writer", "Reviewer"],
                    edges: [{ from: "Writer", to: "Reviewer", rel: "handoff" }]
                }
            );
            var result = executePlan({
                think: false,
                steps: [
                    { id: "write", description: "Write comments", role: "Writer", out: "DraftCode", fixture: { path: "a.malda", summary: "add comments" } },
                    { id: "review", description: "Review the draft", role: "Reviewer", dependsOn: ["write"] }
                ]
            }, team);
            io.print(result.completed.length);
            io.print(result.failed.length);
            io.print(result.results[0].data.path);
            io.print(result.results[0].out);
            io.print(str.indexOf(result.results[1].prompt, "a.malda") >= 0);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("2", lines[0]);
        Assert.Equal("0", lines[1]);
        Assert.Equal("a.malda", lines[2]);
        Assert.Equal("DraftCode", lines[3]);
        Assert.Equal("true", lines[4]);
    }

    [Fact]
    public void ExecutePlan_StepOut_BadFixtureFailsAndSkipsDependent()
    {
        var source = """
            schema DraftCode { path: string; summary: string; }
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." },
                    { name: "Reviewer", role: "reviewer", instructions: "Review." }
                ],
                graph directed {
                    nodes: ["Writer", "Reviewer"],
                    edges: [{ from: "Writer", to: "Reviewer", rel: "handoff" }]
                }
            );
            var result = executePlan({
                think: false,
                steps: [
                    { id: "write", description: "Write comments", role: "Writer", out: "DraftCode", fixture: { path: 1, summary: "nope" } },
                    { id: "review", description: "Review the draft", role: "Reviewer", dependsOn: ["write"] }
                ]
            }, team);
            io.print(result.completed.length);
            io.print(result.failed[0]);
            io.print(result.skipped[0]);
            io.print(result.results[0].success);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("0", lines[0]);
        Assert.Equal("write", lines[1]);
        Assert.Equal("review", lines[2]);
        Assert.Equal("false", lines[3]);
    }

    [Fact]
    public void ExecutePlan_StepOut_UnknownType_PlanError()
    {
        var source = """
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." }
                ],
                graph directed { nodes: ["Writer"], edges: [] }
            );
            var result = executePlan({
                think: false,
                steps: [
                    { id: "write", description: "Write", role: "Writer", out: "Nope" }
                ]
            }, team);
            io.print(result.error != null);
            io.print(str.indexOf(result.error, "unknown out") >= 0);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("true", lines[0]);
        Assert.Equal("true", lines[1]);
    }

    [Fact]
    public void ExecutePlan_StepOut_MissingFixture_ThinkFalse_Fails()
    {
        var source = """
            schema DraftCode { path: string; summary: string; }
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." }
                ],
                graph directed { nodes: ["Writer"], edges: [] }
            );
            var result = executePlan({
                think: false,
                steps: [
                    { id: "write", description: "Write", role: "Writer", out: "DraftCode" }
                ]
            }, team);
            io.print(result.failed[0]);
            io.print(str.indexOf(result.results[0].error, "no fixture") >= 0);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("write", lines[0]);
        Assert.Equal("true", lines[1]);
    }

    [Fact]
    public void ExecutePlan_StepOut_SumType_CoercesVariant()
    {
        var source = """
            type Intent = Search(q) | Buy(sku, qty);
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." }
                ],
                graph directed { nodes: ["Writer"], edges: [] }
            );
            var result = executePlan({
                think: false,
                steps: [
                    { id: "parse", description: "Parse", role: "Writer", out: "Intent", fixture: { tag: "Buy", sku: "SKU-9", qty: 2 } }
                ]
            }, team);
            io.print(result.completed.length);
            io.print(typeOf(result.results[0].data));
            match result.results[0].data {
                case Buy(sku, qty): io.print(sku + " " + string(qty));
                default: io.print("no");
            }
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("1", lines[0]);
        Assert.Equal("variant", lines[1]);
        Assert.Equal("SKU-9 2", lines[2]);
    }

    [Fact]
    public void ValidateTeamPlan_RejectsUnknownHop()
    {
        var team = Assert.IsType<AgentTeamInstance>(TwoMemberTeam(withEdge: false).AsObject());
        var steps = new List<RuntimeValue>
        {
            Step("write", "Write", "Writer"),
            Step("review", "Review", "Reviewer", new[] { "write" })
        };
        var error = AgentsStdLib.ValidateTeamPlan(team, steps);
        Assert.NotNull(error);
        Assert.Contains("no relation", error);
    }

    private static RuntimeValue TwoMemberTeam(bool withEdge, string? contract = "DraftCode")
    {
        var specs = new List<RuntimeValue>
        {
            Spec("Writer", "programmer", "Write."),
            Spec("Reviewer", "reviewer", "Review.")
        };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Reviewer") }, null!);
        if (withEdge)
        {
            var props = new DictionaryInstance();
            props.SetEntry("rel", RuntimeValue.String("handoff"));
            if (contract != null)
                props.SetEntry("contract", RuntimeValue.String(contract));
            graph.CallMethod("addEdge", new List<RuntimeValue>
            {
                RuntimeValue.String("Writer"),
                RuntimeValue.String("Reviewer"),
                RuntimeValue.Null(),
                RuntimeValue.Object(props)
            }, null!);
        }

        return AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);
    }

    private static RuntimeValue ReviewRejectTeam()
    {
        var specs = new List<RuntimeValue>
        {
            Spec("Writer", "programmer", "Write."),
            Spec("Reviewer", "reviewer", "Review.")
        };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Reviewer") }, null!);
        var review = new DictionaryInstance();
        review.SetEntry("rel", RuntimeValue.String("review"));
        graph.CallMethod("addEdge", new List<RuntimeValue>
        {
            RuntimeValue.String("Writer"),
            RuntimeValue.String("Reviewer"),
            RuntimeValue.Null(),
            RuntimeValue.Object(review)
        }, null!);
        var reject = new DictionaryInstance();
        reject.SetEntry("rel", RuntimeValue.String("reject"));
        graph.CallMethod("addEdge", new List<RuntimeValue>
        {
            RuntimeValue.String("Reviewer"),
            RuntimeValue.String("Writer"),
            RuntimeValue.Null(),
            RuntimeValue.Object(reject)
        }, null!);
        return AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);
    }

    private static RuntimeValue ConsultTeam()
    {
        var specs = new List<RuntimeValue>
        {
            Spec("Writer", "programmer", "Write."),
            Spec("Researcher", "researcher", "Look things up.")
        };
        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Writer") }, null!);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Researcher") }, null!);
        var consult = new DictionaryInstance();
        consult.SetEntry("rel", RuntimeValue.String("consult"));
        graph.CallMethod("addEdge", new List<RuntimeValue>
        {
            RuntimeValue.String("Writer"),
            RuntimeValue.String("Researcher"),
            RuntimeValue.Null(),
            RuntimeValue.Object(consult)
        }, null!);
        return AgentsStdLib.Team(
            new List<RuntimeValue> { RuntimeValue.Array(specs), RuntimeValue.Object(graph) },
            null);
    }

    private static RuntimeValue Spec(string name, string role, string instructions)
    {
        var spec = new JsonObject();
        spec.Set("name", RuntimeValue.String(name));
        spec.Set("role", RuntimeValue.String(role));
        spec.Set("instructions", RuntimeValue.String(instructions));
        return RuntimeValue.Object(spec);
    }

    private static RuntimeValue Step(
        string id,
        string description,
        string role,
        string[]? dependsOn = null,
        bool? approved = null)
    {
        var step = new JsonObject();
        step.Set("id", RuntimeValue.String(id));
        step.Set("description", RuntimeValue.String(description));
        step.Set("role", RuntimeValue.String(role));
        if (dependsOn != null)
        {
            var deps = dependsOn.Select(RuntimeValue.String).Cast<RuntimeValue>().ToList();
            step.Set("dependsOn", RuntimeValue.Array(deps));
        }
        if (approved != null)
            step.Set("approved", RuntimeValue.Boolean(approved.Value));
        return RuntimeValue.Object(step);
    }

    private static Type ExpectedType(string kind) => kind switch
    {
        "Agent" => typeof(AgentInstance),
        "CodingAgent" => typeof(CodingAgentInstance),
        "GitAgent" => typeof(GitAgentInstance),
        "HumanAgent" => typeof(HumanAgentInstance),
        "DevAgent" => typeof(DevAgentInstance),
        "MALDACodingAgent" => typeof(MALDACodingAgentInstance),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static List<string> AgentToolNames(AgentInstance agent)
    {
        var toolsField = typeof(AgentInstance).GetField("_tools", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(toolsField);
        var tools = Assert.IsAssignableFrom<List<ToolInstance>>(toolsField!.GetValue(agent));
        return tools.Select(t => t.Name).ToList();
    }

    [Fact]
    public void Team_SpecClient_OverridesDefaultTeamClient()
    {
        var defaultClient = new LLMClientInstance
        {
            ApiUrl = "http://127.0.0.1:1/v1",
            ApiKey = "test-key",
            Model = "default-model"
        };
        var plannerClient = new LLMClientInstance
        {
            ApiUrl = "http://127.0.0.1:1/v1",
            ApiKey = "test-key",
            Model = "planner-model"
        };

        var plannerSpec = new JsonObject();
        plannerSpec.Set("name", RuntimeValue.String("Planner"));
        plannerSpec.Set("role", RuntimeValue.String("planner"));
        plannerSpec.Set("instructions", RuntimeValue.String("Plan."));
        plannerSpec.Set("client", RuntimeValue.Object(plannerClient));

        var coderSpec = new JsonObject();
        coderSpec.Set("name", RuntimeValue.String("Coder"));
        coderSpec.Set("role", RuntimeValue.String("coder"));
        coderSpec.Set("instructions", RuntimeValue.String("Code."));

        var graph = new GraphInstance(true);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Planner") }, null!);
        graph.CallMethod("addNode", new List<RuntimeValue> { RuntimeValue.String("Coder") }, null!);
        var handoff = new DictionaryInstance();
        handoff.SetEntry("rel", RuntimeValue.String("handoff"));
        graph.CallMethod("addEdge", new List<RuntimeValue>
        {
            RuntimeValue.String("Planner"),
            RuntimeValue.String("Coder"),
            RuntimeValue.Null(),
            RuntimeValue.Object(handoff)
        }, null!);

        var teamVal = AgentsStdLib.Team(
            new List<RuntimeValue>
            {
                RuntimeValue.Array(new List<RuntimeValue>
                {
                    RuntimeValue.Object(plannerSpec),
                    RuntimeValue.Object(coderSpec)
                }),
                RuntimeValue.Object(graph),
                RuntimeValue.Object(defaultClient)
            },
            null);

        var team = Assert.IsType<AgentTeamInstance>(teamVal.AsObject());
        Assert.True(team.TryGetAgent("Planner", out var planner));
        Assert.True(team.TryGetAgent("Coder", out var coder));
        Assert.Equal("planner-model", AgentClientModel(planner));
        Assert.Equal("default-model", AgentClientModel(coder));
    }

    [Fact]
    public void Define_InvalidSpecClient_Throws()
    {
        var source = """
            var threw = false;
            try {
                agents.define({
                    name: "Planner",
                    role: "planner",
                    instructions: "Plan.",
                    client: "not-a-client"
                });
            } catch (e) {
                threw = true;
            }
            io.print(threw);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("true", lines[0]);
    }

    [Fact]
    public void ReadJsonBool_ExtractsFencedJsonWithProse()
    {
        Assert.Equal(false, AgentsStdLib.ReadJsonBool("Needs unit tests.\n```json\n{\"approved\": false}\n```", "approved"));
        Assert.Equal(true, AgentsStdLib.ReadJsonBool("{\"approved\": true}", "approved"));
        Assert.Null(AgentsStdLib.ReadJsonBool("Looks great, no JSON here.", "approved"));
    }

    [Fact]
    public void ExecutePlan_FencedRejectionFixture_RoutesToRejectHopAndIncludesUsage()
    {
        var source = """
            var team = agents.team(
                [
                    { name: "Writer", role: "programmer", instructions: "Write." },
                    { name: "Reviewer", role: "reviewer", instructions: "Review." }
                ],
                graph directed {
                    nodes: ["Writer", "Reviewer"],
                    edges: [
                        { from: "Writer", to: "Reviewer", rel: "review" },
                        { from: "Reviewer", to: "Writer", rel: "reject" }
                    ]
                }
            );
            var res = executePlan({
                think: false,
                steps: [
                    { id: "write", description: "Write code", role: "Writer" },
                    { id: "review", description: "Review code", role: "Reviewer", dependsOn: ["write"], fixture: "Found a bug:\n```json\n{\"approved\": false}\n```" },
                    { id: "fix", description: "Fix code", role: "Writer", dependsOn: ["review"] }
                ]
            }, team);
            io.print(res.completed.length);
            io.print(res.skipped.length);
            io.print(res.results[1].approved);
            io.print(res.usage.totalTokens);
            """;
        var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("3", lines[0]);
        Assert.Equal("0", lines[1]);
        Assert.Equal("false", lines[2]);
        Assert.Equal("0", lines[3]);
    }

    [Fact]
    public void ExecutePlan_LiveMockLlm_PropagatesPerStepAndTotalUsage()
    {
        var port = GetFreeLoopbackPort();
        var prefix = $"http://127.0.0.1:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        var callIndex = 0;
        var serverTask = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync();
                }
                catch
                {
                    break;
                }

                var n = System.Threading.Interlocked.Increment(ref callIndex);
                var content = n == 2
                    ? "Missing edge-case test.\\n```json\\n{\\\"approved\\\": false}\\n```"
                    : "step-" + n + "-done";
                var json = "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + content + "\"}}],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":25,\"total_tokens\":125,\"cost\":0.005}}";
                var bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
                ctx.Response.OutputStream.Close();
            }
        });

        try
        {
            var prevStream = System.Environment.GetEnvironmentVariable("MALDA_AGENT_LLM_STREAM");
            System.Environment.SetEnvironmentVariable("MALDA_AGENT_LLM_STREAM", "false");
            try
            {
                var source = $$"""
                    var c1 = new LLMClient("{{prefix}}v1/chat/completions", "test-key", "writer-model");
                    var c2 = new LLMClient("{{prefix}}v1/chat/completions", "test-key", "reviewer-model");
                    var team = agents.team(
                        [
                            { name: "Writer", role: "programmer", instructions: "Write.", client: c1 },
                            { name: "Reviewer", role: "reviewer", instructions: "Review.", client: c2 }
                        ],
                        graph directed {
                            nodes: ["Writer", "Reviewer"],
                            edges: [
                                { from: "Writer", to: "Reviewer", rel: "review" },
                                { from: "Reviewer", to: "Writer", rel: "reject" }
                            ]
                        }
                    );
                    var res = executePlan({
                        steps: [
                            { id: "write", description: "Write code", role: "Writer" },
                            { id: "review", description: "Review code", role: "Reviewer", dependsOn: ["write"] },
                            { id: "fix", description: "Fix code", role: "Writer", dependsOn: ["review"] }
                        ]
                    }, team);
                    io.print(res.completed.length);
                    io.print(res.results[0].usage.promptTokens);
                    io.print(res.results[1].approved);
                    io.print(res.usage.totalTokens);
                    io.print(res.usage.cost > 0);
                    """;
                var lines = RunProgram(source).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal("3", lines[0]);
                Assert.Equal("100", lines[1]);
                Assert.Equal("false", lines[2]);
                Assert.Equal("375", lines[3]);
                Assert.Equal("true", lines[4]);
            }
            finally
            {
                System.Environment.SetEnvironmentVariable("MALDA_AGENT_LLM_STREAM", prevStream);
            }
        }
        finally
        {
            listener.Stop();
            serverTask.Wait(TimeSpan.FromSeconds(2));
        }
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static string? AgentClientModel(AgentInstance agent)
    {
        var convField = typeof(AgentInstance).GetField("_conversation", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(convField);
        var conv = Assert.IsType<ConversationInstance>(convField!.GetValue(agent));
        var clientField = typeof(ConversationInstance).GetField("_client", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(clientField);
        var client = Assert.IsType<LLMClientInstance>(clientField!.GetValue(conv));
        return client.Model;
    }

    private static void NullConversation(AgentInstance agent)
    {
        var convField = typeof(AgentInstance).GetField("_conversation", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(convField);
        convField!.SetValue(agent, null);
    }
}
