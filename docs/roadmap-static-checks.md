# Roadmap: Static Call & Namespace Checks (`malda check` / `malda-lsp`)

**Status:** Landed (Milestones S1–S5 complete)  
**Target surface:** `MaldaLang/IDE/` (shared by `malda check`, `malda-lsp`, Desktop IDE, and Web IDE)  
**Shipped files:**
- `MaldaLang/BuiltIns/StdLibNamespaces.cs` (`MathConstantNames`, `TryGetModuleMembers`)
- `MaldaLang/BuiltIns/UiFrameworkInstance.cs` (`MethodNames`)
- `MaldaLang/BuiltIns/BuiltInArityCatalog.g.cs` + `scripts/generate-builtin-arity-catalog.ps1` (407 specs, also chained from `scripts/sync-llm-builtins-tsv.ps1`)
- `MaldaLang/IDE/SuggestionMatcher.cs` (Levenshtein + unambiguous quick-fix matcher)
- `MaldaLang/IDE/StaticCallChecksDiagnostics.cs` (`malda-stdlib`, `malda-arity`, `malda-undef`), wired in `MaldaLang/IDE/StrictTypesAnalysis.cs`
- `MaldaLang.LanguageServer/MaldaCodeActionHandler.cs` (LSP QuickFix code actions for `malda-stdlib` and `malda-undef`)
- `MaldaLang.Tests/StaticCallChecksTests.cs` (unit tests, `BuiltInArityCatalog` sync guard, full `Examples/` corpus sweep; wired in `.github/workflows/ci.yml`)
**Motivation:** Catch common agent and developer mistakes *before* execution — invalid stdlib namespace members (e.g. `io.dirExists` instead of `io.hasDirectory`), wrong argument counts across `include`d / `import`ed files, and calls to undefined free functions — with actionable *"did you mean..."* suggestions and LSP quick-fixes, while keeping zero false positives on dynamic MALDA patterns.

---

## 1. Current Baseline in the Codebase

`LanguageService.GetDiagnostics(...)` (`MaldaLang/IDE/LanguageService.cs`) already runs parse + multi-file `include` resolution (the parser inlines `include`d statements and stamps `Statement.SourceFileName`) followed by focused diagnostic passes:

| Existing pass | File | What it checks today |
|---|---|---|
| `StdLibNamespaceDiagnostics` | `MaldaLang/IDE/StdLibNamespaceDiagnostics.cs` | Deprecated flat aliases (`print` → `io.print`), deprecated `Math.*` alias, and `malda-shadow` info diagnostics when a user function shadows a flat built-in. Does **not** flag unknown members on `io.*`, `str.*`, `math.*`, `ui.*`, `nn.*`, `buf.*`, etc. |
| `GotchaDiagnostics` | `MaldaLang/IDE/GotchaDiagnostics.cs` | Specific curated footguns (e.g. `arr.append(...)` → `items.append(...)`). |
| `StrictTypesAnalysis` | `MaldaLang/IDE/StrictTypesAnalysis.cs` | Type hints, `TypeCompatibilityDiagnostics`, schema declarations, sum-type match exhaustiveness, `@pure` effects, bounds, `const` immutability. |
| `SymbolBindingIndex` | `MaldaLang/IDE/SymbolBindingIndex.cs` | Lexical scope binding table (used for rename / references / navigation), including hoisting top-level declarations and type members. |
| `ModuleSymbolResolver` | `MaldaLang/IDE/ModuleSymbolResolver.cs` | Loads exported `Functions`, `Classes`, `Variables`, `Schemas`, and `Types` from `import` and `using` targets. |
| `BuiltInRegistry` / `BuiltInArity` | `MaldaLang/BuiltIns/BuiltInRegistry.cs`, `BuiltInArity.cs` | Canonical built-in name registry + runtime `BuiltInArity.Require(name, args, min, max, sig)` checks (scraped by `scripts/sync-llm-builtins-tsv.ps1`). |

### Key runtime facts verified in the interpreter

1. **User functions and prompts enforce exact arity at runtime**:
   - `MaldaLang/Interpreter/Interpreter.Calls.cs:109`: `if (arguments.Count != function.Declaration.Parameters.Count) throw new RuntimeException(...)`
   - `MaldaLang/Interpreter/PromptValue.Execution.cs:18`: `if (arguments.Count != Declaration.Parameters.Count) throw new RuntimeException(...)`
   - There are no default-parameter expressions on `FunctionDeclaration` (`Parameters` is `List<string>`), so any arity mismatch on a statically resolved user function or prompt is guaranteed to fail at runtime.
