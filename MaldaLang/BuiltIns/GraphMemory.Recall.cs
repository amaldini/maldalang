// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using MaldaLang.Interpreter;
using ValueType = MaldaLang.Interpreter.ValueType;
using System.Text.RegularExpressions;

public partial class GraphMemoryInstance
{
    /// <summary>Durable slot for the user's name. One fact per scope.</summary>
    internal const string UserNameCategory = "user-name";

    private const float RecallVectorMinScore = 0.5f;
    private const string NameCanonicalProbe = "nome user name";

    private static readonly Regex UserNameQuestionPattern = new(
        @"\b(come\s+mi\s+chiamo|il\s+mio\s+nome|what(?:'s| is)\s+my\s+name)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex DeicticUserQuestionPattern = new(
        @"\b(chi\s+sono(?:\s+io)?|cosa\s+sai\s+(?:di|su)\s+me|who\s+am\s+i|what\s+do\s+you\s+know\s+about\s+me)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> NameQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "nome", "name", "user name", "nome utente", "il nome", "my name", "the name", "user's name"
    };

    private static readonly HashSet<string> RecallStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "about", "chiamo", "chi", "come", "cosa", "grazie", "know", "name", "nome",
        "please", "ricordi", "sai", "sono", "the", "user", "utente", "what", "whats", "who", "you"
    };

    internal static bool IsUserNameQuestion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        if (UserNameQuestionPattern.IsMatch(text))
            return true;
        var key = text.Trim().TrimEnd('?', '!', '.', ':', ';').Trim();
        return NameQueryKeys.Contains(key);
    }

    internal static bool IsDeicticUserQuestion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return DeicticUserQuestionPattern.IsMatch(text);
    }

    internal static bool IsUserIdentityQuestion(string? text)
    {
        return IsUserNameQuestion(text) || IsDeicticUserQuestion(text);
    }

    private RuntimeValue CallRecall(List<RuntimeValue> args)
    {
        if (args.Count < 1 || args[0].Type != ValueType.String || string.IsNullOrWhiteSpace(args[0].AsString()))
            throw new RuntimeException("recall() expects 1 string argument (question, maxResults?, options?)");

        EnsureInitialized();

        var question = args[0].AsString().Trim();
        var options = ParseQueryOptions(args, out var maxResults);
        var scopes = BuildRecallScopes(options);
        var identity = IsUserIdentityQuestion(question);
        var deictic = IsDeicticUserQuestion(question);

        var merged = new List<RuntimeValue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (identity)
            TryAddRecallNode(merged, seen, FindCategoryNode(UserNameCategory, scopes), maxResults);

        if (deictic)
            AppendSemanticFacts(merged, seen, scopes, maxResults);

        if (merged.Count < maxResults)
        {
            var probeOptions = BuildRecallProbeOptions(options);
            foreach (var probe in BuildRecallProbes(question))
            {
                if (merged.Count >= maxResults)
                    break;
                foreach (var hit in ProbeRecall(probe, maxResults, probeOptions))
                {
                    if (merged.Count >= maxResults)
                        break;
                    TryAddRecallNode(merged, seen, hit, maxResults);
                }
            }
        }

        if (identity && merged.Count == 0)
            AppendSemanticFacts(merged, seen, scopes, maxResults);

        return RuntimeValue.Array(merged);
    }

    private static List<string> BuildRecallProbes(string question)
    {
        var probes = new List<string> { question };
        var content = BuildContentProbe(question);
        if (content != null && !probes.Exists(probe => string.Equals(probe, content, StringComparison.OrdinalIgnoreCase)))
            probes.Add(content);
        if (IsUserNameQuestion(question)
            && !probes.Exists(probe => string.Equals(probe, NameCanonicalProbe, StringComparison.OrdinalIgnoreCase)))
            probes.Add(NameCanonicalProbe);
        return probes;
    }

    private static string? BuildContentProbe(string question)
    {
        var kept = new List<string>();
        foreach (var token in MemoryBm25Index.Tokenize(question))
        {
            if (token.Length < 3 || RecallStopWords.Contains(token))
                continue;
            kept.Add(token);
        }
        if (kept.Count == 0)
            return null;
        var probe = string.Join(" ", kept);
        return string.Equals(probe, question.Trim(), StringComparison.OrdinalIgnoreCase) ? null : probe;
    }

    private JsonObject BuildRecallProbeOptions(JsonObject? options)
    {
        var probe = new JsonObject();
        probe.Set("minScore", RuntimeValue.Float(RecallVectorMinScore));
        probe.Set("hybridLexical", RuntimeValue.Boolean(true));
        probe.Set("lexicalMode", RuntimeValue.String("bm25"));
        probe.Set("lexicalWeight", RuntimeValue.Float(0.3f));
        probe.Set("lexicalMinScore", RuntimeValue.Float(0f));
        probe.Set("activation", RuntimeValue.Boolean(false));
        probe.Set("synapse", RuntimeValue.Boolean(true));
        probe.Set("diversity", RuntimeValue.Float(0f));
        probe.Set("recentCount", RuntimeValue.Integer(0));
        probe.Set("hybrid", RuntimeValue.Boolean(false));
        probe.Set("excludeType", RuntimeValue.String(GetStringOption(options, "excludeType") ?? "pending"));

        CopyRecallOption(options, probe, "scope");
        CopyRecallOption(options, probe, "scopeParent");
        CopyRecallOption(options, probe, "phase");
        CopyRecallOption(options, probe, "type");

        var hierarchy = ReadOrderedStrings(options, "scopeHierarchy");
        if (hierarchy.Count > 0)
        {
            probe.Set(
                "scopeHierarchy",
                RuntimeValue.Array(hierarchy.Select(RuntimeValue.String).ToList()));
        }
        return probe;
    }

    private static void CopyRecallOption(JsonObject? source, JsonObject target, string key)
    {
        var value = GetStringOption(source, key);
        if (!string.IsNullOrWhiteSpace(value))
            target.Set(key, RuntimeValue.String(value));
    }

    private List<RuntimeValue> ProbeRecall(string query, int maxResults, JsonObject probeOptions)
    {
        var result = CallQuery(new List<RuntimeValue>
        {
            RuntimeValue.String(query),
            RuntimeValue.Integer(maxResults),
            RuntimeValue.Object(probeOptions)
        });
        return result.Type == ValueType.Array ? result.AsArray() : new List<RuntimeValue>();
    }

    private static List<string> BuildRecallScopes(JsonObject? options)
    {
        var ordered = ReadOrderedStrings(options, "scopeHierarchy");
        if (ordered.Count == 0)
        {
            var scope = GetStringOption(options, "scope");
            if (!string.IsNullOrWhiteSpace(scope))
                ordered.Add(scope.Trim());
            var parent = GetStringOption(options, "scopeParent");
            if (string.IsNullOrWhiteSpace(parent))
                parent = System.Environment.GetEnvironmentVariable("MALDA_MEMORY_SCOPE_PARENT");
            if (!string.IsNullOrWhiteSpace(parent)
                && !ordered.Exists(scope => string.Equals(scope, parent.Trim(), StringComparison.OrdinalIgnoreCase)))
                ordered.Add(parent.Trim());
        }
        if (!ordered.Exists(scope => string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase)))
            ordered.Add("global");
        return ordered;
    }

    private static List<string> ReadOrderedStrings(JsonObject? options, string key)
    {
        var list = new List<string>();
        if (options == null)
            return list;
        var val = options.Get(key, null);
        if (val == null || val.Type != ValueType.Array)
            return list;
        foreach (var item in val.AsArray())
        {
            if (item.Type != ValueType.String || string.IsNullOrWhiteSpace(item.AsString()))
                continue;
            var text = item.AsString().Trim();
            if (!list.Exists(scope => string.Equals(scope, text, StringComparison.OrdinalIgnoreCase)))
                list.Add(text);
        }
        return list;
    }

    private RuntimeValue? FindCategoryNode(string category, IReadOnlyList<string> scopesInOrder)
    {
        foreach (var scope in scopesInOrder)
        {
            RuntimeValue? best = null;
            var bestStamp = "";
            foreach (var kvp in _nodeMetadata)
            {
                if (kvp.Value.Type != ValueType.Object || kvp.Value.AsObject() is not JsonObject nodeObj)
                    continue;
                if (!CategoryFactMatches(kvp.Value, category, scope))
                    continue;
                var fact = nodeObj.Get("fact", null);
                if (fact == null || fact.Type != ValueType.String || string.IsNullOrWhiteSpace(fact.AsString()))
                    continue;
                var stampVal = nodeObj.Get("timestamp", null);
                var stamp = stampVal != null && stampVal.Type == ValueType.String ? stampVal.AsString() : "";
                if (best != null && string.CompareOrdinal(stamp, bestStamp) <= 0)
                    continue;
                best = kvp.Value;
                bestStamp = stamp;
            }
            if (best != null)
                return best;
        }
        return null;
    }

    private void AppendSemanticFacts(
        List<RuntimeValue> merged,
        HashSet<string> seen,
        IReadOnlyList<string> scopes,
        int maxResults)
    {
        var scopeSet = new HashSet<string>(scopes, StringComparer.OrdinalIgnoreCase);
        var found = new List<(string Stamp, string Id, RuntimeValue Node)>();
        foreach (var kvp in _nodeMetadata)
        {
            if (seen.Contains(kvp.Key))
                continue;
            if (kvp.Value.Type != ValueType.Object || kvp.Value.AsObject() is not JsonObject nodeObj)
                continue;
            var typeVal = nodeObj.Get("type", null);
            if (typeVal == null || typeVal.Type != ValueType.String
                || !string.Equals(typeVal.AsString(), "semantic", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!scopeSet.Contains(GetNodeScope(nodeObj)))
                continue;
            var fact = nodeObj.Get("fact", null);
            if (fact == null || fact.Type != ValueType.String || string.IsNullOrWhiteSpace(fact.AsString()))
                continue;
            var stampVal = nodeObj.Get("timestamp", null);
            var stamp = stampVal != null && stampVal.Type == ValueType.String ? stampVal.AsString() : "";
            found.Add((stamp, kvp.Key, kvp.Value));
        }

        foreach (var item in found.OrderByDescending(entry => entry.Stamp, StringComparer.Ordinal))
        {
            if (merged.Count >= maxResults)
                break;
            TryAddRecallNode(merged, seen, item.Node, maxResults);
        }
    }

    private static bool TryAddRecallNode(
        List<RuntimeValue> merged,
        HashSet<string> seen,
        RuntimeValue? node,
        int maxResults)
    {
        if (node == null || merged.Count >= maxResults)
            return false;
        var id = RecallNodeId(node);
        if (id != null && !seen.Add(id))
            return false;
        if (id == null)
        {
            var line = FormatMemoryLine(node);
            if (!seen.Add(string.IsNullOrWhiteSpace(line) ? node.ToString() ?? "" : line))
                return false;
        }
        merged.Add(node);
        return true;
    }

    private static string? RecallNodeId(RuntimeValue node)
    {
        if (node.Type != ValueType.Object || node.AsObject() is not JsonObject nodeObj)
            return null;
        var id = nodeObj.Get("nodeId", null);
        if (id == null || id.Type != ValueType.String || string.IsNullOrWhiteSpace(id.AsString()))
            return null;
        return id.AsString();
    }
}
