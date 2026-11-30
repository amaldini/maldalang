// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.IDE;

using System;
using System.Collections.Generic;

/// <summary>
/// Small Levenshtein-based closest-match helper for "Did you mean ...?" static diagnostics.
/// </summary>
internal static class SuggestionMatcher
{
    public static string? FindClosest(
        string target,
        IEnumerable<string> candidates,
        out bool isUnambiguous,
        int maxDistance = 2)
    {
        isUnambiguous = false;
        if (string.IsNullOrEmpty(target))
            return null;

        // 1. Exact case-insensitive match wins immediately (e.g. io.hasdirectory -> io.hasDirectory).
        string? caseMatch = null;
        var caseMatchCount = 0;
        foreach (var candidate in candidates)
        {
            if (string.Equals(target, candidate, StringComparison.OrdinalIgnoreCase))
            {
                caseMatch = candidate;
                caseMatchCount++;
            }
        }

        if (caseMatchCount == 1)
        {
            isUnambiguous = true;
            return caseMatch;
        }

        // Scale distance threshold slightly for longer identifiers (e.g. dirExists -> hasDirectory).
        var effectiveMax = target.Length >= 8 ? Math.Max(maxDistance, 3) : maxDistance;
        var bestScore = int.MaxValue;
        string? best = null;
        var tieCount = 0;

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrEmpty(candidate))
                continue;

            var dist = LevenshteinDistance(target, candidate);
            var lowerDist = LevenshteinDistance(target.ToLowerInvariant(), candidate.ToLowerInvariant());
            var effectiveDist = Math.Min(dist, lowerDist + 1);

            if (effectiveDist > effectiveMax)
            {
                // Also allow strong shared-substring/stem hits like dirExists -> hasDirectory
                // or toUpper -> upper when neither is too short.
                if (!HasStrongStemOverlap(target, candidate))
                    continue;
                effectiveDist = effectiveMax + 1;
            }

            if (effectiveDist < bestScore)
            {
                bestScore = effectiveDist;
                best = candidate;
                tieCount = 1;
            }
            else if (effectiveDist == bestScore)
            {
                tieCount++;
            }
        }

        if (best == null)
            return null;

        isUnambiguous = tieCount == 1 && bestScore <= effectiveMax;
        return best;
    }

    private static bool HasStrongStemOverlap(string target, string candidate)
    {
        var t = target.ToLowerInvariant();
        var c = candidate.ToLowerInvariant();

        // Suffix/prefix containment: e.g. toUpper -> upper, fileExists -> hasFile (no), readText -> readFile (no)
        if (t.Length >= 4 && c.Length >= 4 && (t.Contains(c, StringComparison.Ordinal) || c.Contains(t, StringComparison.Ordinal)))
            return true;

        return false;
    }

    internal static int LevenshteinDistance(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
            prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            var ca = a[i - 1];
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = ca == b[j - 1] ? 0 : 1;
                var del = prev[j] + 1;
                var ins = curr[j - 1] + 1;
                var sub = prev[j - 1] + cost;
                curr[j] = Math.Min(Math.Min(del, ins), sub);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}
