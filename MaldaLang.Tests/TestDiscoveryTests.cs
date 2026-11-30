namespace MaldaLang.Tests;

using System.IO;
using MaldaLang.Testing;

public class TestDiscoveryTests : TestBase
{
    [Fact]
    public void Discover_ReturnsDeterministicSortedTestFiles()
    {
        var root = CreateTempDirectory("malda_discovery_");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "tests"));
            File.WriteAllText(Path.Combine(root, "tests", "b.spec.malda"), "print(\"b\");");
            File.WriteAllText(Path.Combine(root, "tests", "a.test.malda"), "print(\"a\");");
            File.WriteAllText(Path.Combine(root, "tests", "ignore.malda"), "print(\"x\");");

            var discovery = new TestDiscovery();
            var files = discovery.Discover(root);

            Assert.Equal(3, files.Count);
            Assert.EndsWith("a.test.malda", files[0], System.StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("b.spec.malda", files[1], System.StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("ignore.malda", files[2], System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            SafeDeleteDirectory(root);
        }
    }

    [Fact]
    public void Discover_Filter_RestrictsResults()
    {
        var root = CreateTempDirectory("malda_discovery_filter_");
        try
        {
            File.WriteAllText(Path.Combine(root, "api.test.malda"), "print(\"api\");");
            File.WriteAllText(Path.Combine(root, "unit.spec.malda"), "print(\"unit\");");

            var discovery = new TestDiscovery();
            var files = discovery.Discover(root, "api");

            Assert.Single(files);
            Assert.EndsWith("api.test.malda", files[0], System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            SafeDeleteDirectory(root);
        }
    }

    [Fact]
    public void Discover_FindsUnderscoreTestAndSpecSuffixes()
    {
        var root = CreateTempDirectory("malda_discovery_underscore_");
        try
        {
            File.WriteAllText(Path.Combine(root, "math_test.malda"), "assertEq(1 + 1, 2);");
            File.WriteAllText(Path.Combine(root, "parser_spec.malda"), "assertNeq(1, 2);");
            File.WriteAllText(Path.Combine(root, "helper.malda"), "io.print(\"skip\");");

            var discovery = new TestDiscovery();
            var files = discovery.Discover(root);

            Assert.Equal(2, files.Count);
            Assert.EndsWith("math_test.malda", files[0], System.StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith("parser_spec.malda", files[1], System.StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            SafeDeleteDirectory(root);
        }
    }

    [Fact]
    public void StructuredAssertions_WorkInInterpreterTranspilerAndJsTarget()
    {
        var source = """
            assertEq(2 + 2, 4, "basic math");
            assertEq([1, [2, 3]], [1, [2, 3]]);
            assertEq({ "a": 1, "b": "ok" }, { "b": "ok", "a": 1 });
            assertNeq([1, 2], [1, 3], "arrays differ");
            var errMsg = assertThrows(() => { error("boom 42"); }, "boom");
            assertEq(errMsg, "boom 42");
            var mismatch = assertThrows(() => { assertEq(1, 2, "count"); }, "count: expected 2, got 1");
            assert(str.indexOf(mismatch, "expected 2, got 1") >= 0);
            io.print("ASSERTIONS_OK");
            """;

        var interpreted = RunProgram(source);
        Assert.Contains("ASSERTIONS_OK", interpreted);

        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(source);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Contains("ASSERTIONS_OK", transpiled.StdOut);

        var tempDir = CreateTempDirectory("malda_assert_js_");
        try
        {
            var testPath = Path.Combine(tempDir, "assertions_test.malda");
            File.WriteAllText(testPath, source);
            var output = new StringWriter();
            var error = new StringWriter();
            var compiler = new MaldaLang.Compiler.Compiler();
            var code = new TestCommandRunner((src, outDir) =>
                {
                    var res = compiler.CompileToJavaScript(src, outDir);
                    return new MaldaLang.Scaffolding.JavaScriptCompileResult(res.Success, res.OutputPath, res.ErrorMessage);
                })
                .Run(new[] { testPath, "--target", "js" }, output, error);
            Assert.Equal(0, code);
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }
}
