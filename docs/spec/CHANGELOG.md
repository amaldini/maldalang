# Malda language specification — CHANGELOG and versioning policy

**Document:** `docs/spec/CHANGELOG.md`  
**Applies to:** [malda-language-1.0.md](malda-language-1.0.md) and successor spec files under `docs/spec/`  
**Toolchain:** `malda` CLI, interpreter, and transpiler follow the active spec; their **package version** (e.g. assembly `1.x`) is independent but should cite the spec version in release notes.

---

## Versioning model

Malda uses **semantic versioning** for the **language specification** (`MAJOR.MINOR.PATCH`):

| Bump | When | Examples |
|------|------|----------|
| **MAJOR** | Breaking change to Tier 0 semantics, syntax removal, or incompatible builtin contract | Remove `fn` alias; change `dict` missing-key from `null` to error; drop flat `abs()` global |
| **MINOR** | Additive, backward-compatible contract | New keyword/syntax; new Tier 1 builtin; new `typeOf` tag while old tag still accepted during deprecation |
| **PATCH** | Clarification only; no observable behavior change in conformance tests | Spec prose fix; document de-facto parser rule; typo in grammar chapter |

**Spec status labels**

| Label | Meaning |
|-------|---------|
| **Draft X.Y** | Normative intent documented; Tier 0 conformance may still be incomplete |
| **Final X.Y** | Tier 0 conformance suite is the acceptance gate for that spec line |

Current line: **Final 1.0** ([malda-language-1.0.md](malda-language-1.0.md), declared 2026-08-12; Draft since 2026-06-04).

---

## What counts as breaking vs additive

### Tier 0 (language kernel)

| Change type | Tier |
|-------------|------|
| New keyword or statement form that existing programs can ignore | **MINOR** (if purely additive) |
| Stricter parse (previously accepted program becomes syntax error) | **MAJOR** |
| Stricter runtime (previously defined program changes result or errors) | **MAJOR** |
| `match` / `async` / actor semantics change | **MAJOR** |
| `null`, truthiness, or dictionary `d["missing"]` behavior change | **MAJOR** |

### Tier 1 (stdlib shipped with core distribution)

| Change type | Tier |
|-------------|------|
| New namespaced builtin (`math.foo`) | **MINOR** |
| New flat global mirroring namespaced API | **MINOR** during migration; removing flat global later is **MAJOR** after deprecation window |
| Moving builtin from core registry to optional pack | **MAJOR** for scripts that relied on zero-config global (pack migration uses deprecation policy below) |

### Tier 2 (optional packs)

Optional packs and platform hosts are versioned **separately** from Tier 0. Pack API breaks do not bump the Tier 0 spec MAJOR unless the core `loadNativeModule` contract changes.

### Documentation-only

| Change type | Tier |
|-------------|------|
| [37-grammar.html](../../ReferenceManual/37-grammar.html) aligned with parser | **PATCH** (spec 1.0 unchanged) |
| Reference Manual narrative | Not spec versioned; track in manual changelog if needed |

---

## One-release deprecation policy

**Default rule** for language surface, flat stdlib globals, and `typeOf` tag renames:

1. **Release N (deprecation release)**  
   - Old and new forms both work where possible.  
   - **IDE** emits `malda-style` or dedicated diagnostic (once per site).  
   - **Runtime** may log a single warning per process for hot paths.  
   - Spec and Reference Manual state the replacement and target removal version.

2. **Release N+1 (removal release)**  
   - Old form removed or hard-errors.  
   - Conformance tests updated; CHANGELOG records **MAJOR** if observable behavior removed.

**Exceptions** (require explicit CHANGELOG entry and roadmap approval):

- Security or correctness bugs (fix in **PATCH** or **MINOR**; if fix breaks programs, treat as **MAJOR**).  
- Optional-pack-only symbols (no core deprecation; use SDK `include` instead).

**Current deprecations (N = 2026-06 core distribution)**

| Surface | Replacement | Removal target |
|---------|-------------|----------------|
| Flat math builtins (`abs`, `sqrt`, …) | `math.*` | Next **MAJOR** core spec after flat-alias period |
| `Math.*` module alias | `math.*` | Same as flat math |
| Flat string builtins (`split`, `join`, …) | `str.*` | Same |
| Flat I/O builtins (`readFile`, `print`, …) | `io.*` | Same |
| `fn` / `def` function keywords | `function` | **Removed** (Unreleased MAJOR) |

---

## How to propose a spec change

1. Update [malda-language-1.0.md](malda-language-1.0.md) (or fork `malda-language-1.1.md` for large drafts).  
2. Add a **Conformance** row and test in `MaldaLang.Tests/Conformance/Tier0/` when behavior is normative.  
3. Add an entry under `[Unreleased]` below with **MAJOR** / **MINOR** / **PATCH** label.  
4. If syntax changes: update [37-grammar.html](../../ReferenceManual/37-grammar.html) and `ReferenceManualGrammarCoverageTests`.  
5. Phase 2.4: `scripts/verify-spec-parser-drift.ps1` and `bitbucket-pipelines.yml` fail PRs that touch `Parser.cs` or `Lexer.cs` without spec/grammar/CHANGELOG update.

**Implementation precedence for Final 1.0:** interpreter + Tier 0 tests → spec prose → Reference Manual.

---

## Release history (spec line)

### [Unreleased]

#### Fixed (PATCH — one error text on every backend)

- An array read outside `0 .. length-1`, division or remainder by `0` / `0.0`, and `/=` by zero throw `Array index out of bounds.` or `Division by zero.` on the interpreter, C# and JavaScript. A write past the end pads with `null` (a negative index still throws, and `a[i] += 1` throws when the read does). Indexing a string throws; an index that is not a whole number throws `Array index must be an integer.`
- `int("abc")` stays `0` on every backend (spec §7.4). `int(true)` and `int(null)` throw `Cannot convert to int`. `int(1e20)` is `-2147483648` on every backend, the unchecked 32-bit cast, where JavaScript used to wrap the low 32 bits.

#### Changed (examples — single-source SDF kernels, G23c)

- `Examples/Games/three_sdf_interpreter.malda` and `Examples/Games/three_sdf_invaders.malda` no longer keep hand-written host copies of their distance functions. The interpreter example picks the surface under the mouse through `glsl.host("sceneDistance", material)`, the same bytecode walk the pixels run, in place of `cpuSceneDistance`. The invaders example tests and carves its shields with the shader's own `sdShield` and a new `cutDistance` kernel (the cut formula `evalOp` used inline) in place of `cpuShield`, and calls `shapeRadius` in place of `boundRadius`. Both declare their opcodes, shape kinds and limits once as top-level MALDA consts instead of repeating them in a `consts:` list. Old and new host code were compared in Node before the old code was deleted (worst difference 9e-16). Examples only; no language or runtime change.

#### Added (JavaScript backend — consts, uniforms and data textures for host-called `@shader()` functions, G23b)

- **Consts:** an `@shader()` function may name a top-level MALDA `const` with an `int`, `float` or `bool` literal (`const K_SPHERE = 0;`). `glsl.compile` and `glsl.source` write `const int K_SPHERE = 0;` into the GLSL for each one their functions use, before the uniforms, and a host-called kernel reads the same value, so one declaration serves host and shader. The `consts` strings of `glsl.compile` keep working; a name in both places keeps the string in the GLSL and must have the same value where a host-called kernel reads it. **`glsl.host("name", material)`** returns a host function for that kernel bound to a `three.createShaderMaterial` material: the kernel and the kernels it calls may read the uniforms declared in the `uniforms` strings of `glsl.compile` in the file and `texelFetch` a `sampler2D` uniform holding a `three.createDataTexture` (RGBA, lod 0). Values are read from the material at each call (`three.setUniform` and `three.updateDataTexture` are seen without rebinding); two materials give two independent functions. **`out` between kernels:** a host-reached kernel may call a kernel with `out` parameters (the argument must be a variable); `out` on the function the host calls is still a compile error. Calling a uniform-reading kernel by plain name, a uniform declared with two types, a varying, a `gl_*` name, `discard`, derivatives, filtered `texture()` and `mat*` types are compile errors that name the function and the construct. A program without `glsl.host` and without a kernel that reads a MALDA const compiles to the same JavaScript and GLSL as before. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html#shader-host-calls) §28.10.1. JavaScript backend only; no Tier 0 change.

#### Added (JavaScript backend — host-callable `@shader()` functions, G23a)

- Host MALDA may call an `@shader()` function by name: `var d = sdBox([qx, qy, qz], s);`. The JavaScript backend then also emits that function, and the kernels it calls, as JavaScript, so a distance function has one source for the GPU and the host. A `vec2` / `vec3` / `vec4` / `ivec*` is a list of 2 / 3 / 4 numbers; a returned vector is a new list and arguments are never written into. A host-called kernel is typed from its hints with GLSL ES rules (no implicit `int` → `float`, `int / int` truncates); a mismatch is a `GLSL type pass` compile error. It may use only its parameters and locals: uniforms, consts, varyings, `gl_*` names, `discard`, `dFdx` / `dFdy` / `fwidth`, `texture()` / `texelFetch()`, `out` parameters and `mat*` types are compile errors that name the function and the construct, and the function stays valid for shader-only use. No new syntax or built-in names: the helpers are `mlRuntime.glsl`, a new optional `glsl` area of `malda-js-runtime.js` kept only when used. A program that never calls a kernel from the host compiles to the same JavaScript as before. `Examples/Games/three_sdf_interpreter.malda` and `three_sdf_invaders.malda` now call the shader's own `sdShape` / `shapeRadius` / `sdRoundBox` in place of hand-written host copies. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html#shader-host-calls) §28.10.1. JavaScript backend only; the interpreter and C# still do not run kernels; no Tier 0 change.

#### Added (MINOR — `io.store*` persistent store; browser files)

- `io.storeGet(key, fallback?)`, `io.storeSet(key, value)`, `io.storeRemove(key)` and `io.storeKeys()` on all three backends: a key-value store that keeps null, bools, numbers, strings, arrays, dicts, object literals, variants and buffers (read back as the same type, as a copy) across runs and reloads. The interpreter and C# write one JSON file per key under `./.malda/store/` (`MALDA_STORE_DIR` overrides); JavaScript uses IndexedDB (localStorage fallback), loaded before `main()` so reads stay synchronous. A function, actor reference, class instance or self-containing value is an error; a `@worker()` actor cannot use the store (`WorkerActorRules`). JavaScript only: `io.openFile(options?)` (picker; text or `buf.bytes`; File System Access handle when available), `io.saveFile(fileOrName, data, options?)` (write back to an opened file, save dialog, or download), `io.downloadFile(name, data, type?)` and `io.onFileDrop(target, callback, options?)`; the interpreter and C# stop at these with a message pointing to `io.readFile` / `io.writeFile`. These members have no flat aliases. Example `Examples/Web/js/notes_editor.malda`. Narrative: [`12-input-output.html`](../../ReferenceManual/12-input-output.html#store-and-files) §12.11.

#### Added (JavaScript backend — `three.*` buffers, picking, controls, render targets)

- **Geometry from buffers:** `three.createBufferGeometry(attributes, options?)` from `buf.*` buffers or arrays (`position`, `normal`, `color`, `uv`, custom names, `index`); a `buf.float32` buffer stays the attribute's storage so `three.updateGeometry(geometry, name)` updates the mesh in place (`updateGeometry(g, name, values)` copies or resizes; `getAttribute` returns the storage). `three.setDrawRange`, `three.createLines` (segments or `"strip"`) and `three.createPoints`. **Picking:** `three.pick(camera, target, x, y, options?)` from renderer pixels and `three.raycast(target, origin, direction, options?)` return `{ object, distance, point, normal, faceIndex, vertices, index, instanceId, uv }`; `three.pickId(renderer, camera, scene, x, y)` reads an ID buffer (per instance) in one 1x1 draw. **Controls:** `three.createOrbitControls(camera, options?)` (drag orbit, right / shift drag pan, wheel and pinch zoom) with `orbitControls` / `panControls` / `zoomControls` / `setControlsTarget` / `setControlsEnabled` / `controlsMoved` / `getControlsCamera` / `disposeControls`, `three.fitToBounds`, and `three.setProjection(controls, "orthographic" | "perspective")`. **Render targets:** `three.createRenderTarget`, `renderToTarget`, `getTargetTexture`, `setTargetSize`, `readPixels` (RGBA `buf.bytes`, rows from the top) and `screenshot` (data URL). **Runtime shaders:** `glsl.source("fn", ...)` and `glsl.functions()` give `@shader()` functions as GLSL strings to compose at runtime. New example `Examples/Games/three_terrain.malda`. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html#three-graphics) §28.10.2. JavaScript backend only; no Tier 0 change.

#### Added (MINOR — `@worker()` actors)

