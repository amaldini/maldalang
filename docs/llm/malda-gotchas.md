# MALDA gotchas: the mistakes the interpreter will not catch

*Applies to: MALDA 1.0.55*

`malda-syntax.md` lists the JS-isms an agent might guess — `let`, `console.log`, `def`.
Those are cheap: the parser rejects them immediately and you fix them on the next run.
`const` is a real keyword (immutable binding). `const BUY;` is name-as-string sugar for
`const BUY = "BUY"`; `var BUY;` is a parse error and does **not** become `"BUY"`.

This file is for the expensive ones. Every entry below **runs without error** and produces
the wrong output, so there is no feedback loop to self-correct from. Read it before you
claim a program works.

The **Lint** column says which tool catches each entry: `ML0xxx` is a `malda lint` rule
(`malda lint path --json`; suppress one line with `// malda-lint-disable-next-line ML0xxx`),
`check: …` is a `malda check` / IDE diagnostic code, `compile: JS0xxx` is the JavaScript
compile pre-check, and `docs-only` means no tool detects it reliably: only this page warns you.

## Silent failures

| You write | What actually happens | Write this instead | Lint |
|-----------|----------------------|--------------------|------|
| `if (n)` / `while (n)` when `n` is `0` | `0`, `0.0`, `""`, and `[]` are **truthy**. Only `null` and `false` are falsy, on the interpreter and on C# / JavaScript transpile. `while (0)` does not stop. | `if (n != 0)` or `while (n > 0)` | ML0008 |
| `print("n is {n}")` | Prints the literal `n is {n}`. A plain string does **not** interpolate. IDE/LSP **malda-interp** Warning (prompt bodies still use `{name}` templates). | `io.print($"n is {n}")` or `io.print("n is " + string(n))` | check: malda-interp (`{name}`); ML0001 (`{a.b}`, `{a[i]}`, `{f(x)}`) |
| `var p2 = parseJSON(toJSON(new Person("Ada", 36)))` expecting a `Person` | `toJSON` dumps **public instance fields** only. `parseJSON` always returns a dict — methods, `private` fields, and identity are gone. | `new Person(data.name, data.age)` after parse. Persist a schema-shaped dict when you can | docs-only |
| `var raw = io.input("? ");` in a loop | At end of input this returns `""` — **not** `null`, and it does not exit. Every later call returns `""` too, so a loop that only advances on valid input never terminates. | Treat empty as end/quit: `if (str.trim(raw) == "") { break; }` | check: malda-gotcha |
| `AnsiConsole.markup("line one")` | No trailing newline, so consecutive calls smear onto one line. | `AnsiConsole.markupLine("line one")` | check: malda-gotcha |
| `parseJson(text)` | A schema-validating parser for LLM output, not a JSON reader. One-arg calls now error and name `parseJSON`; two-arg `parseJSON` names `parseJson`. | `parseJSON(text)` — capital JSON | check: malda-gotcha |
| `validate("Name", value)` expecting a throw | Mismatch returns `{ ok: false, error }` — it does **not** throw. Unknown schema name does throw. | Check `checked.ok`; use `parseJson(text, "Name")` when you want throw-on-mismatch from JSON text | check: malda-gotcha (unused result) |
| Tool / `think()` JSON used without `validate` | Undecorated helpers and `think()` payloads are still unchecked. `@MCPTool` / `@Tool` **with a third-argument schema** are host-validated before the body (`callTool` / `tools/call` / `execute` / agent invoke). Omitting the schema still advertises all-string properties and does **not** check args. | Attach `"AddArgs"` (or a JSON schema string). `server.callTool("add", args)` returns `{ ok, data\|error }`. Other `think()` JSON: `schema` + `validate(...)` before I/O — `Examples/Agents/agent_governance_golden.malda` | ML0002 (`parseJSON` of model output) |
| `@effects("io")` plus `io.readFile(path)` / `webFetch(url)` / `runCommand(cmd)` / `callTool(name)` on a tool that takes those as strings | The decorator only **names** the effect. The model can still invent `/etc/passwd`, any URL, any MCP tool, or any argv. The call succeeds. | Host-mint `cap.fileRead` / `cap.httpGet` / `cap.mcpCall` / `cap.shell`, take a relative path/URL/tool/extra argv, `cap.confine` then consume. How-to: `ReferenceManual/12-input-output.html` §12.6. Scaffold: `malda new agent` | docs-only |
| `randomInt(1, 100)` | Returns `100` too. Both endpoints are included, unlike half-open ranges elsewhere. | Fine as written — just do not subtract 1 | docs-only |
| `println(x)` | `Undefined variable 'println'`. It does not exist. | `print(x)` | docs-only (run-time error) |
| `items.forEach(x => x.done = true)` | Assignment in an **expression** lambda is dropped: the parser keeps only the RHS, so this is `x => true` and `done` is unchanged. No error. Same for `var f = x => x.n = 1`. | `items.forEach(x => { x.done = true; })` — mutations need a block body | ML0005 |
| `var n: int = "abc";`, `n = "a"`, `var p: Person = 1`, `f(s)` when `f(x: int)` and `s: string`, or `var n: int = make()` when `make() -> string` | Runs at runtime under `malda run`. IDE/LSP default reports mismatches as **Errors**. `malda compile --mode transpile` (and `publish`) refuses emit on those Errors; escape `--lenient-types`. CLI `run --strict-types` also enables match/`@pure`/bounds/const. Nothing enforces hints at interpret-time unless you pass `--strict-types`. | Fix the value, validate explicitly, or use `toIntOrNull` | check: malda-types |
| `function zeros(n) { … }` (or a `var` / parameter / import named like a built-in), then `zeros(3)` | Your binding wins wherever it is in scope, on every backend: built-ins resolve last. A helper that differs from the built-in (argument order, degrees vs radians) silently changes results. Releases before this change did the opposite and ran the built-in. A **class method** does not shadow: bare `abs(x)` inside the class is still the built-in. | Name helpers distinctly (`makeZeros`), or write `math.zeros(…)` / `this.abs(x)` so the target is explicit | check: malda-shadow (info, functions) |
| `return x + y` in a method, expecting a top-level `var x` | Bare names in methods are locals, then fields, then the module. A field named `x` wins over the outer `var`. | Rename the field or the global, or pass the outer value as a parameter | docs-only |
| `schema A { b: NotAType; }` or `type T = Ctor(x: NotAType)` | IDE reports `malda-schema` on the declaration; resolving/validating also throws — unknown field / payload types are not silently treated as `string`. | Use a JSON primitive (`string`, `int`, …), a declared schema name (`B` / `B[]`), or a declared sum type | check: malda-schema |
| `str.repeat("-", n / 2)` when `n` is odd | `Error: repeat() expects (string, integer)`. `/` always yields a float; a fractional float is **not** coerced at integer sinks. Whole-valued floats from `math.floor` / `round` / `ceil` (and exact `n / 2`) are accepted. | `str.repeat("-", int(n / 2))` or `math.floor(n / 2)` | ML0011 |
| `str.trim(io.getEnv("MISSING"))` | `getEnv` returns **`null`** when the variable is unset (unlike `io.input`, which returns `""` at EOF). `trim` then errors. | `io.getEnvOr("MISSING")` (or `io.getEnvOr("MISSING", "")`), or `str.trimText(io.getEnv("MISSING"))` | ML0010 |
| `csrfField(secret)` under `enableCsrf(secret)` | CSRF requires **cookie value == form `_csrf`**. `csrfField(secret)` generates a *new* token; if the CSRF cookie was already set to a different token, mutating requests 403. | On the GET that renders the form, reuse `req.cookie("csrf_token")` when valid, or generate once and set both the cookie and the field to that same token | docs-only |
| `req.session.getFlash("err")` twice | Flash values are **one-shot**. The first `getFlash` / `getFlashes` consumes them; a second read in the same request returns empty. | Read flash once when rendering the page, or keep a local variable | docs-only |
| `res.header("X-Foo", "1")` after `res.json(...)` | `res.json` / `send` / `html` / `fragment` **send and close** the HTTP response immediately. Later header/cookie calls throw `response already sent`. | Set cookies and headers *before* `res.json` / `fragment`. Keep slow work *after* the send. | docs-only (run-time error) |
| `ui.dispatchEvent(...)` then `ui.render(...)` without `pullEvent` / state update | The event sits in the session queue. The next tree is built from unchanged state, so the UI looks “stuck”. IDE **UI1001**. | `pullEvent` → update `ui.setState` / locals → rebuild tree → `ui.render` — see `Examples/Web/ui_event_loop.malda` | check: UI1001 |
| `ui.dispatchEvent(event, 1)` treating the second arg as a sequence | The second argument is **sessionId** (string) only. An integer there is ignored; the event goes to `"default"` and is not sequenced. | `ui.dispatchEvent(event, sessionId)` or `ui.dispatchEvent(event, sessionId, sequence)` | ML0012 |
| A live browser UI that calls `ui.pullEvent` once, or loops on it without a pause | `ui.pullEvent` never waits: it returns `null` at once when no browser event is queued. One pull misses every later click; a loop without a pause keeps a CPU core busy. | `ui.run(state, view, update, sessionId)`; or a `while` loop that sleeps briefly on `null` | docs-only |
| `ui.run(...)` in an offline program, expecting it to return when the queued events run out | The CLI and transpiled programs start the UI host, and with a host `ui.run` waits for browser events until `update` returns `null`. The program hangs after the last queued event. | Queue a final event (e.g. `{"type": "close"}`) and return `null` from `update` for it | docs-only |
| A `ui.textField` handler expecting one `input` event per keystroke, or matching events only by `targetPath` in a list that re-renders | The browser coalesces keystrokes into one `input` event 150 ms after the last (`inputDebounceMs` changes it, `0` sends each). An event whose `targetPath` now holds another node (other type or `key`) is dropped when pulled. | Read the field's latest `payload.value`; give list items a `key` and match on `targetKey` | docs-only |
| `ui.mount(tree)` with no session while the browser page opens `?session=app` | The tree goes to session `"default"`; the browser, on `/ui/ws/app`, stays empty and its events queue under `"app"`. | Pass the page's session id to `ui.mount`, `ui.render` and `ui.pullEvent` | docs-only |
| `MALDA_UI_HOST_URL=http://0.0.0.0:…` or a page opened with `?token=…` | A host bound off loopback without `MALDA_UI_AUTH_TOKEN` refuses to start (the CLI prints `UI host not started: …`). The page ignores `?token=`; the socket then gets 401. Pages on other origins get 403. | Set `MALDA_UI_AUTH_TOKEN` and open `/?session=app#token=…` (fragment). Add other page origins to `MALDA_UI_ALLOWED_ORIGIN` | docs-only |
| Mixing `@PAGE` HTML strings with `ui.*` trees as if they were the same model | Both run, but they are different UIs: `@PAGE` returns HTML; `ui.mount` / `ui.render` expect node trees from `ui.button(props, …)`, not `"<button>…"`. | Pick one model per surface; see `ReferenceManual/25-web-ui-hub.html` | docs-only |
| `ui.state(id, key, null)` or `ui.state(id, key, {})` on critical keys | Get-or-create **persists** the default on miss. After TTL/LRU eviction the next call re-poisons the store. IDE **UI1003**. | Peek with `ui.getState`; use `[]` / `0` / `""` when initializing; `ui.pinState` for process-lifetime data — `Examples/Web/ui_state_lifecycle.malda` | check: UI1003 |
| `import "lib.malda"` when you only need one helper | Merges the **entire** export surface into the host scope (name clutter / collisions). | `import { justThis } from "lib.malda"` — `Examples/Modules/selective_import.malda` | docs-only |
| `import "typo.malda";` / `include "typo.malda";` | `include` fails at **parse** time; a file `import` fails at **run** time. Neither is silent in the IDE: `malda check --json` reports a `malda-import` Warning naming the resolved path, F12 on the path jumps to the target, and the editor offers a **"Create module file"** quick fix that makes the resolved path. The import still runs the program with the symbol missing. | Fix the path; run `malda check path.malda --json` and look for `malda-import`; or accept the quick fix to create the missing file | check: malda-import |
| Module with `export function` plus bare `type` / `schema` (no `export type` / `export schema`) | Once any `export` exists, unmarked types/schemas drop off the export surface (IDE + selective import). | `export type …` / `export schema …` — `Examples/Modules/export_type_schema.malda` | docs-only |
| `var api = new RestServer(); api.enableCsrf(...)` | `api` is a **keyword** (`api Name { }`). A statement that starts with `api.` is parsed as an API declaration. | Name the instance `rest` / `server` — `Templates/fullstack/backend/app.malda` | docs-only |
| `enqueueJob` expecting durable workflow semantics | Jobs are a **lightweight SQLite queue** (`./.malda/jobs.db`, or `MALDA_JOBS_CONNECTION`), not `workflow` / `step` / compensate. | Use `workflow { }` for durable steps; use jobs for fire-and-forget workers | docs-only |
| `step` inside `while` / `for` expecting N executions | Steps are memoized by **name**. After the first success, replay returns the journaled result and the body of that step does not run again. | Put the loop **inside** the step callee, or use distinct step names per iteration | ML0006 |
| `now()` / `sleep()` / `writeFile()` / `copyFile()` outside a workflow `step` “should be fine if my helper is pure-ish” | Outside `step`, deny-listed built-ins raise `WF1001`/`WF1002` at **runtime even when nested in a helper**. The IDE walks same-file `function` callees (bounded depth) and reports the same codes; imported/unknown callees are **WF1005 Info**, not a hard error. There is still no Temporal-style history detector — other effects are assumed safe. | Put clock, sleep, I/O, HTTP, and any other effect inside a `step` (`Examples/Workflows/determinism_helpers.malda`) | check: WF1001 / WF1002 / WF1005; ML0004 beyond the deny-list |
| `memory.query(...)` hits used as if `match` / `validate` could see citations | Query returns an **array of nodes**. Provenance stays on the side until you wrap it. | `grounded.wrap(answer, citations)` or opt-in `memory.ask(...)` / `query(..., { grounded: true })` — `{ value, citations, sourced }`. Not a `Grounded` keyword. Example: `Examples/Memory/grounded_ask.malda` | docs-only |
| `@MCPTool("add", "…")` without a schema (or a JSON blob as the third arg) | Every parameter is advertised as <code>"string"</code>. The host does **not** check args. Numbers and optional fields are lost unless you pass a schema. | Declare `schema AddArgs { a: int; b: int; }` and write `@MCPTool("add", "…", "AddArgs")` (or the identifier `AddArgs`). The host then rejects bad `callTool` / `tools/call` / `execute` args before the body. JSON object strings remain valid for enums/defaults. Example: `Examples/MCP/mcp_schema_tool.malda` | check: malda-tools |
| `@MCPTool` fourth argument omitted, or a name that is not a schema | Omitting it advertises no `outputSchema` and `tools/call` has no `structuredContent`. An unknown fourth name throws, same as an unknown third name. | `schema AddResult { sum: int; }` and `@MCPTool("add", "…", "AddArgs", "AddResult")`. No `@effects` sets `readOnlyHint`; `@effects("io")` sets `openWorldHint`. Example: `Examples/MCP/mcp_output_schema.malda` | check: malda-schema |
| `MALDA_AGENT_CONTEXT_BUDGET_TOKENS=4000` expecting a hard abort | Env var only **trims** agent context for undeclared agents. It does not throw. | `@budget(tokens: 4000, tools: 8)` on the prompt or function — abort with a dedicated message when the bound trips | docs-only |
| `prompt p() -> MySchema { tools: [...]; … }` expecting structured `response_format` | For v1 this used to omit format and appendix. Now MALDA **sends both with tools**. Some backends reject `tools` + `json_schema`; the host retries once without format (keeps tools) and remembers that backend. `tools:` is **not** two LLM calls. | Mode A: omit tools (`Examples/Prompts/schema_prompt_structured.malda`). Mode B: one call, structured-if-supported (`Examples/Prompts/prompt_tools_mode.malda`). Mode C: `gather:` + `-> Type` (`Examples/Prompts/prompt_tools_then_structured.malda`) | ML0003 |
| Treating `-> Type` as compile-time typing | Hints are not static types. On **`await`**, the runtime validates JSON against the resolved schema (and may send OpenAI `response_format`). Without `await`, you only build a `PromptInstance`. | Prefer `schema Name { … }` + `await prompt(...) -> Name`; see `Examples/Prompts/schema_prompt_structured.malda`. Offline: `evalPrompt(instance, fixture)` | docs-only |
| `evalPrompt(p, fixture)` expecting an LLM call | No model, no `@budget` consumption, no gather round. Bad fixtures return `{ ok: false, error }` instead of throwing (unlike `await` after repair). Attachment bytes are not read. | Offline check of one prompt. Use `await` / `runPrompt` for the model. The harness is the host program (client, kind, tools, memory, routing) in Reference Manual 19.17.9 | docs-only |
| `await prompt` with `attachments:` on the default local GGUF client | In-process llama.cpp is text-only. MALDA throws before loading the model; it does not strip images/PDFs. | Pass `OpenRouterClient` / `LLMClient` (vision/file-capable model). Example: `Examples/Prompts/multimodal_attachments.malda` | docs-only |
| `@budget(tokens: N)` expecting image/PDF tokens | `@budget` still uses backend usage (or chars/4 on text). Attachment bytes are not a second counter. | Size limits are 8 attachments × 10 MB; pick a vision model that reports usage | docs-only |
| Sum-type prompt returning a plain object | `prompt p() -> Intent` with `type Intent = …` coerces JSON into a **variant**. Object field access like `intent.tag` is wrong. | Use `match intent { case Buy(sku, qty): … }`. Wire JSON must be `{ "tag": "Buy", …payload }` | docs-only |
| Same name for `schema Foo` and `type Foo` | Registration throws — a name cannot be both. | Pick one spelling / rename one of them | docs-only (run-time error) |
| Two sum types that both declare `Ok` (`type r = Ok\|Err` and `type r2 = Ok\|Warning`) then `var x = Ok("Ciao")` | Constructor tags are **global**. Bare `Ok(...)` is last-declaration-wins; `match` / `asVariant` see only the tag. IDE `malda-types` Warning (`--strict-types` Error). | `r.Ok("Ciao")` / `r2.Ok("Ciao")`, or unique constructor names. After `import { r }`, use `r.Ok` — constructors are not flattened | check: malda-types |
| `import { Result } from "lib.malda"` then `Ok(42)` | Selecting the type binds the **namespace**, not the constructors. `Ok` is undefined in the host. | `Result.Ok(42)`, or `import { Ok } from "lib.malda"` | docs-only |
| `validate("Intent", taggedDict)` expecting a variant for `match` | Success returns `{ ok, data }` with **`data` still the dict**. Coercion to `Search(q)` / `Buy(…)` happens on `await prompt … -> Intent`, or on `asVariant("Intent", data)`. | `asVariant("Intent", checked.data)` then `match`; or `await` a typed prompt. Example: `docs/llm/few-shot/25_as_variant.malda` | docs-only |
| `case x: { if (x > 10) … }` expecting later cases to run | An identifier/`_` pattern always matches **unless** the identifier is a declared variant constructor (`case Ok:` matches the `Ok` variant) or an in-scope `const` (`case BUY:` compares with `==`). An `if` **inside** the body does not fall through. | `case x if x > 10:` then a later case. Failed guards try the next arm. Guarded `Ok` / `_` is **not** exhaustive under `--strict-types` | ML0013 |
| `case BUY:` with `var BUY = 1` expecting equality | Only **`const`** names compare. A `var` identifier still binds and always matches. | `const BUY = 1` / `const BUY;` (name-as-string) or `case x if x == BUY` | ML0007 |
| `runProgram` vs `executePlan` / `@Tool` | `runProgram` only calls api methods (no LLM). `executePlan` drives an agent per task step. `@Tool` is a multi-round tool loop. | Use `api` + `program(Api)` + `runProgram` for closed deterministic plans | docs-only |
| `executePlan(plan, team)` with steps that omit `role` | Host-driven team plans do **not** pick a default member. The call returns `{ error }` naming the step. | Set `role` (or `agent`) to a `agents.team` member name. Example: `Examples/Agents/agent_team_graph.malda` | docs-only |
| `executePlan(plan, team)` with `Reviewer` depending on `Writer` but no edge | The graph is an allow-list. A `dependsOn` hop between different roles must match a declared `rel`. Same-role continuation is allowed. | Add `{ from: "Writer", to: "Reviewer", rel: "handoff" }` (or `delegate` / `review` / `consult` / `reject`). Example: `Examples/Agents/agent_team_plan.malda` | docs-only |
| `decomposeTask("…")` then `executePlan(plan, team)` | The default decomposer prompt has no `role` field. Team execution then fails with `missing role`. | Pass the team: `decomposeTask(instruction, client, team)` or `team.decompose(instruction, client?)`. | docs-only |
| `team.handoff(from, to, payload, true)` expecting to stay offline | `think: true` calls `to.think(payload)`. Agents from `define`/`team` still have a conversation object, so this can hit the default local LLM. | Omit the fourth argument, or pass `false` / `{ think: false }`. Example: `Examples/Agents/agent_team_handoff_run.malda` | docs-only |
| `team.review` / `team.reject` on a `handoff` edge | Hops are typed. `review()` needs `rel: review`; `reject()` needs `rel: reject`; `handoff()` needs `rel: handoff`. | Declare the matching edge. `{ approved: false }` / `{ rejected: true }` stay offline. Example: `Examples/Agents/agent_team_review.malda` | docs-only |
| `executePlan` rewrite step after an approved review | A `reject` hop runs only when the predecessor is not approved. Default `approved` is true, so the rewrite is skipped. | Set `approved: false` on the review step (or return JSON `{ approved: false }`). Use `think: false` to stay offline. Example: `Examples/Agents/agent_team_plan_verdict.malda` | docs-only |
| `executePlan` step with `out: "DraftCode"` and `think: false` but no `fixture` | The description string is not coerced. The step fails (`no fixture`) and dependents skip. | Set `fixture` to a dict or LLM-shaped JSON string. Example: `Examples/Agents/agent_team_plan_out.malda` | docs-only |
| `executePlan` then reading `output` as a structured object | `output` stays a string (JSON when `out` succeeds). Loose `think()` text without `out` is unchanged. | Set `step.out` and read `results[i].data`. Use `asVariant` only if you have a tagged dict and no `out`. | docs-only |
| `team.consult` on a `handoff` edge, or expecting it to move the plan | `consult` is a one-shot ask. The edge must be `rel: consult`. It does not set `approved` / `rejected` and does not transfer the plan. | Use `team.consult` on a consult edge. `delegate` / `consult` still install `addSubAgent` for tool loops. Example: `Examples/Agents/agent_team_consult.malda` | docs-only |
| `agents.define({ kind: "CodingAgent" })` expecting a local GGUF download | `define` / `team` never call `DefaultLocalLlm`. The agent is constructed offline. `think()` later fails without a client. | Pass `client` as the second argument, or use `new CodingAgent(...)` when you want the default local model. Example: `Examples/Agents/agent_team_kinds.malda` | docs-only |
| `new CodingAgent(...)` / `kind: "CodingAgent"` expecting `cap.*` or `policy { shell: deny }` to sandbox default tools | Constructors do not take capability tokens. Default `read_file` / `write_file` / `run_command` use a `workingDirectory` string prefix (`run_command` is created without `cap.shell`). `policy` runs on cap consume, so it does not stop those string-path tools. There is no `removeTool`. | For a prefix-only work folder, pass `workingDirectory`. For fewer tools, `DevAgent` `readOnly: true`. For unforgeable limits, `new Agent` + `createRunCommandTool(dir, cap.shell(...))` / `createWebFetchTool(httpCap)` / `@Tool` + `cap.confine`. Manual: `ReferenceManual/19-agent-orchestration.html` specialized kinds. Scaffold: `malda new agent` | docs-only |
| `kind: "Wizard"` or `workingDirectory` on a plain `Agent` | Unknown kinds throw. `workingDirectory` is rejected on `kind: "Agent"`. `includeSymbols` / `readOnly` / `prdAuthorOnly` are `DevAgent` only. | Use `Agent`, `CodingAgent`, `GitAgent`, `HumanAgent`, `DevAgent`, or `MALDACodingAgent`. | docs-only |
| `orchestrator.addSubAgent(...)` as the only org chart | The supervisor can call any installed subagent. Relations live in prompt text. | Prefer `agents.team(specs, graph directed { … })` so hops are an allow-list. `delegate` / `consult` edges still install `addSubAgent` | docs-only |
| `await solve(expr)` in a `workflow` body | Replay re-runs the body. Model calls are **not** WF1001/WF1002, so the LLM can fire again. | Produce the program JSON before `startWorkflow` (or from a helper used as the `step` call). Execute with `step result = runProgram(prog);`. Example: `docs/llm/few-shot/29_runprogram_in_step.malda` | ML0004 |
| `prompt … -> program(Calc)` JSON with `"2"` / `{type,value}` / nested `{call,args}` in `args` | The host now coerces numeric strings, unwraps `{type,value}`, and flattens nested/`@func` calls before `add`/`mul` run. Leftover objects fail validation (they used to be passed through, so `a + b` concatenated or received an object). | Canonical wire: JSON numbers and `"$t0"` — see `Examples/Prompts/api_program_calc.malda` | docs-only |
| `api` methods `_add`/`_mul` but the model emits `add`/`mul` or `+`/`*` | Validation used to fail (or the repair loop kept asking for `_add`). The host maps unique aliases, `Api.` prefixes, and operators, and treats a bare `t0` as `"$t0"`. | Keep the underscore names on the `function`s; the program JSON may say `add`. Structured-output schema uses `api` not `@api` so providers do not drop `response_format` | docs-only |
| `api` / `runProgram` with `--mode js` | JS transpile rejects `api` declarations (host-only, same as prompts). | Interpreter or `malda compile --mode transpile` | compile: JS0012 |
| `new VectorDB(...)` with `--mode js` | JS has no VectorDB runtime (`malda-js-runtime.js`). Emit is a bare `new VectorDB(...)` that fails at run time. | Interpreter or `malda compile --mode transpile` | compile: JS0005 |
| `new OnnxModel(...)` with `--mode js` | Host-only inspect + forward (`Microsoft.ML.OnnxRuntime`). Feeds are rectangular nests; `float`, `double`, `int32`, `int64`, and `bool` follow the input type. `close()` releases the session. JS has no ONNX runtime. | Interpreter or `malda compile --mode transpile` (auto-includes OnnxRuntime) | compile: JS0006 |
| `markdownToHtml` / `hashPassword` / `createJwt` / `race` / `AnsiConsole.*` with `--mode js` | Host libraries (Markdig, PBKDF2, HMAC, Spectre.Console) or blocking task helpers; the rest of `math` / `str` / JSON runs on JS. | Interpreter or `malda compile --mode transpile`; in the browser, `await all(...)` instead of `race` | compile: JS0014 |
| `api` method without a top-level `function` of the same name | `runProgram` fails at the call step. | Declare `function add(a, b) { … }` matching the signature | docs-only |
| `result.map(r, (x) => result.ok(x + 1))` (or `option.map` returning `Some`/`None`) | `map` transforms a **payload**. Interpreter, C#, and JS all wrap as `Ok(Ok(...))` / `Some(Some(...))`. Sequencing fallible steps this way is wrong. | `result.andThen(r, (x) => result.ok(x + 1))` — `fn` must return `Ok`/`Err` (or `Some`/`None` on `option.andThen`) | ML0009 |
| `pdf.extractText(scanned.pdf)` expecting OCR | Extracts the **digital text layer** only (PdfPig). Image-only / scanned PDFs often return empty or near-empty text with no error. | OCR first, or convert to `.md` / `.txt` before BUILD | docs-only |
| `doc.extractText("old.doc")` | Only **`.docx`** (Office Open XML) is supported. Legacy binary `.doc` throws. | Save as `.docx`, or convert before BUILD | docs-only (run-time error) |
| `suite` / `case` / `expect` under `malda run` | Suites are **skipped** on ordinary interpret (like `property`). The file can still print and exit 0. | `malda eval path.malda`. Few-shot: `docs/llm/few-shot/43_eval_suite.malda` | docs-only |
| `expect(cond)` vs `assert` vs `validate` | `expect` throws like `assert`. `validate` returns `{ ok, error }` and does **not** throw on mismatch. | Use `expect` in eval cases; check `checked.ok` after `validate` | docs-only |
| Checking only `r.error` after `validate` / `evalPrompt` | String `error` stays. The tagged variant is on **`r.agentError`**. | Read `r.agentError` when you need `SchemaMismatch` / `Timeout` / … | docs-only |
| `within (30) { … }` | Parser expects a unit: `30s`, `10ms`, or `1m`. Bare `30` is a parse error. | `within (30s) { … }`. Decorator `@within(ms)` is milliseconds only and is **not** this statement | docs-only |
| `@within(5000)` on a function treated as a `within` block | Decorator is a per-function / per-think deadline. It does not wrap a statement subtree. | `within (5s) { … }` for a cancel scope. See `docs/llm/few-shot/44_within_sleep.malda` (times out) | docs-only |
| `policy { shell: deny }` confused with `@effects("pure")` | `@effects` is a static check. `policy` is a runtime deny list on cap consume. | Use both if you need both. `approve` needs `MALDA_POLICY_APPROVE=1` or a host callback; otherwise it denies | docs-only |
| Compacting / mutating `context` in a `workflow` body | **WF1006** — must sit in a `step`. Imported/unknown callees stay Info (like WF1005). | `step _ = s.add("user", text);` inside the workflow. Offline recipe: `Examples/Prompts/context_turns.malda` | check: WF1006 |
| Reading `.usage` when the schema already has a `usage` field | The own object key wins. Metadata `.usage` is hidden. | Do not name a schema field `usage` if you need spend metadata | docs-only |
| `MALDA_REPLAY=…` without `MALDA_REPLAY_STRICT` | A cassette miss journals `cassette_miss` and **calls the live model**. | Set `MALDA_REPLAY_STRICT=1` in CI. Record with `MALDA_RECORD` | docs-only |
| `stream(...)` on in-process GGUF expecting live tokens | LlamaCpp / LLamaSharp is **buffered** — chunks are carved from the finished text. | Treat `for await` as a materialized array. HTTP clients may stream | docs-only |
| `malda check --fix` fixing every gotcha | `--fix` is mechanical only (flat aliases, `$"…"`, `.length()`). Other diagnostics stay. | Re-run `malda check --json` after `--fix`; edit the rest by hand | docs-only |

