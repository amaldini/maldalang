<#
.SYNOPSIS
  Generates MaldaLang/BuiltIns/BuiltInArityCatalog.g.cs from engine BuiltInArity.Require(...)
  call sites and unambiguous BuiltInFunctions "<name>() expects ..." checks.

.DESCRIPTION
  Single source of truth for Milestone S3 static built-in arity checking (malda-arity).
  Re-run after adding or changing built-in arities.
#>
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
)

$ErrorActionPreference = "Stop"

$builtInsDir = Join-Path $RepoRoot "MaldaLang/BuiltIns"
$namespacesPath = Join-Path $builtInsDir "StdLibNamespaces.cs"
$registryPath = Join-Path $builtInsDir "BuiltInRegistry.cs"
$outputPath = Join-Path $builtInsDir "BuiltInArityCatalog.g.cs"

function Get-QuotedNames([string]$text) {
    return [regex]::Matches($text, '"([A-Za-z_][A-Za-z0-9_]*)"') |
        ForEach-Object { $_.Groups[1].Value }
}

function Get-ModuleSet([string]$field) {
    $text = Get-Content -Raw -LiteralPath $namespacesPath
    $pattern = [regex]::Escape($field) + '\s*=\s*new HashSet<string>\([^)]*\)\s*\{(?<body>[^}]*)\}'
    $match = [regex]::Match($text, $pattern)
    if (-not $match.Success) { throw "Could not locate StdLibNamespaces.$field" }
    $set = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($n in (Get-QuotedNames $match.Groups["body"].Value)) { [void]$set.Add($n) }
    return $set
}

function Get-RegistrySet {
    $text = Get-Content -Raw -LiteralPath $registryPath
    $start = $text.IndexOf("GetDescriptor(string name)")
    $end = $text.IndexOf("_ => null", $start)
    $set = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($n in (Get-QuotedNames $text.Substring($start, $end - $start))) { [void]$set.Add($n) }
    return $set
}

$mathSet = Get-ModuleSet "MathMethodNames"
$strSet = Get-ModuleSet "StrMethodNames"
$ioSet = Get-ModuleSet "IoMethodNames"
$ioStoreSet = Get-ModuleSet "IoStoreMethodNames"
$agentsSet = Get-ModuleSet "AgentsMethodNames"
$bufSet = Get-ModuleSet "BufMethodNames"
$capSet = Get-ModuleSet "CapMethodNames"
$groundedSet = Get-ModuleSet "GroundedMethodNames"
$nnSet = Get-ModuleSet "NnMethodNames"
$traceSet = Get-ModuleSet "TraceMethodNames"
$resultSet = Get-ModuleSet "ResultMethodNames"
$optionSet = Get-ModuleSet "OptionMethodNames"
$registrySet = Get-RegistrySet

# Key -> @{ Min; Max; Sig; Priority; Conflict }
$entries = [System.Collections.Generic.Dictionary[string, hashtable]]::new([System.StringComparer]::Ordinal)

function Add-Entry([string]$key, [int]$min, [int]$max, [string]$sig, [int]$priority) {
    if ($entries.ContainsKey($key)) {
        $existing = $entries[$key]
        if ($priority -gt $existing.Priority) {
            $entries[$key] = @{ Min = $min; Max = $max; Sig = $sig; Priority = $priority; Conflict = $false }
        }
        elseif ($priority -eq $existing.Priority) {
            if ($existing.Min -ne $min -or $existing.Max -ne $max) {
                # Merge ranges conservatively so overloaded/multi-check builtins never false-positive.
                $existing.Min = [Math]::Min($existing.Min, $min)
                if ($existing.Max -eq -1 -or $max -eq -1) {
                    $existing.Max = -1
                }
                else {
                    $existing.Max = [Math]::Max($existing.Max, $max)
                }
                $existing.Sig = ""
            }
            elseif ([string]::IsNullOrEmpty($existing.Sig) -and -not [string]::IsNullOrEmpty($sig)) {
                $existing.Sig = $sig
            }
        }
        return
    }

    $entries[$key] = @{ Min = $min; Max = $max; Sig = $sig; Priority = $priority; Conflict = $false }
}