- `@worker() actor Name { … }` runs an actor off the main thread: a Web Worker on JavaScript (`worker_threads` under Node), a thread on the interpreter and C# as every host actor. Spawn arguments, message arguments and replies cross by copy with structured-clone rules on all three backends (scalars as they are; arrays, dicts, object literals and variants deep-copied with sharing kept inside one message; buffers copied). New `buf.transfer(b)` marks a buffer to be moved instead: the receiver gets its storage and the sender's buffer is left with length 0. A function, an actor reference or a class instance / host object is an error at the `send` / `spawn` / `reply` (`A function cannot cross the boundary of worker actor 'W': …`). A worker actor that uses a top-level `var` (directly or through a function or class) or an `import js` binding is rejected before the program runs; consts, functions, classes and types are copied into the worker. A failing message prints `Worker actor 'W' error: …` on stderr and the worker goes on. `@worker()` is the only actor decorator. Narrative: [`18-actors.html`](../../ReferenceManual/18-actors.html#worker-actors).

#### Fixed (PATCH — actors on the interpreter)

- An actor spawned inside another actor could not call top-level functions (`Undefined variable 'helper'`): it looked them up in the spawning actor's interpreter instead of the program's globals.
- A `send … then … timeout ms catch (e) { … }` timeout handler ran on a pool thread on the sender's interpreter while the sender was still in a handler, which could lose that handler's locals; it now runs in the sender's own loop after the current message, as on C# and JavaScript.

#### Added (MINOR — `buf.*` fixed-size numeric buffers and binary data)

- New `buf` namespace on all three backends: `buf.float64(n)` / `float32(n)` / `int32(n)` / `bytes(n)` (zero-filled, fixed length), `buf.from(values, kind?)`, `toArray`, `kind`, `slice`, `fill`, little-endian `buf.readAt(bytes, offset, type)` / `buf.writeAt(bytes, offset, type, value)` (`int8` … `float64`), and `fromUtf8` / `toUtf8` / `fromBase64` / `toBase64`. A buffer indexes like an array (`b[i]`, `b[i] = v`, `+=`, `++`, `.length`, `for in`, printing, `toJSON`), but an index out of range is an error on write too, a written value must be a number, the element type converts it (float32 rounds, int32 / uint8 truncate and wrap like JavaScript typed arrays), and array methods are an error (`buf.toArray`). New `typeOf` tag `"buffer"`. The interpreter and C# share one `TypedBufferInstance`; JavaScript uses `Float64Array` / `Float32Array` / `Int32Array` / `Uint8Array`, and the emitter reads and writes buffer variables through small fast helpers, so the `buffers` benchmark runs about 2× hand-written JavaScript. Narrative: [`06-arrays.html`](../../ReferenceManual/06-arrays.html#buffers).

#### Fixed (PATCH — `a[i]++` on an array element)

- `a[i]++` / `++a[i]` / `a[i]--` emitted invalid code on C# transpile (CS0131) and on JavaScript (`getIndex(…)++`). Both now read and write through the indexed helpers (`RuntimeHelpers.IncrementIndexed`, `mlRuntime.incrementIndex`) with the interpreter's result: an int stays an int, a float adds 1, the postfix form returns the old value.

#### Changed (PATCH — faster numeric JavaScript)

- The JavaScript emitter leaves arithmetic, comparisons and `==` plain for variables that only ever hold numbers (every `var` and assignment of the name is a number by construction; parameters, loop / pattern variables, fields and imports never qualify), and binds `coerceToFloat` to a local for the remaining operands. Output is unchanged; the `floats` / `loops` benchmarks run 12–20× faster and match hand-written JavaScript ([`docs/benchmarks.md`](../benchmarks.md)). JavaScript backend only; no Tier 0 change.

#### Added (tooling — `malda compile --mode esm`)

- `--mode esm` (alias `--target esm`) compiles to an ES module (`.mjs` by default) that imports `./malda-js-runtime.js`, runs the program's top-level code when evaluated (`await main()`) and exports its declarations with the MALDA `import` rule: the `export`-marked functions, classes, variables and types (variant constructors) if any, otherwise every top-level declaration; declarations inlined from imported `.malda` files are not re-exported. JavaScript calls them with plain values (`import { area } from "./geometry.mjs"`); modules compiled into one folder share one runtime instance. The generated `index.html` imports the module. The target partitioner now keeps `SourceFile` on the functions and classes it clones, so C# `#line` directives of included / imported declarations point at their own file. The `malda-js-runtime.js` written beside `--mode js` / `esm` / `pwa` output now keeps the `game.*` / `three.*` areas only when a program compiled into that folder uses them (a core program ships about 57% of the file); its first line lists the kept areas, and a call into a dropped area throws an error that names it. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html#es-modules). No Tier 0 change.

#### Added (MINOR — JavaScript interop, `import js`)

- `import js NAME = "module";`, `import js { a, b } from "module";` and `import js global a, b;` bind JavaScript modules (npm packages, local `.js` / `.mjs` / `.cjs` files, WASM through its glue module) and `globalThis` properties on the JavaScript backend. Modules load through `import()` written into the generated file (a relative specifier resolves against it) before the first statement of `main()`; a missing module or export stops the program naming the specifier. Calls on a chain rooted at an imported name are plain JavaScript; MALDA functions pass as JavaScript callbacks, JavaScript Promises can be awaited, and a rejection is a MALDA error. `new` accepts a dotted path (`new THREE.Vector3(…)`). `js` / `global` are contextual words (`import js;` is still a package import). The interpreter and C# transpile reject `import js` with a hint to `--mode js`; the target partitioner sends it to the JavaScript half of a full-stack source; the JavaScript pre-check treats imported names as the program's own. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html#js-interop), spec §14.1.

#### Added (tooling — `malda test --target js`)

- `malda test --target js` compiles each test file with the JavaScript backend and runs it in Node (`MALDA_NODE_PATH` overrides `node`). The program is written next to the test file for the run (`.malda-test-*.cjs`, removed afterwards) so relative `import js` specifiers and `node_modules` resolve; failures report the error's first line, the value of a MALDA `throw`, and the `.malda` location from the source map. `property` tests are reported as interpreter-only. JavaScript source maps are now written without a UTF-8 BOM, which Node's `--enable-source-maps` could not read. `scripts/run-runtime-benchmarks.ps1` gains a `js-hand` column (hand-written JavaScript twins in `benchmarks/runtime/js-baseline/`) and an `arrays` benchmark; numbers in [`docs/benchmarks.md`](../benchmarks.md). Tooling only; no Tier 0 change.

#### Fixed (PATCH — C# transpile of prompts with `tools:` / `gather:`)

- Building a prompt instance whose body lists `tools:` (Mode B) or `gather:` (Mode C) no longer throws `NullReferenceException` in a C#-transpiled program. The emitted tool-list loop cast the array to `List<RuntimeValue>`, which is `null` for an `ArrayInstance`; it now reads the elements with `RuntimeValue.AsArray()`. `prompt_tools_then_structured.malda` and `prompt_tools_mode.malda` are ship `pair` rows.

#### Changed (MAJOR — user bindings shadow flat built-ins)

- **Built-ins resolve last.** A user binding — `function` (top-level, nested, imported with `import { … }`, or from an `include`), `var` / `const`, parameter, lambda parameter, loop / `catch` / pattern variable — now shadows a flat built-in of the same name wherever it is in scope. Before, the interpreter, C# transpile, and JavaScript all dispatched the built-in for a direct call, so `function zeros(n) { … }` followed by `zeros(3)` silently ran the built-in and the helper was dead code (the interpreter also ran the built-in when a user function named like one was called through a variable). Now `zeros(3)`, `xs |> zeros`, `f = zeros; f(3)` and `xs.map(zeros)` all run the user function, and a parameter named `max` shadows `max` only inside its function. Unchanged: `math.abs(x)` and other namespaced calls always mean the built-in (unless the program binds `math`), and class methods do not shadow (bare `abs(x)` in a class is the built-in; `this.abs(x)` is the method). Programs whose helpers differ from the built-in they were named after change output; in this repo only `Examples/Devices/multi_robot_soccer.malda` did (its degree-based `cos` / `sin` helpers now run and were made exact). `malda check` reports `info[malda-shadow]` on a function named like a built-in and no longer emits the `malda-style` deprecated-alias warning for a call that reaches a user binding; hover, signature help, and Go to Definition show the user function. Shared analysis: `MaldaLang/BuiltIns/BuiltInShadowAnalysis.cs`. Spec §3 *Name resolution and built-ins*. Narrative: [`09-functions.html`](../../ReferenceManual/09-functions.html#shadowing-built-ins).

#### Added (tooling — `malda lint`)

- `malda lint <file|dir>...` reports gotchas from `docs/llm/malda-gotchas.md` as stable `ML0xxx` findings without executing the program: `{a.b}` / `{a[i]}` / `{f(x)}` in a plain string (`ML0001`), unvalidated `parseJSON` of model output (`ML0002`), Mode B prompts (`ML0003`, info), model / network / file / job effects in a workflow body outside a step, including through same-file helpers (`ML0004`), assignment in an expression-bodied lambda (`ML0005`), `step` in a loop (`ML0006`), `case NAME:` on a `var` (`ML0007`), always-true conditions (`ML0008`), `result.map` / `option.map` returning `Ok` / `Some` (`ML0009`), `str.*` on `io.getEnv(…)` (`ML0010`), `str.repeat(s, n / 2)` (`ML0011`), numeric `ui.dispatchEvent` session (`ML0012`), unreachable `case` after a catch-all (`ML0013`); `ML0000` means the file does not parse. Suppress with `// malda-lint-disable-next-line ML0xxx`, a trailing `// malda-lint-disable-line ML0xxx`, or `// malda-lint-disable-file ML0xxx`. `--json` uses the `malda check --json` shape plus `fileCount` / `suppressedCount`; exit `1` when a finding is a warning or an error (info never fails), `2` on usage errors; `--stdin`, `--list-rules`. `malda-lsp` publishes the same findings (source `malda-lint`). Each gotcha now names its rule, check code, or `docs-only`. Narrative: [`02-tools.html`](../../ReferenceManual/02-tools.html#lint). Tooling only; no Tier 0 change.
- `malda lint --fix <file|dir>...` rewrites deprecated flat stdlib aliases (the `malda-style` warning of `malda check`) in place: `print(` → `io.print(`, `max(` → `math.max(`, `upper(` → `str.upper(`, `Math.floor(` → `math.floor(`. Only parser-confirmed calls outside strings, comments and `@shader()` bodies; a name the program (or an included / imported file) binds is left alone, and so is every alias of a module name the program binds. Only the name token changes (CRLF, BOM, comments kept). Suppress with `// malda-lint-disable-next-line malda-style`. `malda-lsp` offers the same rewrite as a quick fix. The JavaScript runtime's `io` module now also exposes `getEnv` / `getEnvOr` / `hasEnv`, so `io.getEnvOr(…)` works with `--mode js` like the flat alias did.

#### Added (tooling — `malda fmt`)

- `malda fmt <file|dir>` formats `.malda` sources in place; `--check` lists unformatted files and exits `1` (CI), `--stdin` writes the formatted source to stdout (editors); `--indent-size N` / `--use-tabs`. It normalizes indentation (bracket depth, `match` case bodies, wrapped operator lines and `if (` / `while (` conditions), spacing around operators, commas and braces, trailing whitespace, blank-line runs (at most one) and the final newline, and never joins or splits lines. Comments are kept; every string literal form (including `$"…"` holes and `"""` prompt bodies) is copied byte for byte. The output must re-lex to the same token stream as the input or the file is left unchanged, and sources the lexer rejects are not formatted. `malda-lsp` `textDocument/formatting` / `rangeFormatting` and the Desktop IDE *Format Document* command use the same `MaldaFormatter` (replacing the brace-only indenter). Narrative: [`02-tools.html`](../../ReferenceManual/02-tools.html#fmt). Tooling only; no Tier 0 change.

#### Changed (PATCH — JavaScript compile pre-check, `JS0001`–`JS0013`)

- `malda compile --mode js` / `--mode pwa` run `JsCapabilityChecker` before emit and fail with **every** use of a host-only feature (file I/O, workflows, prompts, agents / LLM clients / MCP / ACP, VectorDB, ONNX, HTTP servers, `ui.*`, jobs, .NET interop, host processes, closed `api`, `within` / `context` / `policy` / `suite`) listed as `Line L:C - JS0xxx: …`. Programs that compiled before and only failed in the browser (e.g. `readFile(…)`, `new VectorDB()`) now fail at compile time; names the program declares itself are not reported. Codes: [backend-capability-matrix.md](backend-capability-matrix.md#javascript-pre-check-diagnostics). JavaScript backend only; no Tier 0 change.

#### Changed (internal — parser and interpreter source layout)

- `MaldaLang/Parser/Parser.cs` and `MaldaLang/Interpreter/Interpreter.cs` are split into `Parser.<Area>.cs` / `Interpreter.<Area>.cs` partial files; `ParseException` and the interpreter exception types moved to their own files. Code moves only: no syntax or semantics change. `scripts/verify-spec-parser-drift.ps1` now watches every `MaldaLang/Parser/Parser*.cs` file.

#### Changed (PATCH — 3D race draws its roadside as instanced meshes)

- `three_shader_race_car_neural.malda` no longer ray-traces trees, buildings, and signs. The shader writes `gl_FragDepth` for its first hit, and a second `three.render(..., { clear: false })` pass draws the roadside as instanced meshes (as in `three_forest.malda`) with a perspective camera copied from the ray camera, so cars and roadside hide each other correctly. Signs still turn to the camera and keep their 5×7 font text, now a small texture per phrase. The prop grid, prop and font data textures, and about 400 lines of scenery shader code are gone. Runtime additions: `three.createCylinderGeometry`, `three.render(..., { clear: false })`, and an optional `up` on `three.lookAt`. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html) §28.10. JavaScript backend only; no Tier 0 change.

#### Added (MINOR — JavaScript audio voices and 3D sound)

- **`game.audioCreateVoice(options?)`**, **`game.audioSetVoice(voice, options)`**, and **`game.audioStopVoice(voice)`** play a continuous oscillator or noise voice through a low-pass filter. Pitch, volume, cutoff, pan, and position glide, so per-frame engine or wind sounds do not click. Voices stay outside the 32 one-shot cap, and `audioStopAll` stops them. **3D sound:** a `position` option on a voice or on `audioPlaySample` routes it through an HRTF `PannerNode` with distance falloff (`refDistance`, `rolloff`), and **`game.audioSetListener(position, forward?, up?)`** places the listener. `three_shader_race_car_neural.malda` replaces its 85 ms sawtooth blips with one positioned engine voice per car, puts the listener on the camera, turns tire scrub into a noise voice, and mutes with M. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html) §28.9. JavaScript backend only; no Tier 0 change.

#### Added (MINOR — JavaScript `three.*` instancing, shadows, and fog)

- **Instancing:** `three.createInstancedMesh(geometry, material, count)`, `three.setInstance(mesh, index, x, y, z, options?)` (rotation, scale, per-instance color), and `three.setInstanceCount(mesh, count)` draw many copies of a mesh in one call. **Shadows:** `three.setShadows(renderer, enabled)`, `three.setShadow(object, cast, receive?)` (recursive), and `three.setLightShadow(light, options?)` (extent, near / far, map size, bias). `three.lookAt` on a directional or spot light now aims its target. **Fog:** `three.setFog(scene, color, near, far)` and `three.setFogExp(scene, color, density)`. Switching shadows or fog on or off rebuilds the scene's materials on the next render. New example `Examples/Games/three_forest.malda` (2400 trees, 300 rocks, sun shadows, fog). Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html) §28.10. JavaScript backend only; no Tier 0 change.

#### Added (MINOR — JavaScript `three.*` render scale and stats)

- **`three.setRenderScale(renderer, scale)`** draws at a fraction (0.25–2) of the renderer size × devicePixelRatio while the canvas keeps its page size. **`three.setAutoRenderScale(renderer, targetFps?, minScale?, maxScale?)`** lowers the scale when the frame rate stays under 90% of the target and raises it after 3 s at the target. **`three.getRenderScale()`**, **`three.getStats()`** (`fps`, `frameMs`, `renderScale`, `autoScale`, buffer `width` / `height`, `drawCalls`, `triangles`), and **`three.showStats(visible?)`** (also `#malda-stats` in the URL) report it. `three_shader_race_car_neural.malda` uses auto scale 0.5–1 at 60 fps and toggles the overlay with F. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html) §28.10. JavaScript backend only; no Tier 0 change.