## JavaScript transpile differs on numbers

The interpreter and C# transpile agree on all of these; `--mode js` follows JavaScript. Each
one runs without error on every backend and prints different output.

| You write | Interpreter / C# | JavaScript | Portable form | Lint |
|-----------|------------------|------------|---------------|------|
| `1 == 1.0` | `false` — an integer never equals a float | `true` | `float(a) == float(b)`, or compare with a tolerance | docs-only |
| `NaN == NaN` | `true` | `false` | Avoid producing `NaN`; test the inputs instead | docs-only |
| `typeOf(math.floor(4))`, `typeOf(6 / 2)` | `"float"` — floor/ceil/round/trunc/sign/sqrt and `/` always return a float | `"int"` — JavaScript has one number type, so a whole-valued float reads as int | Do not branch on `typeOf` for numbers; `int(x)` / `float(x)` when the kind matters | docs-only |
| `io.print(-0.0)` | `-0` | `0` | Rarely matters; `-4 % 2` prints `0` everywhere | docs-only |

Not differences: `0`, `""` and `[]` are truthy everywhere (see above), and
`str.substring(s, start, length)` takes a **count** on every backend, not an end index.

The pure stdlib (`math.*`, `str.*`, `sort` / `reverse` / `toCsv`, `toJSON` / `parseJSON`, encodings,
`toIntOr` / `formatNumber`, `assert`) prints the same on all three backends. These edges do not:

