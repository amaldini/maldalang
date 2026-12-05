# MALDA syntax pack (for writing programs)

*Applies to: MALDA 1.0.54*

Compact rules for generating correct `.malda`. Prefer this over scraping HTML manuals.

## Style preferences

- Use **`function`**. `fn` and `def` are syntax errors (removed aliases).
- Call standard-library functions through their **namespace**: `math.sqrt(16)`, `str.upper(s)`, `io.print(x)`.
- Statements end with **`;`**. The one optional case is a `match { }` **statement**, whose
  trailing `;` may be omitted (`match expr { ... }` or `match expr { ... };`). A `match`
  used as an **expression** is part of a larger statement and still needs that statement's
  `;`. In `case NAME:`, a declared variant constructor matches that tag; an in-scope
  `const` compares with `==` (no bind); any other identifier binds (catch-all).
- Blocks use `{ }` like C-family languages.
- Dynamic typing; optional type hints exist (`: Type`) but are not required for most examples.
  Under `--strict-types` (and as IDE Warnings otherwise), mismatches include call results
  when the callee declares `-> T`. Schema fields may nest other schema names (`address: Address`
  / `Tag[]`) or a declared **sum type** (`intent: Intent`); unknown field types error on
  resolve (they are not silently `string`). `validate("Intent", dict)` checks the tagged
  JSON shape and returns the original dict — it does not coerce to a variant. Use
  `asVariant("Intent", dict)` when you need `match` without `await prompt … -> Intent`.