#### Fixed (PATCH — `three.getMouseX` on HiDPI)

- `three.getMouseX()` / `getMouseY()` returned drawing-buffer pixels, so on a devicePixelRatio 2 screen they ran to twice the renderer width and `mx / width` aiming in `three_shader_billiards` and `maldanoid3d` was off. They now return renderer units (the `createRenderer` / `setRendererSize` size) on every screen and at every render scale.

#### Added (MINOR — JavaScript `three.*` fixed step and input edges)

- **`three.startFixed(update, render?, tickMs?)`** runs the same fixed-tick loop as `game.startFixed` (default 60 Hz, at most 5 catch-up ticks per frame). **`three.getFixedAlpha()`** returns the 0–1 fraction toward the next tick for interpolation in `render`. **Input edges** come to `three.*` with the `game.*` names: `wasKeyPressed` / `wasKeyReleased`, `wasMousePressed` / `wasMouseReleased`, and `isGamepadConnected` / `getGamepadAxis` / `isGamepadButtonDown` / `wasGamepadButtonPressed` / `wasGamepadButtonReleased`. `three.start` now also opens an input frame per update, so edges work under both loops. The gamepad snapshot is one runtime helper shared by `game.*` and `three.*`. `three_shader_race_car_neural.malda` moves to `startFixed`, drops 14 hand-rolled `…WasDown` flags, and pushes uniforms and the side panel from `render`. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html) §28.10. JavaScript backend only; no Tier 0 change.

#### Added (MINOR — JavaScript `three.*` uniform arrays)

- **Uniform arrays in shader materials:** `glsl.compile` uniforms such as `"vec3 uCars[CAR_COUNT]"` now work from host MALDA. `three.createShaderMaterial` reads `uniform T name[N]` from the shader strings, and `three.setUniform` fills `float` / `int` / `bool` / `vec2-4` / `ivec2-4` arrays from nested or flat lists, in place, instead of turning a list into a `Vector4`. `glsl.compile` now emits `consts` before `uniforms` so a const can size an array. `three_shader_race_car_neural.malda` replaces 24 per-car uniforms and three `if` chains with `uCars` / `uAngles` / `uSteers`. Narrative: [`28-browser-javascript-backend.html`](../../ReferenceManual/28-browser-javascript-backend.html) §28.10.1. JavaScript backend only; no Tier 0 change.

#### Fixed (correctness — one truthiness rule)

- C# transpile (`CoerceToBool`), JavaScript `isTruthy`, UI `{{#if}}`, and `catch (e if …)` filters now follow spec §6, the same rule as the interpreter. Only `null` and `false` are falsy. `0`, `0.0`, `""`, and empty arrays are truthy. Previously those backends treated zero, empty strings, and empty collections as falsy.

#### Clarified (PATCH — showcase examples)

- **Maldanoid showcase autoplay:** `Examples/Games/maldanoid.malda` plays itself when the preview injects `#malda-autoplay`, when the player presses N, or when they click the Neural button on the title screen or HUD (including a normal `malda play` launch). A 4-12-1 net imitates a wall-bounce intercept coach (`Sequential`, `nn.mseGrad`) and the blend hands the paddle to the net as the loss falls. At a loss of 0.03 the network plays alone. The HUD draws the loss trace, hidden-unit activity, and coach versus net aim. A key, click, touch, or stick returns control. Autoplay does not write the high-score save. Playlist: `scripts/showcase/playlist.json`. No Tier 0 semantic change.

#### Clarified (PATCH — REPL class augmentation)

- **REPL later `class Name`:** a second (or later) REPL entry that declares a class already bound in the session **augments** it with the same rules as a later declaration in one file (no primary constructor, no adding/changing `extends`, no repeated member names). Previously the interpreter replaced the class. Instances created before the later entry see the new methods. Spec §20; narrative: [`11-classes-objects.html`](../../ReferenceManual/11-classes-objects.html) §11.7, [`02-tools.html`](../../ReferenceManual/02-tools.html) §2.1.1.

#### Changed (MAJOR — implicit fields beat enclosing `var`)

- **Bare names in methods / constructors:** lookup is locals and parameters of the current call, then instance/static fields of the current class, then the enclosing module, then built-ins. A top-level `var x = 10` no longer shadows field `x` inside `function total() { return x + y; }` — that prints `this.x + this.y`. Parameters still shadow (`this.x = x` in a constructor). Interpreter, C#, and JS agree. Narrative: [`11-classes-objects.html`](../../ReferenceManual/11-classes-objects.html) §11.1 / §11.6. Spec §19.

#### Added (PATCH — ship-contract follow-up)

- **Fullstack / ASK / jobs / Tier 0 C# oracles:** `HttpTraceParityTests` now GETs `/api/health` on a scaffolded `malda new fullstack` host and `/health` + `/ask` on `Examples/Agents/secondbrain_ask_wrapper.malda`. `JobTraceParityTests` compares interpret vs C# job journals with `MALDA_JOBS_CONNECTION` (ids stripped). `Tier0CsharpShipSmokeTests` runs a 5-case C# slice on every PR; the full matrix stays nightly. Registry: [`ship-contract.md`](ship-contract.md). The fullstack template names the mounted server `rest` because `api` is a keyword. `enqueueJob` options and `pageLayout` options accept transpile `DictionaryInstance` literals (same hole as `use()`).

#### Added (MINOR — MCP 2026-07-28)

- **Dual-era MCP:** `MCPServer` answers `server/discover` for protocol `2026-07-28` (`resultType`, `supportedVersions`, `ttlMs`, `cacheScope`, server name `malda`) and still answers `initialize` for `2024-11-05`, `2025-03-26`, `2025-06-18`, and `2025-11-25` without `resultType`. `tools/list` and `tools/call` discover tools without a prior handshake. An unsupported `_meta` protocol version returns JSON-RPC `-32022` with `supported` and `requested`. `tools/list` is ordered by name. A tool with no parameters advertises `additionalProperties: false`.
- **`@MCPTool` output schema:** optional fourth argument, same resolution as the input schema. `tools/call` then includes `structuredContent` when the return value matches; a mismatch is `isError: true` and does not call that content successful. No `@effects` sets `annotations.readOnlyHint`. An `@effects` name that leaves the host sets `openWorldHint`. `destructiveHint` is not emitted.
- **`MCPClient`:** probes `server/discover`, falls back to `initialize` (`2025-11-25`, then `2024-11-05`) when the probe is not a modern result. `isError: true` fails the call. Missing `resultType` is `complete`. One `input_required` round uses the host user channel; a batch session fails instead of reading the console. `destructiveHint` is consulted only after the host marks the server trusted.
- **`agent.addMcpDiscoveryTools()`:** registers stable `search_mcp_tools`, `enable_mcp_server`, and `call_mcp_tool`. Search returns names and descriptions; `detail: "schema"` adds the input schema. Not part of `CodingAgent` / `MALDACodingAgent` bundles. JavaScript: n/a (MCP is host-only). Example: `Examples/MCP/mcp_output_schema.malda`. Few-shot: `docs/llm/few-shot/50_mcptool_output.malda`.

#### Added (MINOR — compact class methods / one-line augmentation)

- **Compact method bodies:** methods accept the same one-expression body as top-level functions: `function total() this.x + this.y;` desugars to `return`. Constructors stay block-only. Applies in a first class, an augmenting `{ }` body, and actors (shared method parse).
- **Brace-less single-method class:** `class Point function total() this.x + this.y;` (optional `public` / `private` / `static`) is a class with one method. If the name already exists it **augments** under the same merge rules as `class Name { … }`. A **first** declaration may attach that method to a primary constructor: `class Point(x, y) function total() this.x + this.y;`. A later declaration still cannot use a primary constructor. No `extends`, fields, or extra members on this form. Grammar: [`37-grammar.html`](../../ReferenceManual/37-grammar.html); narrative: [`11-classes-objects.html`](../../ReferenceManual/11-classes-objects.html) §11.6–11.7. Spec §19–§20.

#### Added (MINOR — class augmentation)

- **Later `class Name { … }`:** a second (or later) `class` with an already-declared name **augments** the first declaration — members are appended. No new keyword. A later declaration cannot use a primary constructor, cannot add or change `extends` (repeating the same superclass is fine), and cannot repeat a member name. `export` on any declaration marks the merged class exported. Previously a second `class Name` replaced the first in the interpreter and failed C#/JS emit; those programs now merge or error on a repeated member. Interpreter, C# transpile, and JS agree (one emitted class). Grammar: [`37-grammar.html`](../../ReferenceManual/37-grammar.html); narrative: [`11-classes-objects.html`](../../ReferenceManual/11-classes-objects.html) §11.7. Spec §20.

#### Added (MINOR — include / import navigation and unresolved-module diagnostics)

- **Module references in tooling:** the quoted path of an `include "…";` or file-form `import "…";` is a navigable file reference. Desktop IDE *Go to Definition* (F12), LSP `textDocument/definition`, and the Outline (`textDocument/documentSymbol`, new `SymbolItemKind.Module`) resolve it against the host file's directory via `ModulePathResolver` — the same rule the parser and module loader use. A file that half-parses still navigates from its import statements (module scanning is pre-parse). No syntax change; `malda check` output set is unchanged apart from the new warning below.
- **`malda-import` diagnostic:** an `include` / file `import` whose target file is absent is now a **Warning** (`line`/`column` on the path literal, `suggestedFix` naming the resolved path) instead of the silent `catch` in `ModuleSymbolResolver`. `malda check --json` exposes it as `code: "malda-import"`. Generated files, resolvable modules, package imports, and unsaved buffers (a non-existent host key such as `main.malda`) stay quiet. The program still fails at run time; this only makes the IDE / check loop loud.
- **"Create module file" quick fix:** the `malda-import` warning now offers a `textDocument/codeAction` quick fix that creates the resolved target through a `CreateFile` resource operation (`documentChanges`), so the `suggestedFix` is actionable in LSP clients instead of advice only. The action is offered only when the client declares `workspace.workspaceEdit.resourceOperations` including `create`.
- **One source-key rule across LSP handlers:** `textDocument/documentSymbol`, `references`, `prepareRename`, `rename`, and `documentHighlight` now pass the document's real filesystem path (via `WorkspaceDocumentManager.GetSourceKey`) like `definition` already did, so an `include` / file `import` that resolves never renders as `(not found)` and caret-on-module requests base on the document's directory on Windows. `didOpen` / `didChange` diagnostics use `WorkspaceDocumentManager.GetLocalFilePath`, which shares that resolution and stays null for an unsaved buffer.