| You write | Interpreter / C# | JavaScript | Portable form | Lint |
|-----------|------------------|------------|---------------|------|
| `toJSON(Some(1))` (any variant) | `"<Variant>"` | `{"tag":"Some","payload":[1]}` | Convert to a dict first: `{ "tag": "Some", "value": x }` | docs-only |
| `math.seed(7); math.random()` | One sequence | Another sequence | Do not compare random output across backends | docs-only |
| `str.regexReplace(s, "(?i)abc", …)` | .NET regex syntax | JavaScript `RegExp` (no inline `(?i)`, no atomic groups) | Portable regex: classes, groups, `?`/`*`/`+`, anchors | docs-only |
| `sort(["b", "A", "a"])` | Current .NET culture order | `localeCompare` order | Sort ASCII text of one case, or pass a compare function | docs-only |
| `{ "b": 1, "2": 2 }` printed / `toJSON` | Insertion order | `"2"` first (JavaScript orders integer-like keys) | Keep dict keys non-numeric | docs-only |

## Half-truths

**`@shader()` is a JavaScript compile-time GLSL kernel; the host can call one, within limits.** `malda compile --mode js` inlines those functions through `glsl.compile({ ... })`. A kernel that host code calls by name (`var d = sdBox([qx, qy, qz], s);`) is also emitted as JavaScript, with a `vec3` as a list of three numbers. Called by name, it may use only its parameters, its locals and top-level MALDA consts with a literal value (`const K_SPHERE = 0;` — `glsl.compile` writes those into the GLSL too, so do not repeat them in `consts: [...]`). To read uniforms or `texelFetch` a data texture, bind it: `var sceneAt = glsl.host("sceneDistance", material);` then `sceneAt([x, y, z])`; the uniforms must be declared in the `uniforms` strings of `glsl.compile` in the same file and have a value in the material. A varying, a `gl_*` name, `discard`, `dFdx`, filtered `texture()` or a `mat*` type is a compile error naming the function. `out` parameters work between kernels but not on the function the host calls: enter through a kernel that returns the value. A host-called kernel is type-checked with GLSL ES rules (`var x: float = 1;` and `a + i` with an int are errors; write `1.0` and `float(i)`). The host computes in float64, the GPU in float32: compare with a margin. Running the file in the interpreter / C# transpile still does not execute kernels. Keep uniforms and the `three.*` loop in host MALDA; keep rays in `@shader()` functions. Raw triple-quoted GLSL strings still work. Kernel locals may be fixed-size arrays (`var stack: float[8];`, initializer optional) and loops may type their variable (`for (var i: int = 0; i < n; i++)`); `float[8]` outside `@shader()` is a parse error. *Lint: docs-only.*

