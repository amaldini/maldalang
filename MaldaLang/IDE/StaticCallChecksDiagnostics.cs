// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.IDE;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaldaLang.BuiltIns;
using MaldaLang.IDE.Models;
using MaldaLang.Parser.AST.Declarations;
using MaldaLang.Parser.AST.Expressions;
using MaldaLang.Parser.AST.Statements;

/// <summary>
/// Milestones S1 &amp; S2 static checks:
/// <list type="bullet">
/// <item><c>malda-stdlib</c>: unknown member access on closed built-in namespaces (<c>io</c>, <c>str</c>, <c>math</c>, <c>ui</c>, <c>agents</c>, <c>nn</c>, <c>buf</c>, etc.) with Levenshtein suggestions and quick-fix info.</item>
/// <item><c>malda-arity</c>: wrong argument count on statically resolved user functions, prompts, and class constructors across <c>include</c>d and <c>import</c>ed files.</item>
/// </list>
/// Respects lexical shadowing, <c>import js</c>, <c>@shader()</c> bodies, and <c>|&gt;</c> pipeline argument prepending.
/// </summary>
public static class StaticCallChecksDiagnostics
{
    public const string StdLibSource = "malda-stdlib";
    public const string AritySource = "malda-arity";
    public const string UndefSource = "malda-undef";

    private static readonly HashSet<string> BuiltInVariantConstructors = new(
        AgentErrorStdLib.Declaration.Constructors.Select(c => c.Name),
        StringComparer.Ordinal);

    private static readonly HashSet<string> ArrayPipelineMethods = new(StringComparer.Ordinal)
    {
        "append", "pop", "shift", "concat", "except", "popOrNull", "shiftOrNull", "get", "at",
        "map", "filter", "reduce", "forEach", "find", "findIndex", "some", "every",
        "sort", "reverse", "slice", "indexOf", "includes", "join", "sum", "average", "min", "max"
    };

    private enum BindingKind
    {
        Dynamic,
        Callable
    }

    private sealed class CallableSignature
    {
        public string Name { get; }
        public string Kind { get; } // "Function", "Prompt", "Constructor"
        public HashSet<int> Arities { get; } = new();
        public string? DeclaredFile { get; }
        public int DeclaredLine { get; }

        public CallableSignature(string name, string kind, int arity, string? declaredFile, int declaredLine)
        {
            Name = name;
            Kind = kind;
            Arities.Add(arity);
            DeclaredFile = declaredFile;
            DeclaredLine = declaredLine;
        }
    }

    private sealed class ScopeBinding
    {
        public BindingKind Kind { get; init; }
        public CallableSignature? Signature { get; init; }

        public static ScopeBinding Dynamic() => new() { Kind = BindingKind.Dynamic };
        public static ScopeBinding Callable(CallableSignature sig) => new() { Kind = BindingKind.Callable, Signature = sig };
    }

    private sealed class ClassInfo
    {
        public string Name { get; }
        public string? Superclass { get; }
        public CallableSignature? ExplicitConstructor { get; }

        public ClassInfo(string name, string? superclass, CallableSignature? explicitConstructor)
        {
            Name = name;
            Superclass = superclass;
            ExplicitConstructor = explicitConstructor;
        }
    }

    private sealed class AnalysisContext
    {
        private readonly Stack<Dictionary<string, ScopeBinding>> _scopes = new();
        public Dictionary<string, ClassInfo> Classes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, CallableSignature>> ModuleAliases { get; } = new(StringComparer.Ordinal);
        public HashSet<string> JsImports { get; } = new(StringComparer.Ordinal);
        public HashSet<string> VariantConstructors { get; } = new(BuiltInVariantConstructors, StringComparer.Ordinal);
        public HashSet<string> TopLevelCallableNames { get; } = new(StringComparer.Ordinal);
        public bool HasOpenImports { get; set; }
        public int TypeBodyDepth { get; set; }
        public StrictTypesOptions Options { get; }
        public List<Diagnostic> Diagnostics { get; }
        public string? DocumentFile { get; }
        public DiagnosticSeverity Severity => Options.ElevateTypeSeverity ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;

        public AnalysisContext(StrictTypesOptions options, List<Diagnostic> diagnostics, string? documentFile)
        {
            Options = options;
            Diagnostics = diagnostics;
            DocumentFile = documentFile;
            PushScope();
        }

        public void PushScope() => _scopes.Push(new Dictionary<string, ScopeBinding>(StringComparer.Ordinal));

        public void PopScope()
        {
            if (_scopes.Count > 1)
                _scopes.Pop();
        }

        public void BindDynamic(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;
            _scopes.Peek()[name] = ScopeBinding.Dynamic();
        }

        public void BindCallable(string name, string kind, int arity, string? declaredFile, int declaredLine)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            var top = _scopes.Peek();
            if (top.TryGetValue(name, out var existing))
            {
                if (existing.Kind == BindingKind.Callable && existing.Signature != null)
                {
                    existing.Signature.Arities.Add(arity);
                }
                return;
            }

            top[name] = ScopeBinding.Callable(new CallableSignature(name, kind, arity, declaredFile, declaredLine));
        }