#### Added (MINOR — math.zeros)

- **`math.zeros(n)` / `math.zeros(rows, cols)`:** 1D vector or 2D nested array filled with `0.0`. Two-argument form allocates a fresh row per row. Dimensions are integers `>= 0` (empty sizes allowed). Interpreter, C# transpile, and JS runtime. Examples: `attention_is_all_you_need.malda`, `svm_linear.malda`.

#### Changed (MAJOR — `match` const identifier patterns)

- **`case NAME` when `NAME` is an in-scope `const`:** compares with `==` and does not bind. A declared variant constructor still wins (`case Ok:` matches the `Ok` variant). A `var` of the same name still binds (catch-all). Nested patterns (`case [BUY, qty]:`) use the same rule. Interpreter, C#, and JS agree. Fixes `case BUY` / `case SELL` always taking the first arm.

#### Added (MINOR — agentic run observability, cassettes, eval suites)

- **LLM cassettes:** `MALDA_RECORD` / `MALDA_REPLAY` / `MALDA_REPLAY_STRICT` intercept every `Chat` path. Cassette key is prompt hash + args + model + mode + schema hash. Secrets are redacted on record.
- **Run journal:** `trace.span` / `trace.journal` / `trace.lastUsage`; `.usage` metadata on prompt results; `MALDA_TRACE=jsonl|otlp` + `MALDA_TRACE_FILE`. Workflow step success is mirrored into the same journal.
- **`suite` / `case` / `expect` / `malda eval`:** sampling-aware eval runner with `--baseline` / `--update-baseline`.
- **`AgentError`:** built-in sum type; `validate` mismatch attaches `agentError` beside the string `error`.
- **`within (30s)`** scopes, **`context Name { … }`**, **`policy { … }`**, **`stream` / `for await`**, **`race` / `firstOk`**.
- **`malda check --fix`**, `malda-gotcha` / `malda-tools` / `malda-agents` diagnostics, WF1006, `@requiresCitations`, typed `@MCPTool` schemas from parameter hints, `malda prompts --diff`.
- **2.0 prep (not shipped):** `malda-gotcha` / `--fix` for flat aliases, `parseJson` vs `parseJSON`, and `arr.append`. Aliases stay until a dedicated 2.0 MAJOR.
- **Documented** in Reference Manual §23 (`24-agentic-runs.html`) and `docs/llm/` (syntax, gotchas, few-shots `43_`–`48_`).

#### Clarified (PATCH — specialized agent kinds vs capability tokens)

- **Specialized agent kinds are tool bundles, not sandboxes:** Reference Manual §18 and `docs/llm/` gotchas/syntax: `CodingAgent` / `GitAgent` / `DevAgent` / `MALDACodingAgent` do not take `cap.*`; `workingDirectory` is a string prefix; `policy { }` does not gate their default string-path tools. No runtime change.

#### Added (MINOR — HTTP / MCP / shell capability tokens)

- **`cap.httpGet` / `cap.mcpCall` / `cap.shell`:** mint unforgeable tokens beyond files. `path` is the confinement string (URL prefix, MCP server, argv prefix); `name` is the optional MCP tool. `cap.confine` branches by kind (join a relative URL, set/check a tool name, append argv). `cap.fetch` / `cap.invoke` / `cap.run` consume matching tokens only — strings and `{ kind, path }` dicts throw. `webFetch` / `MCPServer.callTool` / `MCPClient.callTool` / `runCommand` also accept a matching token. `createWebFetchTool(httpCap?)` and `createRunCommandTool(workingDir?, shellCap?)` bind a token so model-supplied URLs / commands stay under it. Escape and wrong-origin / wrong-tool / wrong-prefix checks throw before HTTP, MCP, or process start. No new keyword and no flat alias. Interpreter and C# transpile agree. JS: mint / `is` / `confine` for the new kinds; `fetch` / `invoke` / `run` are host-only. Example: `Examples/Tools/capability_http_mcp_shell.malda`. Few-shot: `docs/llm/few-shot/42_cap_http_mcp_shell.malda`.

#### Added (MINOR — typed plan step outputs)

- **`executePlan` `step.out`:** a schema, sum-type, or `program(Api)` name. After `think()` (or `step.fixture` when present), the host extracts JSON and coerces through the same path as `await prompt … -> Type` / `evalPrompt` (`validate` for objects; variants for sum types). Success puts the value on `results[i].data` and JSON on `output` / the next step's `Prior step` block. Failed extract marks the step `success: false`, lists it in `failed`, and skips dependents. Unknown `out` fails the whole plan before any `think()`. `plan.think: false` with `out` and no `fixture` fails that step (`no fixture`). A fixture skips `think()` for that step even when `plan.think` is true. Interpreter and C# transpile agree. JavaScript: n/a. Example: `Examples/Agents/agent_team_plan_out.malda`. Few-shot: `docs/llm/few-shot/41_agents_plan_out.malda`.

#### Added (MINOR — sum-type constructor namespaces)

- **`Type.Ctor(...)`:** a `type Result = Ok(value) | Err(msg)` binds `Result` as a runtime namespace of its constructors. `Result.Ok(42)` and bare `Ok(42)` both produce the same tag+payload variant. Interpreter, C#, and JS agree. Example: `Examples/Modules/export_type_schema.malda` uses `Result.Ok` after `import { Result }`.
- **Constructor-tag clash diagnostic:** two user sum types that share a constructor name (`type r = Ok|Err` plus `type r2 = Ok|Warning`) emit `malda-types` Warning; `--strict-types` elevates to Error. Bare `Ok(...)` remains last-declaration-wins.

#### Changed (MINOR — selective `import { Type }`)

- Selecting a sum type no longer flattens its constructors into the importer. `import { Result } from "lib.malda"` binds `Result` (use `Result.Ok`); `import { Ok }` still imports that constructor. `case Ok` still matches the tag when the type is registered. Spec §8.1 / §14.2.

#### Changed (PATCH — ship contract / `result.map` wrap)

- **Interpret/transpile exit identity:** `InterpretTranspilePair` compares interpret vs C# transpile exit class. Both 0 ⇒ same stdout. Both nonzero ⇒ error identity (optional shared token). Mixed success/failure fails the pair. Registry: [`ship-contract.md`](ship-contract.md). CI smoke includes `ShipContractGuardTests` and `WorkflowTranspilerParityTests`.
- **`result.map` / `option.map`:** the interpreter now wraps a variant payload as `Ok(Ok(...))` / `Some(Some(...))`, matching C# and JS. Sequencing fallible steps still uses `andThen`. Pair: `ResultMapNestedVariant_SameStdout`.

#### Added (PATCH — HTTP ship traces)

- **HTTP status + body traces:** `HttpTraceParityTests` GETs `/api/health` on interpret and C# transpile and compares status plus JSON (`JsonNode.DeepEquals`). Inline fixture plus a `malda new webapi` scaffold (ephemeral port baked into the source). Registry: `Templates/webapi/app.malda` is `trace`. JavaScript: n/a.
- **RestServer C# ship holes closed by those traces:** transpiled `server.start()` was a no-op (`CallVoidMethod` dispatched HttpServer/MCP only). `use(fn, { except: [...] })` rejected transpile object literals (`DictionaryInstance`) because options required `JsonObject`. HttpServer `use()` has the same options contract.

#### Added (MINOR — plan verdicts)

- **`executePlan` review/reject branching:** a `reject` hop runs only when the predecessor is not approved; other hops run only when it is approved. Verdict comes from `step.approved` / `step.rejected`, else JSON `{ approved }` / `{ rejected }` in the think output, else default `approved: true`. Skipped steps are listed in `skipped` and recorded on the step result (`skipped`, `reason`) with no `think()` call. Failed or skipped dependencies cascade. **`plan.think: false`** skips `think()` so goldens stay offline (output is the step description). Interpreter and C# transpile agree. JavaScript: n/a. Example: `Examples/Agents/agent_team_plan_verdict.malda`. Few-shot: `docs/llm/few-shot/39_agents_plan_verdict.malda`.

#### Added (MINOR — consult hop)

- **`team.consult(from, to, payload, think?)`:** typed hop. The edge must have `rel: consult` (a `handoff` edge is not enough). Same contract + optional `think` rules as `team.handoff`. One-shot ask: does not transfer the plan and does not set `approved` / `rejected`. `delegate` / `consult` edges still install `addSubAgent` for supervisor tool loops. Interpreter and C# transpile agree. JavaScript: n/a. Example: `Examples/Agents/agent_team_consult.malda`. Few-shot: `docs/llm/few-shot/40_agents_consult.malda`.

#### Added (MINOR — review / reject hops)

- **`team.review(from, to, payload, think?)` / `team.reject(...)`:** typed hops. The edge must have `rel: review` or `rel: reject` (a `handoff` edge is not enough). Same contract + optional `think` rules as `team.handoff`. Review returns `{ ok, approved, data }` (`approved` defaults `true`; `{ approved: false }` stays offline). Reject returns `{ ok, rejected, data }` (`rejected` defaults `true`). `team.handoff` now requires `rel: handoff`. `executePlan` records the incoming hop `rel` on each role-change step result. Interpreter and C# transpile agree. JavaScript: n/a. Example: `Examples/Agents/agent_team_review.malda`. Few-shot: `docs/llm/few-shot/38_agents_review_reject.malda`.

#### Added (MINOR — operational handoff and prior-step prompts)

- **`team.handoff(from, to, payload, think?)`:** fourth argument `true` or `{ think: true }` / `{ run: true }` calls `to.think(payload)` after the allow-list + contract check. Object payloads are `toJSON`'d for `think()`. Default remains validate-only so offline goldens make no LLM call. Returns `{ ok, data }` or `{ ok, data, response }` or `{ ok: false, error }`.
- **`executePlan` prior outputs:** each step's `think()` prompt is the description plus `Prior step <id>:` blocks from `dependsOn`. The step result includes `prompt`. Interpreter and C# transpile agree. JavaScript: n/a. Example: `Examples/Agents/agent_team_handoff_run.malda`. Few-shot: `docs/llm/few-shot/37_agents_handoff_think.malda`.

#### Added (MINOR — team plan hops)

- **`executePlan(plan, team)` hop check:** after topo-sort, a `dependsOn` edge between different `role`s must match a declared team relation. Same-role continuation does not need a self-edge. The check runs before `think()`, so an illegal hop returns `{ error }` with no LLM call. `decomposeTask(instruction, client?, team?)` (second argument may be the team) puts member names and relations in the decomposer prompt and rejects plans that omit `role` or hop off-graph. `team.decompose(instruction, client?)` is the same call. Interpreter and C# transpile agree. JavaScript: n/a. Example: `Examples/Agents/agent_team_plan.malda`. Few-shot: `docs/llm/few-shot/36_agents_plan.malda`.

#### Added (MINOR — declarative agent teams)

- **`agents.define` / `agents.team`:** namespaced helpers (no flat alias, no new keyword) that build an agent from `{ name, role, instructions, kind?, tools?, memoryScope?, workingDirectory?, includeSymbols?, readOnly?, prdAuthorOnly? }` and bind an array of those specs to a directed graph. Extra graph-literal edge keys besides `from` / `to` / `weight` / `properties` (`rel`, `contract`, …) become edge properties. Allowed `rel`: `handoff`, `delegate`, `review`, `consult`, `reject`. Allowed `kind`: `Agent` (default), `CodingAgent`, `GitAgent`, `HumanAgent`, `DevAgent`, `MALDACodingAgent`. Specialized kinds use the same tool bundles as `new CodingAgent` / `new DevAgent` / … Construction does not auto-download a local model (the three-client constructors run with a null client). `workingDirectory` is required-optional on specialized kinds only; `includeSymbols` / `readOnly` / `prdAuthorOnly` apply only to `DevAgent`. Unknown nodes, rels, or kinds fail before any LLM call. `delegate` / `consult` edges install `addSubAgent`. `team.handoff(from, to, payload)` allows only a declared edge and `validate`s `contract` when set. `executePlan(plan, team)` (or `team.run(plan)`) requires each step to name `role` (or `agent`). `agent.kind` is the class tag. Interpreter and C# transpile agree. JavaScript: n/a (host-only). Examples: `Examples/Agents/agent_team_graph.malda`, `Examples/Agents/agent_team_kinds.malda`. Few-shots: `docs/llm/few-shot/34_agents_team.malda`, `docs/llm/few-shot/35_agents_kind.malda`.

#### Changed (PATCH — Mandelbrot iterate and decade sliders)

- **`Examples/Games/three_shader_mandelbrot.malda`:** the host page exposes range sliders for iterate budget (64–2048) and wrap decades (2–32). The BigInt orbit is precomputed at the 2048 runtime max; the shader loop cap matches. Defaults stay 1024 iterates / 8 decades. Hold Space to pause; `[` `]` change speed.

