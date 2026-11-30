// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MaldaLang.Interpreter;
using ValueType = MaldaLang.Interpreter.ValueType;

/// <summary>
/// Read-only discovery, search, and section-level reading over the bundled MALDA
/// framework documentation: <c>docs/llm/</c>, <c>ReferenceManual/</c> (chapters,
/// headings, glossary, HTML-to-Markdown sections), and <c>Examples/</c>.
/// </summary>
public static class MaldaDocsService
{
    public readonly record struct MaldaDocsRoot(
        string HomeDir,
        string? LlmDir,
        string? ReferenceManualDir,
        string? ExamplesDir);

    private static readonly Regex MainBlockRegex = new(
        @"<main\b[^>]*>(?<inner>[\s\S]*?)</main>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StripBlockRegex = new(
        @"<(script|style|nav|header|footer|head)\b[^>]*>[\s\S]*?</\1>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BreadcrumbsRegex = new(
        @"<div\s+class=""breadcrumbs""[^>]*>[\s\S]*?</div>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex HeadingTagRegex = new(
        @"<h(?<level>[1-6])\b(?<attrs>[^>]*)>(?<text>[\s\S]*?)</h\k<level>>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex IdAttrRegex = new(
        @"\bid\s*=\s*""(?<id>[^""]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PreCodeRegex = new(
        @"<pre\b[^>]*>\s*<code\b[^>]*>(?<code>[\s\S]*?)</code>\s*</pre>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PreOnlyRegex = new(
        @"<pre\b[^>]*>(?<code>[\s\S]*?)</pre>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex InlineCodeRegex = new(
        @"<code\b[^>]*>(?<code>[\s\S]*?)</code>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TableRowRegex = new(
        @"<tr\b[^>]*>(?<cells>[\s\S]*?)</tr>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TableCellRegex = new(
        @"<t[hd]\b[^>]*>(?<cell>[\s\S]*?)</t[hd]>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnyTagRegex = new(
        @"<[^>]+>",
        RegexOptions.Compiled);

    private static readonly Regex MultiBlankLinesRegex = new(
        @"\n{3,}",
        RegexOptions.Compiled);

    /// <summary>
    /// Locates the MALDA installation / checkout root containing <c>docs/llm/</c>
    /// and/or <c>ReferenceManual/</c>.
    /// </summary>
    public static MaldaDocsRoot? ResolveMaldaHome()
    {
        var seeds = new List<string>();

        var envHome = System.Environment.GetEnvironmentVariable("MALDA_HOME");
        if (!string.IsNullOrWhiteSpace(envHome))
            seeds.Add(envHome.Trim());

        var baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(baseDir))
            seeds.Add(baseDir);

        var asmLoc = Assembly.GetExecutingAssembly().Location;
        if (!string.IsNullOrWhiteSpace(asmLoc))
        {
            var asmDir = Path.GetDirectoryName(asmLoc);
            if (!string.IsNullOrWhiteSpace(asmDir))
                seeds.Add(asmDir);
        }

        try
        {
            var cwd = Directory.GetCurrentDirectory();
            if (!string.IsNullOrWhiteSpace(cwd))
                seeds.Add(cwd);
        }
        catch
        {
            // Ignore unreadable CWD.
        }

        foreach (var pathDir in EnumeratePathMaldaDirectories(System.Environment.GetEnvironmentVariable("PATH")))
            seeds.Add(pathDir);

