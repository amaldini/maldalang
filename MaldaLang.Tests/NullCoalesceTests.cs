// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class NullCoalesceTests : TestBase
{
    [Fact]
    public void NullCoalesce_KeepsNonNullValues()
    {
        var output = RunProgram("""
            print(0 ?? 1);
            print(false ?? true);
            print("hi" ?? "x");
            print(null ?? "fallback");
            print((null ?? null) ?? "z");
            """).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("0", output[0].Trim());
        Assert.Equal("false", output[1].Trim());
        Assert.Equal("hi", output[2].Trim());
        Assert.Equal("fallback", output[3].Trim());
        Assert.Equal("z", output[4].Trim());
    }

    [Fact]
    public void NullCoalesce_CombinesWithNullConditional()
    {
        var output = RunProgram("""
            var user = null;
            print(user?.name ?? "guest");
            print("|" + str.trimText(user?.name) + "|");
            var obj = { "name": "Ada" };
            print(obj?.name ?? "guest");
            """).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("guest", output[0].Trim());
        Assert.Equal("||", output[1].Trim());
        Assert.Equal("Ada", output[2].Trim());
    }

    [Fact]
    public void NullCoalesce_ShortCircuitsRightSide()
    {
        var output = RunProgram("""
            var hits = 0;
            function bump() {
                hits = hits + 1;
                return "B";
            }
            print("A" ?? bump());
            print(hits);
            print(null ?? bump());
            print(hits);
            """).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("A", output[0].Trim());
        Assert.Equal("0", output[1].Trim());
        Assert.Equal("B", output[2].Trim());
        Assert.Equal("1", output[3].Trim());
    }

    [Fact]
    public void NullCoalesce_MatchesInTranspiledMode()
    {
        var source = """
            print(null ?? "ok");
            print(0 ?? 9);
            var u = null;
            print(u?.x ?? "g");
            """;
        var interpreted = RunProgram(source);
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(source);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted.Replace("\r", ""), transpiled.StdOut.Replace("\r", ""));
    }

    [Fact]
    public void OptionalChaining_MethodCallAndDotBracketIndex_ShortCircuitAcrossBackends()
    {
        var source = """
            class Greeter {
                var prefix;
                function Greeter(p) {
                    this.prefix = p;
                }
                function hello(name) {
                    return this.prefix + " " + name;
                }
            }

            var calls = 0;
            function sideEffect() {
                calls = calls + 1;
                return "Ada";
            }

            var missing = null;
            io.print(missing?.hello(sideEffect()) ?? "skipped");
            io.print(calls);

            var g = new Greeter("Hi");
            io.print(g?.hello(sideEffect()) ?? "skipped");
            io.print(calls);

            var s = null;
            io.print(s?.upper() ?? "no-str");
            var s2 = "ok";
            io.print(s2?.upper() ?? "no-str");

            var arr = null;
            io.print(arr?.[0] ?? -1);
            var arr2 = [10, 20, 30];
            io.print(arr2?.[1] ?? -1);
            """;

        var interpreted = RunProgram(source).Replace("\r", "").Trim();
        Assert.Equal("skipped\n0\nHi Ada\n1\nno-str\nOK\n-1\n20", interpreted);

        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(source);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted, transpiled.StdOut.Replace("\r", "").Trim());

        var jsTestSource = """
            class Greeter {
                var prefix;
                function Greeter(p) {
                    this.prefix = p;
                }
                function hello(name) {
                    return this.prefix + " " + name;
                }
            }
            var calls = 0;
            function sideEffect() {
                calls = calls + 1;
                return "Ada";
            }
            var missing = null;
            assertEq(missing?.hello(sideEffect()) ?? "skipped", "skipped");
            assertEq(calls, 0);
            var g = new Greeter("Hi");
            assertEq(g?.hello(sideEffect()), "Hi Ada");
            assertEq(calls, 1);
            var arr = null;
            assertEq(arr?.[0] ?? -1, -1);
            var arr2 = [10, 20, 30];
            assertEq(arr2?.[1], 20);
            """;
        var tempDir = CreateTempDirectory("opt_chain_js_");
        try
        {
            var testPath = Path.Combine(tempDir, "opt_chain_test.malda");
            File.WriteAllText(testPath, jsTestSource);
            var jsOut = new StringWriter();
            var jsErr = new StringWriter();
            var compiler = new MaldaLang.Compiler.Compiler();
            var code = new MaldaLang.Testing.TestCommandRunner((src, outDir) =>
                {
                    var res = compiler.CompileToJavaScript(src, outDir);
                    return new MaldaLang.Scaffolding.JavaScriptCompileResult(res.Success, res.OutputPath, res.ErrorMessage);
                })
                .Run(new[] { testPath, "--target", "js" }, jsOut, jsErr);
            Assert.True(code == 0, jsOut.ToString() + "\n" + jsErr.ToString());
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }
}