#### Added (MINOR — three data textures + Mandelbrot perturbation)

- **`three.createDataTexture` / `three.updateDataTexture` / `three.mandelbrotOrbit` (JavaScript backend only):** `createDataTexture(width, height, pixels, options?)` builds an RGBA `DataTexture` (default float32; `"type": "byte"` for 8-bit), nearest-filtered, no mipmaps, ready immediately. `updateDataTexture(handle, pixels)` rewrites the buffer. `mandelbrotOrbit(real, imag, maxIter)` parses **decimal strings** for C (MALDA IEEE doubles cannot hold a deep center), walks `Z_{n+1} = Z_n² + C` in BigInt fixed-point (256 fraction bits), and packs `(re, im, alive, 1)` into a 1-row float texture. `createShaderMaterial` / `setUniform` unwrap those handles for `sampler2D`. Interpreter / C# transpile: n/a (`three.*`).
- **`Examples/Games/three_shader_mandelbrot.malda`:** Seahorse Valley infinite zoom now uses the BigInt reference orbit plus a scaled-perturbation `@shader()` kernel (not GPU float-float). Host scale wraps after 8 decades (1024-iterate coloring budget; past float32 ulp). Hold Space to pause; `[` `]` change speed. Host page: `three_shader_mandelbrot_runtime_smoke_test.html`.

#### Added (PATCH — infinite Mandelbrot zoom example)

- **`Examples/Games/three_shader_mandelbrot.malda`:** GPU Mandelbrot infinite zoom on the existing `three.createShaderMaterial` / `@shader()` path. The kernel uses float-float (hi/lo) complex arithmetic around Seahorse Valley; host MALDA advances an exponential scale that wraps after six decades so the dive loops. Hold Space to pause; `[` `]` change speed. Host page: `three_shader_mandelbrot_runtime_smoke_test.html`. No new `game.*` / `three.*` names. JavaScript backend only.

#### Added (PATCH — GPU billiards example)

- **`Examples/Games/three_shader_billiards.malda`:** playable GLSL pool table on the existing `three.createShaderMaterial` / `@shader()` path. Host MALDA aims the cue and steps 2D circle physics (elastic ball–ball, cushion restitution, pockets, friction); the kernel traces `uBall0`–`uBall15`, a cue stick, an aim line, and 7-segment decals. The cue stays locked on the white ball; mouse-on-table aims (A/D fine-tunes). Hold click or Space to charge power, release to shoot; R reracks; `[` `]` / `+` `−` zoom; `C` or **Stop camera** zeros orbit speed. Sliders set cushion e, ball e, and felt friction. Host page: `three_shader_billiards_runtime_smoke_test.html`. No new `game.*` / `three.*` names. JavaScript backend only.

#### Added (PATCH — billiards appendix in the Reference Manual)

- **`ReferenceManual/39-appendix-gpu-billiards.html`:** playable compiled GPU billiards as a manual appendix (`billiards-play.html` + committed `three_shader_billiards.js`). Change the `.malda` source and recompile; a guard fails if the committed JS drifts. GitHub Pages copies `three.min.js` and `malda-js-runtime.js` beside the chapter.

#### Added (MINOR — @MCPTool / @Tool host-validate args)

- **Host-validate `@MCPTool` / `@Tool` arguments:** when the third argument attaches a schema (name or JSON object string), incoming MCP `tools/call`, `MCPServer.callTool(name, args)`, agent `@Tool` invoke, and `tool.execute(args)` run the same `validate()` check **before** the function body. Failure does not call the body: `callTool` returns `{ ok: false, error }`; MCP `tools/call` returns `isError: true`; agents / `execute` return `Error: tool arguments failed schema: …`. Omitted third argument stays advertise-only (auto-generated all-string properties, no host check). Direct `add(1, 2)` calls are unchanged. Interpreter and C# transpile agree. JavaScript: n/a (MCP is host-only). Example: `Examples/MCP/mcp_schema_tool.malda`. Few-shot: `docs/llm/few-shot/32_mcptool_validate.malda`.

#### Added (MINOR — @MCPTool / @Tool schema names)

- **`@MCPTool` / `@Tool` third argument:** a registered `schema` or sum-type name (`"AddArgs"` or the identifier `AddArgs`) is resolved to JSON Schema the same way as `validate("AddArgs", …)`. A JSON schema object string still works (enums, defaults). Omitted still auto-generates all-string properties. Unknown names error (they used to be ignored when the string was not valid JSON). `MCPServer.getTools()` returns `{ name, description, inputSchema }` without starting STDIO. Interpreter and C# transpile agree. JavaScript: n/a (MCP is host-only). Example: `Examples/MCP/mcp_schema_tool.malda`. Few-shot: `docs/llm/few-shot/31_mcptool_schema.malda`.

#### Added (MINOR — prompt attachments)

- **Prompt `attachments:` (image/pdf):** additive prompt-body field. `user` / `system` stay strings. Each item is `{ kind: "image"|"pdf", path }` or `{ kind: "image", url }` (`http`/`https` pass-through, no in-process fetch). Kind may be inferred from `.png`/`.jpg`/`.jpeg`/`.webp`/`.gif`/`.pdf`. `path` may be a string or `cap.fileRead` token. Building a `PromptInstance` stores metadata only; `await` / `runPrompt` / `agent.think` encode OpenAI `image_url` / `file` content parts on HTTP clients. In-process GGUF throws (text-only). Max 8 items, 10 MB each. JavaScript: n/a (prompts are host-only). Example: `Examples/Prompts/multimodal_attachments.malda`.

#### Changed (PATCH — drop former informal overview from precedence)

- **Normative precedence** in [`malda-language-1.0.md`](malda-language-1.0.md) no longer names the retired informal overview. Final 1.0 order is unchanged: interpreter + Tier 0 tests → spec prose → Reference Manual. `README.md` is explicitly non-normative.

#### Added (PATCH — program(Api) few-shots / runProgram in step)

- **Closed `api` / `program(Api)` few-shots:** `docs/llm/few-shot/28_api_program_prompt.malda` is `prompt … -> program(Api)` plus `evalPrompt` fixture plus `runProgram` (offline stand-in for Mode A `response_format` / GBNF). `docs/llm/few-shot/29_runprogram_in_step.malda` is `step result = runProgram(prog)` with the plan JSON as workflow input. Example: `Examples/Workflows/runprogram_in_step.malda`. Produce the plan before `startWorkflow`; do not `await` in the workflow body (replay would re-prompt; not WF1001). JavaScript: n/a (prompts / `api` are host-only).

#### Added (MINOR — GGUF GBNF constrained decode)

- **In-process llama.cpp / LLamaSharp typed prompts:** Mode A and Mode C extract compile the resolved `-> Type` JSON Schema (schema, sum type, or `program(Api)`) to a GBNF grammar and set `DefaultSamplingPipeline.Grammar`. Local GGUF sampling cannot emit tokens outside that contract. Mode B tool rounds stay unconstrained so the model can emit tool calls. OpenAI-compatible HTTP backends still use `response_format`; the schema appendix and validate/repair loop are unchanged. JavaScript: n/a (prompts are host-only). Converter: `MaldaLang/BuiltIns/JsonSchemaGbnf.cs`.

#### Added (MINOR — JS game tile helpers)

- **G17 `game.drawTiles` / `game.tileAt` / `game.sweepTiles` (JavaScript backend only):** `game.tileAt(cells, col, row, options?)` returns the id at cell coordinates (nested rows or a flat array plus `columns`; floors `col`/`row`; out of range is `out`, default `empty`/`0`). `game.drawTiles(handle, cells, tileW, tileH, options?)` blits non-empty ids from an atlas (`id - firstId`, default `firstId` 1; unready no-op; camera/alpha/blend apply; culls to the view). Options `{ x?, y?, columns?, rows?, empty?, srcW?, srcH?, atlasColumns?, firstId? }`. `game.sweepTiles(x, y, w, h, dx, dy, cells, tileW, tileH, options?)` returns the same `{ hit, t, nx, ny, x, y }` as `sweepRect` against solid cells (default: any id other than `empty`; optional `solids` array; `out` cells can be a solid border). Pure query/sweep (no canvas). Not Tiled/LDtk. Smoke: `Examples/Games/game_tiles_smoke.malda`. Showcase `maldadash` draws with `drawTiles`, queries with `tileAt`, and uses `sweepTiles` for spark bounces. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game tint / setBlend)

- **G16 `game.setBlend` / `drawImageEx` tint (JavaScript backend only):** `game.setBlend(mode)` / `game.getBlend()` set the canvas composite for subsequent world draws. Names: `"alpha"` (default, `source-over`), `"add"` (`lighter`), `"multiply"`, `"screen"`; aliases `"source-over"` / `"lighter"` map to `"alpha"` / `"add"`; unknown / empty → `"alpha"`. `createCanvas` resets to `"alpha"`. `clear()` always composites as `"alpha"` and does not change the current mode. Blend does not affect `setPixel` / `blitPixels`. `game.drawImageEx` options add `{ tint?, tintFill? }`: `tint` is a CSS color on an offscreen copy (omit / empty → no tint); default is multiply (white is identity); `tintFill: true` replaces RGB and keeps alpha (white fill is a hit-flash). Smoke: `Examples/Games/game_sprite_smoke.malda`. Showcase `malda_platform` flashes the player on coin collect and draws an additive spark. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — evalPrompt)

- **`evalPrompt(prompt, fixture, typeName?)`:** offline fixture in/out on a `PromptInstance`. Same JSON extract / `TryValidateReturnType` coerce path as `await prompt … -> Type`, with no LLM, no repair loop, and no gather tool round. Returns `{ ok, data }` or `{ ok: false, error }` (`validate` shape). Success `data` is a **variant** for sum types (unlike `validate`, which leaves a dict). Fixture is a dict/object or an LLM-shaped JSON string (markdown fences allowed). Optional `typeName` overrides `instance.returnType`. `instance.eval(fixture)` is the same helper. Mode C `gather:` instances still carry `returnType` so extract contracts can be fixture-tested. Interpreter and C# transpile agree. JavaScript: n/a (prompts are host-only). Example: `Examples/Prompts/eval_prompt.malda`. Few-shot: `docs/llm/few-shot/27_eval_prompt.malda`.

#### Added (MINOR — `malda new agent`)

- **`malda new agent [directory]`:** fourth template beside `webapi` / `fullstack` / `game`. Emits `tools.malda` (`schema NoteArgs` + `validate` + `cap.confine` / `cap.read`), `app.malda` (host-mints `notes/` with `getProgramDirectory()`, `@Tool("read_note")`, offline demo), `notes/welcome.txt`, optional `tests/cap_tools.test.malda`, and `README.md`. Next step: `malda app.malda` (and `malda test`). No `config/environments`; `--local-first` is ignored. Tokens stay on the host — tool args are a relative path only. Few-shot: [`docs/llm/few-shot/26_tool_cap_read.malda`](../llm/few-shot/26_tool_cap_read.malda). Docs: [`docs/start-here.md`](../start-here.md) path “Build An AI App”. Template: `Templates/agent/`. Interpreter / C# transpile: n/a (host-only scaffold).

#### Changed (MINOR — Mode B structured-if-supported)

- **Mode B (`tools:` + `-> Type`):** send OpenAI `response_format` and the `MALDA_OUTPUT_SCHEMA` appendix together with tools (one LLM call, not a silent Mode C rewrite). If the backend rejects tools+`json_schema`, the host retries once without format (keeps tools) and remembers that backend so later rounds skip the failed request. Mode C `gather:` is unchanged (tool round unconstrained, then a typed extract). Example: `Examples/Prompts/prompt_tools_mode.malda`.

#### Added (PATCH — malda check --json)

- **`malda check`:** parse + IDE/`LanguageService` diagnostics without executing (parser, type hints, schema/sum-type names, interpolation, UI loop, workflow determinism). `--json` emits `{ ok, executed: false, file, errorCount, warningCount, infoCount, diagnostics[] }` with 1-based `line`/`column`. Default type-mismatch severity matches the IDE (Errors); `--strict-types` is the full CLI suite; `--lenient-types` keeps mismatches as warnings. Exit 0 with warnings-only, 1 if any error, 2 on usage/I/O. `malda --check "<code>"` remains syntax-only compiler Validate.

#### Added (MINOR — asVariant)

- **`asVariant(typeName, value)`:** coerce a tagged dict (JSON wire `{ "tag": "Buy", … }`) into a sum-type variant for `match`. `validate("Intent", dict)` still returns the original dict. An already-built variant is returned as-is when its tag belongs to the type. Throws on a non-sum schema, unknown tag, or payload that fails the sum-type JSON Schema (same rules as typed-prompt coerce). Interpreter and C# transpile agree. JavaScript: `mlRuntime.schema.asVariant` (tag + constructor param order; payload-type checks stay as weak as JS `validate`). Example: `Examples/Basics/as_variant.malda`. Few-shot: `docs/llm/few-shot/25_as_variant.malda`.

#### Added (MINOR — JS game.sweepRects)