        public bool TryLookup(string name, out ScopeBinding binding)
        {
            foreach (var scope in _scopes)
            {
                if (scope.TryGetValue(name, out binding!))
                    return true;
            }

            binding = null!;
            return false;
        }

        public bool IsShadowed(string name)
        {
            if (JsImports.Contains(name))
                return true;
            if (ModuleAliases.ContainsKey(name))
                return true;
            return TryLookup(name, out _);
        }

        public CallableSignature? ResolveConstructor(string className)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var current = className;
            while (!string.IsNullOrWhiteSpace(current) && visited.Add(current))
            {
                if (!Classes.TryGetValue(current, out var info))
                    return null; // Unknown / host superclass: bail out conservatively.

                if (info.ExplicitConstructor != null)
                    return info.ExplicitConstructor;

                if (string.IsNullOrWhiteSpace(info.Superclass))
                    return null; // No explicit constructor anywhere in hierarchy.

                current = info.Superclass;
            }

            return null;
        }
    }

    public static void Validate(
        IEnumerable<Statement> statements,
        StrictTypesOptions options,
        List<Diagnostic> diagnostics,
        string? sourceFileName = null)
    {
        var statementList = statements as IList<Statement> ?? statements.ToList();
        var ctx = new AnalysisContext(options, diagnostics, sourceFileName);

        HoistTopLevel(statementList, ctx, sourceFileName);

        foreach (var statement in statementList)
        {
            var start = diagnostics.Count;
            VisitStatement(statement, ctx);
            DiagnosticSourceFiles.Stamp(diagnostics, start, statement);
            StripAutoFixForIncludedDiagnostics(diagnostics, start, sourceFileName);
        }
    }

    private static void StripAutoFixForIncludedDiagnostics(
        List<Diagnostic> diagnostics,
        int startIndex,
        string? documentFile)
    {
        for (var i = startIndex; i < diagnostics.Count; i++)
        {
            var d = diagnostics[i];
            if (d.SourceFile != null && !DiagnosticSourceFiles.IsSameFile(d.SourceFile, documentFile))
            {
                d.AutoFix = null;
            }
        }
    }

    private static void HoistTopLevel(IList<Statement> statements, AnalysisContext ctx, string? sourceFileName)
    {
        // First load imported modules so local declarations can override them if shadowed.
        if (!string.IsNullOrWhiteSpace(sourceFileName))
        {
            LoadImportedCallables(statements, ctx, sourceFileName);
        }

        foreach (var stmt in statements)
        {
            switch (stmt)
            {
                case JsImportStatement jsImport:
                    foreach (var name in jsImport.Names)
                        ctx.JsImports.Add(name);
                    break;
                case ImportStatement importStmt:
                    if (!string.IsNullOrWhiteSpace(importStmt.Alias))
                    {
                        ctx.BindDynamic(importStmt.Alias);
                    }
                    else if (importStmt.SelectedNames != null)
                    {
                        // Selected names that were not loaded into a known callable still shadow namespaces.
                        foreach (var selected in importStmt.SelectedNames)
                        {
                            if (!ctx.TryLookup(selected, out _))
                                ctx.BindDynamic(selected);
                        }
                    }
                    break;
                case UsingStatement usingStmt:
                    if (!string.IsNullOrWhiteSpace(usingStmt.Alias))
                        ctx.BindDynamic(usingStmt.Alias);
                    break;
                case FunctionDeclaration func:
                    if (!ShaderFunction.IsMarked(func))
                    {
                        ctx.BindCallable(func.Name, "Function", func.Parameters.Count, func.SourceFile, func.Line);
                        ctx.TopLevelCallableNames.Add(func.Name);
                    }
                    else
                    {
                        ctx.BindDynamic(func.Name);
                    }
                    break;
                case PromptDeclaration prompt:
                    ctx.BindCallable(prompt.Name, "Prompt", prompt.Parameters.Count, prompt.SourceFile, prompt.Line);
                    ctx.TopLevelCallableNames.Add(prompt.Name);
                    break;
                case ClassDeclaration cls:
                    RegisterClass(cls, ctx);
                    ctx.BindDynamic(cls.Name);
                    break;
                case ActorDeclaration actor:
                    ctx.BindDynamic(actor.Name);
                    break;
                case WorkflowDeclaration wf:
                    ctx.BindDynamic(wf.Name);
                    break;
                case SchemaDeclaration schema:
                    ctx.BindDynamic(schema.Name);
                    break;
                case TypeDeclaration typeDecl:
                    ctx.BindDynamic(typeDecl.TypeName);
                    foreach (var ctor in typeDecl.Constructors)
                        ctx.VariantConstructors.Add(ctor.Name);
                    break;
                case ContextDeclaration ctxDecl:
                    ctx.BindDynamic(ctxDecl.Name);
                    break;
                case VarDeclStatement varDecl:
                    ctx.BindDynamic(varDecl.Name);
                    break;
                case DestructuringVarDecl destructDecl:
                    BindPattern(destructDecl.Pattern, ctx);
                    break;
            }
        }
    }

    private static void LoadImportedCallables(IList<Statement> statements, AnalysisContext ctx, string sourceFileName)
    {
        try
        {
            var imported = ModuleSymbolResolver.LoadImportedSymbols(statements, sourceFileName);

            foreach (var import in imported.Imports)
            {
                if (string.IsNullOrWhiteSpace(import.Alias))
                    continue;

                if (string.IsNullOrWhiteSpace(import.ResolvedPath) ||
                    import.ResolvedPath.StartsWith("embedded:", StringComparison.Ordinal) ||
                    !File.Exists(import.ResolvedPath))
                {
                    ctx.ModuleAliases[import.Alias] = new Dictionary<string, CallableSignature>(StringComparer.Ordinal);
                    continue;
                }

                var aliasMap = new Dictionary<string, CallableSignature>(StringComparer.Ordinal);
                try
                {
                    var moduleSource = File.ReadAllText(import.ResolvedPath);
                    var lexer = new Lexer(moduleSource, import.ResolvedPath);
                    var parser = new MaldaLang.Parser.Parser(lexer.Tokenize(), import.ResolvedPath);
                    var moduleStatements = parser.Parse();
                    foreach (var modStmt in ModuleSymbolResolver.GetExportedStatements(moduleStatements))
                    {
                        if (modStmt is FunctionDeclaration fn && !ShaderFunction.IsMarked(fn))
                        {
                            if (aliasMap.TryGetValue(fn.Name, out var existing))
                                existing.Arities.Add(fn.Parameters.Count);
                            else
                                aliasMap[fn.Name] = new CallableSignature(fn.Name, "Function", fn.Parameters.Count, import.ResolvedPath, fn.Line);
                        }
                    }
                }
                catch
                {
                    // Best-effort
                }

                ctx.ModuleAliases[import.Alias] = aliasMap;
            }

            // Unaliased imports (selective or wildcard) expose exported functions/classes/vars/types directly.
            var hasUnaliasedImports = imported.Imports.Any(i => string.IsNullOrWhiteSpace(i.Alias));
            if (hasUnaliasedImports)
            {
                if (imported.Imports.Any(i =>
                        string.IsNullOrWhiteSpace(i.Alias) &&
                        (i.SelectedNames == null || i.SelectedNames.Count == 0) &&
                        (string.IsNullOrWhiteSpace(i.ResolvedPath) ||
                         i.ResolvedPath.StartsWith("embedded:", StringComparison.Ordinal) ||
                         !File.Exists(i.ResolvedPath))))
                {
                    ctx.HasOpenImports = true;
                }

                foreach (var fn in imported.Functions)
                {
                    if (!ShaderFunction.IsMarked(fn))
                    {
                        ctx.BindCallable(fn.Name, "Function", fn.Parameters.Count, fn.SourceFile, fn.Line);
                        ctx.TopLevelCallableNames.Add(fn.Name);
                    }
                }

                foreach (var cls in imported.Classes)
                {
                    RegisterClass(cls, ctx);
                    ctx.BindDynamic(cls.Name);
                }

                foreach (var v in imported.Variables)
                {
                    ctx.BindDynamic(v.Name);
                }

                foreach (var t in imported.Types)
                {
                    ctx.BindDynamic(t.TypeName);
                    foreach (var ctor in t.Constructors)
                        ctx.VariantConstructors.Add(ctor.Name);
                }
            }
        }
        catch
        {
            ctx.HasOpenImports = true;
        }
    }

    private static void RegisterClass(ClassDeclaration cls, AnalysisContext ctx)
    {
        CallableSignature? ctorSig = null;
        foreach (var member in cls.Members)
        {
            if (member.Type == MemberType.Constructor && member.Value is FunctionDeclaration ctorDecl)
            {
                ctorSig = new CallableSignature(
                    cls.Name,
                    "Constructor",
                    ctorDecl.Parameters.Count,
                    cls.SourceFile,
                    ctorDecl.Line > 0 ? ctorDecl.Line : cls.Line);
                break;
            }
        }

        if (!ctx.Classes.ContainsKey(cls.Name))
        {
            ctx.Classes[cls.Name] = new ClassInfo(cls.Name, cls.Superclass, ctorSig);
        }
    }

    private static void VisitStatement(Statement statement, AnalysisContext ctx)
    {
        switch (statement)
        {
            case FunctionDeclaration func:
                if (ShaderFunction.IsMarked(func))
                    return;
                ctx.PushScope();
                foreach (var param in func.Parameters)
                    ctx.BindDynamic(param);
                VisitBlockStatements(func.Body, ctx);
                ctx.PopScope();
                break;

            case ClassDeclaration cls:
                ctx.TypeBodyDepth++;
                try
                {
                    foreach (var member in cls.Members)
                    {
                        if (member.Value is FunctionDeclaration method && !ShaderFunction.IsMarked(method))
                        {
                            ctx.PushScope();
                            foreach (var param in method.Parameters)
                                ctx.BindDynamic(param);
                            VisitBlockStatements(method.Body, ctx);
                            ctx.PopScope();
                        }
                        else if (member.Value is Expression fieldInit)
                        {
                            VisitExpression(fieldInit, ctx);
                        }
                    }
                }
                finally
                {
                    ctx.TypeBodyDepth--;
                }
                break;

            case ActorDeclaration actor:
                ctx.TypeBodyDepth++;
                try
                {
                    foreach (var member in actor.Members)
                    {
                        if (member.Value is FunctionDeclaration method && !ShaderFunction.IsMarked(method))
                        {
                            ctx.PushScope();
                            foreach (var param in method.Parameters)
                                ctx.BindDynamic(param);
                            VisitBlockStatements(method.Body, ctx);
                            ctx.PopScope();
                        }
                        else if (member.Value is Expression fieldInit)
                        {
                            VisitExpression(fieldInit, ctx);
                        }
                    }
                }
                finally
                {
                    ctx.TypeBodyDepth--;
                }
                break;

            case WorkflowDeclaration wf:
                ctx.PushScope();
                foreach (var param in wf.Parameters)
                    ctx.BindDynamic(param);
                VisitBlockStatements(wf.Body, ctx);
                ctx.PopScope();
                break;

            case BlockStatement block:
                ctx.PushScope();
                VisitBlockStatements(block, ctx);
                ctx.PopScope();
                break;

            case VarDeclStatement varDecl:
                if (varDecl.Initializer != null)
                    VisitExpression(varDecl.Initializer, ctx);
                ctx.BindDynamic(varDecl.Name);
                break;

            case DestructuringVarDecl destructDecl:
                VisitExpression(destructDecl.Initializer, ctx);
                BindPattern(destructDecl.Pattern, ctx);
                break;

            case DestructuringAssignment destructAssign:
                VisitExpression(destructAssign.Value, ctx);
                break;

            case AssignmentStatement assign:
                VisitExpression(assign.Target, ctx);
                VisitExpression(assign.Value, ctx);
                break;

            case ExpressionStatement exprStmt:
                VisitExpression(exprStmt.Expression, ctx);
                break;

            case ReturnStatement ret:
                if (ret.Value != null)
                    VisitExpression(ret.Value, ctx);
                break;

            case PrintStatement print:
                VisitExpression(print.Expression, ctx);
                break;

            case ThrowStatement thr:
                VisitExpression(thr.Exception, ctx);
                break;

            case IfStatement ifStmt:
                VisitExpression(ifStmt.Condition, ctx);
                VisitStatement(ifStmt.ThenBranch, ctx);
                if (ifStmt.ElseBranch != null)
                    VisitStatement(ifStmt.ElseBranch, ctx);
                break;

            case WhileStatement whileStmt:
                VisitExpression(whileStmt.Condition, ctx);
                VisitStatement(whileStmt.Body, ctx);
                break;

            case ForStatement forStmt:
                ctx.PushScope();
                if (forStmt.Initializer != null)
                    VisitStatement(forStmt.Initializer, ctx);
                if (forStmt.Condition != null)
                    VisitExpression(forStmt.Condition, ctx);
                if (forStmt.Increment != null)
                    VisitExpression(forStmt.Increment, ctx);
                VisitStatement(forStmt.Body, ctx);
                ctx.PopScope();
                break;

            case ForInStatement forIn:
                VisitExpression(forIn.Collection, ctx);
                ctx.PushScope();
                ctx.BindDynamic(forIn.VariableName);
                VisitStatement(forIn.Body, ctx);
                ctx.PopScope();
                break;

            case UsingResourceStatement usingRes:
                VisitExpression(usingRes.Initializer, ctx);
                ctx.PushScope();
                ctx.BindDynamic(usingRes.VariableName);
                VisitBlockStatements(usingRes.Body, ctx);
                ctx.PopScope();
                break;

            case TryStatement tryStmt:
                ctx.PushScope();
                VisitBlockStatements(tryStmt.TryBlock, ctx);
                ctx.PopScope();
                foreach (var clause in tryStmt.CatchClauses)
                {
                    ctx.PushScope();
                    if (!string.IsNullOrWhiteSpace(clause.ExceptionVariable))
                        ctx.BindDynamic(clause.ExceptionVariable);
                    if (clause.Filter != null)
                        VisitExpression(clause.Filter, ctx);
                    VisitBlockStatements(clause.Body, ctx);
                    ctx.PopScope();
                }
                if (tryStmt.FinallyBlock != null)
                {
                    ctx.PushScope();
                    VisitBlockStatements(tryStmt.FinallyBlock, ctx);
                    ctx.PopScope();
                }
                break;

            case DeferStatement defer:
                VisitStatement(defer.Body, ctx);
                break;

            case WithinStatement within:
                ctx.PushScope();
                VisitBlockStatements(within.Body, ctx);
                ctx.PopScope();
                break;

            case SendStatement send:
                VisitExpression(send.Target, ctx);
                foreach (var arg in send.Arguments)
                    VisitExpression(arg, ctx);
                if (send.TimeoutMilliseconds != null)
                    VisitExpression(send.TimeoutMilliseconds, ctx);
                if (send.Callback != null)
                {
                    ctx.PushScope();
                    if (!string.IsNullOrWhiteSpace(send.Callback.ParameterName))
                        ctx.BindDynamic(send.Callback.ParameterName);
                    VisitBlockStatements(send.Callback.Body, ctx);
                    ctx.PopScope();
                }
                if (send.TimeoutErrorHandler != null)
                {
                    ctx.PushScope();
                    if (!string.IsNullOrWhiteSpace(send.TimeoutErrorHandler.ParameterName))
                        ctx.BindDynamic(send.TimeoutErrorHandler.ParameterName);
                    VisitBlockStatements(send.TimeoutErrorHandler.Body, ctx);
                    ctx.PopScope();
                }
                break;

            case WorkflowStepStatement step:
                VisitExpression(step.CallExpression, ctx);
                break;

            case SuiteDeclaration suite:
                foreach (var evalCase in suite.Cases)
                {
                    ctx.PushScope();
                    VisitBlockStatements(evalCase.Body, ctx);
                    ctx.PopScope();
                }
                break;

            case EvalCaseDeclaration evalCase:
                ctx.PushScope();
                VisitBlockStatements(evalCase.Body, ctx);
                ctx.PopScope();
                break;

            case PropertyDeclaration prop:
                ctx.PushScope();
                foreach (var param in prop.Parameters)
                    ctx.BindDynamic(param);
                VisitBlockStatements(prop.Body, ctx);
                ctx.PopScope();
                break;
        }
    }

    private static void VisitBlockStatements(BlockStatement block, AnalysisContext ctx)
    {
        // Hoist nested FunctionDeclarations inside the block so mutual recursion works.
        foreach (var stmt in block.Statements)
        {
            if (stmt is FunctionDeclaration nested && !ShaderFunction.IsMarked(nested))
            {
                ctx.BindCallable(nested.Name, "Function", nested.Parameters.Count, nested.SourceFile, nested.Line);
            }
        }

        foreach (var stmt in block.Statements)
        {
            VisitStatement(stmt, ctx);
        }
    }

    private static void VisitExpression(Expression expression, AnalysisContext ctx)
    {
        switch (expression)
        {
            case PipeExpression pipe:
                VisitExpression(pipe.Left, ctx);
                VisitPipedRight(pipe.Right, ctx);
                break;

            case FunctionCallExpression call:
                CheckFunctionCall(call, pipedArgOffset: 0, ctx);
                VisitExpression(call.Callee, ctx);
                foreach (var arg in call.Arguments)
                    VisitExpression(arg, ctx);
                break;

            case MemberAccessExpression member:
                CheckClosedNamespaceMember(member, ctx);
                VisitExpression(member.Object, ctx);
                break;

            case NewExpression newExpr:
                CheckConstructorArity(newExpr, ctx);
                foreach (var arg in newExpr.Arguments)
                    VisitExpression(arg, ctx);
                break;

            case BinaryExpression binary:
                VisitExpression(binary.Left, ctx);
                VisitExpression(binary.Right, ctx);
                break;

            case UnaryExpression unary:
                VisitExpression(unary.Right, ctx);
                break;

            case PostfixExpression postfix:
                VisitExpression(postfix.Left, ctx);
                break;

            case TernaryExpression ternary:
                VisitExpression(ternary.Condition, ctx);
                VisitExpression(ternary.ThenBranch, ctx);
                VisitExpression(ternary.ElseBranch, ctx);
                break;

            case AwaitExpression awaitExpr:
                VisitExpression(awaitExpr.Expression, ctx);
                break;

            case AsyncExpression asyncExpr:
                VisitExpression(asyncExpr.Expression, ctx);
                break;

            case ArrayAccessExpression arrayAccess:
                VisitExpression(arrayAccess.Array, ctx);
                VisitExpression(arrayAccess.Index, ctx);
                break;

            case ArrayLiteralExpression arrayLit:
                foreach (var el in arrayLit.Elements)
                    VisitExpression(el, ctx);
                break;

            case ObjectLiteralExpression objLit:
                foreach (var (key, value) in objLit.Properties)
                {
                    VisitExpression(key, ctx);
                    VisitExpression(value, ctx);
                }
                break;

            case DictionaryLiteralExpression dictLit:
                foreach (var (key, value) in dictLit.Entries)
                {
                    VisitExpression(key, ctx);
                    VisitExpression(value, ctx);
                }
                break;

            case LambdaExpression lambda:
                ctx.PushScope();
                foreach (var p in lambda.Parameters)
                    ctx.BindDynamic(p);
                if (lambda.ExpressionBody != null)
                    VisitExpression(lambda.ExpressionBody, ctx);
                if (lambda.BlockBody != null)
                    VisitBlockStatements(lambda.BlockBody, ctx);
                ctx.PopScope();
                break;

            case MatchExpression match:
                VisitExpression(match.Value, ctx);
                foreach (var arm in match.Cases)
                {
                    ctx.PushScope();
                    BindPattern(arm.Pattern, ctx);
                    if (arm.Guard != null)
                        VisitExpression(arm.Guard, ctx);
                    VisitStatement(arm.Body, ctx);
                    ctx.PopScope();
                }
                if (match.DefaultCase != null)
                    VisitStatement(match.DefaultCase, ctx);
                break;

            case InterpolatedStringExpression interp:
                foreach (var seg in interp.Segments)
                {
                    if (seg.Expression != null)
                        VisitExpression(seg.Expression, ctx);
                }
                break;

            case ListComprehensionExpression listComp:
                VisitExpression(listComp.Iterable, ctx);
                ctx.PushScope();
                ctx.BindDynamic(listComp.Variable);
                if (listComp.Filter != null)
                    VisitExpression(listComp.Filter, ctx);
                VisitExpression(listComp.Element, ctx);
                ctx.PopScope();
                break;

            case DictComprehensionExpression dictComp:
                VisitExpression(dictComp.Iterable, ctx);
                ctx.PushScope();
                ctx.BindDynamic(dictComp.Variable);
                if (dictComp.Filter != null)
                    VisitExpression(dictComp.Filter, ctx);
                VisitExpression(dictComp.Key, ctx);
                VisitExpression(dictComp.Value, ctx);
                ctx.PopScope();
                break;

            case SpawnExpression spawn:
                foreach (var arg in spawn.Arguments)
                    VisitExpression(arg, ctx);
                break;

            case NamedArgumentExpression named:
                VisitExpression(named.Value, ctx);
                break;
        }
    }

    private static void VisitPipedRight(Expression right, AnalysisContext ctx)
    {
        switch (right)
        {
            case FunctionCallExpression call:
                if (call.Callee is IdentifierExpression id && ArrayPipelineMethods.Contains(id.Name))
                {
                    // Could dispatch as an array method (no prepended arg) when left is an array.
                    VisitExpression(call.Callee, ctx);
                }
                else
                {
                    CheckFunctionCall(call, pipedArgOffset: 1, ctx);
                    VisitExpression(call.Callee, ctx);
                }
                foreach (var arg in call.Arguments)
                    VisitExpression(arg, ctx);
                break;

            case IdentifierExpression pipedId:
                if (!ArrayPipelineMethods.Contains(pipedId.Name) &&
                    !ctx.JsImports.Contains(pipedId.Name))
                {
                    if (ctx.TryLookup(pipedId.Name, out var binding))
                    {
                        if (binding.Kind == BindingKind.Callable &&
                            binding.Signature != null &&
                            !binding.Signature.Arities.Contains(1))
                        {
                            EmitArityDiagnostic(binding.Signature, actualArgs: 1, pipedId.Line, pipedId.Column, pipedId.Name.Length, ctx);
                        }
                    }
                    else
                    {
                        CheckBuiltInArity(pipedId.Name, actualArgs: 1, pipedId.Line, pipedId.Column, pipedId.Name.Length, ctx);
                    }
                }
                break;

            case MemberAccessExpression pipedMember:
                CheckClosedNamespaceMember(pipedMember, ctx);
                if (pipedMember.Object is IdentifierExpression pipedNs)
                {
                    if (ctx.ModuleAliases.TryGetValue(pipedNs.Name, out var modFns) &&
                        modFns.TryGetValue(pipedMember.Member, out var modSig))
                    {
                        if (!modSig.Arities.Contains(1))
                            EmitArityDiagnostic(modSig, actualArgs: 1, pipedMember.Line, pipedMember.Column, pipedMember.Member.Length, ctx);
                    }
                    else if (!ctx.IsShadowed(pipedNs.Name))
                    {
                        var canonicalNs = pipedNs.Name == StdLibNamespaces.DeprecatedMathModuleAlias
                            ? StdLibNamespaces.MathModule
                            : pipedNs.Name;
                        CheckBuiltInArity($"{canonicalNs}.{pipedMember.Member}", actualArgs: 1, pipedMember.Line, pipedMember.Column, pipedMember.Member.Length, ctx);
                    }
                }
                VisitExpression(pipedMember.Object, ctx);
                break;

            default:
                VisitExpression(right, ctx);
                break;
        }
    }

    private static void CheckClosedNamespaceMember(MemberAccessExpression member, AnalysisContext ctx)
    {
        if (member.Object is not IdentifierExpression ns)
            return;

        if (ctx.IsShadowed(ns.Name))
            return;

        IReadOnlySet<string>? validMembers = null;
        if (StdLibNamespaces.TryGetModuleMembers(ns.Name, out var stdMembers))
        {
            validMembers = stdMembers;
        }
        else if (string.Equals(ns.Name, "ui", StringComparison.Ordinal))
        {
            validMembers = UiFrameworkInstance.MethodNames;
        }

        if (validMembers == null || validMembers.Contains(member.Member))
            return;

        var suggestion = SuggestionMatcher.FindClosest(member.Member, validMembers, out var isUnambiguous);
        var displayNs = ns.Name == StdLibNamespaces.DeprecatedMathModuleAlias ? StdLibNamespaces.MathModule : ns.Name;
        var hint = suggestion != null ? $" Did you mean '{displayNs}.{suggestion}'?" : "";

        var line = Math.Max(0, member.Line - 1);
        var column = Math.Max(0, member.Column - 1);
        var length = Math.Max(1, member.Member.Length);

        var diag = new Diagnostic
        {
            Severity = ctx.Severity,
            Message = $"Unknown member '{member.Member}' on namespace '{ns.Name}'.{hint}",
            Line = line,
            Column = column,
            Length = length,
            Source = StdLibSource,
            SuggestedFix = suggestion != null ? $"{displayNs}.{suggestion}" : string.Empty
        };

        if (suggestion != null && isUnambiguous)
        {
            diag.AutoFix = new AutoFixInfo
            {
                Description = $"Replace '{member.Member}' with '{suggestion}'",
                Line = line,
                Column = column,
                TextToInsert = suggestion,
                LengthToReplace = member.Member.Length
            };
        }

        ctx.Diagnostics.Add(diag);
    }

    private static void CheckFunctionCall(FunctionCallExpression call, int pipedArgOffset, AnalysisContext ctx)
    {
        var actualCount = call.Arguments.Count + pipedArgOffset;

        if (call.Callee is IdentifierExpression id)
        {
            if (ctx.JsImports.Contains(id.Name))
                return;

            if (ctx.TryLookup(id.Name, out var binding))
            {
                if (binding.Kind == BindingKind.Callable &&
                    binding.Signature != null &&
                    !binding.Signature.Arities.Contains(actualCount))
                {
                    EmitArityDiagnostic(binding.Signature, actualCount, id.Line, id.Column, id.Name.Length, ctx);
                }
                return;
            }

            if (BuiltInRegistry.IsInterpreterBuiltIn(id.Name))
            {
                CheckBuiltInArity(id.Name, actualCount, id.Line, id.Column, id.Name.Length, ctx);
                return;
            }

            CheckUndefinedFreeCall(id, ctx);
            return;
        }

        if (call.Callee is MemberAccessExpression member &&
            member.Object is IdentifierExpression alias)
        {
            if (ctx.ModuleAliases.TryGetValue(alias.Name, out var exportedFns))
            {
                if (exportedFns.TryGetValue(member.Member, out var modSig) &&
                    !modSig.Arities.Contains(actualCount))
                {
                    EmitArityDiagnostic(modSig, actualCount, member.Line, member.Column, member.Member.Length, ctx);
                }
                return;
            }

            if (!ctx.IsShadowed(alias.Name))
            {
                var canonicalNs = alias.Name == StdLibNamespaces.DeprecatedMathModuleAlias
                    ? StdLibNamespaces.MathModule
                    : alias.Name;
                CheckBuiltInArity($"{canonicalNs}.{member.Member}", actualCount, member.Line, member.Column, member.Member.Length, ctx);
            }
        }
    }

    private static void CheckBuiltInArity(
        string callName,
        int actualArgs,
        int line,
        int column,
        int length,
        AnalysisContext ctx)
    {
        if (!BuiltInArityCatalog.ByCallName.TryGetValue(callName, out var spec))
            return;

        if (actualArgs >= spec.Min && (spec.Max == BuiltInArity.Unbounded || actualArgs <= spec.Max))
            return;

        var expected = BuiltInArity.DescribeArguments(spec.Min, spec.Max, spec.Signature);
        ctx.Diagnostics.Add(new Diagnostic
        {
            Severity = ctx.Severity,
            Message = $"Built-in '{callName}' expects {expected}, got {actualArgs}.",
            Line = Math.Max(0, line - 1),
            Column = Math.Max(0, column - 1),
            Length = Math.Max(1, length),
            Source = AritySource
        });
    }

    private static void CheckUndefinedFreeCall(IdentifierExpression id, AnalysisContext ctx)
    {
        if (ctx.HasOpenImports || ctx.TypeBodyDepth > 0)
            return;

        if (ctx.VariantConstructors.Contains(id.Name))
            return;

        // Check if the caller forgot a namespace prefix on a namespace-only stdlib function
        // (e.g. relu(x) -> nn.relu(x), float64(n) -> buf.float64(n), team(...) -> agents.team(...)).
        string? qualifiedSuggestion = TryFindNamespaceOnlyMatch(id.Name);
        string? suggestion = null;
        var isUnambiguous = false;

        if (qualifiedSuggestion != null)
        {
            suggestion = qualifiedSuggestion;
            isUnambiguous = true;
        }
        else
        {
            var candidates = ctx.TopLevelCallableNames
                .Concat(BuiltInArityCatalog.ByCallName.Keys.Where(k => !k.Contains('.', StringComparison.Ordinal)));
            suggestion = SuggestionMatcher.FindClosest(id.Name, candidates, out isUnambiguous);
        }

        var hint = suggestion != null ? $" Did you mean '{suggestion}'?" : "";
        var line = Math.Max(0, id.Line - 1);
        var column = Math.Max(0, id.Column - 1);
        var length = Math.Max(1, id.Name.Length);

        var diag = new Diagnostic
        {
            Severity = DiagnosticSeverity.Warning,
            Message = $"Undefined function '{id.Name}'.{hint}",
            Line = line,
            Column = column,
            Length = length,
            Source = UndefSource,
            SuggestedFix = suggestion ?? string.Empty
        };

        if (suggestion != null && isUnambiguous)
        {
            diag.AutoFix = new AutoFixInfo
            {
                Description = $"Replace '{id.Name}' with '{suggestion}'",
                Line = line,
                Column = column,
                TextToInsert = suggestion,
                LengthToReplace = id.Name.Length
            };
        }

        ctx.Diagnostics.Add(diag);
    }

    private static string? TryFindNamespaceOnlyMatch(string name)
    {
        var matches = new List<string>();
        if (StdLibNamespaces.IoStoreMethodNames.Contains(name) || StdLibNamespaces.IoNamespaceOnlyMethodNames.Contains(name)) matches.Add($"io.{name}");
        if (StdLibNamespaces.NnMethodNames.Contains(name)) matches.Add($"nn.{name}");
        if (StdLibNamespaces.BufMethodNames.Contains(name)) matches.Add($"buf.{name}");
        if (StdLibNamespaces.AgentsMethodNames.Contains(name)) matches.Add($"agents.{name}");
        if (StdLibNamespaces.TraceMethodNames.Contains(name)) matches.Add($"trace.{name}");
        if (StdLibNamespaces.CapMethodNames.Contains(name)) matches.Add($"cap.{name}");
        if (StdLibNamespaces.ResultMethodNames.Contains(name)) matches.Add($"result.{name}");
        if (StdLibNamespaces.OptionMethodNames.Contains(name)) matches.Add($"option.{name}");
        if (StdLibNamespaces.GroundedMethodNames.Contains(name)) matches.Add($"grounded.{name}");
        return matches.Count == 1 ? matches[0] : null;
    }

    private static void CheckConstructorArity(NewExpression newExpr, AnalysisContext ctx)
    {
        if (ctx.JsImports.Contains(newExpr.ClassName))
            return;

        var ctorSig = ctx.ResolveConstructor(newExpr.ClassName);
        if (ctorSig == null)
            return;

        if (!ctorSig.Arities.Contains(newExpr.Arguments.Count))
        {
            EmitArityDiagnostic(ctorSig, newExpr.Arguments.Count, newExpr.Line, newExpr.Column, newExpr.ClassName.Length, ctx);
        }
    }

    private static void EmitArityDiagnostic(
        CallableSignature sig,
        int actualArgs,
        int line,
        int column,
        int length,
        AnalysisContext ctx)
    {
        var sorted = sig.Arities.OrderBy(a => a).ToList();
        var expectedText = sorted.Count == 1
            ? $"{sorted[0]} {(sorted[0] == 1 ? "argument" : "arguments")}"
            : $"{string.Join(" or ", sorted)} arguments";

        var where = FormatDeclarationLocation(sig, ctx.DocumentFile);
        ctx.Diagnostics.Add(new Diagnostic
        {
            Severity = ctx.Severity,
            Message = $"{sig.Kind} '{sig.Name}' expects {expectedText}, got {actualArgs}{where}.",
            Line = Math.Max(0, line - 1),
            Column = Math.Max(0, column - 1),
            Length = Math.Max(1, length),
            Source = AritySource
        });
    }

    private static string FormatDeclarationLocation(CallableSignature sig, string? documentFile)
    {
        if (sig.DeclaredLine <= 0)
            return string.Empty;

        if (!string.IsNullOrWhiteSpace(sig.DeclaredFile) &&
            !DiagnosticSourceFiles.IsSameFile(sig.DeclaredFile, documentFile))
        {
            return $" (declared at {DiagnosticSourceFiles.ToDisplayPath(sig.DeclaredFile)}:{sig.DeclaredLine})";
        }

        return $" (declared at line {sig.DeclaredLine})";
    }

    private static void BindPattern(Pattern? pattern, AnalysisContext ctx)
    {
        switch (pattern)
        {
            case IdentifierPattern id:
                ctx.BindDynamic(id.Name);
                break;
            case ArrayPattern arr:
                foreach (var el in arr.Elements)
                    BindPattern(el, ctx);
                if (!string.IsNullOrEmpty(arr.Rest?.Name))
                    ctx.BindDynamic(arr.Rest.Name);
                break;
            case ArrayDestructuringPattern arrDest:
                foreach (var el in arrDest.Elements)
                    BindPattern(el, ctx);
                if (!string.IsNullOrEmpty(arrDest.Rest?.Name))
                    ctx.BindDynamic(arrDest.Rest.Name);
                break;
            case ObjectPattern obj:
                foreach (var prop in obj.Properties)
                {
                    if (prop.Pattern != null)
                        BindPattern(prop.Pattern, ctx);
                    else
                        ctx.BindDynamic(prop.BindingName ?? prop.Key);
                }
                break;
            case ObjectDestructuringPattern objDest:
                foreach (var prop in objDest.Properties)
                {
                    if (prop.Pattern != null)
                        BindPattern(prop.Pattern, ctx);
                    else
                        ctx.BindDynamic(prop.BindingName ?? prop.Key);
                }
                break;
            case VariantPattern variant:
                foreach (var payload in variant.PayloadPatterns)
                    BindPattern(payload, ctx);
                break;
            case RestPattern rest:
                ctx.BindDynamic(rest.Name);
                break;
        }
    }
}