**Top-level `function`s see top-level `var`s on every backend**, including `--mode js` (script `var`s are module-scoped beside the functions, not locals of `main()`). A `function` inside a block is local on the interpreter, C# transpile, and JavaScript: the name disappears when the block ends, and the body sees that block's variables. Call it after the declaration. *Lint: docs-only.*

**`import js` modules resolve against the compiled `.js`, not the `.malda`.** `import js lib = "./lib.mjs";` works when `lib.mjs` sits next to the output file; `malda play` serves `.malda-play/` and copies only `assets/`, so a module beside the source is "not found" there. Keep local modules in `assets/` and import `"./assets/lib.mjs"`: that path works for `malda play`, for `malda compile` next to the source, and for `malda test --target js`. Bare names (`"three"`) need `node_modules` in Node and an import map or a full URL in the browser. Values from JavaScript keep MALDA truthiness: `if (s.indexOf(x))` is true for `-1` and for `0`; compare explicitly. Example: `malda test tests/ --target js`. *Lint: docs-only.*

**A value from `import js` is a JavaScript value, not a MALDA one.** `null` and `undefined` both read as `null`, so `obj.missing == null` cannot tell an absent member from one set to `null`; ask JavaScript (`"key" in obj` through a helper module). `==` on two JavaScript objects is identity, and a method the object defines itself wins over the MALDA method of that name (`list.append(x)` on a JS object calls its own `append`). A JavaScript class instance (`new THREE.Vector3(…)`) or function cannot cross into a `@worker()` actor (only plain data, buffers and variants are copied), and a worker cannot use `import js` bindings at all. *Lint: docs-only.*