2. **`include`d files are already merged into the AST**:
   - `Parser.Parse()` expands `include "..."` inline and tags each AST node with its origin `SourceFileName`.
   - `DiagnosticSourceFiles.Stamp(diagnostics, start, statement)` attributes diagnostics back to the exact included file, line, and column in both `malda check --json` and `malda-lsp`.
3. **Closed vs. open namespaces**:
   - **Closed built-in namespaces** (exact member sets known at compile/check time):
     - `StdLibNamespaces`: `math`, `Math` (deprecated alias), `str`, `io` (`IoMethodNames` ∪ `IoStoreMethodNames`), `pdf`, `doc`, `result`, `option`, `grounded`, `cap`, `agents`, `trace`, `nn`, `buf`.
     - `UiFrameworkInstance`: `ui` (`Methods` set in `MaldaLang/BuiltIns/UiFrameworkInstance.cs`).
     - JS-only namespaces (`game`, `three`): finite catalogs already tracked by `JsTranspiler` / `BackendCapabilityMatrix` (can be validated optionally or in S1b).
   - **Open / dynamic namespaces** (must **not** be rejected for unknown members):
     - `dom.*` (arbitrary browser DOM APIs), any identifier bound by `import js`, any local variable/parameter/field shadowing a namespace name (e.g. `function f(str) { return str.custom(); }`).

---

## 2. Diagnostic Codes & Severity Policy

| Code | Rule | Default severity (Phase 1) | `--strict-types` / Phase 2 |
|---|---|---|---|
| `malda-stdlib` | Unknown member on a known built-in namespace (`io.dirExists(...)`) | **Error** (in `StrictTypesOptions.Default`) / **Warning** (in `Lenient`) | **Error** |
| `malda-arity` | Wrong argument count to a statically resolved user function, prompt, or built-in | **Error** (user functions & prompts) / **Warning** → **Error** (built-ins after corpus sweep) | **Error** |
| `malda-undef` | Direct call `foo(...)` to an unbound identifier with no declaration, local binding, import, or built-in | **Warning** (Phase 1 rollout) | **Error** (opt-in or after full `Examples/` verification) |

All three passes honor:
- `DiagnosticSourceFiles.Stamp(...)` so diagnostics inside `include`d files report the included file path.
- `@shader()` skip rule (GLSL bodies use GPU intrinsics like `vec3`, `mix`, `smoothstep`, `texture`).
- `import js` skip rule (identifiers introduced by `import js` are external JS globals/namespaces).
- Local lexical shadowing (a parameter or `var` named `io`, `str`, `math`, `ui`, or matching a top-level function name shadows the global/namespace inside its scope).

---

## 3. Milestones & Implementation Plan

### Milestone S1 — Built-In Namespace Member Validation (`malda-stdlib`)

**Goal:** Flag `ns.unknownMethod(...)` on all closed stdlib & UI namespaces with a Levenshtein *"Did you mean ...?"* suggestion.

**Changes:**
1. **Expose canonical member sets cleanly (single source of truth):**
   - `MaldaLang/BuiltIns/StdLibNamespaces.cs`: add `public static bool TryGetModuleMethods(string moduleName, out IReadOnlyCollection<string> methods)` returning the exact union for each namespace (`io` returns `IoMethodNames` ∪ `IoStoreMethodNames`; `Math` maps to `MathMethodNames`).
   - `MaldaLang/BuiltIns/UiFrameworkInstance.cs`: expose `public static IReadOnlySet<string> MethodNames => Methods;` (keeping `Methods` private/readonly) and register `"ui"` in the namespace validator.
2. **Add shared Levenshtein helper:**
   - `MaldaLang/IDE/SuggestionMatcher.cs` (small, allocation-light `FindClosest(string target, IEnumerable<string> candidates, int maxDistance = 2)` with case-insensitive exact match priority, prefix boost, and edit-distance tie-breaking).
