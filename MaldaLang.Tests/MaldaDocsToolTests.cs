// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using Xunit;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class MaldaDocsToolTests : TestBase
{
    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static JsonObject ExecuteDocs(params (string Key, RuntimeValue Value)[] pairs)
    {
        var args = new JsonObject();
        foreach (var (k, v) in pairs)
            args.Set(k, v);
        var res = MaldaDocsService.ExecuteTool(args);
        Assert.Equal(Interpreter.ValueType.Object, res.Type);
        return Assert.IsType<JsonObject>(res.AsObject());
    }

    [Fact]
    public void MaldaDocs_Overview_ListsLlmPackReferenceManualChaptersAndExamples()
    {
        var obj = ExecuteDocs(("action", RuntimeValue.String("overview")));
        Assert.True(obj.Get("ok").AsBoolean());

        var llmFiles = obj.Get("llmPackFiles").AsArray().Select(v => v.AsString()).ToList();
        Assert.Contains("docs/llm/malda-syntax.md", llmFiles);
        Assert.Contains("docs/llm/malda-gotchas.md", llmFiles);
        Assert.Contains("docs/llm/malda-builtins.tsv", llmFiles);
        Assert.True(obj.Get("fewShotCount").AsInteger() >= 20);

        var chapters = obj.Get("referenceManualChapters").AsArray();
        Assert.True(chapters.Count >= 35, $"Expected >= 35 chapters, got {chapters.Count}");
        Assert.Contains(chapters, c => c.AsObject().Get("path").AsString() == "ReferenceManual/17-database.html");
        Assert.Contains(chapters, c => c.AsObject().Get("path").AsString() == "ReferenceManual/10-prompts.html");

        var exampleCategories = obj.Get("exampleCategories").AsArray().Select(v => v.AsString()).ToList();
        Assert.Contains("Examples/Basics", exampleCategories);
        Assert.Contains("Examples/Agents", exampleCategories);
        Assert.Equal(Interpreter.ValueType.Null, obj.Get("maldaHome").Type);
    }

    [Fact]
    public void MaldaDocs_List_AndReadOnDirectory_BrowseExamplesAndFewShots()
    {
        var listRes = ExecuteDocs(
            ("action", RuntimeValue.String("list")),
            ("path", RuntimeValue.String("Examples/Web")));
        Assert.True(listRes.Get("ok").AsBoolean());
        Assert.Equal("list", listRes.Get("action").AsString());
        Assert.Equal("Examples/Web", listRes.Get("path").AsString());
        var files = listRes.Get("files").AsArray().Select(v => v.AsString()).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.StartsWith("Examples/Web/", f, StringComparison.OrdinalIgnoreCase));

        // Passing a directory to action='read' falls back to listing instead of failing
        var readDirRes = ExecuteDocs(
            ("action", RuntimeValue.String("read")),
            ("path", RuntimeValue.String("Examples/Web")));
        Assert.True(readDirRes.Get("ok").AsBoolean());
        Assert.Equal("list", readDirRes.Get("action").AsString());
        Assert.NotEmpty(readDirRes.Get("files").AsArray());

        // Shorthand 'few-shot' resolves to docs/llm/few-shot
        var fewShotRes = ExecuteDocs(
            ("action", RuntimeValue.String("list")),
            ("path", RuntimeValue.String("few-shot")));
        Assert.True(fewShotRes.Get("ok").AsBoolean());
        Assert.Equal("docs/llm/few-shot", fewShotRes.Get("path").AsString());
        Assert.NotEmpty(fewShotRes.Get("files").AsArray());

        // Traversal is still blocked
        var badRes = ExecuteDocs(
            ("action", RuntimeValue.String("list")),
            ("path", RuntimeValue.String("Examples/../MaldaLang")));
        Assert.False(badRes.Get("ok").AsBoolean());
    }

    [Fact]
    public void MaldaDocs_OutsidePathHint_RedirectsExamplesAndManualToMaldaDocs()
    {
        var dirHint = MaldaDocsService.TryBuildOutsidePathHint("C:/malda/Examples/Web");
        Assert.Contains("malda_docs", dirHint);
        Assert.Contains("action: \"list\", path: \"Examples/Web\"", dirHint);

        var fileHint = MaldaDocsService.TryBuildOutsidePathHint("C:\\malda\\ReferenceManual\\17-database.html");
        Assert.Contains("malda_docs", fileHint);
        Assert.Contains("action: \"read\", path: \"ReferenceManual/17-database.html\"", fileHint);

        Assert.Equal("", MaldaDocsService.TryBuildOutsidePathHint("C:/Windows/win.ini"));
    }

    [Fact]
    public void MaldaDocs_Search_FindsBuiltInsGlossaryHeadingsFewShotsAndExamples()
    {
        var builtinRes = ExecuteDocs(
            ("action", RuntimeValue.String("search")),
            ("query", RuntimeValue.String("randomInt")),
            ("scope", RuntimeValue.String("builtins")));
        Assert.True(builtinRes.Get("ok").AsBoolean());
        var builtins = builtinRes.Get("builtins").AsArray();
        Assert.NotEmpty(builtins);
        Assert.Contains(builtins, b => b.AsObject().Get("name").AsString() == "randomInt");

        var manualRes = ExecuteDocs(
            ("action", RuntimeValue.String("search")),
            ("query", RuntimeValue.String("SqliteClient")),
            ("scope", RuntimeValue.String("manual")));
        Assert.True(manualRes.Get("ok").AsBoolean());
        var manualHits = manualRes.Get("manual").AsArray();
        Assert.NotEmpty(manualHits);
        Assert.Contains(manualHits, h => h.AsObject().Get("path").AsString().Contains("17-database.html", StringComparison.OrdinalIgnoreCase));

        var allRes = ExecuteDocs(
            ("action", RuntimeValue.String("search")),
            ("query", RuntimeValue.String("workflow")),
            ("scope", RuntimeValue.String("all")));
        Assert.True(allRes.Get("ok").AsBoolean());
        Assert.True(allRes.Get("totalHits").AsInteger() > 0);
        Assert.NotEmpty(allRes.Get("llmPack").AsArray());
        Assert.NotEmpty(allRes.Get("manual").AsArray());
    }

    [Fact]
    public void MaldaDocs_Read_ExtractsCleanReferenceManualHtmlSectionAndPaginates()
    {
        var sectionRes = ExecuteDocs(
            ("action", RuntimeValue.String("read")),
            ("path", RuntimeValue.String("ReferenceManual/10-prompts.html#template")),
            ("maxLines", RuntimeValue.Integer(80)));
        Assert.True(sectionRes.Get("ok").AsBoolean());
        Assert.Equal("ReferenceManual/10-prompts.html", sectionRes.Get("path").AsString());
        Assert.Equal("template", sectionRes.Get("section").AsString());

        var content = sectionRes.Get("content").AsString();
        Assert.Contains("10.1 Overview", content);
        Assert.Contains("```malda", content);
        Assert.DoesNotContain("<nav>", content);
        Assert.DoesNotContain("<link rel=", content);
        Assert.DoesNotContain("<!DOCTYPE", content);

        var syntaxRes = ExecuteDocs(
            ("action", RuntimeValue.String("read")),
            ("path", RuntimeValue.String("malda-syntax.md")),
            ("offsetLine", RuntimeValue.Integer(1)),
            ("maxLines", RuntimeValue.Integer(25)));
        Assert.True(syntaxRes.Get("ok").AsBoolean());
        Assert.Equal("docs/llm/malda-syntax.md", syntaxRes.Get("path").AsString());
        Assert.Equal(25, syntaxRes.Get("endLine").AsInteger());
        Assert.True(syntaxRes.Get("truncated").AsBoolean());
    }

    [Fact]
    public void MaldaDocs_Read_BlocksPathTraversalAndOutsideFiles()
    {
        var traversal = ExecuteDocs(
            ("action", RuntimeValue.String("read")),
            ("path", RuntimeValue.String("docs/llm/../../MaldaLang/Program.cs")));
        Assert.False(traversal.Get("ok").AsBoolean());

        var outside = ExecuteDocs(
            ("action", RuntimeValue.String("read")),
            ("path", RuntimeValue.String("MaldaLang/Program.cs")));
        Assert.False(outside.Get("ok").AsBoolean());

        var abs = ExecuteDocs(
            ("action", RuntimeValue.String("read")),
            ("path", RuntimeValue.String(Path.Combine(RepoRoot(), "README.md"))));
        Assert.False(abs.Get("ok").AsBoolean());
    }

    private static Dictionary<string, ToolInstance> GetAgentTools(AgentInstance agent)
    {
        var conv = Assert.IsType<ConversationInstance>(agent.GetConversation().AsObject());
        var toolsField = typeof(ConversationInstance).GetField("_tools", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(toolsField);
        return Assert.IsType<Dictionary<string, ToolInstance>>(toolsField!.GetValue(conv));
    }

    [Fact]
    public void DevAgent_And_MaldaCodingAgent_RegisterMaldaDocsAsParallelSafeTool()
    {
        var externalDir = Path.Combine(Path.GetTempPath(), $"malda_docs_ext_{Guid.NewGuid():N}");
        Directory.CreateDirectory(externalDir);
        try
        {
            var docsTool = Assert.IsType<ToolInstance>(BuiltInTools.CreateMaldaDocsTool().AsObject());
            Assert.True(ConversationInstance.IsParallelSafeBuiltInTool(docsTool, "malda_docs"));
            Assert.True(ConversationInstance.IsNamedBuiltInTool("malda_docs"));

            var devRw = new DevAgentInstance("Coder", "dev", "Write code", (LLMClientInstance?)null, externalDir, false, null, false, false);
            var devRo = new DevAgentInstance("Reviewer", "reviewer", "Review code", (LLMClientInstance?)null, externalDir, false, null, true, false);
            var devPrd = new DevAgentInstance("Interviewer", "pm", "Draft PRD", (LLMClientInstance?)null, externalDir, false, null, false, true);
            var maldaAgent = new MALDACodingAgentInstance("MaldaDev", "dev", "Write MALDA", (LLMClientInstance?)null, externalDir, null);

            var rwTools = GetAgentTools(devRw);
            var roTools = GetAgentTools(devRo);
            var prdTools = GetAgentTools(devPrd);
            var maldaTools = GetAgentTools(maldaAgent);

            Assert.Contains("malda_docs", rwTools.Keys);
            Assert.Contains("malda_docs", roTools.Keys);
            Assert.DoesNotContain("malda_docs", prdTools.Keys);
            Assert.Contains("malda_docs", maldaTools.Keys);

            // Executing through the agent's ConversationInstance (rooted at an unrelated temp folder)
            // still resolves MALDA docs via MaldaDocsService.ResolveMaldaHome().
            var conv = Assert.IsType<ConversationInstance>(devRw.GetConversation().AsObject());
            var execMethod = typeof(ConversationInstance).GetMethod("ExecuteMaldaTool", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(execMethod);
            var argsObj = new JsonObject();
            argsObj.Set("action", RuntimeValue.String("search"));
            argsObj.Set("query", RuntimeValue.String("HttpServer"));
            argsObj.Set("scope", RuntimeValue.String("manual"));
            var toolResult = Assert.IsType<RuntimeValue>(execMethod!.Invoke(conv, new object?[] { "malda_docs", docsTool, RuntimeValue.Object(argsObj), argsObj, null, null }));
            Assert.Equal(Interpreter.ValueType.Object, toolResult.Type);
            var obj = Assert.IsType<JsonObject>(toolResult.AsObject());
            Assert.True(obj.Get("ok").AsBoolean());
            Assert.True(obj.Get("totalHits").AsInteger() > 0);
        }
        finally
        {
            if (Directory.Exists(externalDir)) Directory.Delete(externalDir, true);
        }
    }

    [Fact]
    public void MaldaDocs_ResolveMaldaHome_DiscoversInstallFromPathWhenMaldaHomeUnset()
    {
        var fakeInstall = Path.Combine(Path.GetTempPath(), "malda_path_discover_" + Guid.NewGuid().ToString("N"));
        var binDir = Path.Combine(fakeInstall, "bin");
        var llmDir = Path.Combine(fakeInstall, "docs", "llm");
        try
        {
            Directory.CreateDirectory(binDir);
            Directory.CreateDirectory(llmDir);
            var exeName = OperatingSystem.IsWindows() ? "malda.exe" : "malda";
            File.WriteAllText(Path.Combine(binDir, exeName), "");
            File.WriteAllText(Path.Combine(llmDir, "malda-syntax.md"), "# MALDA Syntax\n");

            var fakePath = string.Join(Path.PathSeparator, new[]
            {
                Path.Combine(fakeInstall, "nonexistent"),
                binDir
            });

            var seeds = MaldaDocsService.EnumeratePathMaldaDirectories(fakePath).ToList();
            Assert.Contains(binDir, seeds);

            var resolved = MaldaDocsService.ResolveMaldaHomeFromSeeds(seeds);
            Assert.NotNull(resolved);
            Assert.Equal(Path.GetFullPath(fakeInstall), resolved!.Value.HomeDir);
            Assert.Equal(Path.GetFullPath(llmDir), resolved.Value.LlmDir);
        }
        finally
        {
            if (Directory.Exists(fakeInstall)) Directory.Delete(fakeInstall, true);
        }
    }
}
