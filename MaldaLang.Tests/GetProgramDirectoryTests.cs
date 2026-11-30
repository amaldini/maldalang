// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using System;
using System.IO;
using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using MaldaLang.Tests.Planning;
using Xunit;
using ValueType = MaldaLang.Interpreter.ValueType;
using MaldaCompiler = MaldaLang.Compiler.Compiler;

namespace MaldaLang.Tests;

public class GetProgramDirectoryTests : TestBase
{
    [Fact]
    public void GetProgramDirectory_UsesSourceScriptDirectory_WhenFileExists()
    {
        var tempDir = CreateTempDirectory("gpd_src_");
        var scriptPath = Path.Combine(tempDir, "probe.malda");
        File.WriteAllText(scriptPath, "print(getProgramDirectory());\n");

        var interpreter = new Interpreter.Interpreter(currentFile: scriptPath);
        var result = BuiltInFunctions.CallBuiltIn(
            "getProgramDirectory",
            new System.Collections.Generic.List<RuntimeValue>(),
            interpreter);

        Assert.Equal(ValueType.String, result.Type);
        Assert.Equal(
            Path.GetFullPath(tempDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(result.AsString()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            ignoreCase: true);
    }

    [Fact]
    public void GetProgramDirectory_IgnoresTranspiledPlaceholder_UsesProcessDirectory()
    {
        var interpreter = new Interpreter.Interpreter(currentFile: "transpiled");
        var result = BuiltInFunctions.CallBuiltIn(
            "getProgramDirectory",
            new System.Collections.Generic.List<RuntimeValue>(),
            interpreter);

        Assert.Equal(ValueType.String, result.Type);
        var expected = Path.GetDirectoryName(Path.GetFullPath(System.Environment.ProcessPath!))!;
        Assert.Equal(
            Path.GetFullPath(expected).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(result.AsString()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            ignoreCase: true);
    }

    [Fact]
    public void MaldaTest_PassesCurrentFile_SoGetProgramDirectoryIsTheTestFolder()
    {
        var tempDir = CreateTempDirectory("gpd_test_");
        try
        {
            var testPath = Path.Combine(tempDir, "probe.test.malda");
            File.WriteAllText(Path.Combine(tempDir, "marker.txt"), "ok");
            File.WriteAllText(
                testPath,
                "var marker = io.pathJoin(getProgramDirectory(), \"marker.txt\");\nassert(io.pathExists(marker), \"getProgramDirectory should be the test file folder\");\n");

            var output = new StringWriter();
            var error = new StringWriter();
            var code = new MaldaLang.Testing.TestCommandRunner().Run(new[] { testPath }, output, error);

            Assert.Equal(0, code);
            Assert.Equal(string.Empty, error.ToString());
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void SourceRequiresLLamaSharp_DetectsLlamaEmbedder()
    {
        Assert.True(MaldaCompiler.SourceRequiresLLamaSharp("var e = new LlamaEmbedder(\"m.gguf\");"));
        Assert.False(MaldaCompiler.SourceRequiresLLamaSharp("print(\"hello\");"));
    }

    [Fact]
    public void IoScriptDirScriptPathCwdAndWriteFileAtomic_WorkInInterpreterAndTranspile()
    {
        var tempDir = CreateTempDirectory("io_helpers_");
        try
        {
            var scriptPath = Path.Combine(tempDir, "probe.malda");
            var outPath = Path.Combine(tempDir, "nested", "state.json");
            var outPathEsc = outPath.Replace("\\", "\\\\");
            var source = $@"
io.print(""CWD="" + io.cwd());
io.print(""SDIR="" + io.scriptDir());
io.print(""SPATH="" + io.scriptPath());
var ok1 = io.writeFileAtomic(""{outPathEsc}"", ""first"");
var ok2 = io.writeFileAtomic(""{outPathEsc}"", {{ ""step"": 2 }});
io.print(""W1="" + string(ok1));
io.print(""W2="" + string(ok2));
io.print(""CONTENT="" + io.readFile(""{outPathEsc}""));
";
            File.WriteAllText(scriptPath, source);

            var lexer = new Lexer(source, scriptPath);
            var statements = new MaldaLang.Parser.Parser(lexer.Tokenize(), scriptPath).Parse();
            var interpreter = new Interpreter.Interpreter(currentFile: scriptPath);
            var sw = new StringWriter();
            var oldOut = Console.Out;
            Console.SetOut(sw);
            try
            {
                interpreter.InterpretAsync(statements).GetAwaiter().GetResult();
            }
            finally
            {
                Console.SetOut(oldOut);
            }

            var output = sw.ToString();
            Assert.Contains("CWD=" + Directory.GetCurrentDirectory(), output);
            Assert.Contains("SDIR=" + Path.GetFullPath(tempDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), output, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("SPATH=" + Path.GetFullPath(scriptPath), output, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("W1=true", output);
            Assert.Contains("W2=true", output);
            Assert.Contains("\"step\":2", output.Replace(" ", ""));
            // No leftover .tmp files in target directory
            var nestedFiles = Directory.GetFiles(Path.Combine(tempDir, "nested"));
            Assert.Single(nestedFiles);

            // Verify C# transpile parity for io.cwd / io.scriptDir / io.scriptPath / io.writeFileAtomic
            var transpileOutPath = Path.Combine(tempDir, "nested2", "atomic.txt");
            var transpileOutEsc = transpileOutPath.Replace("\\", "\\\\");
            var transpileSource = $@"
io.print(""CWD_NONEMPTY="" + string(str.length(io.cwd()) > 0));
io.print(""SDIR_NONEMPTY="" + string(str.length(io.scriptDir()) > 0));
io.print(""SPATH_NONEMPTY="" + string(str.length(io.scriptPath()) > 0));
io.print(""ATOMIC="" + string(io.writeFileAtomic(""{transpileOutEsc}"", ""atomic-ok"")));
io.print(""READ="" + io.readFile(""{transpileOutEsc}""));
";
            var compiled = TranspiledTestRunner.CompileAndRunFromSource(transpileSource);
            Assert.Equal(0, compiled.ExitCode);
            Assert.Contains("CWD_NONEMPTY=true", compiled.StdOut);
            Assert.Contains("SDIR_NONEMPTY=true", compiled.StdOut);
            Assert.Contains("SPATH_NONEMPTY=true", compiled.StdOut);
            Assert.Contains("ATOMIC=true", compiled.StdOut);
            Assert.Contains("READ=atomic-ok", compiled.StdOut);

            // Namespace-only: no flat global aliases
            Assert.Null(BuiltInRegistry.GetDescriptor("cwd"));
            Assert.Null(BuiltInRegistry.GetDescriptor("scriptDir"));
            Assert.Null(BuiltInRegistry.GetDescriptor("scriptPath"));
            Assert.Null(BuiltInRegistry.GetDescriptor("writeFileAtomic"));
            Assert.Null(BuiltInRegistry.GetDescriptor("readJson"));
            Assert.Null(BuiltInRegistry.GetDescriptor("writeJsonAtomic"));
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task IoJsonHelpers_ReadJsonAndWriteJsonAtomic_WorkInInterpreterAndCSharpTranspile()
    {
        var tempDir = CreateTempDirectory("io_json_");
        try
        {
            var dataPath = Path.Combine(tempDir, "nested", "state.json");
            var corruptPath = Path.Combine(tempDir, "corrupt.json");
            var missingPath = Path.Combine(tempDir, "missing.json");
            File.WriteAllText(corruptPath, "{ not valid json");

            var dataEsc = dataPath.Replace("\\", "\\\\");
            var corruptEsc = corruptPath.Replace("\\", "\\\\");
            var missingEsc = missingPath.Replace("\\", "\\\\");

            var source = $@"
var wrote = io.writeJsonAtomic(""{dataEsc}"", {{ ""name"": ""malda"", ""counts"": [1, 2, 3], ""ok"": true }});
var loaded = io.readJson(""{dataEsc}"");
var fbMissing = io.readJson(""{missingEsc}"", {{ ""fallback"": true }});
var fbCorrupt = io.readJson(""{corruptEsc}"", [99]);
var threwMissing = false;
try {{
    io.readJson(""{missingEsc}"");
}} catch (e) {{
    threwMissing = true;
}}
var threwCorrupt = false;
try {{
    io.readJson(""{corruptEsc}"");
}} catch (e) {{
    threwCorrupt = true;
}}
io.print(""WROTE="" + string(wrote));
io.print(""NAME="" + loaded.name);
io.print(""COUNT1="" + string(loaded.counts[1]));
io.print(""OK="" + string(loaded.ok));
io.print(""FB_MISSING="" + string(fbMissing.fallback));
io.print(""FB_CORRUPT="" + string(fbCorrupt[0]));
io.print(""THREW_MISSING="" + string(threwMissing));
io.print(""THREW_CORRUPT="" + string(threwCorrupt));
";
            var interpOut = await RunProgramAsync(source);
            Assert.Contains("WROTE=true", interpOut);
            Assert.Contains("NAME=malda", interpOut);
            Assert.Contains("COUNT1=2", interpOut);
            Assert.Contains("OK=true", interpOut);
            Assert.Contains("FB_MISSING=true", interpOut);
            Assert.Contains("FB_CORRUPT=99", interpOut);
            Assert.Contains("THREW_MISSING=true", interpOut);
            Assert.Contains("THREW_CORRUPT=true", interpOut);

            var compiled = TranspiledTestRunner.CompileAndRunFromSource(source);
            Assert.Equal(0, compiled.ExitCode);
            Assert.Contains("WROTE=true", compiled.StdOut);
            Assert.Contains("NAME=malda", compiled.StdOut);
            Assert.Contains("COUNT1=2", compiled.StdOut);
            Assert.Contains("OK=true", compiled.StdOut);
            Assert.Contains("FB_MISSING=true", compiled.StdOut);
            Assert.Contains("FB_CORRUPT=99", compiled.StdOut);
            Assert.Contains("THREW_MISSING=true", compiled.StdOut);
            Assert.Contains("THREW_CORRUPT=true", compiled.StdOut);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task StrIncludes_WorksOnStringsAndArraysAcrossAllThreeBackends()
    {
        var source = @"
io.print(""S1="" + string(str.includes(""hello world"", ""world"")));
io.print(""S2="" + string(str.includes(""hello world"", ""xyz"")));
io.print(""S3="" + string(str.includes(""item-42"", 42)));
io.print(""A1="" + string(str.includes([1, 2, 3], 2)));
io.print(""A2="" + string(str.includes([1, 2, 3], 9)));
io.print(""A3="" + string(str.includes([""a"", ""b""], ""b"")));
";
        var expected = new[] { "S1=true", "S2=false", "S3=true", "A1=true", "A2=false", "A3=true" };

        var interpOut = await RunProgramAsync(source);
        foreach (var line in expected) Assert.Contains(line, interpOut);

        var compiled = TranspiledTestRunner.CompileAndRunFromSource(source);
        Assert.Equal(0, compiled.ExitCode);
        foreach (var line in expected) Assert.Contains(line, compiled.StdOut);

        InterpretJsPair.AssertSameFromSource(source, "str-includes-parity");
    }
}