3. **Extend `StdLibNamespaceDiagnostics` (or add `NamespaceMemberDiagnostics.cs` invoked from `LanguageService.GetDiagnostics`):**
   - Track lexical bindings (parameters, `var`, `const`, `for`, `for..in`, `catch`, lambda params, `import js`, `import`/`using` aliases) using a lightweight `Stack<HashSet<string>>` scope tracker while walking statements.
   - On `FunctionCallExpression` with `Callee = MemberAccessExpression(IdentifierExpression ns, member)` (and non-call `MemberAccessExpression` on closed namespaces where properties do not exist):
     - Skip if `ns.Name` is in any active local scope, in `_jsImportNames`, or in imported module aliases.
     - Skip inside `@shader()` functions.
     - If `ns.Name` is a closed built-in namespace and `member` is not in its member set:
       - Compute best candidate via `SuggestionMatcher.FindClosest(...)`.
       - Emit `malda-stdlib`: e.g. `Unknown member 'dirExists' on namespace 'io'. Did you mean 'io.hasDirectory'?`
       - Attach `AutoFixInfo` replacing `member` with the single unambiguous suggestion (distance ≤ 2 and unique winner).
4. **Tests:**
   - New `MaldaLang.Tests/StaticCallChecksTests.cs` covering:
     - Typos across `io`, `str`, `math`, `agents`, `nn`, `buf`, `ui`, `cap`, `trace`, `result`, `option`.
     - Shadowing safety: `function f(io) { return io.anything(); }` produces **0** diagnostics.
     - `import js { Math }` safety: `Math.clz32(x)` produces **0** diagnostics.
     - `@shader()` safety: GLSL calls produce **0** diagnostics.
     - Corpus check: run `LanguageService.GetDiagnostics` across all `Examples/**/*.malda` to confirm 0 false positives.

**Estimated effort:** Small (~0.5–1 day). Highest immediate value-to-risk ratio.

---

### Milestone S2 — Cross-`include` & Cross-`import` User Function / Prompt Arity (`malda-arity`)

**Goal:** Catch wrong argument counts on calls to user-defined `function`, `prompt`, and class `constructor` declarations across single files, `include` graphs, and `import`/`using` modules.

**Changes:**
1. **Add `MaldaLang/IDE/CallArityDiagnostics.cs`:**
   - **Pass 1 (Declaration index):**
     - Walk top-level `statements` (which already contain all `include`d files) and collect:
       - `FunctionDeclaration` → `(Name, Parameters.Count, SourceFileName, Line)`. If the same top-level name is declared more than once, record a `HashSet<int>` of arities (or mark ambiguous) to avoid false positives on conditional redefinitions.
       - `PromptDeclaration` → `(Name, Parameters.Count, SourceFileName, Line)`.
       - `ClassDeclaration` → find `constructor` method (`Parameters.Count`) if explicitly declared.
       - Sum-type constructors via existing `SumTypeIndex` (avoid duplicating variant arity logic if already checked by `TypeCompatibilityDiagnostics`; verify overlap first).
     - If `sourceFileName != null`, merge exported functions/classes from `ModuleSymbolResolver.LoadImportedSymbols(statements, sourceFileName)` (respecting `import ... as alias` for `alias.fn(...)` calls and `import { a, b } from ...` selective imports!).
   - **Pass 2 (Scoped call-site walk):**
     - Maintain a lexical scope stack mapping local identifier names to either:
       - `LocalFunction(int arity)` (for nested `function` declarations), or
       - `DynamicValue` (for `var`, `const`, parameters, lambdas, catch vars, loop vars — shadows any outer function of the same name so calling a callback variable never triggers a false arity error).
     - On `FunctionCallExpression`:
       - Case A: `IdentifierExpression id` → resolve innermost lexical binding; if it resolves to a known user `FunctionDeclaration` or `PromptDeclaration` with exact arity `expected` and `call.Arguments.Count != expected`:
         - Emit `malda-arity`: `Function 'loadWorkspace' expects 2 arguments, got 1 (declared at modules/02-workspace.malda:18).`
       - Case B: `MemberAccessExpression(IdentifierExpression alias, member)` where `alias` is an `import ... as alias` module alias → check exported function arity on that module.
       - Skip `@shader()` bodies and `import js` names.
     - On `NewExpression`:
       - If target is a user `ClassDeclaration` with an explicit `constructor` method and `newExpr.Arguments.Count != ctorArity`:
         - Emit `malda-arity` for the constructor mismatch.
2. **Wire into `StrictTypesAnalysis.Analyze(...)` (or `LanguageService.GetDiagnostics`):**
   - Respect `StrictTypesOptions` (`Error` in `Default`, `Warning` in `Lenient` so `malda compile --lenient-types` stays permissive).