- **G11 `game.sweepRects` (JavaScript backend only):** `game.sweepRects(x, y, w, h, dx, dy, obstacles)` returns the same `{ hit, t, nx, ny, x, y }` as `sweepRect` against the earliest hit in an array of `{ x, y, w, h }` (ties keep the first in array order). Empty / missing / non-array: miss (`t` 1, end pose). Skip non-objects and `w`/`h` ≤ 0. Pure function: no canvas, no camera. Smoke: `Examples/Games/game_collision_smoke.malda`. Showcase `malda_platform` uses one `plats` array. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game.followCamera)

- **G12 `game.followCamera` (JavaScript backend only):** `game.followCamera(targetX, targetY, viewW, viewH, worldW, worldH, options?)` pans so the target sits at `(screenX, screenY)` then clamps the view inside `(0, 0)–(worldW, worldH)`. Options `{ screenX?, screenY?, snap? }`; default screen is view center; `snap: true` floors pan after clamp; `worldW ≤ viewW` → `camX = 0` (same for Y). Does not change zoom. Requires canvas. Showcase `malda_platform`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS audioPlaySample pan / playbackRate)

- **G13 sample pan / playbackRate (JavaScript backend only):** `game.audioPlaySample(url, volume?, options?)` options are additive `{ loop?, pan?, playbackRate? }`. `pan` clamp `[-1, 1]` (default `0`; ignored if `createStereoPanner` is missing). `playbackRate` default `1`; non-positive / non-finite → `1`; clamp `[0.25, 4]`. Pending plays store pan and rate. Smoke: `Examples/Games/game_audio_sample_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS gamepad release / deadzone)

- **G14 gamepad completeness (JavaScript backend only):** `game.wasGamepadButtonReleased(index, button)` is the release twin of `wasGamepadButtonPressed` (same update-only clock; false in `render`). `game.getGamepadAxis(index, axis, deadzone?)` keeps the two-arg form raw; optional `deadzone` clamp `[0, 1]` returns `0` when `|v| ≤ deadzone` with no radial rescale. Smoke: `Examples/Games/game_input_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Changed (MINOR — JS game starter loop)

- **G15 `malda new game` uses `startFixed`:** `Templates/game/app.malda` calls `game.startFixed(updateGame, renderGame)` (default 60 Hz, max 5 catch-up). Bounce stays on `game.start`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game query / pixel / strokeCircle)

- **G10 2D query helpers (JavaScript backend only):** `game.imageWidth(handle)` / `game.imageHeight(handle)` return the bitmap size, or `0` until ready (no canvas required). `game.getCanvasWidth()` / `game.getCanvasHeight()` are backing-store pixels. `game.measureText(text, font?)` returns `{ width, height }` in unscaled font pixels (ignores camera pan/zoom; height uses canvas bounding boxes when present, else the `px` size in `font`). `game.setPixelated(enabled)` disables smoothing and sets CSS `image-rendering: pixelated` (`createCanvas` resets to browser smoothing). `game.strokeCircle(x, y, radius, color?, width?)` strokes a circle; camera pan and zoom apply (default color `#ffffff`, width `1`). Smoke: `Examples/Games/game_sprite_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game.setCameraZoom)

- **`game.setCameraZoom` (JavaScript backend only):** `game.setCameraZoom(z)` / `game.getCameraZoom()` scale world draws after the camera pan (default `1`; non-positive / non-finite → `1`; clamp `[0.05, 100]`). Sizes, radii, and stroke widths scale. `pushCamera` / `popCamera` stack pan and zoom. `screenToWorld` / `worldToScreen` / `getMouseWorldX` honor zoom (`getMouseX` stays canvas pixels). HUD: push, `setCamera(0, 0)`, `setCameraZoom(1)`, draw, pop. `createCanvas` resets zoom to `1`. Smoke: `Examples/Games/game_sprite_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game camera space / mouse edges)

- **Camera space and mouse edges (JavaScript backend only):** `game.pushCamera()` / `game.popCamera()` stack the current camera (HUD: push, `setCamera(0, 0)`, draw, pop; empty pop is a no-op; `createCanvas` clears the stack). `game.screenToWorld(x, y)` / `game.worldToScreen(x, y)` return `{ x, y }` in canvas pixels vs world. `game.getMouseWorldX()` / `game.getMouseWorldY()` are canvas mouse plus the current camera (`getMouseX` / `getTouches` stay canvas pixels). `game.wasMousePressed(button?)` / `game.wasMouseReleased(button?)` use the same update-only clock as `wasKeyPressed` (default button `0`; first touch still aliases button 0). Overlap / `sweepRect` stay pure numbers. Smoke: `Examples/Games/game_sprite_smoke.malda`, `Examples/Games/game_input_smoke.malda`. Showcase `malda_platform` HUD uses the camera stack; the player faces with `drawImageEx` `flipX`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game.drawImageEx)

- **`game.drawImageEx` (JavaScript backend only):** `game.drawImageEx(handle, x, y, options?)` draws an image (optional atlas `sx`/`sy`/`sw`/`sh`, dest `w`/`h`) with origin `ox`/`oy`, rotation `angle` (radians; canvas Y+ down so positive is clockwise), and `flipX`/`flipY` around that origin. Default origin is dest top-left, so `flipX` without `ox` draws to the left of `x`; in-place facing uses `ox = w / 2`. Unready handles no-op. Camera and `setAlpha` apply. `drawImage` / `drawImageRect` signatures unchanged. Not a sprite object. Smoke: `Examples/Games/game_sprite_smoke.malda`. Showcase `malda_platform` spins coins with it. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game.sweepRect)

- **`game.sweepRect` (JavaScript backend only):** `game.sweepRect(x, y, w, h, dx, dy, ox, oy, ow, oh)` returns `{ hit, t, nx, ny, x, y }` at the first contact along the motion delta. Miss: `hit` false, `t` 1, `x`/`y` at the end pose. Hit: `t` in `[0, 1]`, position at impact, `nx`/`ny` pointing out of the obstacle (canvas Y+ down: floor `ny = -1`). Zero/negative sizes miss. Positive-area overlap at the start is `t` 0 plus a minimum-translation normal. Surface contact with parallel motion is not a hit (axis-separated platformer walks work). Pure function: no canvas, no camera. Not a physics engine / tileset / swept circle. Smoke: `Examples/Games/game_collision_smoke.malda`. Showcase `malda_platform` uses axis-separated sweep instead of the 18px landing slop. Interpreter / C# transpile: n/a (`game-canvas`).

#### Clarified (PATCH — docs / tracking only)

- **G11–G15 2D plan specified:** [`docs/roadmap-games.md`](../roadmap-games.md) expands the ranked post-G10 slices from draft one-liners to full workstream contracts (calls, guardrails, smoke, files, ship order). G11–G15 later landed (see Unreleased MINOR rows). No Tier 0 semantic change.

- **Maldanoid rally polish:** `Examples/Games/maldanoid.malda` prefers the incoming velocity axis and ignores the last brick for a few ticks, serves near-vertical and builds speed on the paddle, pauses from serve, draws HP bars and shaped power-ups, and saves `{ high, bestCombo }`. No Tier 0 semantic change.

- **Maldanoid feel pass:** `Examples/Games/maldanoid.malda` now depenetrates after brick hits, caps the ball trail, punches `setCamera` with sparks, aims the serve from paddle/touch, follows the first touch, and draws pause/result panels. BGM decode errors stay off the playfield. Still primitive-draw. No Tier 0 semantic change.

- **Maldanoid uses the post-kit 2D loop:** `Examples/Games/maldanoid.malda` stays on the primitive-draw track (no sprites) but now calls `game.startFixed`, `overlapRect` / `overlapCircle`, `wasKeyPressed`, `getTouches` / gamepad helpers, G1 `drawLine` / `strokeRect` / `setAlpha`, and `game.save` / `load` for the high score. Bounce remains the minimal `game.start` loop. No Tier 0 semantic change.

- **Games kit G0–G9 landed:** [`docs/roadmap-games.md`](../roadmap-games.md) is no longer a forward plan. Status, architecture docs layout, `llms.txt`, and the games examples README now say G0–G9 shipped (2026-08-21). Remaining ideas sit in After G9 / non-goals. No Tier 0 semantic change.

#### Added (MINOR — fullstack game scores template)

- **G9 `malda new game --fullstack`:** flag on the G6 `game` template (alias `malda new game-fullstack`) emits one `.malda` with `@client()` canvas (`startFixed`, key edges, AABB, `game.save`/`load`) plus `@GET` / `@POST` `/api/scores` and `schema Score` / `validate("Score", …)`. Server list is in-memory (top 10). Next step is `malda compile app.malda --mode fullstack -o dist` then run the server with `MALDA_WEB_DIRECTORY` pointing at `dist/web`. `malda play` refuses fullstack sources. Host prompts / LLM NPCs stay README commentary. Docs: [`docs/start-here.md`](../start-here.md) path “Build a Browser Game”. Template: `Templates/game-fullstack/`.

#### Fixed (PATCH — RestServer JSON object returns)

- **Transpiled RestServer handlers** that return MALDA object literals now serialize as JSON objects. C# emit uses `Dictionary<string, object?>`; RestServer previously dropped that to HTTP `null`. HttpServer already converted dictionaries; both now share `WebRuntimeHelpers.ConvertTranspiledResultToRuntimeValue`. Needed for G9 `/api/health` and `/api/scores`.

#### Added (MINOR — JS three.* textures / glTF / look-at)

- **G8 `three.createTexture` / `three.loadGLTF` / `three.lookAt` (JavaScript backend only):** `createTexture(url)` returns a handle immediately (async decode; missing files stay unready). `createStandardMaterial` accepts `"map"` (texture handle) and leaves the map unset until ready. `loadGLTF(url)` returns a group you can `add` immediately; children appear when `modelIsReady(handle)` is true (JSON `.gltf` or `.glb`; failures stay unready). The runtime owns the loader (no extra host `<script>`). `lookAt(object, x, y, z)` requires `lookAt` on the three.js object. Orbit controls stay out. Example: `Examples/Games/three_textured.malda`. Interpreter / C# transpile: n/a (`three.*`).

#### Added (MINOR — JS game kit showcase)

- **G7 showcase `malda_platform`:** featured side-scroller that uses G1–G5 together (`loadImage` / `drawImageRect`, `setCamera`, `overlapRect`, `wasKeyPressed`, `audioPlaySample`, `startFixed`, `save`/`load`) and compiles `--mode js`. Bounce / Maldanoid / Maldadash stay. Example: `Examples/Games/malda_platform.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — `malda new game` / `malda play`)

- **G6 CLI scaffolding + preview:** `malda new game [directory]` is a third template beside `webapi` / `fullstack`. It emits `app.malda`, `index.html` (runtime then compiled script), `README.md`, and optional `assets/`. Next step: `malda play app.malda`. No `config/environments` and `--local-first` is ignored. `malda play <file.malda>` compiles `--mode js` into a sibling `.malda-play/` folder, copies `malda-js-runtime.js` and `assets/` when present, serves a host page, and prints a local URL (`--open` may launch a browser; Ctrl+C stops). PWA packaging remains `malda compile --mode pwa`. Interpreter / C# transpile: n/a (`game-canvas`). Docs: [`docs/start-here.md`](../start-here.md) path “Build a Browser Game”.

#### Added (MINOR — JS game fixed timestep + save)

- **G5 `game.startFixed` / `game.save` / `game.load` / `game.removeSave` (JavaScript backend only):** `startFixed(updateFn, renderFn?, tickMs?)` defaults `tickMs` to `1000 / 60`, accrues wall time, calls `update(tickMs)` zero or more times per rAF (max 5 catch-up, then drop remainder), then `render` once. Mutually exclusive with `game.start`. `save`/`load`/`removeSave` store JSON in origin-scoped `localStorage` under `malda.game.` (not files). Quota / missing storage / corrupt JSON: save no-ops, load returns `null`. Example: `Examples/Games/game_fixed_save_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game sample SFX)

- **G4 `game.audioPlaySample` / `game.audioStopSample` (JavaScript backend only):** overlapping WAV/OGG one-shots through the shared Web Audio graph. `audioPlaySample(url, volume?, options?)` decodes once per URL (`volume` default `1`, clamp `[0, 1]`; `{ loop: true }` repeats) and returns `null`. `audioStopSample(url?)` stops samples only — not the v1 HTML-audio track, pattern, or tones. Failed fetch/decode and empty URL no-op. Samples share the 32-node cap. Audio Spec v1 signatures unchanged. Example: `Examples/Games/game_audio_sample_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game collision helpers)

- **G3 `game.*` overlap queries (JavaScript backend only):** `game.overlapRect(x1, y1, w1, h1, x2, y2, w2, h2)` is inclusive AABB (touching edges count). `game.overlapCircle(x1, y1, r1, x2, y2, r2)`. `game.pointInRect` / `game.pointInCircle`. Width, height, or radius ≤ 0 → `false`. Pure functions: no canvas, no camera offset. Not swept AABB or physics. Example: `Examples/Games/game_collision_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — JS game input edges)