**`ui.*` compiled with `--mode js` runs in the page (local mode), and needs `malda-ui-client.js` beside the runtime.** The generated `index.html` loads it with `data-ui-mode="local"`; a hand-written page must too, before `malda-js-runtime.js`. `ui.run` waits for clicks in a page but returns at once in Node or in `malda test --target js` once the queue is empty, so tests queue events with `ui.dispatchEvent` first. `ui.template` / `partial` / `layout` / `renderList` / `crud*` / `generate` / `invalidate` / `sessionId` / `redirectWithSession` stay host-only (`JS0008`). Tell controls apart with `event["payload"]["action"]` (the handler prop's text, `"onClick": "save"` → `"save"`), not with `targetPath`, which changes when the tree does. *Lint: docs-only.*

**The `malda-js-runtime.js` beside a compiled program keeps `game.*` / `three.*` only if a program compiled into that folder uses them.** Copying a compiled game next to a runtime written for a program without `game.*` fails with `malda-js-runtime.js was written without the 'game' area`. Compile every program into the folder it runs from (the runtime then keeps every area any of them uses), or copy the runtime together with the program. *Lint: docs-only.*

**A `@worker()` actor gets copies, and shares no variables.** A value sent to it, passed to `spawn` or returned by `reply` is copied: mutating it on one side does not change the other. A function, an actor reference (`self`) or a class instance cannot cross: the `send` throws. `buf.transfer(b)` moves a buffer, and `b.length` is 0 afterwards on the sender. A worker that reads or writes a top-level `var` (even through a helper function) is rejected on every backend; use `const` or pass the value. A handler that throws only prints `Worker actor 'W' error: …` on stderr, so a `send … then` without `timeout` waits forever. *Lint: docs-only.*

**`three.*` buffer geometry changes only after `updateGeometry`.** Writing `positions[i]` on a `buf.float32` buffer passed to `three.createBufferGeometry` changes the storage, but the GPU copy and the bounds that `three.pick` tests refresh only on `three.updateGeometry(geometry, "position")`. A `buf.float64` buffer or an array is copied, so writes to it never reach the mesh; get the storage with `three.getAttribute`. `three.pick` takes renderer pixels (`three.getMouseX()` / `getMouseY()`), and a click that ended an orbit drag still fires `wasMouseReleased`: check `!three.controlsMoved(controls)` first. *Lint: docs-only.*

**`io.storeGet` returns a copy.** Changing the dict or array it returned does not change the store: call `io.storeSet` again. Keys share one store per folder (host) or per site (browser), so prefix them (`"notes.draft"`). The browser file calls (`io.openFile`, `io.saveFile`, `io.onFileDrop`, `io.downloadFile`) run only with `--mode js` and `openFile` / `saveFile` must be called from a click or key handler; on the interpreter use `io.readFile` / `io.writeFile`. *Lint: docs-only.*

**A `buf.*` buffer is not an array.** Its length is fixed: `b[b.length] = v` is an error (an array pads with `null`), `b.append` / `b.map` are errors (use `buf.toArray(b)`), and a written value must be a number. `buf.float32` rounds (`0.1` reads back as `0.10000000149011612`, so `f[0] == 0.1` is false), and `buf.int32` / `buf.bytes` wrap (`bytes[0] = 257` stores 1). On JavaScript `for (var x in b)` sees writes made to later elements during the loop; the interpreter and C# iterate a snapshot, so do not write ahead while iterating. *Lint: docs-only.*

**`malda -e` / `--exec` runs a snippet; `malda eval` runs `suite` / `case`.** `--eval` is rejected on both the top-level CLI and `malda check` so the names cannot collide. Example: `malda -e "io.print(1);"` or `malda eval path.malda`. *Lint: docs-only.*

**`malda play` serves `.malda-play/`, not the source folder.** The command compiles `--mode js` into a sibling preview directory, copies `malda-js-runtime.js`, copies `three.min.js` when the program calls `three.*`, and (if present) copies `assets/`. It watches the source, sibling `index.html`, and `assets/`, rebuilds in place, and reloads the browser (`--no-watch` serves the first compile only). `game.loadImage("assets/foo.png")` works in preview because `assets/` is copied; a file sitting next to the `.malda` but outside `assets/` is not. PWA output is still `malda compile --mode pwa`. Fullstack score apps (`malda new game --fullstack`) are refused: compile `--mode fullstack` and run the server with `MALDA_WEB_DIRECTORY`. Example: `malda new game my-game` then `malda play app.malda`. *Lint: docs-only.*

**Two `function boot()` declarations, one `@client()` and one `@server()`, are how a shared `boot();` call hits the right backend.** Unmarked top-level calls go to both partitions. Duplicate names are filtered by target before emit. Do not run that file with the interpreter. Template: `Templates/game-fullstack/app.malda`. *Lint: docs-only.*

**`game.startFixed` does not pass wall-clock `dtMs`.** `update` always receives `tickMs` (default `1000 / 60`). A hitch runs at most five catch-up ticks and drops the rest — you no longer copy `if (dt > 50) dt = 50`. `game.start` and `startFixed` cannot run together. `game.save` / `load` / `removeSave` are origin `localStorage` under `malda.game.`, not files; missing or corrupt data is `null`. Example: `Examples/Games/game_fixed_save_smoke.malda`. *Lint: docs-only.*

**`game.audioStopSample` does not stop the music track or pattern.** Sample one-shots share the Web Audio node cap with tones, but `audioStopSample(url?)` never calls `audioStopTrack` / `audioStopPattern`. Omit the URL to stop every sample. Decode is cached per URL; a missing file is a silent no-op. Call `audioInit` after a click or key or the browser will mute everything. Example: `Examples/Games/game_audio_sample_smoke.malda`. *Lint: docs-only.*

**`game.overlapRect` counts touching edges, not only interiors.** Inclusive AABB: a box at `x=0,w=10` overlaps one at `x=10`. Zero or negative width/height/radius is `false`. Helpers are pure (no canvas) and ignore `setCamera`. Example: `Examples/Games/game_collision_smoke.malda`. *Lint: docs-only.*

**`game.overlapRect` does not stop a fast mover.** A box that ends the tick past a thin wall reports no overlap — it tunneled. `game.sweepRect(x, y, w, h, dx, dy, ox, oy, ow, oh)` returns `{ hit, t, nx, ny, x, y }` at first contact (`t` is 1 and `x`/`y` are the end pose on a miss). `game.sweepRects(..., obstacles)` is the same against an array of `{ x, y, w, h }` (earliest `t`; ties keep the first). Canvas Y+ is down, so a floor is `ny = -1`. Walking along a touching floor while sweeping X is not a hit. Positive-area overlap at the start is `t` 0 plus an MTV normal — not a physics engine. Example: `Examples/Games/game_collision_smoke.malda`. *Lint: docs-only.*

**`game.tileAt` is cell coordinates, not pixels.** `col` is X and `row` is Y (row 0 at the top). Values are floored. Out of range is `out` (default `0`), not a throw — a cave that should be steel outside must pass `{ "out": WALL }`. Nested rows (`cells[row][col]`) or a flat array **plus** `columns`; a flat array without `columns` is an empty map. `drawTiles` skips id `0` (atlas index is `id - 1` unless you set `firstId`). `sweepTiles` is CCD against solid cells, not Tiled. Example: `Examples/Games/game_tiles_smoke.malda`. *Lint: docs-only.*

**`game.wasKeyPressed` is true for one update, never in `render`.** Edges are snapshotted at the start of `update` and cleared before `render`. Holding a key does not retrigger. Same names as `isKeyDown`. `wasMousePressed` / `wasMouseReleased` use the same clock (default button `0`). `wasGamepadButtonPressed` / `wasGamepadButtonReleased` match that clock. `getTouches()` is canvas pixels; the first active touch still aliases mouse button 0 (so a new touch also edges `wasMousePressed(0)`). Missing pads return disconnected / axis `0`. `getGamepadAxis(index, axis, deadzone?)` keeps the two-arg form raw; optional deadzone returns `0` when `|v| ≤ deadzone` (no radial rescale). Example: `Examples/Games/game_input_smoke.malda`. *Lint: docs-only.*

**`game.loadImage` is ready later, not now.** The call returns a handle immediately. `drawImage` / `drawImageRect` / `drawImageEx` / `drawTiles` silently no-op until `imageIsReady` is true (missing files stay unready and do not throw). `imageWidth` / `imageHeight` are `0` until then — do not use them as atlas frame size before ready. Start the loop anyway; check readiness in `render`. Camera (`setCamera`) offsets `fillRect` / images / text / lines / `strokeCircle`, not `setPixel` / `blitPixels`. `setCameraZoom` (default `1`) also scales those world sizes; non-positive zoom resets to `1`. `measureText` ignores pan and zoom (font pixels at zoom 1 — measure HUD after `pushCamera` + `setCameraZoom(1)`). `getMouseX` stays in canvas pixels; `getMouseWorldX` / `screenToWorld` add the camera and divide by zoom. HUD: `pushCamera` + `setCamera(0, 0)` + `setCameraZoom(1)` + draw + `popCamera`. `drawImageEx` flip/rotate around `(ox, oy)` (default dest top-left): `flipX` without `ox` draws to the left of `x` — set `ox` to `w / 2` for in-place facing. `drawImageEx` `tint` is multiply (white is identity); white hit-flash needs `tintFill: true`. `setPixelated(true)` is opt-in crisp pixels; `createCanvas` turns it back off. Example: `Examples/Games/game_sprite_smoke.malda`. *Lint: docs-only.*

**`game.setBlend` sticks until you reset it.** `"add"` / `"multiply"` / `"screen"` apply to every later `fillRect` / image / text draw (not `setPixel` / `blitPixels`). `clear()` still wipes the frame in `"alpha"` and does **not** restore the mode — call `setBlend("alpha")` after sparks. Unknown names become `"alpha"`. `createCanvas` resets blend. Example: `Examples/Games/game_sprite_smoke.malda`. *Lint: docs-only.*

**`three.createTexture` / `three.loadGLTF` are ready later, not now.** The calls return a handle/group immediately. `createStandardMaterial({ "map": handle })` leaves `map` unset until the texture is ready (missing files stay unready and do not throw). `loadGLTF` is a group you can `add` right away; children appear when `modelIsReady` is true. Failures stay unready. Orbit controls are not in the wrapper. Example: `Examples/Games/three_textured.malda`. *Lint: docs-only.*

**`three.mandelbrotOrbit` is JavaScript BigInt, not the interpreter.** Pass **decimal strings** for the center (`"-0.75"`, not a MALDA float). Host numbers are IEEE double and will round a deep C before the orbit is built. The helper packs a 1-row float texture; `createShaderMaterial` / `setUniform` unwrap that handle for `sampler2D`. Interpreter and C# transpile do not run `three.*`. Example: `Examples/Games/three_shader_mandelbrot.malda`. *Lint: docs-only.*

**The interpreter and `malda compile --mode transpile` are different backends.** A program that
runs under the interpreter is not automatically a program that compiles. Prefer the
interpret/transpile pair suite (`InterpretTranspilePairTests`) when you need a shippable
`.exe`. Escape sequences inside `$"..."` (for example `\n`,
`\r`, `\t`) are valid in both; if transpile fails with a C# string error (`CS1039`), inspect
`GeneratedProgram.cs` next to `-o` — and `build_errors.txt` in that same folder. Unknown
escapes (e.g. `\x`, or a single `\d` meant for regex) are a **lexer error** — write `\\d` in
a string when you need a literal backslash for a regex. Product-level support (agents, HTTP
servers, workflows vs browser DOM) is summarized in
[`docs/spec/backend-capability-matrix.md`](../spec/backend-capability-matrix.md). *Lint: docs-only.*

**Colour and Unicode borders disappear when you pipe output.** Spectre.Console strips ANSI
escapes when stdout is not a terminal, and MALDA also turns off Unicode capabilities for
redirected / non-terminal output. So `malda prog.malda > out.txt` or a piped stdin test
produces plain text — and `"rounded"` / `"heavy"` panel borders fall back to square corners
(square box-drawing) even though those styles work in an interactive terminal. Under a
non-UTF-8 console codepage (common default in Windows Git Bash) box-drawing can also arrive
as mojibake — same non-bug class, different symptom. Do not debug this; it is correct
behaviour for a non-TTY / mismatched encoding. *Lint: docs-only.*

**`AnsiConsole.panel` border styles are three values, not Spectre's full set.** Only
`"rounded"`, `"double"` and `"heavy"` are recognised. Anything else — including `"square"`,
`"ascii"`, `"none"`, or a typo — silently becomes square. There is no error. *Lint: check: malda-gotcha (`borderStyle` literal).*

**`AnsiConsole.panel` renders unparseable markup literally.** The body and title are parsed
as markup, but content that is not valid markup — arbitrary JSON, code, a stack trace with
brackets — falls back to literal text instead of raising. So a malformed tag shows up as
text rather than as an error. The same markup parsing applies inside `AnsiConsole.table`
cells and headers. *Lint: docs-only.*

**`math.floor` / `round` / `ceil` still return floats.** Integer sinks (counts, indexes,
seeds, `str.repeat`, …) coerce whole-valued floats automatically, so
`str.repeat("-", math.floor(n / 2))` works. The value is still tagged float: `print` shows
`1` not `1.0`, and a fractional float such as `2.7` is still rejected. Use `int(...)` when
you want an integer value, not only an integer-accepting call. *Lint: docs-only.*

**`math.matmul` inner dimensions must match.** `math.dot` is 1D only; `math.matmul` is 2D@2D,
2D@1D, or 1D@2D. A shape mismatch throws rather than broadcasting. *Lint: docs-only.*

**`nn.dense` weights are `[in, out]`.** That is the same layout as `math.matmul(x, weights)`.
`nn.dense` returns `{ pre, out }`. `nn.denseBackward` needs that `pre` whenever the activation
is not `linear`, because `dRelu` / `dSigmoid` / the other `nn.d*` helpers differentiate the
pre-activation. `nn.mseGrad` is elementwise `pred - target` (the gradient of `1/2 (p-t)^2`),
which is not the gradient of `nn.mse` (that averages). `leakyRelu` and `elu`
inside `dense` use the default alpha (`0.01` and `1`). `math.sigmoid` / `tanh` / `softmax`
stay, and `nn.sigmoid` / `tanh` / `softmax` call the same functions. `nn.relu`, `nn.mse`,
and `nn.crossEntropyFromLogits` are only on `nn`. There is no autograd tape.
A CHW picture wrapped in one more list is a batch of one: `input[0][0][0]` is a row, and
`Conv2D.forward` returns NCHW. One picture stays CHW, so that slot is a number.
`nn.sequential` builds only `Dense` rows. A conv block, and a net made of smaller nets,
is `new Sequential([...])`, including a nested `Sequential` or a class with `forward` and
`backward` (`sgd`, `train`, and `eval` are optional). `train()` / `eval()` on `Sequential` and
`Parallel` call the same method on every child that defines it. `Dense.forward` accepts a
vector or a `[batch, inFeatures]` matrix. `Flatten` of NCHW keeps that batch axis;
CHW still becomes one vector. `nn.mse` on two matrices is the mean over every cell.
`Sequential.fit(inputs, targets, epochs, lr, loss?, batchSize?, shuffle?)` stays one sample
at a time when `batchSize` is omitted or `1`. A larger batch stacks samples, and `shuffle`
reorders each epoch with `math.randomInt` after `math.seed`. `new Parallel([branch, ...], "add")`
sums same-shaped outputs and sends the same upstream to every branch. `"concat"` joins vectors,
or joins CHW / NCHW maps on the channel axis, and `backward` splits that axis. `new Identity()`
is the skip. See Reference Manual 14.10.1, 14.10.2, and 14.11.6.
`net.state()` copies the weights into a plain object (`type` plus the parameter arrays, and
`layers` / `branches` for containers). `net.load(state)` does **not** build layers: construct
the same net first, then load. It checks every type and shape before writing, so a state for
another shape throws and changes nothing. Save with `io.writeFile(path, toJSON(net.state()))`,
restore with `net.load(parseJSON(io.readFile(path)))`. Activation, stride, and dropout `p` come
from the constructor, not the state. `grads()` is that same tree for the last `backward`: copies, so editing them does not change `sgd`. A layer with parameters throws until `backward`. `BatchNorm2D` leaves `runningMean` / `runningVar` out of `grads()`. Clip, decay, or Adam stays in the program: write the new numbers into a `state()` object and `load` it. See Reference Manual 14.10.3 and 14.10.4. *Lint: docs-only.*

**Flat built-in names are deprecated aliases.** `sqrt(16)` and `Math.sqrt(16)` both run, but
the language server reports both as deprecated. Prefer `math.sqrt(16)`. See the namespace
rule in [`malda-syntax.md`](malda-syntax.md). *Lint: check: malda-style.*

**Typed prompts send `response_format` to OpenAI-compatible chat APIs** when `-> Type` is set
and the body is not a Mode C `gather:` instance. In-process GGUF (LLamaSharp) converts the
same schema to a **GBNF grammar** and constrains sampling (Mode A / Mode C extract). Tool
rounds (Mode B) stay unconstrained so the model can emit tool calls. MALDA also appends a
compact **schema appendix** to the system message. Validation + repair retries still run
after the reply. If an OpenAI-compatible backend rejects `response_format` (including tools
+ `json_schema`), the host retries once without it (keeps tools) and remembers that backend.
Supported modes: **A** typed structured (no tools); **B** tools listed, structured-if-supported
(one call); **C** `gather:` then a typed extract without tools — see
`Examples/Prompts/prompt_tools_mode.malda` and `prompt_tools_then_structured.malda`. *Lint: docs-only.*

## Before you say it works

Look up any built-in you are unsure about in [`malda-builtins.tsv`](malda-builtins.tsv) —
one lookup, five columns (`name`, preferred call, arguments, notes, returns). Notes hold
footguns; **returns** is where null-vs-empty and typed results live. The preferred-call
column uses `<array>.append` for member-style methods — that is a receiver method, not a
free-function namespace:

```bash
awk -F'\t' '$1 == "randomInt"' docs/llm/malda-builtins.tsv
```

(`grep -P` is not reliable in Windows Git Bash; prefer `awk` as above, or
`grep -E '^randomInt	'` with a literal tab.)

Then run the program. [`README.md`](README.md) describes how to smoke-test programs that
read input or use randomness, which are exactly the ones that look untestable.