3. **Tests:**
   - Cross-`include` arity mismatch (caller in `main.malda`, callee in `helpers.malda` — verify `SourceFile`, line, column, and declaration hint).
   - Cross-`import` (`import "./mod.malda" as m; m.add(1);` and selective `import { add } from "./mod.malda";`).
   - Prompt arity mismatch (`prompt summarize(text, maxWords) { ... }`, called with 1 arg).
   - Local variable shadowing a function name (must produce 0 diagnostics).
   - Nested function shadowing an outer function with different arity (must check against the inner function).
   - Recursive calls and mutually recursive functions (hoisted before Pass 2).

**Estimated effort:** Medium (~1–1.5 days).

---

### Milestone S3 — Static Built-In Arity Validation (`malda-arity`)

**Goal:** Extend `malda-arity` from user functions to built-in functions (both flat like `toJSON(...)` and namespaced like `str.replace(...)`, `io.pathJoin(...)`, `agents.team(...)`, `nn.dense(...)`).

**Changes:**
1. **Single-source arity metadata (avoid hand-maintained duplicate tables):**
   - Extend `scripts/sync-llm-builtins-tsv.ps1` (which *already* parses every `BuiltInArity.Require(name, args, min, max, sig)` call across `MaldaLang/BuiltIns/*.cs`) to also emit a small generated C# file `MaldaLang/BuiltIns/BuiltInArityCatalog.g.cs` containing `IReadOnlyDictionary<string, (int Min, int Max, string Signature)>` keyed by both flat name (`"toJSON"`) and qualified name (`"io.pathJoin"`, `"agents.team"`, `"nn.dense"`, `"buf.slice"`).
   - For legacy built-ins that still check `args.Count` manually instead of `BuiltInArity.Require`, migrate them incrementally to `BuiltInArity.Require` (matching `AGENTS.md` § New built-in checklist) — any built-in absent from the catalog is conservatively skipped (zero false positives).
2. **Add a CI guard test (`BuiltInArityCatalogGuardTests`):**
   - Fails if `BuiltInArityCatalog.g.cs` drifts from `BuiltInArity.Require(...)` call sites (same pattern as `BuiltInSurfaceGuardTests` and `scripts/generate-core-builtin-inventory.ps1`).
3. **Hook into `CallArityDiagnostics`:**
   - On `ns.method(args...)` (when `ns` is an unshadowed closed namespace) or flat `builtin(args...)` (when `ShadowsBuiltIn == false`):
     - Look up `(min, max, sig)` in `BuiltInArityCatalog`.
     - If `args.Count < min || (max != BuiltInArity.Unbounded && args.Count > max)`:
       - Reuse `BuiltInArity.DescribeArguments(min, max, sig)` so the static error message is **word-for-word identical** to the runtime error!

**Estimated effort:** Medium (~1–1.5 days, depending on how many legacy built-ins are migrated to `BuiltInArity.Require`).

---

### Milestone S4 — Undefined Free-Function Call Detection (`malda-undef`)

**Goal:** Catch misspelled or nonexistent free-function calls (`computTotal(x)` instead of `computeTotal(x)`) without breaking MALDA's dynamic features.

**Changes:**
1. **Add `MaldaLang/IDE/UndefinedCallDiagnostics.cs`:**
   - Reuse the hoisted symbol table + lexical scope stack from S2.
   - Known valid bare callees include:
     - Any in-scope `FunctionDeclaration`, `PromptDeclaration`, `ClassDeclaration`, or sum-type variant constructor (`SumTypeIndex`).
     - Any in-scope `var`, `const`, parameter, loop variable, catch variable, or lambda parameter (dynamic callable!).
     - Any flat built-in in `BuiltInRegistry.IsInterpreterBuiltIn(name)` or host global (`print`, `sleep`, `redirect`, `RedirectTo`, `componentFragment`, etc. — build the complete list from `BuiltInFunctions.RegisterBuiltIns` + `BuiltInRegistry`).
     - Any symbol imported via `import` / `using` / `import js` (note: for wildcard `import` or unresolved package imports whose path cannot be read, bail out conservatively to avoid false positives!).
     - Inside a `ClassDeclaration` method body: any method or field declared on the class or its superclass chain (and bail out if the superclass is external/unknown).
     - Inside an `actor` declaration body: any handler/state/method on the actor.
     - Inside `@shader()` functions: skip completely.
   - When `foo(...)` matches none of the above:
     - Search in-scope functions + `BuiltInRegistry` + `StdLibNamespaces` for closest match via `SuggestionMatcher.FindClosest(...)`.
     - If `foo` matches a stdlib member without its namespace (e.g. `hasDirectory` or `pathJoin`), suggest the namespaced form (`Did you mean 'io.hasDirectory'?`).
     - Emit `malda-undef` as `DiagnosticSeverity.Warning` initially.