- **G2 `game.*` key edges, touches, and gamepad (JavaScript backend only):** `game.wasKeyPressed(key)` / `game.wasKeyReleased(key)` are true on the first `update` after key-down / key-up (same names as `isKeyDown`). `game.getTouches()` returns `[{ id, x, y }]` in canvas pixels. `game.isGamepadConnected(index?)`, `game.getGamepadAxis(index, axis)`, `game.isGamepadButtonDown(index, button)`, `game.wasGamepadButtonPressed(index, button)`. Edges are snapshotted at the start of `update` and are **false in `render`**. First touch still aliases mouse button 0. Missing Gamepad API → disconnected / axis `0`. `game.stop()` clears keys and button edges. Example: `Examples/Games/game_input_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`). `three.*` input is unchanged.

#### Added (MINOR — JS game sprites / camera)

- **G1 `game.*` images and camera (JavaScript backend only):** `game.loadImage(url)` returns a handle immediately (async decode; missing files stay unready and do not throw). `game.imageIsReady`, `game.drawImage`, `game.drawImageRect` blit bitmaps / atlas frames. `game.drawLine` / `game.strokeRect` / `game.setAlpha`. `game.setCamera` offsets world draws (`fillRect`, images, text, lines) and does **not** move `setPixel` / `blitPixels`. Example: `Examples/Games/game_sprite_smoke.malda`. Interpreter / C# transpile: n/a (`game-canvas`).

#### Added (MINOR — result/option bind)

- **`result.andThen` / `option.andThen`:** sequencing helpers beside `map`. `result.andThen(r, fn)` calls `fn(payload)` when `r` is `Ok` and returns that Result unchanged; `Err` skips `fn`. `fn` must return `Ok`/`Err` (a bare payload is an error — use `result.map`). Same contract on `option` with `Some`/`None`. Pipe-friendly: `parse(raw) |> result.andThen(validate)`. Interpreter, C# transpile, and JS agree. Conformance: `result-andthen-chain.malda`. Narrative: [`13-built-in-functions.html`](../../ReferenceManual/13-built-in-functions.html) §13.19.1.

#### Added (MINOR — optional api parameter types)

- **`api` method params:** optional `SchemaType` hints, same form as sum-type constructor payloads (`function add(a: number, b: number)`). Name-only remains valid and permissive. Declared types feed program JSON Schema (narrow the `args` union; always keep `string` for `"$alias"`) and coercion (`"2"` becomes a number only when the hint is `number`/`int`; a `string` hint keeps `"2"`). Prompt parameters stay name-only. Implementing `function` bodies stay untyped. Grammar: [`37-grammar.html`](../../ReferenceManual/37-grammar.html) `ApiMethodSig`; narrative: [`10-prompts.html`](../../ReferenceManual/10-prompts.html) §10.8. Example: `Examples/Prompts/api_program_calc.malda`.

#### Fixed (PATCH — interpreter task isolation)

- **Overlapping `async` + `sleep`:** hot-started user functions no longer share the interpreter environment, `this`, or execution/call/defer stacks. `var tA = async computeA(); var tB = async computeB();` when both callees `sleep` binds on the caller and keeps callee locals. `WrapCallAsTask` now wraps user-function `async` (not only builtins). Spec §11.1; example `Examples/Basics/async_all_example.malda`; tests `AsyncTaskIsolationTests`.

#### Fixed (PATCH — C# destructure temps)

- **Two destructuring bindings in one C# method:** the C# transpiler now suffixes `__destructureValue` / `__destructureArr` (and rest temps) so `var [a, b] = …;` followed by `var { name } = …;` compiles. JS already uniquified. Pair: `InterpretTranspilePairTests.Destructuring_SameStdout`.

#### Fixed (PATCH — program JSON argument types)

- **`program(Api)` / `runProgram`:** LLM program JSON no longer passes leftover objects or numeric strings through as api operands. The host flattens nested `{call,args}` (and TypeChat `@func`/`@args`/`@ref`/`@steps`), coerces `"2"` to a number, unwraps `{type,value}` wrappers, fills missing `@api` / `as` / `return`, then validates. Structured-output schema for `args` no longer includes `object` (that union made models emit wrappers). Leftover objects fail validation/repair instead of reaching `add`/`mul`. Example: `Examples/Prompts/api_program_calc.malda`. Narrative: [`ReferenceManual/10-prompts.html`](../../ReferenceManual/10-prompts.html) §10.8.

- **`program(Api)` call names / structured output:** unique aliases map onto declared methods (`add`/`+` → `_add` when that is the only add-like method), bare `t0` becomes `"$t0"`, and `response_format` rewrites `@api` → `api`, strips `x-malda-*`, and turns `type: [string, number, …]` into `anyOf` so OpenAI-compatible providers keep structured output instead of falling back to free-form JSON. The schema appendix example uses the real method names (including a leading underscore).

#### Added (MINOR — match case guards)

- **`case Pattern if expr:`** optional guard on `match` arms, same `if` word as `catch (e if …)`. Pattern binds first; a falsy guard skips the arm and tries the next case. Interpreter, C# transpile, and JS agree on boolean predicates. Under `--strict-types`, a guarded arm does not cover a variant or count as a catch-all. Conformance: `match-guard.malda`. Grammar: [`37-grammar.html`](../../ReferenceManual/37-grammar.html); narrative: [`08-control-structures.html`](../../ReferenceManual/08-control-structures.html).

#### Removed (MAJOR — function keyword aliases)

- **`fn` / `def`:** no longer tokenize as `function`. The parser rejects them with *`fn`/`def` is not a function keyword. Use `function`.* Previously accepted programs that used the aliases are now syntax errors. IDE no longer offers `fn`/`def` completions. Spec §3 / grammar `FunctionDecl` / reserved-word lists updated.

#### Added (MINOR — capability tokens)

- **L6:** namespaced helper `cap.fileRead(path)` / `cap.fileWrite(path)` / `cap.dirList(path)` mints an unforgeable capability token (`kind`, `path`). `cap.read` / `cap.write` / `cap.list` consume matching tokens only — strings and object literals are rejected, so a tool cannot invent a path. `cap.is(value, kind?)` and `cap.confine(token, relativePath)` inspect and attenuate. `io.readFile` / `io.writeFile` / `io.listDirectory` also accept a matching token. No flat `cap()` alias and no new keyword. Interpreter and C# transpile agree. JS: mint / `is` / `confine` only (file consume is host-only). Example: `Examples/Tools/capability_tokens.malda`. Plan: [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).

#### Added (MINOR — grounded values)

- **L5:** namespaced helper `grounded.wrap(value, citations?)` returns `{ value, citations, sourced }` with citations `{ source, id?, span? }`. No flat `grounded()` alias and no new keyword (v2 `grounded<T>` / match-visible kind stays gated). Opt-in GraphMemory ASK: `memory.ask(query, maxResults?, options?)` (or `query(..., { grounded: true })`) wraps hits with citations from `filePath` / `source` / `nodeId`. Interpreter and C# transpile agree. JS: `grounded.wrap` only (GraphMemory is host-only). Example: `Examples/Memory/grounded_ask.malda`. Plan: [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).

#### Added (MINOR — workflow call-graph determinism)

- **L4:** WF1001/WF1002 apply when a deny-listed built-in runs in a deterministic workflow section **even if nested in a helper**. IDE/LSP walks same-file `function` callees (bounded depth) outside `step` / `onReject`; imported or unknown callees are **WF1005 Info**, not a hard error. Interpreter and C# transpile agree (reuse in-workflow / in-step flags). JS: n/a (workflows are host-only). Not Temporal-style history comparison; durability remains single-writer SQLite ([`docs/workflows-ha.md`](../workflows-ha.md)). Example: `Examples/Workflows/determinism_helpers.malda`. Plan: [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).

#### Added (MINOR — resource budget decorator)

- **L3:** `@budget(tokens: N, tools: N, cost: N?)` beside `@within(ms)` on functions and prompts. Named keys only; unknown keys are errors under `--strict-types` (`malda-bounds`). Runtime aborts with a dedicated message when a bound trips. `tokens` is prompt+completion when the backend reports usage, otherwise a documented chars/4 best-effort count. `tools` is invocation count in that prompt/agent turn, not allow-list length. Optional `cost` when the backend exposes it. Interpreter and C# transpile agree. JS: n/a (prompts are host-only). `MALDA_AGENT_CONTEXT_BUDGET_TOKENS` remains a context-trim fallback for undeclared agents, not a second abort API. Example: `Examples/Prompts/prompt_budget.malda`. Plan: [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).

#### Added (MINOR — gather-then-extract prompts)

- **L2:** `gather: ["tool", …]` on a `prompt` with `-> Type` is Mode C in one declaration: a tool round, then a **fresh** typed prompt without tools (Mode A validate/repair). Plain `tools:` + `-> Type` stays Mode B (no silent two-call reinterpret). `gather:` requires `-> Type` (schema, sum type, or `program(Api)`) and cannot combine with `tools:`. Offline `prompt(...)` without `await` does not call the model. Example: `Examples/Prompts/prompt_tools_then_structured.malda`. Plan: [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).

#### Added (MINOR — primary constructors)

- **`class Name(params)`:** parameter list after the class name desugars to public fields plus a synthesized constructor. Body optional (`class Point(x, y);` or `{ methods }`). Cannot combine with `extends` or an explicit `function Name(...)`. Grammar: [`37-grammar.html`](../../ReferenceManual/37-grammar.html); narrative: [`11-classes-objects.html`](../../ReferenceManual/11-classes-objects.html) §10.11.

#### Added (MINOR — additive module syntax)

- **Selective imports:** `import { a, b } from "path.malda"` / `from package` — merge only named export-surface bindings; missing names error. Design: [`docs/selective-imports.md`](../selective-imports.md); example `Examples/Modules/selective_import.malda`.
- **`export type` / `export schema`:** same export surface as values; `export type T` includes constructors; selective import expands type↔ctors; IDE/transpile gate types/schemas when the module uses any `export`. Example: `Examples/Modules/export_type_schema.malda`.

#### Added (MINOR — schema / sum-type validate)

- **L1a:** `validate("Intent", value)` resolves sum-type names against the existing tagged `oneOf` schema. Schema fields may name a sum type (`intent: Intent` / `Intent[]`). Success still returns the original dict (no variant coercion). Exclusive names unchanged. Example: `Examples/Basics/schema_sumtype_validate.malda`. Plan: [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).
- **L1b:** optional types on variant constructor payloads: `type Intent = Search(query: string) | Buy(sku: string, qty: int)`. Name-only constructors remain valid. Generated JSON Schema uses those field types (primitives, `[]`, schema/sum names). Prompt parameters stay name-only. Example: `Examples/Basics/sumtype_typed_payloads.malda`.

#### Clarified (PATCH — docs / tracking only)

- **Closed `api` / `program(Api)` / `runProgram`:** already shipped (v0.1.50). `api Name { function m(params); }` plus `prompt … -> program(Name)` validates TypeChat-style JSON (`@api`, `steps[{call,args,as}]`, `return`); `runProgram` executes those steps with no further LLM calls. Interpreter and C# transpile agree. JS: n/a (prompts are host-only; JS transpile rejects `api`). Example: `Examples/Prompts/api_program_calc.malda`. Narrative: [`ReferenceManual/10-prompts.html`](../../ReferenceManual/10-prompts.html) §10.8.
- **`typeOf(variant)` / `typeOf(task)`:** already return `"variant"` / `"task"` (Tier 0 T0-096/T0-097); removed stale post-Final gap bullet. Overlapping `async` + `sleep` between `var` bindings is isolated (see Unreleased PATCH — interpreter task isolation).
- **Post-Final language constructs plan:** ranked workstreams L1–L6 (schema/sum-type unification, gather-then-extract prompts, `@budget`, workflow call-graph determinism, grounded values, capability tokens). Tracking only — no Tier 0 semantic change. See [`docs/roadmap-language-constructs.md`](../roadmap-language-constructs.md).
- **Trust plan:** ranked workstreams DT0–DT6 (strict compile as the ship boundary, transpile smoke, loud gotchas). DT6 landed: toolchain **1.0.0** ([`docs/releases/v1.0.0.md`](../releases/v1.0.0.md)). Tracking only — no Tier 0 semantic change. See [`docs/roadmap-trust.md`](../roadmap-trust.md).
- **Games platform plan:** ranked workstreams G0–G9 (JS-only `game.*` / `three.*` kit: sprites, input edges, overlap helpers, sample SFX, `malda play`, 3D assets, fullstack scores). **G0–G9 landed** (2026-08-21). Tracking only — no Tier 0 semantic change. See [`docs/roadmap-games.md`](../roadmap-games.md).

#### Clarified (PATCH — product / Tier-2 docs only; no Tier 0 semantic change)