function Try-ParseExpects([string]$rest) {
    $r = $rest.Trim().TrimEnd(".")

    # "0 arguments", "1 argument", "2 arguments: (a, b)", "2 arguments (a, b)"
    $m = [regex]::Match($r, '^(\d+)\s+arguments?(?:\s*:?\s*\(([^)]*)\))?$')
    if ($m.Success) {
        $n = [int]$m.Groups[1].Value
        return @{ Min = $n; Max = $n; Sig = $m.Groups[2].Value.Trim() }
    }

    # "1-3 arguments: (a, b?, c?)" or "1 to 3 arguments"
    $m = [regex]::Match($r, '^(\d+)\s*(?:-|to)\s*(\d+)\s+arguments?(?:\s*:?\s*\(([^)]*)\))?$')
    if ($m.Success) {
        return @{ Min = [int]$m.Groups[1].Value; Max = [int]$m.Groups[2].Value; Sig = $m.Groups[3].Value.Trim() }
    }

    # "1 or 2 arguments: (a, b?)"
    $m = [regex]::Match($r, '^(\d+)\s+or\s+(\d+)\s+arguments?(?:\s*:?\s*\(([^)]*)\))?$')
    if ($m.Success) {
        $a = [int]$m.Groups[1].Value
        $b = [int]$m.Groups[2].Value
        if ($b -eq $a + 1) {
            return @{ Min = $a; Max = $b; Sig = $m.Groups[3].Value.Trim() }
        }
        return $null
    }

    # "at least 1 argument: (a, ...)"
    $m = [regex]::Match($r, '^at least\s+(\d+)\s+arguments?(?:\s*:?\s*\(([^)]*)\))?$')
    if ($m.Success) {
        return @{ Min = [int]$m.Groups[1].Value; Max = -1; Sig = $m.Groups[2].Value.Trim() }
    }

    return $null
}

# Map module-dedicated files so instance/module methods only register under their namespace.
$moduleFiles = @{
    "AgentsStdLib.cs"   = @{ Ns = "agents";   Set = $agentsSet }
    "BufStdLib.cs"      = @{ Ns = "buf";      Set = $bufSet }
    "CapStdLib.cs"      = @{ Ns = "cap";      Set = $capSet }
    "GroundedStdLib.cs" = @{ Ns = "grounded"; Set = $groundedSet }
    "IoStore.cs"        = @{ Ns = "io";       Set = $ioStoreSet }
    "NnStdLib.cs"       = @{ Ns = "nn";       Set = $nnSet }
    "TraceStdLib.cs"    = @{ Ns = "trace";    Set = $traceSet }
    "ResultInstance.cs" = @{ Ns = "result";   Set = $resultSet }
    "OptionInstance.cs" = @{ Ns = "option";   Set = $optionSet }
}

# Flat built-in implementation files (safe to extract flat + math/str/io/pdf/doc aliases).
$flatFiles = Get-ChildItem -LiteralPath $builtInsDir -Filter "*.cs" | Where-Object {
    $_.Name -like "BuiltInFunctions*.cs" -or
    $_.Name -in @("MathAnneal.cs", "TypedPromptValidator.cs", "StreamStdLib.cs", "AiPipelineHelpers.cs")
}

$arityPattern = 'BuiltInArity\.Require\(\s*"(?<name>[A-Za-z_][A-Za-z0-9_]*)"\s*,\s*[A-Za-z_][A-Za-z0-9_]*\s*,\s*(?<min>\d+)\s*,\s*(?<max>BuiltInArity\.Unbounded|-?\d+)\s*(?:,\s*"(?<sig>[^"]*)"\s*)?\)'
$msgPattern = '"(?<name>[A-Za-z_][A-Za-z0-9_]*)\(\) expects (?<rest>[^"]+)"'

# 1. Process dedicated module files
foreach ($kvp in $moduleFiles.GetEnumerator()) {
    $filePath = Join-Path $builtInsDir $kvp.Key
    if (-not (Test-Path -LiteralPath $filePath)) { continue }
    $text = Get-Content -Raw -LiteralPath $filePath
    $ns = $kvp.Value.Ns
    $allowed = $kvp.Value.Set

    foreach ($m in [regex]::Matches($text, $arityPattern)) {
        $name = $m.Groups["name"].Value
        if (-not $allowed.Contains($name)) { continue }
        $maxText = $m.Groups["max"].Value
        $max = if ($maxText -eq "BuiltInArity.Unbounded") { -1 } else { [int]$maxText }
        Add-Entry "$ns.$name" ([int]$m.Groups["min"].Value) $max $m.Groups["sig"].Value 2
    }

    foreach ($m in [regex]::Matches($text, $msgPattern)) {
        $name = $m.Groups["name"].Value
        if (-not $allowed.Contains($name)) { continue }
        $parsed = Try-ParseExpects $m.Groups["rest"].Value
        if ($null -ne $parsed) {
            Add-Entry "$ns.$name" $parsed.Min $parsed.Max $parsed.Sig 1
        }
    }
}