2. **Corpus audit before promoting severity:**
   - Run a filtered guard test (`ExamplesStaticChecksGuardTests`) over every `.malda` file in `Examples/` to verify 0 false positives (and fix any genuine bugs discovered in examples!).
   - Keep `malda-undef` at `Warning` by default during Phase 1, with an optional `--strict-undef` / promotion in a follow-up release once real-world feedback confirms zero noise.

**Estimated effort:** Medium (~1–2 days, primarily spent auditing edge cases like actors, class inheritance, and unresolved external package imports).

---

### Milestone S5 — LSP Quick-Fixes, `malda check --fix`, & Docs

**Goal:** Make static check diagnostics immediately actionable in VS Code (`malda-lsp`), Desktop IDE, and CLI agent loops (`malda check --json`).

**Changes:**
1. **Auto-fix plumbing:**
   - Populate `Diagnostic.AutoFix` (`AutoFixInfo`) for unambiguous `malda-stdlib` and `malda-undef` typo matches (edit distance ≤ 2, unique best candidate).
   - Verify `MaldaLang.LanguageServer` CodeAction handler surfaces these fixes cleanly in VS Code / Cursor.
   - Ensure `malda check --json` emits the `code` (`malda-stdlib`, `malda-arity`, `malda-undef`), `file` (for included files), `line`, `column`, `length`, and `suggestedFix`.
2. **Documentation & tests:**
   - Document the new diagnostic codes in `docs/llm/` (so coding agents know how `malda check --json` catches typos and arity errors) and in the CLI/check section of `ReferenceManual/`.
   - Add `StaticCallChecksTests` to the CI smoke filter in `.github/workflows/ci.yml`.

**Estimated effort:** Small (~0.5 day).

---

## 4. Risk Matrix & Guardrails

| Risk | Mitigation |
|---|---|
| **False positives on dynamic callbacks** (`var fn = handlers[k]; fn(x);`) | Any `var`, `const`, parameter, or field binding marks the identifier as `DynamicValue` in the lexical scope, suppressing `malda-arity` and `malda-undef`. |
| **Shadowed stdlib namespace names** (`function f(str) { return str.foo(); }`) | Lexical scope tracker suppresses `malda-stdlib` whenever the namespace identifier is bound in an enclosing local scope, parameter list, `import js`, or module alias. |
| **Unresolved `import` / external package** | If `ModuleSymbolResolver` cannot resolve an `import`/`using` target on disk, mark the file as having open imports and suppress `malda-undef` (while still running `malda-stdlib` and local `malda-arity`). |
| **`@shader()` GLSL & `import js` interop** | Skip `@shader()` bodies entirely (already established in `StdLibNamespaceDiagnostics.cs`) and skip identifiers listed in `JsImportStatement.Names`. |
| **Breaking existing `Examples/` or user builds** | Run `ExamplesStaticChecksGuardTests` across all `Examples/**/*.malda` in CI; roll out `malda-undef` as `Warning` first; honor `StrictTypesOptions.Lenient` (`--lenient-types`). |
| **Drift between runtime arity and static arity** | Generate `BuiltInArityCatalog.g.cs` from `BuiltInArity.Require(...)` call sites and enforce parity via `BuiltInArityCatalogGuardTests`. |

---

## 5. Recommended Execution Order

1. **PR 1 (S1):** `malda-stdlib` namespace member validation + `SuggestionMatcher` + `StaticCallChecksTests` + `Examples/` sweep.
2. **PR 2 (S2):** `malda-arity` for user functions, prompts, and class constructors across `include` and `import`/`using`.
3. **PR 3 (S3):** `BuiltInArityCatalog.g.cs` generator + `malda-arity` for built-ins + `BuiltInArityCatalogGuardTests`.
4. **PR 4 (S4 + S5):** `malda-undef` (Warning-first) + LSP quick-fixes + `docs/llm/` + CI smoke filter update.