- **A1 tools vs `response_format`:** exclusivity = no OpenAI `response_format` and no `MALDA_OUTPUT_SCHEMA` appendix when the prompt lists `tools:` (Mode B); `await` + `-> Type` still validates/repairs. Mode C is `gather:` + `-> Type` (one declaration). Supported modes A/B/C documented in [`docs/llm/malda-gotchas.md`](../llm/malda-gotchas.md), [`ReferenceManual/10-prompts.html`](../../ReferenceManual/10-prompts.html) §10.5, and `Examples/Prompts/prompt_tools_*.malda`.
- **DT2 compile gate / DT4 loud gotchas:** `malda compile --mode transpile` and `publish` run `StrictTypesAnalysis` (`Enabled`) and refuse emit on Errors; `--lenient-types` skips. `malda run` stays opt-in `--strict-types`. IDE/LSP `malda-interp` warns on plain `{ident}` strings outside prompt bodies. `parseJson` / `parseJSON` arity errors name the other builtin. Plan: [`docs/roadmap-trust.md`](../roadmap-trust.md). No Tier 0 semantic change.

### [1.0.0] — 2026-08-12 (Final)

**Status:** Final 1.0 declared 2026-08-12. Tier 0 conformance green on interpreter + C# (`scripts/run-tier0-conformance.ps1`: 316 passed, 0 failed). JavaScript Tier 0 remains a separate matrix subset and is **not** Final-gated.

#### Added (shipped under Draft; absorbed into Final without Tier 0 semantic change)

- **CI:** `scripts/verify-spec-parser-drift.ps1`, `scripts/verify-spec-guards.ps1`, `SpecParserDriftGuardTests`, `bitbucket-pipelines.yml` (Phase 2.4).
- **Phase 4.2:** Canonical `typeOf` tags (`int`, `bool`, `dict`, `variant`, `task`, …); `isTag()` with legacy alias matching; `Tier0TypeTags` — see [phase-4.2-type-tags.md](../planning/phase-4.2-type-tags.md).
- **Phase 4.3:** `malda run` / script execution flag `--strict-types`; unknown type-hint errors; non-exhaustive sum-type `match` errors (`malda-match`) — see [phase-4.3-strict-types.md](../planning/phase-4.3-strict-types.md).
- **Phase 4.4:** `result.*` and `option.*` stdlib (`map`, `unwrapOr`, tag tests); null-conditional `?.` / `?[]` — see [phase-4.4-result-option.md](../planning/phase-4.4-result-option.md).
- **Phase 4.5:** Tagged catch `catch (e if condition)` with ordered clause matching — see [phase-4.5-tagged-catch.md](../planning/phase-4.5-tagged-catch.md).

#### Deprecated (Release N = 2026-06 core distribution)

| Surface | Replacement | Removal target |
|---------|-------------|----------------|
| `typeOf` comparison to `"integer"` / `"boolean"` | `"int"` / `"bool"` or `isTag(x, "integer")` during window | Next **MAJOR** after deprecation release |
| Expecting `typeOf(dict)` → `"object"` | `"dict"` or `isTag(x, "dict")` | Same |

#### Final checklist (completed 2026-08-12) — Draft 1.0 → Final

- [x] Tier 0 conformance green on interpreter + C# (`scripts/run-tier0-conformance.ps1` / matrix thresholds) — verified 2026-08-12 (316 passed)
- [x] T1 operator + selected Tier-1 builtin return inference shipped (IDE analysis)
- [x] T2 IDE/LSP type Errors by default + opt-out (`malda.types.strict` / Desktop menu)
- [x] T3 nested schema resolve + IDE field diagnostics (`malda-schema`)
- [x] Remaining draft gaps below marked defer-post-Final with owner/version

Implementation plan: [`docs/roadmap-p0-types-impl.md`](../roadmap-p0-types-impl.md).

#### Known gaps (defer post-Final — do not block Final 1.0)

- Multi-backend product parity (agents/HTTP/workflows on JS) — **not Final-gated**; owner **maintainers**; Tier 0 JS tracked separately via the backend matrix.

#### Closed post-Final (already shipped at Final)

- `typeOf(variant)` / `typeOf(task)` return canonical kind tags `"variant"` / `"task"` (not `"unknown"`); Tier 0 T0-096 / T0-097. Constructor tags stay in `match`, not `typeOf`.
- Concurrent `async` + `sleep` between consecutive `var` bindings: interpreter per-task `InterpreterActivation` (Unreleased PATCH). See spec §11.1.

### [1.0.0-draft] — 2026-06-04 (Phase 3 modules)

#### Added (MINOR — additive)

- Keywords `import` and `export`; file and package import with isolated module environments.  
- Spec §14 and [phase-3-modules-design.md](../planning/phase-3-modules-design.md).  
- Grammar: `ImportStmt`, `ExportableDecl` in [37-grammar.html](../../ReferenceManual/37-grammar.html).

#### Implementation (Phase 3.2)

- `ModuleLoader.LoadFileModuleAsync`, `ModuleExports` filtering, `ImportStatement` in parser/interpreter.

### [1.0.0-draft] — 2026-06-04

**Status:** Historical Draft entry. Superseded by **[1.0.0] Final** (2026-08-12).

#### Added (normative documentation)

- Initial [malda-language-1.0.md](malda-language-1.0.md): value model, null, truthiness, `match`, sum types, `async`/`await`/`all`, actors, `typeOf`/`isNumber`, dictionary missing-key → `null`.  
- Expanded [37-grammar.html](../../ReferenceManual/37-grammar.html) (Phase 2.2).  
- This CHANGELOG and semver policy (Phase 2.3).

#### Implementation alignment (already shipped in toolchain)

- **Pack isolation (2026-06-03):** optional vertical-pack symbols removed from `BuiltInRegistry`. Spec: out of Tier 0.  
- **Phase 1.1:** optional-pack bootstrap auto-globals removed from core.  
- **Phase 1.2:** `math`, `str`, `io` namespaces; flat globals deprecated (one-release policy).  
- **Interpreter:** `WrapCallAsTask` for `async userFn()` environment binding (2026-06-04).

#### P0 readiness notes (2026-08-12) — types / schema (landed before Final)

- **Call-site checking:** IDE/LSP default elevates type mismatches to **Error** (`StrictTypesOptions.Default` / `malda.types.strict`); covers literals, hinted ids, `new`, call `-> T` (same unit + imports), operators (when both sides inferable), and selected Tier-1 builtin returns (`math` / `str` / `io`). CLI `--strict-types` remains explicit and also enables match/`@pure`/bounds/const.  
- **Nested schemas:** field types may name other schemas (`Other` / `Other[]`); unknown field types and cycles error on resolve; IDE `malda-schema` diagnostics on unknown field types; import + `validate` covered by tests.  
- **Workflow (minimal):** WF1001 denies `now` / `random*` / `randn` / `sleep`; WF1002 denies filesystem/process/HTTP built-ins outside `step`; IDE/LSP static WF1001/WF1002 on direct calls; durability remains single-box SQLite + fixed deny-list (not Temporal replay detection).

### Pre-spec baseline (reference only)

| Date | Event | Spec impact |
|------|--------|-------------|
| 2026-06-04 | Phase 0 inventory + Tier 0 test skeleton | Informed Draft 1.0 |
| 2026-06-04 | Phase 1 clean core DoD | Reinforced Tier 0 / Tier 1 boundary |
| 2026-06-03 | Optional vertical packs moved out of core registry | Tier 2 split |

---

## Revision history (this file)

| Date | Change |
|------|--------|
| 2026-10-15 | Tooling: `malda lint` (`ML0000`–`ML0013`), also in `malda-lsp` diagnostics (I6) |
| 2026-10-15 | Tooling: `malda fmt` formatter, also behind LSP and Desktop IDE formatting (I3) |
| 2026-10-15 | PATCH: JavaScript compile pre-check `JS0001`–`JS0013` (I4) |
| 2026-09-24 | MINOR: host classes `Dense` / `Sequential` and `nn.sequential` (fixed dense stack, online SGD; no tape, no Adam) |
| 2026-09-06 | MINOR: `executePlan` `step.out` + `fixture` typed outputs (`evalPrompt` coerce path) |
| 2026-09-06 | MINOR: sum-type constructor namespaces (`Result.Ok`); clash diagnostic; `import { T }` no longer flattens constructors |
| 2026-09-05 | PATCH: HTTP ship traces (`HttpTraceParityTests`) for `Templates/webapi` `/api/health`; RestServer `start()` + `use()` options now match C# transpile |
| 2026-09-05 | PATCH: ship-contract registry + interpret/transpile exit identity; interpreter `result.map` wraps like C#/JS |
| 2026-06-04 | Initial CHANGELOG and semver policy (Phase 2.3) |
| 2026-06-04 | Phase 2.4: parser/spec drift CI script and Bitbucket pipeline |
| 2026-08-12 | P0 readiness notes: call-site return hints, nested schemas, WF1001 aliases |
| 2026-08-12 | Final checklist + T1/T2/T3 type maturity updates; link `roadmap-p0-types-impl.md` |
| 2026-08-12 | Declared **Final 1.0**; Tier 0 green (316); post-Final gaps owned (maintainers) |
| 2026-08-12 | A1: tools vs `response_format` Modes A/B/C clarified (PATCH docs; Unreleased) |
| 2026-08-14 | Link post-Final language constructs plan (`docs/roadmap-language-constructs.md`; PATCH docs) |
| 2026-08-15 | Trust plan (`docs/roadmap-trust.md`; PATCH docs). Toolchain 1.0 gated on DT2-B + DT3. |
| 2026-08-15 | MAJOR: `fn` / `def` removed; only `function` remains |
| 2026-08-14 | L1a: `validate` + nested schema fields resolve sum-type names (MINOR) |
| 2026-08-14 | L1b: optional constructor payload types in JSON Schema emit (MINOR) |
| 2026-08-21 | PATCH: overlapping `async` + `sleep` interpreter task isolation |
| 2026-08-21 | Games platform plan (`docs/roadmap-games.md`; PATCH docs). G0 only. |
| 2026-08-22 | Games kit G0–G9 marked landed (`docs/roadmap-games.md`; PATCH docs). |
| 2026-08-22 | PATCH: Maldanoid example adopts G1/G2/G3/G5 helpers (`startFixed`, overlap, input edges, save/load) |
| 2026-08-22 | PATCH: Maldanoid feel pass (depenetration, sparks, serve aim, result panels) |
| 2026-08-25 | MINOR: `asVariant(typeName, value)` coerces tagged dicts to sum-type variants |
| 2026-08-26 | MINOR: Mode B sends `response_format` with tools (retry/remember if rejected) |
| 2026-08-27 | MINOR: `malda new agent` cap-confined tool scaffold |
| 2026-08-27 | MINOR: `evalPrompt(prompt, fixture)` offline PromptInstance harness |
| 2026-09-01 | MINOR: `@MCPTool` / `@Tool` host-validates attached-schema args; `MCPServer.callTool` |
| 2026-08-31 | MINOR: `@MCPTool` / `@Tool` third argument accepts a MALDA schema name |
| 2026-08-28 | PATCH: `program(Api)` few-shots + `runProgram` in a durable `step` |
| 2026-08-21 | MINOR: JS `game.loadImage` / camera / draw extras (G1) |
| 2026-08-21 | MINOR: JS `game.wasKeyPressed` / touches / gamepad (G2) |
| 2026-08-21 | MINOR: JS `game.overlapRect` / circle / point queries (G3) |
| 2026-08-21 | MINOR: JS `game.audioPlaySample` / `audioStopSample` (G4) |
| 2026-08-21 | MINOR: JS `game.startFixed` / `save` / `load` / `removeSave` (G5) |
| 2026-08-21 | MINOR: `malda new game` / `malda play` JS preview (G6) |
| 2026-08-21 | MINOR: JS game kit showcase `malda_platform` (G7) |
| 2026-08-21 | MINOR: JS `three.createTexture` / `loadGLTF` / `lookAt` (G8) |
| 2026-08-25 | MINOR: JS `game.sweepRect` swept AABB helper |
| 2026-08-25 | MINOR: JS `game.drawImageEx` flip / rotate / origin blit |
| 2026-08-25 | MINOR: JS camera space / `wasMousePressed` / `pushCamera` |
| 2026-08-25 | MINOR: JS `game.setCameraZoom` world-draw scale |
| 2026-08-25 | MINOR: JS `game.sweepRects` multi-obstacle sweep (G11) |
| 2026-08-25 | MINOR: JS `game.followCamera` follow clamp (G12) |
| 2026-08-25 | MINOR: JS `audioPlaySample` pan / playbackRate (G13) |
| 2026-08-25 | MINOR: JS `wasGamepadButtonReleased` / axis deadzone (G14) |
| 2026-08-25 | MINOR: `malda new game` uses `startFixed` (G15) |
| 2026-08-27 | MINOR: JS `game.setBlend` / `drawImageEx` tint / `tintFill` (G16) |
| 2026-08-27 | MINOR: JS `game.drawTiles` / `tileAt` / `sweepTiles` (G17) |
| 2026-09-20 | MINOR: neural-nets kit — `math.dot` / `matmul` / `transpose` / `relu` / `sigmoid` / `tanh` / `mse`; host `OnnxModel` inspect+forward (`docs/roadmap-neural.md`) |
| 2026-09-23 | MINOR: `nn.*` groups activations, local derivatives, `dense` / `denseBackward`, `mseGrad`, `softmaxGrad`. `relu`, `mse`, and `crossEntropyFromLogits` are only on `nn`. `math.sigmoid` / `tanh` / `softmax` stay |
