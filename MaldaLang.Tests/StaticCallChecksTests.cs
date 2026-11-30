// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaldaLang.IDE;
using MaldaLang.IDE.Models;
using MaldaLang.IDE.Services;
using Xunit;

namespace MaldaLang.Tests;

public class StaticCallChecksTests
{
    private readonly LanguageService _service = new();

    // ---------------------------------------------------------------------
    // Milestone S1: malda-stdlib (closed namespace member validation)
    // ---------------------------------------------------------------------

    [Fact]
    public void StdLib_UnknownIoMember_ReportsErrorWithSuggestionAndAutoFix()
    {
        var source = @"
var ok = io.hasDirectory(""a"");
var bad = io.hasDirectoy(""a"");
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.StdLibSource)
            .ToList();

        var diag = Assert.Single(diags);
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains("Unknown member 'hasDirectoy' on namespace 'io'", diag.Message);
        Assert.Contains("Did you mean 'io.hasDirectory'?", diag.Message);
        Assert.NotNull(diag.AutoFix);
        Assert.Equal("hasDirectory", diag.AutoFix!.TextToInsert);
        Assert.Equal("hasDirectoy".Length, diag.AutoFix.LengthToReplace);
    }

    [Fact]
    public void StdLib_MathConstantsAndValidMembers_ProduceZeroDiagnostics()
    {
        var source = @"
var a = math.PI * 2.0 + math.E + math.TAU;
var b = math.sqrt(9);
var c = str.upper(""hi"");
var d = io.pathJoin(""a"", ""b"");
var e = agents.define({ ""name"": ""a"", ""role"": ""r"", ""instructions"": ""i"" });
var f = nn.relu(1.0);
var g = buf.float64(4);
var h = ui.text(""hello"");
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.StdLibSource)
            .ToList();

        Assert.Empty(diags);
    }

    [Fact]
    public void StdLib_UnknownUiAndStrMembers_SuggestNearestMatch()
    {
        var source = @"
var a = str.toUpper(""hi"");
var b = ui.buton(""Save"");
var c = math.sqt(4);
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.StdLibSource)
            .ToList();

        Assert.Equal(3, diags.Count);
        Assert.Contains("str.upper", diags[0].Message);
        Assert.Contains("ui.button", diags[1].Message);
        Assert.Contains("math.sqrt", diags[2].Message);
    }

    [Fact]
    public void StdLib_ShadowedNamespaceParameterOrLocalVar_ProducesZeroDiagnostics()
    {
        var source = @"
function custom(io, str) {
    var a = io.anythingCustom();
    var b = str.nonExistent();
    return a + b;
}

function withLocal() {
    var ui = { ""customWidget"": 1 };
    return ui.customWidget;
}
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.StdLibSource)
            .ToList();

        Assert.Empty(diags);
    }

    [Fact]
    public void StdLib_ImportJsAndShaderBodies_AreSkipped()
    {
        var source = @"
import js { Math } from ""global"";
var x = Math.clz32(42);

@shader()
function frag(uv) {
    return math.customGpuHelper(uv);
}
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.StdLibSource)
            .ToList();

        Assert.Empty(diags);
    }

    [Fact]
    public void StdLib_LenientMode_DowngradesToWarning()
    {
        var source = @"var x = io.noSuchFn(1);";
        var diags = _service.GetDiagnostics(source, strictTypesOptions: StrictTypesOptions.Lenient)
            .Where(d => d.Source == StaticCallChecksDiagnostics.StdLibSource)
            .ToList();

        var diag = Assert.Single(diags);
        Assert.Equal(DiagnosticSeverity.Warning, diag.Severity);
    }

    // ---------------------------------------------------------------------
    // Milestone S2: malda-arity (user functions, prompts, constructors)
    // ---------------------------------------------------------------------

    [Fact]
    public void Arity_UserFunctionMismatch_ReportsExpectedAndActualCount()
    {
        var source = @"
function add(a, b) {
    return a + b;
}

var ok = add(1, 2);
var tooFew = add(1);
var tooMany = add(1, 2, 3);
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.AritySource)
            .ToList();

        Assert.Equal(2, diags.Count);
        Assert.Contains("Function 'add' expects 2 arguments, got 1", diags[0].Message);
        Assert.Contains("Function 'add' expects 2 arguments, got 3", diags[1].Message);
    }

    [Fact]
    public void Arity_PromptAndConstructorMismatch_AndInheritedConstructor()
    {
        var source = @"
prompt summarize(text, maxWords) {
    system: ""Summarize concisely.""
    user: ""{text} in {maxWords} words""
}

class Base {
    var x = 0;
    var y = 0;
    function Base(x, y) {
        this.x = x;
        this.y = y;
    }
}

class Child extends Base {
    function sum() {
        return this.x + this.y;
    }
}

var p = summarize(""hello"");
var b = new Base(1);
var cOk = new Child(1, 2);
var cBad = new Child(1, 2, 3);
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.AritySource)
            .ToList();

        Assert.Equal(3, diags.Count);
        Assert.Contains("Prompt 'summarize' expects 2 arguments, got 1", diags[0].Message);
        Assert.Contains("Constructor 'Base' expects 2 arguments, got 1", diags[1].Message);
        Assert.Contains("Constructor 'Base' expects 2 arguments, got 3", diags[2].Message);
    }

    [Fact]
    public void Arity_PipeExpression_CountsPrependedLeftArgument()
    {
        var source = @"
function add(a, b) {
    return a + b;
}

function double(n) {
    return n * 2;
}

var ok1 = 5 |> add(3);
var ok2 = 5 |> double;
var ok3 = [1, 2, 3] |> map(x => x * 2);
var bad1 = 5 |> add(3, 4);
var bad2 = 5 |> add;
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.AritySource)
            .ToList();

        Assert.Equal(2, diags.Count);
        Assert.Contains("Function 'add' expects 2 arguments, got 3", diags[0].Message);
        Assert.Contains("Function 'add' expects 2 arguments, got 1", diags[1].Message);
    }

    [Fact]
    public void Arity_ShadowedByLocalCallbackOrNestedFunction_RespectsLexicalScope()
    {
        var source = @"
function work(a, b) {
    return a + b;
}

function runWithCallback(work) {
    return work(1);
}

function runWithNested() {
    function work(x) {
        return x * 2;
    }
    var ok = work(10);
    var bad = work(10, 20);
    return ok + bad;
}
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.AritySource)
            .ToList();

        var diag = Assert.Single(diags);
        Assert.Contains("Function 'work' expects 1 argument, got 2", diag.Message);
    }

    [Fact]
    public void Arity_CrossIncludeAndCrossImport_ReportsExactFileAndDeclaration()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "malda_static_checks_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var helperPath = Path.Combine(tempDir, "helpers.malda");
            File.WriteAllText(helperPath, @"
function greet(name, times) {
    return name;
}
");
            var modPath = Path.Combine(tempDir, "math_mod.malda");
            File.WriteAllText(modPath, @"
export function multiply(a, b) {
    return a * b;
}
");
            var subPath = Path.Combine(tempDir, "sub_mod.malda");
            File.WriteAllText(subPath, @"
export function subtract(a, b) {
    return a - b;
}
");
            var mainPath = Path.Combine(tempDir, "main.malda");
            var mainSource = @"
include ""helpers.malda"";
import mm = ""./math_mod.malda"";
import { subtract } from ""./sub_mod.malda"";

var a = greet(""Andrea"");
var b = mm.multiply(3);
var c = subtract(10);
var ok = greet(""Andrea"", 2);
var ok2 = mm.multiply(3, 4);
var ok3 = subtract(10, 4);
";
            File.WriteAllText(mainPath, mainSource);

            var diags = _service.GetDiagnostics(mainSource, mainPath)
                .Where(d => d.Source == StaticCallChecksDiagnostics.AritySource)
                .ToList();

            Assert.Equal(3, diags.Count);
            Assert.Contains("Function 'greet' expects 2 arguments, got 1", diags[0].Message);
            Assert.Contains("helpers.malda", diags[0].Message);
            Assert.Contains("Function 'multiply' expects 2 arguments, got 1", diags[1].Message);
            Assert.Contains("math_mod.malda", diags[1].Message);
            Assert.Contains("Function 'subtract' expects 2 arguments, got 1", diags[2].Message);
            Assert.Contains("sub_mod.malda", diags[2].Message);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    // ---------------------------------------------------------------------
    // Milestone S3: malda-arity (built-in arity catalog)
    // ---------------------------------------------------------------------

    [Fact]
    public void Arity_BuiltInCalls_CatchWrongArgumentCountsAndRespectShadowing()
    {
        var source = @"
var ok1 = str.replace(""abc"", ""a"", ""x"");
var ok2 = math.clamp(5, 0, 10);
var ok3 = assert(true);
var ok4 = assert(true, ""ok"");
var ok5 = ""abc"" |> str.replace(""a"", ""x"");

var bad1 = str.replace(""abc"", ""a"");
var bad2 = math.clamp(5, 0);
var bad3 = assert();
var bad4 = agents.team([{}]);
var bad5 = buf.slice(buf.bytes(4));

function shadow(str) {
    return str.replace(""only-one"");
}
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.AritySource)
            .ToList();

        Assert.Equal(5, diags.Count);
        Assert.Contains("Built-in 'str.replace' expects", diags[0].Message);
        Assert.Contains("Built-in 'math.clamp' expects 3 arguments", diags[1].Message);
        Assert.Contains("Built-in 'assert' expects 1-2 arguments", diags[2].Message);
        Assert.Contains("Built-in 'agents.team' expects 2-3 arguments", diags[3].Message);
        Assert.Contains("Built-in 'buf.slice' expects 2-3 arguments", diags[4].Message);
    }

    // ---------------------------------------------------------------------
    // Milestone S4: malda-undef (undefined free-function call warnings)
    // ---------------------------------------------------------------------

    [Fact]
    public void Undef_MisspelledUserFunctionAndNamespaceOnlyBuiltin_EmitWarningWithSuggestion()
    {
        var source = @"
function computeTotal(a, b) {
    return a + b;
}

var ok = computeTotal(1, 2);
var typo = computTotal(1, 2);
var missingNs = relu(1.5);
var okVariant = Timeout(500);
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.UndefSource)
            .ToList();

        Assert.Equal(2, diags.Count);
        Assert.All(diags, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));

        Assert.Contains("Undefined function 'computTotal'", diags[0].Message);
        Assert.Contains("Did you mean 'computeTotal'?", diags[0].Message);
        Assert.NotNull(diags[0].AutoFix);
        Assert.Equal("computeTotal", diags[0].AutoFix!.TextToInsert);

        Assert.Contains("Undefined function 'relu'", diags[1].Message);
        Assert.Contains("Did you mean 'nn.relu'?", diags[1].Message);
        Assert.NotNull(diags[1].AutoFix);
        Assert.Equal("nn.relu", diags[1].AutoFix!.TextToInsert);
    }

    [Fact]
    public void Undef_DynamicCallbacksVariantConstructorsAndClassMethods_ProduceZeroWarnings()
    {
        var source = @"
type Shape = Circle(r) | Empty;

function apply(cb, x) {
    var localFn = cb;
    return localFn(x);
}

class Greeter {
    function helper() {
        return ""hi"";
    }
    function greet() {
        return helper();
    }
}

var c = Circle(5);
var r = apply(n => n + 1, 10);
";
        var diags = _service.GetDiagnostics(source)
            .Where(d => d.Source == StaticCallChecksDiagnostics.UndefSource)
            .ToList();

        Assert.Empty(diags);
    }

    [Fact]
    public void BuiltInArityCatalog_MatchesBuiltInArityRequireCallSites()
    {
        var repoRoot = FindRepoRoot();
        var builtInsDir = Path.Combine(repoRoot, "MaldaLang", "BuiltIns");
        var regex = new System.Text.RegularExpressions.Regex(
            @"BuiltInArity\.Require\(\s*""(?<name>[A-Za-z_][A-Za-z0-9_]*)""\s*,\s*[A-Za-z_][A-Za-z0-9_]*\s*,\s*(?<min>\d+)\s*,\s*(?<max>BuiltInArity\.Unbounded|-?\d+)",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        var flatFiles = Directory.GetFiles(builtInsDir, "BuiltInFunctions*.cs", SearchOption.TopDirectoryOnly);
        var checkedCount = 0;

        foreach (var file in flatFiles)
        {
            var text = File.ReadAllText(file);
            foreach (System.Text.RegularExpressions.Match m in regex.Matches(text))
            {
                var name = m.Groups["name"].Value;
                if (name is "append" or "pop" or "shift")
                    continue;
                if (!MaldaLang.BuiltIns.BuiltInRegistry.IsInterpreterBuiltIn(name))
                    continue;

                var min = int.Parse(m.Groups["min"].Value);
                var maxText = m.Groups["max"].Value;
                var max = maxText == "BuiltInArity.Unbounded" ? MaldaLang.BuiltIns.BuiltInArity.Unbounded : int.Parse(maxText);

                Assert.True(
                    MaldaLang.BuiltIns.BuiltInArityCatalog.ByCallName.TryGetValue(name, out var spec),
                    $"Built-in '{name}' is missing from BuiltInArityCatalog.g.cs. Run scripts/generate-builtin-arity-catalog.ps1.");
                Assert.True(
                    spec.Min <= min && (spec.Max == MaldaLang.BuiltIns.BuiltInArity.Unbounded || (max != MaldaLang.BuiltIns.BuiltInArity.Unbounded && spec.Max >= max)),
                    $"Built-in '{name}' arity drifted in BuiltInArityCatalog.g.cs (catalog={spec.Min}..{spec.Max}, code={min}..{max}). Run scripts/generate-builtin-arity-catalog.ps1.");
                checkedCount++;
            }
        }

        Assert.True(checkedCount > 20, $"Expected >20 verified BuiltInArity.Require sites, found {checkedCount}");
    }

    [Fact]
    public async Task LspCodeAction_OffersQuickFixesForStdLibAndUndefTypos()
    {
        var source = @"
function computeTotal(a, b) {
    return a + b;
}

var a = io.hasDirectoy(""dir"");
var b = computTotal(1, 2);
";
        var uri = OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.From("file:///static_checks_test.malda");
        var store = new MaldaLang.LanguageServer.DocumentStore();
        store.Set(uri, source);

        var ideDiags = _service.GetDiagnostics(source, "/static_checks_test.malda");
        var lspDiags = ideDiags
            .Where(d => d.Source is StaticCallChecksDiagnostics.StdLibSource or StaticCallChecksDiagnostics.UndefSource)
            .Select(d => new OmniSharp.Extensions.LanguageServer.Protocol.Models.Diagnostic
            {
                Source = d.Source,
                Message = d.Message,
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
                    new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(d.Line, d.Column),
                    new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(d.Line, d.Column + d.Length))
            })
            .ToList();

        Assert.Equal(2, lspDiags.Count);

        var handler = new MaldaLang.LanguageServer.MaldaCodeActionHandler(store, _service);
        var result = await handler.Handle(new OmniSharp.Extensions.LanguageServer.Protocol.Models.CodeActionParams
        {
            TextDocument = new OmniSharp.Extensions.LanguageServer.Protocol.Models.TextDocumentIdentifier(uri),
            Range = lspDiags[0].Range,
            Context = new OmniSharp.Extensions.LanguageServer.Protocol.Models.CodeActionContext
            {
                Diagnostics = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Container<OmniSharp.Extensions.LanguageServer.Protocol.Models.Diagnostic>(lspDiags)
            }
        }, System.Threading.CancellationToken.None);

        Assert.NotNull(result);
        var titles = result!
            .Where(item => item.IsCodeAction && item.CodeAction != null)
            .Select(item => item.CodeAction!.Title)
            .ToList();

        Assert.Contains("Replace 'hasDirectoy' with 'hasDirectory'", titles);
        Assert.Contains("Replace 'computTotal' with 'computeTotal'", titles);
    }

    [Fact]
    public void ExamplesCorpus_HasZeroStaticCallCheckErrors()
    {
        var repoRoot = FindRepoRoot();
        var examplesDir = Path.Combine(repoRoot, "Examples");
        Assert.True(Directory.Exists(examplesDir), $"Examples directory not found at {examplesDir}");

        var files = Directory.GetFiles(examplesDir, "*.malda", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.NotEmpty(files);

        var failures = new List<string>();
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            var diags = _service.GetDiagnostics(source, file)
                .Where(d => d.Source is StaticCallChecksDiagnostics.StdLibSource or StaticCallChecksDiagnostics.AritySource)
                .ToList();

            foreach (var d in diags)
            {
                var rel = Path.GetRelativePath(repoRoot, d.SourceFile ?? file);
                failures.Add($"{rel}:{d.Line + 1}:{d.Column + 1} [{d.Source}] {d.Message}");
            }
        }

        Assert.True(
            failures.Count == 0,
            $"Static call checks found {failures.Count} issue(s) across Examples/:\n" + string.Join("\n", failures.Take(40)));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MaldaLang.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate MaldaLang.sln from test output directory.");
    }
}
