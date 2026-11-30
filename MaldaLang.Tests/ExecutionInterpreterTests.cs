using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using MaldaLang.PackageManager;
using MaldaLang.PackageManager.Models;
using MaldaLang.Parser;
using Xunit;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class ExecutionInterpreterTests : TestBase
{
    private sealed record PackageFile(string RelativePath, string Contents);

    private async Task InterpretAsync(Interpreter.Interpreter interpreter, string source)
    {
        var lexer = new Lexer(source);
        var tokens = lexer.Tokenize();
        var parser = new Parser.Parser(tokens);
        var statements = parser.Parse();

        Assert.Empty(parser.Errors);
        await interpreter.InterpretAsync(statements);
    }

    private async Task<string> RunWithInterpreterAsync(Interpreter.Interpreter interpreter, string source)
    {
        RedirectConsole();
        try
        {
            await InterpretAsync(interpreter, source);
            return GetOutput();
        }
        finally
        {
            RestoreConsole();
        }
    }

    private static ModuleLoader CreateTestModuleLoader(PackageStorage storage)
    {
        var originalRegistryUrl = System.Environment.GetEnvironmentVariable("MALDA_REGISTRY_URL");
        System.Environment.SetEnvironmentVariable("MALDA_REGISTRY_URL", "https://test-registry.maldalang.com");
        try
        {
            var registry = new PackageRegistry(storage);
            var resolver = new ModuleResolver(storage, registry);
            return new ModuleLoader(resolver);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("MALDA_REGISTRY_URL", originalRegistryUrl);
        }
    }

    private static void InstallPackage(
        PackageStorage storage,
        string packageName,
        string version,
        string mainContents,
        List<PackageFile>? additionalFiles = null,
        Dictionary<string, string>? exports = null)
    {
        var sourceDir = Path.Combine(Path.GetTempPath(), "execution_interp_pkg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sourceDir);

        try
        {
            var libDir = Path.Combine(sourceDir, "lib");
            Directory.CreateDirectory(libDir);
            File.WriteAllText(Path.Combine(libDir, "index.malda"), mainContents);

            if (additionalFiles != null)
            {
                foreach (var file in additionalFiles)
                {
                    var fullPath = Path.Combine(sourceDir, file.RelativePath);
                    var parentDir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }

                    File.WriteAllText(fullPath, file.Contents);
                }
            }

            storage.InstallPackage(packageName, version, sourceDir);
            storage.SavePackageMetadata(packageName, version, new PackageMetadata
            {
                Name = packageName,
                Version = version,
                Main = "lib/index.malda",
                Exports = exports
            });
        }
        finally
        {
            if (Directory.Exists(sourceDir))
            {
                Directory.Delete(sourceDir, true);
            }
        }
    }

    private static void SetModuleLoader(Interpreter.Interpreter interpreter, ModuleLoader moduleLoader)
    {
        var moduleLoaderField = typeof(Interpreter.Interpreter).GetField("_moduleLoader", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(moduleLoaderField);
        moduleLoaderField!.SetValue(interpreter, moduleLoader);
    }

    [Fact]
    public async Task CreateExecutionInterpreter_RebindsFunctionClosuresToCopiedGlobals()
    {
        var root = new Interpreter.Interpreter();
        await InterpretAsync(root,
            """
            var baseValue = 10;
            function addBase(x) {
                return baseValue + x;
            }
            """);

        var child = root.CreateExecutionInterpreter();

        var childOutput = await RunWithInterpreterAsync(child,
            """
            baseValue = 20;
            print(addBase(5));
            """);

        var rootOutput = await RunWithInterpreterAsync(root,
            """
            print(addBase(5));
            """);

        Assert.Equal("25", childOutput);
        Assert.Equal("15", rootOutput);
    }

    [Fact]
    public async Task CreateExecutionInterpreter_DoesNotShareMutableGlobalObjects()
    {
        var root = new Interpreter.Interpreter();
        await InterpretAsync(root,
            """
            var config = { count: 1 };
            function currentCount() {
                return config.count;
            }
            """);

        var child = root.CreateExecutionInterpreter();

        var childOutput = await RunWithInterpreterAsync(child,
            """
            config.count = 2;
            print(currentCount());
            """);

        var rootOutput = await RunWithInterpreterAsync(root,
            """
            print(currentCount());
            """);

        Assert.Equal("2", childOutput);
        Assert.Equal("1", rootOutput);
    }

    [Fact]
    public async Task CreateExecutionInterpreter_PreservesClassesAndBuiltIns()
    {
        var root = new Interpreter.Interpreter();
        await InterpretAsync(root,
            """
            class Greeter {
                function shout() {
                    return upper("hello");
                }
            }
            """);

        var child = root.CreateExecutionInterpreter();

        var output = await RunWithInterpreterAsync(child,
            """
            var greeter = new Greeter();
            print(greeter.shout());
            print(string(123));
            """);

        var lines = output.Split('\n');
        Assert.Equal("HELLO", lines[0]);
        Assert.Equal("123", lines[1]);
    }

    [Fact]
    public async Task CreateExecutionInterpreter_PreservesDirectImportsAlreadyLoadedInRootGlobals()
    {
        var packagesDir = CreateTempDirectory("execution_import_globals_pkgs_");
        try
        {
            var storage = new PackageStorage(packagesDir);
            InstallPackage(
                storage,
                "sharedlib",
                "1.0.0",
                """
                var answer = 7;
                """);

            var root = new Interpreter.Interpreter();
            SetModuleLoader(root, CreateTestModuleLoader(storage));

            await InterpretAsync(root,
                """
                using sharedlib;
                """);

            var child = root.CreateExecutionInterpreter();

            var output = await RunWithInterpreterAsync(child,
                """
                print(answer);
                """);

            Assert.Equal("7", output);
        }
        finally
        {
            SafeDeleteDirectory(packagesDir);
        }
    }

    [Fact]
    public async Task CreateExecutionInterpreter_ReimportUsesFreshModuleLoaderCache()
    {
        var packagesDir = CreateTempDirectory("execution_import_cache_pkgs_");
        try
        {
            var storage = new PackageStorage(packagesDir);
            InstallPackage(
                storage,
                "once",
                "1.0.0",
                """
                print("module init");
                var answer = 7;
                """);

            var moduleLoader = CreateTestModuleLoader(storage);
            var root = new Interpreter.Interpreter();
            SetModuleLoader(root, moduleLoader);

            var rootFirstOutput = await RunWithInterpreterAsync(root,
                """
                using once;
                print(answer);
                """);

            var child = root.CreateExecutionInterpreter();
            SetModuleLoader(child, CreateTestModuleLoader(storage));

            var childOutput = await RunWithInterpreterAsync(child,
                """
                using once;
                print(answer);
                """);

            var rootSecondOutput = await RunWithInterpreterAsync(root,
                """
                using once;
                print(answer);
                """);

            Assert.Equal("module init\n7", rootFirstOutput);
            Assert.Equal("module init\n7", childOutput);
            Assert.Equal("7", rootSecondOutput);
        }
        finally
        {
            SafeDeleteDirectory(packagesDir);
        }
    }

    [Fact]
    public async Task CreateExecutionInterpreter_PreservesActorsAndNestedSpawns()
    {
        var dir = CreateTempDirectory("execution_actors_");
        var outFile = Path.Combine(dir, "actor_result.txt").Replace("\\", "/");
        try
        {
            var root = new Interpreter.Interpreter();
            await InterpretAsync(root,
                $$"""
                function writeResult(msg) {
                    io.writeFile("{{outFile}}", msg);
                }

                actor LeafWorker {
                    on finish(msg) {
                        writeResult("leaf:" + msg);
                    }
                }

                actor OuterRunner {
                    on kick(label) {
                        var leaf = spawn LeafWorker();
                        sleep(20);
                        send leaf.finish(label);
                    }
                }

                function triggerRun(label) {
                    var runner = spawn OuterRunner();
                    sleep(20);
                    send runner.kick(label);
                    return "accepted:" + label;
                }
                """);

            var child = root.CreateExecutionInterpreter();
            var output = await RunWithInterpreterAsync(child,
                """
                print(triggerRun("ok"));
                """);

            Assert.Equal("accepted:ok", output);

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!File.Exists(outFile) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(25);
            }

            Assert.True(File.Exists(outFile), "Expected nested actor spawned from execution interpreter to write result file.");
            Assert.Equal("leaf:ok", File.ReadAllText(outFile));
        }
        finally
        {
            SafeDeleteDirectory(dir);
        }
    }

    [Fact]
    public async Task CreateExecutionInterpreter_PreservesSumTypeConstructorsAndRegisteredTools()
    {
        var root = new Interpreter.Interpreter();
        await InterpretAsync(root,
            """
            type Outcome = Ok(v) | Err(msg);

            @Tool("ping_tool", "Ping tool")
            function pingTool(x) {
                return "pong:" + string(x);
            }

            function wrapOk(v) {
                return Ok(v);
            }
            """);

        Assert.NotNull(ToolRegistry.Instance.GetTool("ping_tool"));

        var child = root.CreateExecutionInterpreter();

        Assert.NotNull(ToolRegistry.Instance.GetTool("ping_tool"));

        var output = await RunWithInterpreterAsync(child,
            """
            var res = wrapOk(42);
            match res {
                case Ok(n): print("OK:" + string(n));
                case Err(e): print("ERR:" + string(e));
            }
            """);

        Assert.Equal("OK:42", output);
    }

    [Fact]
    public async Task RunInIsolatedActivation_IsolatesConcurrentCallsAndSharesGlobals()
    {
        var root = new Interpreter.Interpreter();
        await InterpretAsync(root,
            """
            var sharedCount = 0;

            function recurseSum(n) {
                if (n <= 0) {
                    return 0;
                }
                return n + recurseSum(n - 1);
            }

            function compute(id, delayMs) {
                var localTag = "req-" + string(id);
                sleep(delayMs);
                var sum = recurseSum(id);
                return localTag + ":" + string(sum);
            }

            function bumpShared() {
                sharedCount = sharedCount + 1;
                return sharedCount;
            }
            """);

        var computeFn = root._globals.Get("compute").AsFunction();
        var bumpFn = root._globals.Get("bumpShared").AsFunction();

        // Sequential global mutations persist across isolated activations (matching C# transpiled mode)
        var b1 = await root.CallFunctionInIsolatedActivationAsync(bumpFn, new List<RuntimeValue>());
        var b2 = await root.CallFunctionInIsolatedActivationAsync(bumpFn, new List<RuntimeValue>());
        Assert.Equal(1, b1.AsInteger());
        Assert.Equal(2, b2.AsInteger());
        Assert.Equal(2, root._globals.Get("sharedCount").AsInteger());

        // Overlapping concurrent calls stay isolated in their own activations (locals, recursion, return)
        var tasks = Enumerable.Range(1, 16)
            .Select(i => Task.Run(() => root.CallFunctionInIsolatedActivationAsync(
                computeFn,
                new List<RuntimeValue> { RuntimeValue.Integer(i), RuntimeValue.Integer((17 - i) * 3) })))
            .ToArray();

        var results = await Task.WhenAll(tasks);
        for (var i = 1; i <= 16; i++)
        {
            var expected = $"req-{i}:{i * (i + 1) / 2}";
            Assert.Equal(expected, results[i - 1].AsString());
        }
    }

    [Fact]
    public async Task HttpServer_IsolatedActivations_PersistGlobalsAndIsolateConcurrentRequests()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var root = new Interpreter.Interpreter();
        HttpServerInstance? server = null;
        try
        {
            await InterpretAsync(root,
                $$"""
                var hits = 0;
                var server = new HttpServer({{port}}, null, null, "127.0.0.1");

                function fact(n) {
                    if (n <= 1) { return 1; }
                    return n * fact(n - 1);
                }

                @POST("/inc")
                function onInc() {
                    hits = hits + 1;
                    return string(hits);
                }

                @GET("/calc/{n}")
                function onCalc(n) {
                    var num = int(n);
                    var label = "n=" + string(num);
                    sleep((10 - num) * 5);
                    return label + ",fact=" + string(fact(num));
                }

                server.start();
                """);

            server = root._globals.Get("server").AsObject() as HttpServerInstance;
            Assert.NotNull(server);

            using var http = new HttpClient();
            Assert.Equal("1", await (await http.PostAsync($"http://127.0.0.1:{port}/inc", null)).Content.ReadAsStringAsync());
            Assert.Equal("2", await (await http.PostAsync($"http://127.0.0.1:{port}/inc", null)).Content.ReadAsStringAsync());
            Assert.Equal("3", await (await http.PostAsync($"http://127.0.0.1:{port}/inc", null)).Content.ReadAsStringAsync());

            var concurrent = Enumerable.Range(1, 8)
                .Select(n => http.GetStringAsync($"http://127.0.0.1:{port}/calc/{n}"))
                .ToArray();

            var responses = await Task.WhenAll(concurrent);
            int Factorial(int x) => x <= 1 ? 1 : x * Factorial(x - 1);
            for (var n = 1; n <= 8; n++)
            {
                Assert.Equal($"n={n},fact={Factorial(n)}", responses[n - 1]);
            }
        }
        finally
        {
            server?.Stop();
        }
    }
}