- **Prompt parameters are name-only** — write `prompt greet(name) { ... }`, never `prompt greet(name: string)`.
- Prompt `-> ReturnType` is **not** static typing. Three supported modes:
  - **A Structured** — `await` + `-> Type` + **no `gather:`**: resolve JSON Schema, append
    `MALDA_OUTPUT_SCHEMA` appendix, send OpenAI-compatible `response_format`, then
    validate/repair (≤3). In-process GGUF (LLamaSharp) also applies a GBNF grammar from
    the same schema so local sampling cannot leave the contract. Example: `Examples/Prompts/schema_prompt_structured.malda`.
  - **B Tools** — prompt body lists `tools: [...]` (one call, not two). Same appendix +
    `response_format` as Mode A. If the backend rejects tools+`json_schema`, retry once
    without format (keep tools). Example: `Examples/Prompts/prompt_tools_mode.malda`.
  - **C Gather-then-extract** — `gather: ["read_file", …]` + `-> Type` on one prompt:
    tool round, then a fresh typed prompt without tools (Mode A). Offline without
    `await` does not call the model. Example: `Examples/Prompts/prompt_tools_then_structured.malda`.
    `gather:` cannot combine with `tools:` and requires `-> Type`.
  Bounds: `@within(ms)` is wall-clock; `@budget(tokens: N, tools: N, cost: N?)` aborts when a
  resource bound trips (`tools` = invocations, not allow-list length). Env
  `MALDA_AGENT_CONTEXT_BUDGET_TOKENS` only trims undeclared agent context.
  GraphMemory citations are a wrapper, not a keyword: `grounded.wrap(value, citations?)`
  returns `{ value, citations, sourced }` (`citations` = `{ source, id?, span? }`).
  Opt-in ASK: `memory.ask(q, n?, options?)` or `query(..., { grounded: true })`.
  No flat `grounded()` alias. Example: `Examples/Memory/grounded_ask.malda`.
  Multi-agent teams are data, not a keyword: `agents.define(spec, client?)` and
  `agents.team(specs, topology, client?)`. Topology is a `graph directed` whose extra
  edge keys (`rel`, `contract`) become relations. Allowed `rel`: `handoff`, `delegate`,
  `review`, `consult`, `reject`. Spec `kind` selects the class: `Agent` (default),
  `CodingAgent`, `GitAgent`, `HumanAgent`, `DevAgent`, `MALDACodingAgent`. Optional
  `workingDirectory` on specialized kinds; `includeSymbols` / `readOnly` /
  `prdAuthorOnly` on `DevAgent` only. `workingDirectory` is a string prefix on
  bundled file tools, not a `cap.*` token. Constructors do not accept tokens.
  `policy { }` does not gate those default string-path tools. Least privilege:
  `new Agent` + factories / `@Tool` + `cap.confine`. `readOnly` is `DevAgent` only.
  `team.handoff` / `team.review` / `team.reject` / `team.consult`
  `(from, to, payload, think?)` allow only a declared edge whose `rel` matches the
  method and `validate`s `contract` when set. `true` / `{ think: true }` then calls
  `to.think(payload)` (object payloads become JSON). Default is validate-only.
  Review returns `{ ok, approved, data }` (`{ approved: false }` stays offline);
  reject returns `{ ok, rejected, data }`; consult returns `{ ok, data }` (one-shot
  ask, does not transfer the plan). `executePlan(plan, team)` requires
  each step to name `role` (or `agent`); a `dependsOn` hop between different roles
  must match a declared relation. Dependent steps receive prior outputs in the think
  prompt; the step result includes that hop's `rel`. A `reject` hop runs only when
  the predecessor is not approved; other hops run only when it is approved
  (`step.approved` or JSON output; default true). `step.out` names a schema,
  sum type, or `program(Api)`: think JSON (or `step.fixture`) is coerced like
  `await prompt … -> Type` / `evalPrompt`. Failed extract fails the step and
  skips dependents. Unknown `out` fails the plan before `think()`.
  `plan.think: false` skips `think()` (typed steps then need `fixture`).
  `decomposeTask(instruction, client?, team?)` (or
  `team.decompose`) lists the roster in the prompt and checks those hops. No flat
  `agents()` / `define()` / `team()` alias. Construction does not auto-download a
  local model. JavaScript: n/a (host-only).
  Examples: `Examples/Agents/agent_team_graph.malda`, `Examples/Agents/agent_team_kinds.malda`,
  `Examples/Agents/agent_team_plan.malda`, `Examples/Agents/agent_team_handoff_run.malda`,
  `Examples/Agents/agent_team_review.malda`, `Examples/Agents/agent_team_plan_verdict.malda`,
  `Examples/Agents/agent_team_consult.malda`, `Examples/Agents/agent_team_plan_out.malda`.
  Few-shots: `docs/llm/few-shot/34_agents_team.malda`, `docs/llm/few-shot/35_agents_kind.malda`,
  `docs/llm/few-shot/36_agents_plan.malda`, `docs/llm/few-shot/37_agents_handoff_think.malda`,
  `docs/llm/few-shot/38_agents_review_reject.malda`, `docs/llm/few-shot/39_agents_plan_verdict.malda`,
  `docs/llm/few-shot/40_agents_consult.malda`, `docs/llm/few-shot/41_agents_plan_out.malda`.
  Inference harness: the host program. Per role it sets the client, `kind`, `tools`,
  and memory (`memoryScope`, or `enableMemory` / `useMemory`). Routing stays in ordinary
  functions. `tierFor` sends a `Low` draft to the open client and a `High` draft to the
  closed client. A failed open `-> Patch` escalates once to the closed client. The closed
  client also sits on the `review` edge and returns a short verdict. Quote the pull request
  from those tiers (`open` price 0, `closed` a constant). Offline: null clients,
  `evalPrompt` (one prompt; the fixture check is not the harness), `think: false`.
  The golden uses default `Agent` members, with no tools and no memory; `kind`, `tools`,
  and `memoryScope` are spec fields (19.17.1). Example:
  `Examples/Agents/inference_harness.malda`. Few-shot: `docs/llm/few-shot/49_inference_harness.malda`.
  File / HTTP / MCP / shell tools that should not invent a path, URL, tool name, or
  argv take a capability token, not a string: `cap.fileRead("notes.md")` then
  `cap.read(token)`; `cap.httpGet("https://example.com")` then `cap.fetch`;
  `cap.mcpCall("local", "add")` then `cap.invoke`; `cap.shell("git")` then `cap.run`.
  `cap.read({ kind, path })` throws. `@effects("io")` stays a name allow-list. No
  flat `cap()` alias. The model must not pass a token (JSON cannot round-trip one).
  Host-mint a root and `cap.confine` a relative path / URL / tool / extra argv from
  tool args. Scaffold: `malda new agent`.
  `new CodingAgent(...)` / `kind: "CodingAgent"` does not take `cap.*`; bundled
  `run_command` is created without `cap.shell`. See specialized kinds in
  `ReferenceManual/19-agent-orchestration.html`.
  Examples: `Examples/Tools/capability_tokens.malda`,
  `Examples/Tools/capability_http_mcp_shell.malda`.
  Few-shots: `docs/llm/few-shot/26_tool_cap_read.malda`,
  `docs/llm/few-shot/42_cap_http_mcp_shell.malda`.
  `@MCPTool("name", "desc", schema?, outputSchema?)` / `@Tool(...)` optional third
  argument is a registered schema or sum-type name (`"AddArgs"` or `AddArgs`), a JSON
  schema object string, or omitted (all parameters advertised as strings, no host check).
  `@MCPTool` optional fourth argument is an output schema, same resolution rules.
  Omitting it does not advertise `outputSchema`. An attached input schema is enforced
  on `MCPServer.callTool`, MCP `tools/call`, `tool.execute`, and agent invoke — same
  rules as `validate()`. No `@effects` sets `readOnlyHint`; an effect that leaves the
  host (`io`, `http`, `shell`, …) sets `openWorldHint`. `destructiveHint` is not set.
  `new MCPServer().getTools()` returns `{ name, description, inputSchema }` and, when
  present, `outputSchema` and `annotations`, without starting STDIO.
  Example: `Examples/MCP/mcp_schema_tool.malda`, `Examples/MCP/mcp_output_schema.malda`.
  Few-shots: `docs/llm/few-shot/31_mcptool_schema.malda`, `32_mcptool_validate.malda`,
  `50_mcptool_output.malda`.
  Without `await`, you get a `PromptInstance` (schema attached when resolvable and no
  `gather:`). `evalPrompt(instance, fixture)` (or `instance.eval(fixture)`) runs the same
  extract / validate / coerce path as `await` on a dict or LLM-shaped JSON string — no
  model, no repair loop. Success `data` for a sum type is a variant. Example:
  `Examples/Prompts/eval_prompt.malda`. Few-shot: `docs/llm/few-shot/27_eval_prompt.malda`.
  Optional `attachments:` on the prompt body is additive (`user`/`system` stay strings).
  Each item is `{ kind: "image"|"pdf", path }` or `{ kind: "image", url }` (http/https,
  no host fetch). Kind may be omitted when the extension is `.png`/`.jpg`/`.jpeg`/`.webp`/`.gif`/`.pdf`.
  Path may be a string or `cap.fileRead` token. Constructing the instance does not read bytes;
  `await` / `runPrompt` / `think` encode OpenAI content parts on HTTP clients. In-process GGUF
  throws. Max 8 items, 10 MB each. Example: `Examples/Prompts/multimodal_attachments.malda`.
  Few-shot: `docs/llm/few-shot/30_prompt_attachments.malda`.
  Prefer a `schema Name { … }` for structured objects, or a **sum type**
  (`type Intent = Search(query: string) | Buy(sku: string, qty: int)`) when the model must pick one of several
  shapes — success yields a real variant for `match`. Constructor payload types are optional;
  name-only (`Search(query)`) stays a permissive JSON field. Call constructors as `Ok(1)` or
  `Result.Ok(1)` (the type name is a namespace). Shared constructor tags warn (`malda-types`);
  prefer `r.Ok` / unique names. `import { Result }` binds `Result`, not `Ok`. Sum-type JSON wire shape:
  `{ "tag": "Buy", "sku": "...", "qty": 2 }` (tag = constructor name; payload fields
  use the constructor parameter names). For closed call plans use
  `api Calc { function add(a: number, b: number); }` with `prompt p(...) -> program(Calc)` then
  `runProgram(prog)` — deterministic, no tool loop (interpreter and C# transpile; not JS). Program JSON:
  `{ "@api":"Calc", "steps":[{"call":"add","args":[2,3],"as":"t0"}], "return":"$t0" }`.
  Args must be JSON numbers (not `"2"`) or `"$alias"`; nested `{call,args}`, TypeChat `@func`/`@ref`,
  and `{type,value}` wrappers are flattened/coerced. Unique call aliases (`add` → `_add`, `+` → add)
  and bare `t0` (without `$`) are resolved. Leftover objects in args are rejected.
  `await` sends `response_format` (and GBNF on in-process GGUF); fixture-test with
  `evalPrompt(solve(expr), fixture)` then `runProgram(checked.data)`. Few-shot:
  `docs/llm/few-shot/28_api_program_prompt.malda`. For a durable agent, produce the plan
  **before** `startWorkflow` and execute with `step result = runProgram(prog);` (a `step`
  RHS is a single call). Do not `await` in the workflow body — replay would re-prompt.
  Few-shot: `docs/llm/few-shot/29_runprogram_in_step.malda`. Example:
  `Examples/Workflows/runprogram_in_step.malda`.
- After generating a file, run **`malda check path.malda --json`** before `malda path.malda`.
  It does not execute: parse + IDE diagnostics (parser, types, schema names, interpolation).
  `ok: false` means fix `diagnostics[]` (1-based `line`/`column`) and check again.
- Interpolate with a **`$`-prefixed** string: `$"total: {n}"`, `$"{a} of {b}"`. The braces
  take any expression (`{n * 2}`, `{math.sqrt(x)}`, `{items[0]}`), and `$` strings compose
  with `AnsiConsole` markup. A plain string does **not** interpolate — `"total: {n}"` prints
  the literal `{n}`. Prompt bodies interpolate without the `$`. Concatenation (`+ string(x)`)
  still works when you prefer it.

## Which spelling to use for standard-library calls

Most stdlib functions answer to three names. They all run, but only one is current:

```malda
io.print(math.sqrt(16));      // preferred: namespaced
io.print(Math.sqrt(16));      // deprecated module alias (capital M)
io.print(sqrt(16));           // deprecated flat alias
```

The language server emits a `malda-style` warning on the last two — *Prefer 'math.sqrt(...)'
instead of 'sqrt(...)' (deprecated flat alias)* — so code written with them arrives with
warnings attached. Use `math.`, `str.`, `io.`, and `nn.` in new code; `malda lint --fix <file|dir>`
rewrites existing flat calls (it skips names the program declares itself). The `few-shot/`
snippets, `Examples/` (CI keeps it `malda fmt`-clean with no fixable flat alias), and the
Reference Manual first-contact pages (Home Quick Start, §1.7, §32.0–32.8) model that preferred
style. Later manual chapters still use flat
spellings in many places; read those as equivalent, do not copy the style.

Which names are namespaced is listed in the `call` column of
[`malda-builtins.tsv`](malda-builtins.tsv). Names that never had a namespace — `parseJSON`,
`toJSON`, `sleep`, `range`, `exit` — are written bare.

Built-ins resolve **last**: a `function`, `var`, parameter, or import you name `zeros` / `max` /
`clamp` shadows the flat built-in wherever it is in scope (all backends). `math.zeros(…)` is
always the built-in. A class method does not shadow — call it as `this.abs(x)`.

## Core constructs

```malda
io.print("Hello");

var x = 10;
var name = "Ada";
const MAX = 3;            // binding cannot be reassigned
const BUY;                // same as const BUY = "BUY";
const SELL, EURUSD;       // each name becomes that string
var items = [1, 2, 3];
items.append(4);          // member-style method — NOT a free function, and there is no `arr` namespace
var last = items.pop();   // remove last;  items.shift() removes first
var unique = items.except([1]);  // new array without values that appear in the argument
var first = items[0];
var n = items.length;     // property, not a call: items.length() is an error
                          // str.length(items) also works
var person = { "name": "Ada", "age": 36 };
person.age = 37;

if (x > 5) {
    io.print("big");
} else {
    io.print("small");
}

while (x > 0) {
    x = x - 1;
    if (x == 5) { continue; }
    if (x == 0) { break; }
}

for (var i = 0; i < 3; i = i + 1) {
    io.print(i);
}

foreach (var item in items) {
    io.print(item);
}

function add(a, b) {
    return a + b;
}

if (true) {
    var factor = 3;
    function scale(n) {
        return n * factor;
    }
    factor = 4;
    io.print(scale(2));
}

var double = (n) => n * 2;
var triple = function(n) { return n * 3; };   // anonymous function = (n) => { return n * 3; }
var nums = [1, 2, 3,];                         // one trailing comma is fine in [], {}, dict {}, calls, params
```

`if`, `while`, `&&`, `||`, and `not` treat only `null` and `false` as falsy. `0`, `0.0`, `""`, and `[]` are truthy. Write `n != 0` when zero should fail the condition.

## Classes

```malda
class Counter {
    var value = 0;

    function Counter() {
    }

    function inc() {
        this.value = this.value + 1;
        return this.value;
    }
}

var c = new Counter();
io.print(c.inc());
```

A parameter list after the class name is a primary constructor: each parameter becomes a public field, and `new Name(...)` assigns them. The body is optional (`class Point(x, y);`) and may add methods, including a brace-less first method (`class Point(x, y) function total() this.x + this.y;`). Do not mix this form with `extends` or with an explicit `function Point(...)`. `toJSON` dumps those public fields (and other public instance fields); `parseJSON` returns a dict, not a class instance. Inside methods, a bare name is a local or parameter first, then a field of `this` (or a static field), then an enclosing `var`. An outer `var x` does not shadow a field `x`; use a parameter or a renamed global if you meant the outer binding. `this.x` is still required when a parameter shadows the field.

```malda
class Point(x, y) function total() this.x + this.y;
var p = new Point(3, 4);
io.print(p.total());
```

A later `class Name { … }` with the same name **augments** the original class (appends members). Do not use a primary constructor, change `extends`, or repeat a member name on the later declaration. Methods share the compact function body (`function total() this.x + this.y;`). A single added method can omit the class braces: `class Point function total() this.x + this.y;`. The same merge applies across REPL entries in one session.

```malda
class Point(x, y);
class Point { function total() this.x + this.y; }
class Point function doubled() this.x * 2;
io.print(new Point(3, 4).total());
io.print(new Point(3, 4).doubled());
```

## Prompts (AI)

```malda
prompt greet(name) {
    user: "Hello, {name}!"
}

var g = greet("Ada");
io.print(g.user);
```

## Persistent store and browser files

`io.storeGet(key, fallback?)` / `io.storeSet(key, value)` / `io.storeRemove(key)` / `io.storeKeys()` keep
values across runs on every backend. `io.openFile` / `io.saveFile` / `io.downloadFile` / `io.onFileDrop` are
browser-only (`--mode js`).

```malda
var draft = io.storeGet("notes.draft", { "text": "" });
io.storeSet("notes.draft", { "text": draft["text"] + "!" });
```

## Actors (concurrency)

Actor handlers do not see the `io` / `math` / `str` namespaces — use the flat `print`
alias inside `on` handlers. Outside the actor, prefer `io.print`.

```malda
actor Counter {
    var count = 0;

    on increment() {
        count = count + 1;
    }

    on get() {
        print(count);
    }
}

var a = spawn Counter();
sleep(100);
send a.increment();
send a.get();
sleep(500);
```

Prefer `sleep(...)` for timing in examples/tests (not busy-wait loops). Copy actor patterns from `Examples/Actors/`.

`@worker()` before `actor` runs it off the main thread (a Web Worker on `--mode js`, a thread
elsewhere). Arguments and replies are copied; `buf.transfer(b)` moves a buffer. The worker may use
the program's functions, classes and consts, not its top-level `var`s:

```malda
@worker()
actor Crunch {
    on sum(values) {
        var total = 0;
        for (var v in values) { total = total + v; }
        reply(total);
    }
}

actor Page {
    on start() {
        var crunch = spawn Crunch();
        send crunch.sum([1, 2, 3]) then (total) { io.print(total); };
    }
}
```

## Web / REST (server)

```malda
@GET("/api/health")
function health() {
    return parseJSON("{\"ok\": true}");
}
```

Decorators like `@GET`, `@POST`, `@PAGE` attach to **function** declarations.

Prefer a single listener for UI + API: construct `new RestServer()` (no port), then
`http.mount(api)` on an `HttpServer` that owns the port. Call `http.enableSession(secret)`
(and optionally `http.enableCsrf(secret)`) before `start`. Session data is on `req.session`
(`get` / `set` / `flash` / `getFlash`). For HTML forms use `csrfField`, `bindForm`,
`formErrors`, and `pageLayout` (or `ui.layout` for richer pages). Server-driven component
trees use `ui.*` with signature `ui.control(props, children?, key?)` — no JSX; see
`few-shot/19_ui_tree.malda` and `ReferenceManual/26-web-ui.html`. Background work that is
not a durable workflow uses `enqueueJob` / `claimJob` / `completeJob` / `failJob` against
`./.malda/jobs.db` (override with `MALDA_JOBS_CONNECTION`). Durable `workflow` bodies outside `step` refuse deny-listed built-ins
(`now`, `sleep`, `writeFile`, …) as `WF1001`/`WF1002` **including through same-file helpers**;
imported/unknown callees are `WF1005` Info. See `Examples/Workflows/determinism_helpers.malda`.
See `Examples/Web/auth_cookie_login.malda` and
`docs/tutorials/fullstack-sessions-auth.md`.

## Modules (`import` / `export` vs `include`)

```malda
// File module: isolated env; only `export` bindings merge into the importer.
// Modules still see math / str / io (stdlib is the enclosing environment).
import "helpers/math_lib.malda";
io.print(addOne(41));

// Selective: merge only named exports (error if missing / not exported).
import { add, VERSION } from "helpers/math_lib.malda";

// include splices source into the host (shared globals). Prefer import when the
// library is self-contained; keep include for host-contract helpers that assign
// importer globals (e.g. UI_LANG = …).
```

See `Examples/Modules/selective_import.malda`, `Examples/Basics/modules_import.malda`, and `Examples/Basics/modules_include.malda`.

JavaScript modules (`--mode js` only; the interpreter and C# transpile stop with an error):

```malda
import js THREE = "three";                    // module namespace (npm name, "./file.mjs", URL)
import js { Vector3 } from "three";          // named exports
import js global document, window;          // globalThis properties (missing -> null)

var v = new THREE.Vector3(1, 2, 3);           // `new` takes a dotted path
var response = await window.fetch("/data.json");   // await any JS Promise; a rejection is catchable
document.body.addEventListener("click", e => io.print(e.clientX));   // MALDA functions are JS callbacks
```

`js` / `global` are contextual (`import js;` is a package import). Relative specifiers resolve
against the compiled `.js` file: keep local modules under `assets/` and import
`"./assets/lib.mjs"` so `malda play`, `malda compile` next to the source, and
`malda test --target js` all find them. CommonJS `module.exports` is `NAME.default`.

Numeric buffers (every backend): `var g = buf.float64(n);` then `g[i]`, `g[i] = v`, `g.length`,
`for (var x in g)`; fixed length, out-of-range write is an error, no array methods
(`buf.toArray(g)`). Binary: `buf.bytes(n)`, `buf.readAt(b, offset, "uint32")`,
`buf.writeAt(b, offset, "float32", v)` (little-endian), `buf.fromUtf8` / `toUtf8` / `toBase64`.
Prefer buffers for numeric loops compiled to JavaScript: they run as typed arrays.

To call MALDA from JavaScript, compile with `--mode esm`: the `.mjs` exports the `export`-marked
declarations (all top-level ones when the file has no `export`) and runs top-level code on import.

Tooling treats the quoted path as a file reference: **F12 / `textDocument/definition` on `include "lib.malda";` or `import "lib.malda";` jumps to that file**, and the Outline lists the modules a file pulls in. A missing target is a `malda-import` **warning** in `malda check --json` / the IDE (the program still fails at run time), so check that field rather than assuming an unresolved `import` was quiet.

## Null-safe boundaries

- `obj?.field` / `arr?[i]` — null-conditional member / index (yields `null` when the
  receiver is `null`).
- `a ?? b` — null coalescing: use `b` only when `a` is `null` (keeps `0` / `false` / `""`).
- `str.text(v)` — coerce to string; `null` → `""` (unlike `string(null)` → `"null"`).
- `str.trimText(v)` — `str.trim(str.text(v))`.
- `io.getEnvOr(name, default?)` — never `null`; default is `""` when omitted.

Prefer `str.trimText(response?.content)` over nested `if (response != null) { if (response.content != null) … }`.

## Common mistakes (avoid)

| Wrong / JS-like | MALDA |
|-----------------|--------|
| `let x = 1` | `var x = 1` (use `const x = 1` only when the binding must not be reassigned) |
| `const BUY = "BUY"` | `const BUY;` when the string equals the name; `const BUY, SELL;` for a list |
| `var BUY;` expecting `"BUY"` | `const BUY;` — only bare `const` is name-as-string; `var` still needs `=` |
| `function f(x: number)` on prompts | `prompt f(x)` name-only. Constructor payloads may use `Buy(sku: string)` and `api` methods may use `add(a: number)` — that is not prompt typing. |
| `console.log(x)` | `io.print(x)` |
| `println(x)` | `io.print(x)` — `println` does not exist |
| `fn f() {}` or `def f() {}` | `function f() {}` — aliases are syntax errors |
| Omitting `;` on statements | Required — without it the CLI reports a parse error and exits non-zero |
| Inventing Python `def` style indent blocks | use `{ }` |
| `"total: {n}"` | `$"total: {n}"` — or `"total: " + string(n)`. Plain strings do not interpolate |

Those are the errors the parser catches for you. The ones it does not catch are in
[`malda-gotchas.md`](malda-gotchas.md); read that before declaring a program correct.

## Agentic constructs (1.0.18+)

`suite` / `context` / `policy` / `within` are **contextual** (not reserved). `var context = 1;`
parses. `case` is already a keyword (`case "title" {` vs `case Pattern:`). `expect` / `stream`
are builtins. JS: n/a (host-only). Human chapter: `ReferenceManual/24-agentic-runs.html`.
Few-shots: `43_`–`48_`.

```
suite "name" {                    // skipped by malda run; malda eval executes
    @samples(N) @threshold(0.9)   // optional; judge after a passing body
    case "title" { expect(cond); }  // expect throws like assert
}

context Session {                 // then new Session(); .add / .turns
    budget: 800 tokens;
    pin: systemFacts;
    retain: last 2;
    evict: oldest;                // oldest | lowestScore | none
    compact: prompt summarize;    // optional; journaled model call
}
// Example: Examples/Prompts/context_turns.malda (offline retain + pass .turns)

policy {                          // file-level; enforced on cap consume
    fs:    readOnly under "./work";
    net:   allow "api.example.com", "*.internal";
    shell: deny;                  // deny | allow | readOnly | approve
    mcp:   allow "local";
}

within (30s) { … }                // units: Nms | Ns | Nm  (not bare 30)
within (10ms) budget(tokens: N, tools: N, cost: N?) { … }
@within(ms)                       // decorator; milliseconds only; not the statement
```

CLI: `malda eval path.malda [--baseline .malda/evals.json] [--update-baseline]`,
`malda prompts --diff .malda/evals.json`, `malda check --fix`.
Env: `MALDA_RECORD` / `MALDA_REPLAY` / `MALDA_REPLAY_STRICT` (cassette key = prompt hash +
args + model + mode + schema; miss → `cassette_miss` + live fallback unless STRICT),
`MALDA_TRACE=jsonl|otlp` + `MALDA_TRACE_FILE` (not `malda trace` session files),
`MALDA_POLICY_APPROVE=1` (else `approve` denies).

Builtins: `trace.span("n", fn)` / `trace.journal()` / `trace.lastUsage()`; `.usage` is
metadata (own key `usage` wins). `stream(value, schema?)` + `for await (var c in …)`.
`race` / `firstOk` / `all` (`all` keeps going; failed slots are `AgentError.Upstream`).
`AgentError` on `r.agentError` beside string `error` (throws still throw).
`grounded.wrap` + `$"…"` citation union; `@requiresCitations` on sinks.
WF1006: context mutate / compact inside `workflow` only in a `step`.

Known gaps: GGUF `stream` is buffered;
`policy { shell: approve }` is env/callback, not a workflow approval UI.

## Agent host tools (prefer factories, not the shell)

When a program registers host-wrapped agent tools, call the factory — do not shell out:

- Diagnose with `check_malda` / `createCheckMaldaTool` (same LanguageService report as
  `malda check --json`). Do not use `run_command` + `malda check`. `get_parse_errors` is
  syntax-only and does not replace `check_malda`. Few-shot: `docs/llm/few-shot/33_check_malda.malda`.
- File lifecycle: `delete_file` / `createDeleteFileTool`, `copy_file` / `createCopyFileTool`,
  `ensure_dir` / `createEnsureDirTool` — not `run_command` with `rm` / `cp` / `mkdir`.
- After `web_search`, fetch the URL with `web_fetch` / `createWebFetchTool` (not a second
  search, and not `run_command` + curl).

## Operators

- Logic: `and` / `or` / `not` (also `&&` `||` `!`)
- Equality: `==` `!=`
- Arithmetic: `+ - * / %`
- Lambdas / return markers: `=>` or `->` (same token); `function (x) { ... }` is the
  anonymous-function spelling of a block lambda

## Where to go deeper

- Silent failures: [`malda-gotchas.md`](malda-gotchas.md)
- Grammar: [`malda-grammar.md`](malda-grammar.md)
- Builtins: [`malda-builtins-min.md`](malda-builtins-min.md), lookup table [`malda-builtins.tsv`](malda-builtins.tsv)
- Spec semantics: `docs/spec/malda-language-1.0.md`
- Full chapters: `ReferenceManual/`
- Real programs: `Examples/`