        return ResolveMaldaHomeFromSeeds(seeds);
    }

    internal static List<string> EnumeratePathMaldaDirectories(string? pathEnv)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(pathEnv))
            return results;

        var candidateNames = OperatingSystem.IsWindows()
            ? new[] { "malda.exe", "malda.bat", "malda.cmd", "malda" }
            : new[] { "malda" };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawEntry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var entry = rawEntry.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(entry))
                continue;

            foreach (var name in candidateNames)
            {
                string candidate;
                try
                {
                    candidate = Path.Combine(entry, name);
                }
                catch
                {
                    continue;
                }

                if (!File.Exists(candidate))
                    continue;

                if (seen.Add(entry))
                    results.Add(entry);

                try
                {
                    var target = File.ResolveLinkTarget(candidate, returnFinalTarget: true);
                    var targetDir = target?.FullName != null ? Path.GetDirectoryName(target.FullName) : null;
                    if (!string.IsNullOrWhiteSpace(targetDir) && seen.Add(targetDir))
                        results.Add(targetDir);
                }
                catch
                {
                    // Ignore unreadable symlink targets.
                }
                break;
            }
        }

        return results;
    }

    internal static MaldaDocsRoot? ResolveMaldaHomeFromSeeds(IEnumerable<string> seeds)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var seed in seeds)
        {
            DirectoryInfo? dir;
            try
            {
                dir = new DirectoryInfo(Path.GetFullPath(seed));
            }
            catch
            {
                continue;
            }

            while (dir != null)
            {
                if (visited.Add(dir.FullName))
                {
                    var llmDir = Path.Combine(dir.FullName, "docs", "llm");
                    var refDir = Path.Combine(dir.FullName, "ReferenceManual");
                    var exDir = Path.Combine(dir.FullName, "Examples");

                    var hasLlm = File.Exists(Path.Combine(llmDir, "malda-syntax.md")) ||
                                 File.Exists(Path.Combine(llmDir, "malda-builtins.tsv"));
                    var hasRef = File.Exists(Path.Combine(refDir, "chapters.json")) ||
                                 File.Exists(Path.Combine(refDir, "index.html"));

                    if (hasLlm || hasRef)
                    {
                        return new MaldaDocsRoot(
                            dir.FullName,
                            Directory.Exists(llmDir) ? llmDir : null,
                            Directory.Exists(refDir) ? refDir : null,
                            Directory.Exists(exDir) ? exDir : null);
                    }
                }
                dir = dir.Parent;
            }
        }

        return null;
    }

    public static RuntimeValue ExecuteTool(ObjectInstance argsObj)
    {
        var root = ResolveMaldaHome();
        if (root == null)
        {
            return ErrorObject(
                "MALDA documentation root not found (expected docs/llm/ or ReferenceManual/ near the malda binary, or set MALDA_HOME).");
        }

        var action = GetOptionalString(argsObj, "action")?.Trim().ToLowerInvariant();
        var query = GetOptionalString(argsObj, "query")?.Trim();
        var path = GetOptionalString(argsObj, "path")?.Trim();

        if (string.IsNullOrEmpty(action))
        {
            if (!string.IsNullOrEmpty(path))
                action = "read";
            else if (!string.IsNullOrEmpty(query))
                action = "search";
            else
                action = "overview";
        }

        return action switch
        {
            "overview" => BuildOverview(root.Value),
            "list" => ExecuteList(root.Value, argsObj, path),
            "search" => ExecuteSearch(root.Value, argsObj, query),
            "read" => ExecuteRead(root.Value, argsObj, path),
            _ => ErrorObject($"Unsupported action '{action}'. Expected 'overview', 'list', 'search', or 'read'.")
        };
    }

    private static RuntimeValue BuildOverview(MaldaDocsRoot root)
    {
        var res = new JsonObject();
        res.Set("ok", RuntimeValue.Boolean(true));
        res.Set("action", RuntimeValue.String("overview"));

        // 1. docs/llm files
        var llmFiles = new List<RuntimeValue>();
        var fewShotCount = 0;
        if (!string.IsNullOrEmpty(root.LlmDir) && Directory.Exists(root.LlmDir))
        {
            foreach (var file in Directory.GetFiles(root.LlmDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                llmFiles.Add(RuntimeValue.String("docs/llm/" + Path.GetFileName(file)));
            }
            var fsDir = Path.Combine(root.LlmDir, "few-shot");
            if (Directory.Exists(fsDir))
            {
                fewShotCount = Directory.GetFiles(fsDir, "*.malda").Length;
            }
        }
        res.Set("llmPackFiles", RuntimeValue.Array(llmFiles));
        res.Set("fewShotCount", RuntimeValue.Integer(fewShotCount));

        // 2. ReferenceManual chapters
        var chapters = new List<RuntimeValue>();
        if (!string.IsNullOrEmpty(root.ReferenceManualDir))
        {
            var chaptersPath = Path.Combine(root.ReferenceManualDir, "chapters.json");
            if (File.Exists(chaptersPath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(chaptersPath));
                    if (doc.RootElement.TryGetProperty("chapters", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in arr.EnumerateArray())
                        {
                            var file = el.TryGetProperty("file", out var fProp) ? fProp.GetString() ?? "" : "";
                            var title = el.TryGetProperty("title", out var tProp) ? tProp.GetString() ?? "" : "";
                            var category = el.TryGetProperty("category", out var cProp) ? cProp.GetString() ?? "" : "";
                            var desc = el.TryGetProperty("description", out var dProp) ? dProp.GetString() ?? "" : "";
                            if (string.IsNullOrEmpty(file))
                                continue;
                            var item = new JsonObject();
                            item.Set("path", RuntimeValue.String("ReferenceManual/" + file));
                            item.Set("title", RuntimeValue.String(title));
                            if (!string.IsNullOrEmpty(category))
                                item.Set("category", RuntimeValue.String(category));
                            if (!string.IsNullOrEmpty(desc))
                                item.Set("description", RuntimeValue.String(desc));
                            chapters.Add(RuntimeValue.Object(item));
                        }
                    }
                }
                catch
                {
                    // Fallback to empty chapter list if malformed.
                }
            }
        }
        res.Set("referenceManualChapters", RuntimeValue.Array(chapters));

        // 3. Top-level Examples categories
        var exDirs = new List<RuntimeValue>();
        if (!string.IsNullOrEmpty(root.ExamplesDir) && Directory.Exists(root.ExamplesDir))
        {
            foreach (var dir in Directory.GetDirectories(root.ExamplesDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(name) && !name.StartsWith(".", StringComparison.Ordinal))
                    exDirs.Add(RuntimeValue.String("Examples/" + name));
            }
        }
        res.Set("exampleCategories", RuntimeValue.Array(exDirs));
        res.Set("tip", RuntimeValue.String(
            "Use malda_docs exclusively to browse or read these docs (NEVER pass docs/llm/, ReferenceManual/, Examples/, or install paths to glob, list_directory, grep, or read_file): " +
            "action='list' with path (e.g. 'Examples/Web', 'docs/llm/few-shot'), " +
            "action='search' with query and optional scope ('all'|'builtins'|'manual'|'llm'|'examples'), " +
            "or action='read' with path (e.g. 'docs/llm/malda-syntax.md', 'ReferenceManual/17-database.html#sqlite', 'Examples/Basics/first_look.malda')."));

        return RuntimeValue.Object(res);
    }

    private static RuntimeValue ExecuteList(MaldaDocsRoot root, ObjectInstance argsObj, string? rawPath)
    {
        var target = string.IsNullOrWhiteSpace(rawPath) ? "Examples" : rawPath.Trim();
        if (!TryResolveConfinedDocPath(root, target, out var fullPath, out var canonicalRel, out var err))
            return ErrorObject(err);

        if (!Directory.Exists(fullPath))
        {
            if (File.Exists(fullPath))
                return ErrorObject($"'{canonicalRel}' is a file, not a directory. Call malda_docs({{ action: \"read\", path: \"{canonicalRel}\" }}) to read it.");
            return ErrorObject($"Documentation directory not found: '{canonicalRel}'.");
        }

        var limit = Math.Clamp(GetOptionalInt(argsObj, "limit", 60), 1, 200);
        var directories = new List<RuntimeValue>();
        var files = new List<RuntimeValue>();

        foreach (var dir in Directory.GetDirectories(fullPath).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal))
                continue;
            directories.Add(RuntimeValue.String(Path.GetRelativePath(root.HomeDir, dir).Replace('\\', '/')));
            if (directories.Count >= limit)
                break;
        }

        var allFiles = Directory.GetFiles(fullPath, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var truncated = false;
        foreach (var file in allFiles)
        {
            var name = Path.GetFileName(file);
            if (string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal))
                continue;
            if (files.Count >= limit)
            {
                truncated = true;
                break;
            }
            files.Add(RuntimeValue.String(Path.GetRelativePath(root.HomeDir, file).Replace('\\', '/')));
        }

        var res = new JsonObject();
        res.Set("ok", RuntimeValue.Boolean(true));
        res.Set("action", RuntimeValue.String("list"));
        res.Set("path", RuntimeValue.String(canonicalRel));
        res.Set("directories", RuntimeValue.Array(directories));
        res.Set("files", RuntimeValue.Array(files));
        res.Set("totalFiles", RuntimeValue.Integer(allFiles.Count));
        res.Set("truncated", RuntimeValue.Boolean(truncated));
        res.Set("tip", RuntimeValue.String(
            "Pass any entry from 'files' to malda_docs({ action: \"read\", path: \"...\" }). Do not use glob or read_file on these paths."));
        return RuntimeValue.Object(res);
    }

    private static RuntimeValue ExecuteSearch(MaldaDocsRoot root, ObjectInstance argsObj, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return ErrorObject("malda_docs(action='search') requires a non-empty 'query' string.");

        var scope = (GetOptionalString(argsObj, "scope") ?? "all").Trim().ToLowerInvariant();
        if (scope != "all" && scope != "builtins" && scope != "manual" && scope != "llm" && scope != "examples")
            return ErrorObject($"Invalid scope '{scope}'. Expected 'all', 'builtins', 'manual', 'llm', or 'examples'.");

        var limit = Math.Clamp(GetOptionalInt(argsObj, "limit", 15), 1, 40);
        var terms = query.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var res = new JsonObject();
        res.Set("ok", RuntimeValue.Boolean(true));
        res.Set("action", RuntimeValue.String("search"));
        res.Set("query", RuntimeValue.String(query));
        res.Set("scope", RuntimeValue.String(scope));

        var totalHits = 0;

        if ((scope == "all" || scope == "builtins") && !string.IsNullOrEmpty(root.LlmDir))
        {
            var builtins = SearchBuiltIns(root.LlmDir, query, terms, limit);
            res.Set("builtins", RuntimeValue.Array(builtins));
            totalHits += builtins.Count;
        }

        if ((scope == "all" || scope == "manual") && !string.IsNullOrEmpty(root.ReferenceManualDir))
        {
            var manualHits = SearchReferenceManual(root.ReferenceManualDir, query, terms, limit);
            res.Set("manual", RuntimeValue.Array(manualHits));
            totalHits += manualHits.Count;
        }

        if ((scope == "all" || scope == "llm") && !string.IsNullOrEmpty(root.LlmDir))
        {
            var llmHits = SearchLlmPack(root.LlmDir, query, terms, limit);
            res.Set("llmPack", RuntimeValue.Array(llmHits));
            totalHits += llmHits.Count;
        }

        if ((scope == "all" || scope == "examples") && !string.IsNullOrEmpty(root.ExamplesDir))
        {
            var exHits = SearchExamples(root.ExamplesDir, query, terms, limit);
            res.Set("examples", RuntimeValue.Array(exHits));
            totalHits += exHits.Count;
        }

        res.Set("totalHits", RuntimeValue.Integer(totalHits));
        return RuntimeValue.Object(res);
    }

    private static List<RuntimeValue> SearchBuiltIns(string llmDir, string query, string[] terms, int limit)
    {
        var tsvPath = Path.Combine(llmDir, "malda-builtins.tsv");
        if (!File.Exists(tsvPath))
            return new List<RuntimeValue>();

        var scored = new List<(int Score, JsonObject Entry)>();
        foreach (var rawLine in File.ReadLines(tsvPath))
        {
            if (string.IsNullOrWhiteSpace(rawLine) || rawLine.StartsWith("#", StringComparison.Ordinal))
                continue;

            var cols = rawLine.Split('\t');
            if (cols.Length < 2)
                continue;

            var name = cols[0].Trim();
            var call = cols[1].Trim();
            var args = cols.Length > 2 ? cols[2].Trim() : "";
            var notes = cols.Length > 3 ? cols[3].Trim() : "";
            var returns = cols.Length > 4 ? cols[4].Trim() : "";

            var score = 0;
            if (name.Equals(query, StringComparison.OrdinalIgnoreCase) || call.Equals(query, StringComparison.OrdinalIgnoreCase))
                score = 100;
            else if (name.Contains(query, StringComparison.OrdinalIgnoreCase) || call.Contains(query, StringComparison.OrdinalIgnoreCase))
                score = 60;
            else if (MatchesAllTerms(rawLine, terms))
                score = 30;
            else if (terms.Length > 1 && terms.Any(t => name.Contains(t, StringComparison.OrdinalIgnoreCase) || call.Contains(t, StringComparison.OrdinalIgnoreCase)))
                score = 15;

            if (score <= 0)
                continue;

            var entry = new JsonObject();
            entry.Set("name", RuntimeValue.String(name));
            entry.Set("call", RuntimeValue.String(call));
            if (!string.IsNullOrEmpty(args))
                entry.Set("args", RuntimeValue.String(args));
            if (!string.IsNullOrEmpty(notes))
                entry.Set("notes", RuntimeValue.String(notes));
            if (!string.IsNullOrEmpty(returns))
                entry.Set("returns", RuntimeValue.String(returns));
            scored.Add((score, entry));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(limit)
            .Select(x => RuntimeValue.Object(x.Entry))
            .ToList();
    }

    private static List<RuntimeValue> SearchReferenceManual(string refDir, string query, string[] terms, int limit)
    {
        var scored = new List<(int Score, JsonObject Entry)>();

        // 1. Glossary terms (high signal summaries + anchor hrefs)
        var glossaryPath = Path.Combine(refDir, "glossary.json");
        if (File.Exists(glossaryPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(glossaryPath));
                if (doc.RootElement.TryGetProperty("terms", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var term = el.TryGetProperty("term", out var tp) ? tp.GetString() ?? "" : "";
                        var href = el.TryGetProperty("href", out var hp) ? hp.GetString() ?? "" : "";
                        var summary = el.TryGetProperty("summary", out var sp) ? sp.GetString() ?? "" : "";
                        var aliases = new List<string>();
                        if (el.TryGetProperty("aliases", out var ap) && ap.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var a in ap.EnumerateArray())
                            {
                                var s = a.GetString();
                                if (!string.IsNullOrEmpty(s))
                                    aliases.Add(s);
                            }
                        }

                        var combined = term + " " + string.Join(" ", aliases) + " " + summary;
                        var score = 0;
                        if (term.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                            aliases.Any(a => a.Equals(query, StringComparison.OrdinalIgnoreCase)))
                            score = 100;
                        else if (term.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                 aliases.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase)))
                            score = 75;
                        else if (MatchesAllTerms(combined, terms))
                            score = 45;

                        if (score > 0)
                        {
                            var entry = new JsonObject();
                            entry.Set("source", RuntimeValue.String("glossary"));
                            entry.Set("term", RuntimeValue.String(term));
                            entry.Set("path", RuntimeValue.String("ReferenceManual/" + href));
                            entry.Set("summary", RuntimeValue.String(summary));
                            scored.Add((score, entry));
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 2. Headings index (all chapter sections + anchor ids)
        var headingsPath = Path.Combine(refDir, "headings.json");
        if (File.Exists(headingsPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(headingsPath));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        var file = el.TryGetProperty("file", out var fp) ? fp.GetString() ?? "" : "";
                        var id = el.TryGetProperty("id", out var ip) ? ip.GetString() ?? "" : "";
                        var title = el.TryGetProperty("title", out var tp) ? tp.GetString() ?? "" : "";
                        var combined = title + " " + id + " " + file;

                        var score = 0;
                        if (id.Equals(query, StringComparison.OrdinalIgnoreCase) || title.Equals(query, StringComparison.OrdinalIgnoreCase))
                            score = 90;
                        else if (title.Contains(query, StringComparison.OrdinalIgnoreCase) || id.Contains(query, StringComparison.OrdinalIgnoreCase))
                            score = 65;
                        else if (MatchesAllTerms(combined, terms))
                            score = 40;

                        if (score > 0 && !string.IsNullOrEmpty(file))
                        {
                            var pathSpec = string.IsNullOrEmpty(id)
                                ? "ReferenceManual/" + file
                                : "ReferenceManual/" + file + "#" + id;
                            var entry = new JsonObject();
                            entry.Set("source", RuntimeValue.String("heading"));
                            entry.Set("title", RuntimeValue.String(title));
                            entry.Set("path", RuntimeValue.String(pathSpec));
                            scored.Add((score, entry));
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 3. Fallback full-text scan over English ReferenceManual/*.html if few structured hits
        if (scored.Count < limit)
        {
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var htmlPath in Directory.GetFiles(refDir, "*.html").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var fileName = Path.GetFileName(htmlPath);
                if (string.IsNullOrEmpty(fileName) || seenFiles.Contains(fileName))
                    continue;

                var text = ConvertHtmlToCleanMarkdown(File.ReadAllText(htmlPath), section: null);
                var lines = text.Split('\n');
                var currentHeading = fileName;
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.StartsWith("#", StringComparison.Ordinal))
                        currentHeading = line.TrimStart('#', ' ').Trim();

                    if (line.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (terms.Length > 1 && MatchesAllTerms(line, terms)))
                    {
                        var entry = new JsonObject();
                        entry.Set("source", RuntimeValue.String("chapter_text"));
                        entry.Set("path", RuntimeValue.String("ReferenceManual/" + fileName));
                        entry.Set("section", RuntimeValue.String(currentHeading));
                        entry.Set("line", RuntimeValue.Integer(i + 1));
                        entry.Set("snippet", RuntimeValue.String(Truncate(line.Trim(), 200)));
                        scored.Add((25, entry));
                        seenFiles.Add(fileName);
                        break;
                    }
                }
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(limit)
            .Select(x => RuntimeValue.Object(x.Entry))
            .ToList();
    }

    private static List<RuntimeValue> SearchLlmPack(string llmDir, string query, string[] terms, int limit)
    {
        var scored = new List<(int Score, JsonObject Entry)>();

        // 1. Top-level markdown guides in docs/llm/
        foreach (var file in Directory.GetFiles(llmDir, "*.md").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var rel = "docs/llm/" + Path.GetFileName(file);
            var lines = File.ReadAllLines(file);
            var currentHeading = Path.GetFileName(file);
            var fileHits = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.StartsWith("#", StringComparison.Ordinal))
                    currentHeading = line.TrimStart('#', ' ').Trim();

                if (line.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    (terms.Length > 1 && MatchesAllTerms(line, terms)))
                {
                    var entry = new JsonObject();
                    entry.Set("path", RuntimeValue.String(rel));
                    entry.Set("section", RuntimeValue.String(currentHeading));
                    entry.Set("line", RuntimeValue.Integer(i + 1));
                    entry.Set("snippet", RuntimeValue.String(Truncate(line.Trim(), 200)));
                    scored.Add((55, entry));
                    fileHits++;
                    if (fileHits >= 3)
                        break;
                }
            }
        }

        // 2. Few-shot .malda snippets
        var fewShotDir = Path.Combine(llmDir, "few-shot");
        if (Directory.Exists(fewShotDir))
        {
            foreach (var file in Directory.GetFiles(fewShotDir, "*.malda").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var fileName = Path.GetFileName(file);
                var rel = "docs/llm/few-shot/" + fileName;
                if (fileName.Contains(query, StringComparison.OrdinalIgnoreCase) || MatchesAllTerms(fileName, terms))
                {
                    var entry = new JsonObject();
                    entry.Set("path", RuntimeValue.String(rel));
                    entry.Set("snippet", RuntimeValue.String("Few-shot runnable snippet matching '" + query + "'"));
                    scored.Add((70, entry));
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (lines[i].Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (terms.Length > 1 && MatchesAllTerms(lines[i], terms)))
                    {
                        var entry = new JsonObject();
                        entry.Set("path", RuntimeValue.String(rel));
                        entry.Set("line", RuntimeValue.Integer(i + 1));
                        entry.Set("snippet", RuntimeValue.String(Truncate(lines[i].Trim(), 200)));
                        scored.Add((40, entry));
                        break;
                    }
                }
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(limit)
            .Select(x => RuntimeValue.Object(x.Entry))
            .ToList();
    }

    private static List<RuntimeValue> SearchExamples(string examplesDir, string query, string[] terms, int limit)
    {
        var scored = new List<(int Score, JsonObject Entry)>();
        var files = Directory.EnumerateFiles(examplesDir, "*.malda", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var relFromHome = "Examples/" + Path.GetRelativePath(examplesDir, file).Replace('\\', '/');
            if (relFromHome.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                relFromHome.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                continue;

            if (relFromHome.Contains(query, StringComparison.OrdinalIgnoreCase) || MatchesAllTerms(relFromHome, terms))
            {
                var entry = new JsonObject();
                entry.Set("path", RuntimeValue.String(relFromHome));
                entry.Set("snippet", RuntimeValue.String("Example file matching '" + query + "'"));
                scored.Add((60, entry));
                if (scored.Count >= limit * 2)
                    break;
                continue;
            }

            try
            {
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < Math.Min(lines.Length, 250); i++)
                {
                    if (lines[i].Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (terms.Length > 1 && MatchesAllTerms(lines[i], terms)))
                    {
                        var entry = new JsonObject();
                        entry.Set("path", RuntimeValue.String(relFromHome));
                        entry.Set("line", RuntimeValue.Integer(i + 1));
                        entry.Set("snippet", RuntimeValue.String(Truncate(lines[i].Trim(), 200)));
                        scored.Add((30, entry));
                        break;
                    }
                }
            }
            catch
            {
            }

            if (scored.Count >= limit * 2)
                break;
        }

        return scored
            .OrderByDescending(x => x.Score)
            .Take(limit)
            .Select(x => RuntimeValue.Object(x.Entry))
            .ToList();
    }

    private static RuntimeValue ExecuteRead(MaldaDocsRoot root, ObjectInstance argsObj, string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return ErrorObject("malda_docs(action='read') requires a 'path' string (e.g. 'docs/llm/malda-syntax.md' or 'ReferenceManual/10-prompts.html#template').");

        var section = GetOptionalString(argsObj, "section")?.Trim();
        var pathPart = rawPath.Trim().Replace('\\', '/');

        // Support inline #anchor syntax like ReferenceManual/17-database.html#sqlite
        var hashIdx = pathPart.IndexOf('#');
        if (hashIdx >= 0)
        {
            var anchor = pathPart[(hashIdx + 1)..].Trim();
            pathPart = pathPart[..hashIdx].Trim();
            if (string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(anchor))
                section = anchor;
        }

        if (!TryResolveConfinedDocPath(root, pathPart, out var fullPath, out var canonicalRel, out var err))
            return ErrorObject(err);

        if (Directory.Exists(fullPath))
            return ExecuteList(root, argsObj, canonicalRel);

        if (!File.Exists(fullPath))
            return ErrorObject($"Documentation file not found: '{canonicalRel}'.");

        var offsetLine = Math.Max(1, GetOptionalInt(argsObj, "offsetLine", 1));
        var maxLines = Math.Clamp(GetOptionalInt(argsObj, "maxLines", 180), 10, 400);

        var rawText = File.ReadAllText(fullPath);
        string rendered;
        var isHtml = fullPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
        if (isHtml)
        {
            rendered = ConvertHtmlToCleanMarkdown(rawText, section);
        }
        else if (!string.IsNullOrEmpty(section) && fullPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            rendered = ExtractMarkdownSection(rawText, section);
        }
        else
        {
            rendered = rawText.Replace("\r\n", "\n");
        }

        var lines = rendered.Split('\n');
        var totalLines = lines.Length;
        var startIdx = Math.Min(offsetLine - 1, Math.Max(0, totalLines - 1));
        var count = Math.Min(maxLines, Math.Max(0, totalLines - startIdx));
        var slice = string.Join("\n", lines.Skip(startIdx).Take(count));
        var endLine = count == 0 ? startIdx : startIdx + count;
        var truncated = endLine < totalLines;

        var res = new JsonObject();
        res.Set("ok", RuntimeValue.Boolean(true));
        res.Set("action", RuntimeValue.String("read"));
        res.Set("path", RuntimeValue.String(canonicalRel));
        if (!string.IsNullOrEmpty(section))
            res.Set("section", RuntimeValue.String(section));
        res.Set("totalLines", RuntimeValue.Integer(totalLines));
        res.Set("startLine", RuntimeValue.Integer(startIdx + 1));
        res.Set("endLine", RuntimeValue.Integer(endLine));
        res.Set("truncated", RuntimeValue.Boolean(truncated));
        res.Set("content", RuntimeValue.String(slice));
        return RuntimeValue.Object(res);
    }

    internal static bool TryResolveConfinedDocPath(
        MaldaDocsRoot root,
        string requestedRel,
        out string fullPath,
        out string canonicalRel,
        out string error)
    {
        fullPath = "";
        canonicalRel = "";
        error = "";

        var normalized = requestedRel.Trim().Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(normalized))
        {
            error = "Path cannot be empty.";
            return false;
        }
        if (Path.IsPathRooted(requestedRel) || normalized.Contains(":", StringComparison.Ordinal))
        {
            error = "Absolute paths are not allowed. Use a relative path under docs/llm/, ReferenceManual/, or Examples/.";
            return false;
        }
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s == ".."))
        {
            error = "Path traversal ('..') is not allowed.";
            return false;
        }

        // Allow convenient shorthands:
        //   "10-prompts.html" -> "ReferenceManual/10-prompts.html"
        //   "malda-syntax.md" -> "docs/llm/malda-syntax.md"
        //   "few-shot" or "few-shot/18_schema_prompt.malda" -> "docs/llm/few-shot/..."
        var trimmed = normalized.TrimEnd('/');
        var isAllowedPrefix =
            trimmed.Equals("docs/llm", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("ReferenceManual", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Examples", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("docs/llm/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("ReferenceManual/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("Examples/", StringComparison.OrdinalIgnoreCase);

        if (!isAllowedPrefix)
        {
            if (trimmed.Equals("few-shot", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("few-shot/", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "docs/llm/" + trimmed;
            }
            else if (normalized.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && root.ReferenceManualDir != null)
            {
                normalized = "ReferenceManual/" + trimmed;
            }
            else if (root.LlmDir != null &&
                     (File.Exists(Path.Combine(root.LlmDir, trimmed.Replace('/', Path.DirectorySeparatorChar))) ||
                      Directory.Exists(Path.Combine(root.LlmDir, trimmed.Replace('/', Path.DirectorySeparatorChar)))))
            {
                normalized = "docs/llm/" + trimmed;
            }
            else
            {
                error = $"Path '{requestedRel}' must be under docs/llm/, ReferenceManual/, or Examples/.";
                return false;
            }
        }
        else
        {
            normalized = trimmed;
        }

        var candidate = Path.GetFullPath(Path.Combine(root.HomeDir, normalized.Replace('/', Path.DirectorySeparatorChar)));
        var candidateWithSep = EnsureTrailingSep(candidate);
        var allowedRoots = new[] { root.LlmDir, root.ReferenceManualDir, root.ExamplesDir }
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => EnsureTrailingSep(Path.GetFullPath(d!)))
            .ToList();

        if (!allowedRoots.Any(r => candidateWithSep.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
        {
            error = "Resolved path escapes allowed MALDA documentation roots.";
            return false;
        }

        fullPath = candidate;
        canonicalRel = Path.GetRelativePath(root.HomeDir, candidate).Replace('\\', '/');
        return true;
    }

    /// <summary>
    /// When an agent passes a path outside the project working directory to a file tool
    /// (<c>glob</c>, <c>read_file</c>, <c>list_directory</c>, <c>grep</c>), checks whether the
    /// path looks like a MALDA documentation/examples path and returns an actionable redirect
    /// to <c>malda_docs</c> (or empty string if unrelated).
    /// </summary>
    internal static string TryBuildOutsidePathHint(string? attemptedPath)
    {
        if (string.IsNullOrWhiteSpace(attemptedPath))
            return "";

        var norm = attemptedPath.Trim().Replace('\\', '/').TrimEnd('/');
        string? suggestedRel = null;

        var root = ResolveMaldaHome();
        if (root != null)
        {
            try
            {
                var full = Path.GetFullPath(attemptedPath.Trim());
                var fullWithSep = EnsureTrailingSep(full);
                var allowedRoots = new[] { root.Value.LlmDir, root.Value.ReferenceManualDir, root.Value.ExamplesDir }
                    .Where(d => !string.IsNullOrEmpty(d))
                    .Select(d => EnsureTrailingSep(Path.GetFullPath(d!)));

                if (allowedRoots.Any(r => fullWithSep.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
                {
                    suggestedRel = Path.GetRelativePath(root.Value.HomeDir, full).Replace('\\', '/');
                }
            }
            catch
            {
                // Ignore malformed paths and fall back to segment matching below.
            }
        }

        if (suggestedRel == null)
        {
            foreach (var marker in new[] { "docs/llm", "ReferenceManual", "Examples" })
            {
                var idx = norm.IndexOf("/" + marker, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var candidate = norm[(idx + 1)..];
                    if (candidate.Equals(marker, StringComparison.OrdinalIgnoreCase) ||
                        candidate.StartsWith(marker + "/", StringComparison.OrdinalIgnoreCase))
                    {
                        suggestedRel = candidate;
                        break;
                    }
                }
            }
        }

        if (string.IsNullOrEmpty(suggestedRel))
            return "";

        var isLikelyFile = Path.HasExtension(suggestedRel);
        var suggestedCall = isLikelyFile
            ? $"malda_docs({{ action: \"read\", path: \"{suggestedRel}\" }})"
            : $"malda_docs({{ action: \"list\", path: \"{suggestedRel}\" }})";

        return $" For MALDA framework docs, ReferenceManual, or Examples, do NOT use file tools — call {suggestedCall} (or action: \"search\").";
    }

    internal static string ConvertHtmlToCleanMarkdown(string html, string? section)
    {
        if (string.IsNullOrEmpty(html))
            return "";

        var body = html;
        var mainMatch = MainBlockRegex.Match(html);
        if (mainMatch.Success)
            body = mainMatch.Groups["inner"].Value;

        body = StripBlockRegex.Replace(body, "");
        body = BreadcrumbsRegex.Replace(body, "");

        if (!string.IsNullOrWhiteSpace(section))
        {
            body = ExtractHtmlSection(body, section.Trim());
        }

        // Preserve fenced code blocks using sentinel placeholders so inner tags/newlines survive.
        var codeBlocks = new List<string>();
        body = PreCodeRegex.Replace(body, m =>
        {
            var decoded = WebUtility.HtmlDecode(AnyTagRegex.Replace(m.Groups["code"].Value, "")).Trim('\r', '\n');
            var idx = codeBlocks.Count;
            codeBlocks.Add("\n```malda\n" + decoded + "\n```\n");
            return $"__MALDA_CODE_BLOCK_{idx}__";
        });
        body = PreOnlyRegex.Replace(body, m =>
        {
            var decoded = WebUtility.HtmlDecode(AnyTagRegex.Replace(m.Groups["code"].Value, "")).Trim('\r', '\n');
            var idx = codeBlocks.Count;
            codeBlocks.Add("\n```\n" + decoded + "\n```\n");
            return $"__MALDA_CODE_BLOCK_{idx}__";
        });

        // Convert headings
        body = HeadingTagRegex.Replace(body, m =>
        {
            var level = int.Parse(m.Groups["level"].Value);
            var text = CleanInlineHtml(m.Groups["text"].Value);
            var idMatch = IdAttrRegex.Match(m.Groups["attrs"].Value);
            var idSuffix = idMatch.Success ? $" {{#{idMatch.Groups["id"].Value}}}" : "";
            return "\n" + new string('#', level) + " " + text + idSuffix + "\n";
        });

        // Convert table rows to pipe-separated lines
        body = TableRowRegex.Replace(body, m =>
        {
            var cells = TableCellRegex.Matches(m.Groups["cells"].Value)
                .Select(cm => CleanInlineHtml(cm.Groups["cell"].Value))
                .ToList();
            return cells.Count == 0 ? "" : "\n| " + string.Join(" | ", cells) + " |\n";
        });

        // Inline code
        body = InlineCodeRegex.Replace(body, m => "`" + WebUtility.HtmlDecode(AnyTagRegex.Replace(m.Groups["code"].Value, "")) + "`");

        // Block breaks & list items
        body = Regex.Replace(body, @"<li\b[^>]*>", "\n- ", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"<(?:p|div|br|tr|section|article|blockquote|hr)\b[^>]*/?>", "\n", RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"</(?:p|div|ul|ol|table|section|article|blockquote)>", "\n", RegexOptions.IgnoreCase);

        body = AnyTagRegex.Replace(body, "");
        body = WebUtility.HtmlDecode(body);

        // Normalize whitespace line-by-line while keeping code blocks intact
        var normalizedLines = body.Replace("\r\n", "\n")
            .Split('\n')
            .Select(l => l.Trim());
        var joined = string.Join("\n", normalizedLines);

        for (var i = 0; i < codeBlocks.Count; i++)
        {
            joined = joined.Replace($"__MALDA_CODE_BLOCK_{i}__", codeBlocks[i], StringComparison.Ordinal);
        }

        joined = MultiBlankLinesRegex.Replace(joined, "\n\n").Trim();
        return joined;
    }

    private static string ExtractHtmlSection(string html, string section)
    {
        var matches = HeadingTagRegex.Matches(html);
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            var level = int.Parse(m.Groups["level"].Value);
            var attrs = m.Groups["attrs"].Value;
            var titleText = CleanInlineHtml(m.Groups["text"].Value);
            var idMatch = IdAttrRegex.Match(attrs);
            var idVal = idMatch.Success ? idMatch.Groups["id"].Value : "";

            var isMatch = (!string.IsNullOrEmpty(idVal) && idVal.Equals(section, StringComparison.OrdinalIgnoreCase)) ||
                          titleText.Contains(section, StringComparison.OrdinalIgnoreCase) ||
                          (!string.IsNullOrEmpty(idVal) && idVal.Contains(section, StringComparison.OrdinalIgnoreCase));
            if (!isMatch)
                continue;

            var start = m.Index;
            var end = html.Length;
            for (var j = i + 1; j < matches.Count; j++)
            {
                var nextLevel = int.Parse(matches[j].Groups["level"].Value);
                if (nextLevel <= level)
                {
                    end = matches[j].Index;
                    break;
                }
            }
            return html.Substring(start, end - start);
        }

        // Section not found -> return full chapter so the caller still gets useful context.
        return html;
    }

    private static string ExtractMarkdownSection(string markdown, string section)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var startIdx = -1;
        var startLevel = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (!trimmed.StartsWith("#", StringComparison.Ordinal))
                continue;
            var level = 0;
            while (level < trimmed.Length && trimmed[level] == '#')
                level++;
            var headingText = trimmed[level..].Trim();
            if (headingText.Contains(section, StringComparison.OrdinalIgnoreCase))
            {
                startIdx = i;
                startLevel = level;
                break;
            }
        }
        if (startIdx < 0)
            return markdown.Replace("\r\n", "\n");

        var endIdx = lines.Length;
        for (var j = startIdx + 1; j < lines.Length; j++)
        {
            var trimmed = lines[j].TrimStart();
            if (!trimmed.StartsWith("#", StringComparison.Ordinal))
                continue;
            var level = 0;
            while (level < trimmed.Length && trimmed[level] == '#')
                level++;
            if (level > 0 && level <= startLevel)
            {
                endIdx = j;
                break;
            }
        }

        return string.Join("\n", lines.Skip(startIdx).Take(endIdx - startIdx));
    }

    private static string CleanInlineHtml(string fragment)
    {
        var noTags = AnyTagRegex.Replace(fragment, " ");
        var decoded = WebUtility.HtmlDecode(noTags);
        return Regex.Replace(decoded, @"\s+", " ").Trim();
    }

    private static bool MatchesAllTerms(string haystack, string[] terms)
    {
        if (terms.Length == 0)
            return false;
        foreach (var t in terms)
        {
            if (!haystack.Contains(t, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static string EnsureTrailingSep(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen] + "...";

    private static string? GetOptionalString(ObjectInstance obj, string key)
    {
        try
        {
            var val = obj.Get(key, null);
            return val != null && val.Type == ValueType.String ? val.AsString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static int GetOptionalInt(ObjectInstance obj, string key, int defaultValue)
    {
        try
        {
            var val = obj.Get(key, null);
            if (val == null)
                return defaultValue;
            if (val.Type == ValueType.Integer)
                return (int)val.AsInteger();
            if (val.Type == ValueType.Float)
                return (int)val.AsFloat();
            if (val.Type == ValueType.String && int.TryParse(val.AsString(), out var parsed))
                return parsed;
            return defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static RuntimeValue ErrorObject(string message)
    {
        var err = new JsonObject();
        err.Set("ok", RuntimeValue.Boolean(false));
        err.Set("error", RuntimeValue.String(message));
        return RuntimeValue.Object(err);
    }
}
