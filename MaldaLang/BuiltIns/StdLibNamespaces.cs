// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

/// <summary>
/// Phase 1.2 stdlib namespaces: math.*, str.*, io.* with deprecated flat aliases.
/// </summary>
public static class StdLibNamespaces
{
    public const string MathModule = "math";
    public const string StrModule = "str";
    public const string IoModule = "io";
    public const string PdfModule = "pdf";
    public const string DocModule = "doc";
    public const string ResultModule = "result";
    public const string OptionModule = "option";
    public const string GroundedModule = "grounded";
    public const string CapModule = "cap";
    public const string AgentsModule = "agents";
    public const string TraceModule = "trace";
    public const string NnModule = "nn";
    public const string BufModule = "buf";
    public const string DeprecatedMathModuleAlias = "Math";

    public static readonly IReadOnlySet<string> MathMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "abs", "sum", "average", "max", "min", "pow", "sqrt",
        "floor", "ceil", "round", "trunc", "sign",
        "exp", "log", "log10", "log2",
        "sin", "cos", "tan", "asin", "acos", "atan", "atan2",
        "hypot", "clamp", "degToRad", "radToDeg", "zeros",
        "rsqrt", "randn", "argmax", "argmin", "logSumExp", "softmax",
        "dot", "matmul", "transpose", "sigmoid", "tanh",
        "randomChoiceWeighted", "seed", "random", "randomInt", "randomFloat", "anneal"
    };

    public static readonly IReadOnlySet<string> StrMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "length", "upper", "lower", "trim", "text", "trimText", "substring", "indexOf", "replace", "split",
        "normalizeText", "tokenize", "tokenOverlap", "similarity", "extractNumbers",
        "regexMatch", "regexReplace", "regexFind",
        "startsWith", "endsWith", "padStart", "padEnd", "includes", "join", "repeat",
        "base64Encode", "base64Decode", "md5", "sha256"
    };

    public static readonly IReadOnlySet<string> ResultMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "ok", "err", "map", "andThen", "unwrapOr", "isOk", "isErr"
    };

    public static readonly IReadOnlySet<string> OptionMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "some", "none", "map", "andThen", "unwrapOr", "isSome", "isNone"
    };

    public static readonly IReadOnlySet<string> GroundedMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "wrap"
    };

    public static readonly IReadOnlySet<string> CapMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "fileRead", "fileWrite", "dirList",
        "httpGet", "mcpCall", "shell",
        "is", "confine",
        "read", "write", "list",
        "fetch", "invoke", "run"
    };

    public static readonly IReadOnlySet<string> AgentsMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "define", "team"
    };

    public static readonly IReadOnlySet<string> TraceMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "span", "journal", "lastUsage"
    };

    /// <summary>
    /// Neural-net helpers. <c>sigmoid</c>, <c>tanh</c>, and <c>softmax</c> also live on <c>math</c>.
    /// <c>relu</c>, <c>mse</c>, and <c>crossEntropyFromLogits</c> are only here. No flat aliases.
    /// </summary>
    public static readonly IReadOnlySet<string> NnMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "relu", "sigmoid", "tanh", "mse", "softmax", "crossEntropyFromLogits",
        "leakyRelu", "elu", "gelu", "silu", "softplus",
        "dRelu", "dLeakyRelu", "dElu", "dGelu", "dSilu", "dSoftplus", "dSigmoid", "dTanh",
        "dense", "denseBackward", "mseGrad", "softmaxGrad", "sequential"
    };

    /// <summary>
    /// Fixed-size numeric buffers and binary data (<see cref="BufStdLib"/>). No flat aliases.
    /// </summary>
    public static readonly IReadOnlySet<string> BufMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "float64", "float32", "int32", "bytes", "from", "toArray", "kind", "slice", "fill",
        "readAt", "writeAt", "fromUtf8", "toUtf8", "fromBase64", "toBase64", "transfer"
    };

    /// <summary>
    /// <c>io</c> members served by <see cref="IoStore"/>, not the flat built-in registry (no flat
    /// aliases): the persistent store, and the browser file calls (JavaScript only).
    /// </summary>
    public static readonly IReadOnlySet<string> IoStoreMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "storeGet", "storeSet", "storeRemove", "storeKeys",
        "openFile", "saveFile", "downloadFile", "onFileDrop"
    };

    /// <summary>
    /// Host <c>io.*</c> helpers with no flat global aliases: process working directory,
    /// running script path/directory, durable atomic file writes, and safe JSON file I/O.
    /// </summary>
    public static readonly IReadOnlySet<string> IoNamespaceOnlyMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "cwd", "scriptDir", "scriptPath", "writeFileAtomic", "readJson", "writeJsonAtomic"
    };

    public static readonly IReadOnlySet<string> IoMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "print", "input",
        "readFile", "writeFile", "copyFile", "readFileBase64", "writeFileBase64", "readPng", "writePng", "readTextFileLines",
        "deleteFile", "hasFile", "hasDirectory", "ensureDir", "listDirectory",
        "glob", "grep", "replaceInFile",
        "pathExists", "pathJoin", "pathNormalize", "pathGetExtension", "isPathUnder",
        "getEnv", "getEnvOr", "hasEnv", "getFileName", "getDirectoryName",
        "hasEmbeddedFolder", "embeddedFolderRoot",
        "gitStatus", "gitAdd", "gitCommit", "gitDiff", "gitLog", "gitBranch", "gitCheckout", "gitPull", "gitPush"
    };

    /// <summary>
    /// pdf.* methods. CallBuiltIn uses <c>extractPdfText</c>; the module exposes <c>extractText</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> PdfMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "extractText"
    };

    public static string ResolvePdfBuiltInName(string methodName) =>
        methodName == "extractText" ? "extractPdfText" : methodName;

    /// <summary>
    /// doc.* methods. CallBuiltIn uses <c>extractDocxText</c>; the module exposes <c>extractText</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> DocMethodNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "extractText"
    };

    public static string ResolveDocBuiltInName(string methodName) =>
        methodName == "extractText" ? "extractDocxText" : methodName;

    /// <summary>
    /// The namespace a deprecated flat alias belongs to (<c>print</c> → <c>io</c>, <c>max</c> →
    /// <c>math</c>, <c>upper</c> → <c>str</c>). Single source for the <c>malda-style</c> warning
    /// and <c>malda lint --fix</c>. A name on several modules resolves in the order math, str, io.
    /// </summary>
    public static bool TryGetFlatAliasModule(string flatName, out string module)
    {
        if (MathMethodNames.Contains(flatName))
            module = MathModule;
        else if (StrMethodNames.Contains(flatName))
            module = StrModule;
        else if (IoMethodNames.Contains(flatName))
            module = IoModule;
        else
        {
            module = "";
            return false;
        }

        return true;
    }

    public static bool TryGetDeprecatedFlatAliasMessage(string flatName, out string message)
    {
        if (TryGetFlatAliasModule(flatName, out var module))
        {
            message = $"Prefer '{module}.{flatName}(...)' instead of '{flatName}(...)' (deprecated flat alias).";
            return true;
        }

        message = "";
        return false;
    }

    /// <summary>Message for <c>Math.member(...)</c> (deprecated module alias of <c>math</c>).</summary>
    public static string DeprecatedMathModuleAliasMessage(string member) =>
        $"Prefer 'math.{member}(...)' instead of 'Math.{member}(...)' (deprecated module alias).";

    public static readonly IReadOnlySet<string> MathConstantNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "PI", "E", "TAU", "INF", "NaN"
    };

    private static readonly IReadOnlySet<string> MathMemberNames =
        new HashSet<string>(MathMethodNames.Concat(MathConstantNames), StringComparer.Ordinal);

    private static readonly IReadOnlySet<string> IoMemberNames =
        new HashSet<string>(IoMethodNames.Concat(IoStoreMethodNames).Concat(IoNamespaceOnlyMethodNames), StringComparer.Ordinal);

    public static bool IsStdLibModuleMethod(string moduleName, string methodName) =>
        moduleName switch
        {
            MathModule or DeprecatedMathModuleAlias => MathMethodNames.Contains(methodName),
            StrModule => StrMethodNames.Contains(methodName),
            IoModule => IoMethodNames.Contains(methodName) || IoStoreMethodNames.Contains(methodName) || IoNamespaceOnlyMethodNames.Contains(methodName),
            PdfModule => PdfMethodNames.Contains(methodName),
            DocModule => DocMethodNames.Contains(methodName),
            ResultModule => ResultMethodNames.Contains(methodName),
            OptionModule => OptionMethodNames.Contains(methodName),
            GroundedModule => GroundedMethodNames.Contains(methodName),
            CapModule => CapMethodNames.Contains(methodName),
            AgentsModule => AgentsMethodNames.Contains(methodName),
            TraceModule => TraceMethodNames.Contains(methodName),
            NnModule => NnMethodNames.Contains(methodName),
            BufModule => BufMethodNames.Contains(methodName),
            _ => false
        };

    /// <summary>
    /// Returns the closed member set (methods and constants) for a built-in stdlib namespace.
    /// Used by static namespace validation (<c>malda-stdlib</c>).
    /// </summary>
    public static bool TryGetModuleMembers(string moduleName, out IReadOnlySet<string> members)
    {
        members = moduleName switch
        {
            MathModule or DeprecatedMathModuleAlias => MathMemberNames,
            StrModule => StrMethodNames,
            IoModule => IoMemberNames,
            PdfModule => PdfMethodNames,
            DocModule => DocMethodNames,
            ResultModule => ResultMethodNames,
            OptionModule => OptionMethodNames,
            GroundedModule => GroundedMethodNames,
            CapModule => CapMethodNames,
            AgentsModule => AgentsMethodNames,
            TraceModule => TraceMethodNames,
            NnModule => NnMethodNames,
            BufModule => BufMethodNames,
            _ => null!
        };

        return members != null;
    }
}