# 2. Process flat BuiltInFunctions files (and mirror to math/str/io/pdf/doc/nn namespaces)
function Add-FlatAndAliases([string]$name, [int]$min, [int]$max, [string]$sig, [int]$priority) {
    # Skip array-receiver-only helpers ("append", "pop", "shift")
    if ($name -in @("append", "pop", "shift")) { return }

    if ($registrySet.Contains($name)) {
        Add-Entry $name $min $max $sig $priority
    }
    if ($mathSet.Contains($name)) { Add-Entry "math.$name" $min $max $sig $priority }
    if ($strSet.Contains($name))  { Add-Entry "str.$name"  $min $max $sig $priority }
    if ($ioSet.Contains($name))   { Add-Entry "io.$name"   $min $max $sig $priority }
    if ($nnSet.Contains($name))   { Add-Entry "nn.$name"   $min $max $sig $priority }
    if ($name -eq "extractPdfText")  { Add-Entry "pdf.extractText" $min $max $sig $priority }
    if ($name -eq "extractDocxText") { Add-Entry "doc.extractText" $min $max $sig $priority }
}

foreach ($file in $flatFiles) {
    $text = Get-Content -Raw -LiteralPath $file.FullName

    foreach ($m in [regex]::Matches($text, $arityPattern)) {
        $name = $m.Groups["name"].Value
        $maxText = $m.Groups["max"].Value
        $max = if ($maxText -eq "BuiltInArity.Unbounded") { -1 } else { [int]$maxText }
        Add-FlatAndAliases $name ([int]$m.Groups["min"].Value) $max $m.Groups["sig"].Value 2
    }

    foreach ($m in [regex]::Matches($text, $msgPattern)) {
        $name = $m.Groups["name"].Value
        $parsed = Try-ParseExpects $m.Groups["rest"].Value
        if ($null -ne $parsed) {
            Add-FlatAndAliases $name $parsed.Min $parsed.Max $parsed.Sig 1
        }
    }
}

function Escape-CsString([string]$s) {
    return $s.Replace('\', '\\').Replace('"', '\"')
}

$sortedKeys = @($entries.Keys) | Sort-Object -CaseSensitive

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("// Copyright (c) 2026 Andrea Maldini")
[void]$sb.AppendLine("// SPDX-License-Identifier: MIT OR Apache-2.0")
[void]$sb.AppendLine("// <auto-generated>")
[void]$sb.AppendLine("// Generated by scripts/generate-builtin-arity-catalog.ps1 - do not hand-edit.")
[void]$sb.AppendLine("// </auto-generated>")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("namespace MaldaLang.BuiltIns;")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("using System;")
[void]$sb.AppendLine("using System.Collections.Generic;")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("public readonly record struct BuiltInAritySpec(int Min, int Max, string Signature);")
[void]$sb.AppendLine("")
[void]$sb.AppendLine("/// <summary>")
[void]$sb.AppendLine("/// Static built-in arity table derived from <see cref=`"BuiltInArity.Require`"/> and")
[void]$sb.AppendLine("/// engine arity guards. Used by Milestone S3 (<c>malda-arity</c>).")
[void]$sb.AppendLine("/// </summary>")
[void]$sb.AppendLine("public static class BuiltInArityCatalog")
[void]$sb.AppendLine("{")
[void]$sb.AppendLine("    public static IReadOnlyDictionary<string, BuiltInAritySpec> ByCallName { get; } =")
[void]$sb.AppendLine("        new Dictionary<string, BuiltInAritySpec>(StringComparer.Ordinal)")
[void]$sb.AppendLine("        {")

foreach ($key in $sortedKeys) {
    $e = $entries[$key]
    $maxExpr = if ($e.Max -eq -1) { "BuiltInArity.Unbounded" } else { "$($e.Max)" }
    $sigEsc = Escape-CsString $e.Sig
    [void]$sb.AppendLine("            [`"$(Escape-CsString $key)`"] = new($($e.Min), $maxExpr, `"$sigEsc`"),")
}

[void]$sb.AppendLine("        };")
[void]$sb.AppendLine("}")

[System.IO.File]::WriteAllText($outputPath, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Wrote $($sortedKeys.Count) built-in arity specs to MaldaLang/BuiltIns/BuiltInArityCatalog.g.cs"
