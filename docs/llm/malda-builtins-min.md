# MALDA builtins (minimum set for codegen)

*Applies to: MALDA 1.0.55*

**If a name is not in [`malda-builtins.tsv`](malda-builtins.tsv), it does not exist — do not
invent it.** The TSV is generated from the engine and guarded by a test, so absence from it
is authoritative, not merely a documentation gap.

A curated introduction, not the catalog. For one specific name, look it up in the generated
table, which lists every built-in with its preferred spelling, its arguments, and any gotcha:

```bash
awk -F'\t' '$1 == "randomInt"' docs/llm/malda-builtins.tsv
# randomInt  math.randomInt  2 arguments: (min, max)  min and max are BOTH included ...
```

The third column is the arity the built-in enforces, in its own words: call it wrongly and
the runtime error says exactly that. An empty third column means the built-in is variadic —
`all(...tasks)` and the `ui*` component builders, which all take `(props?, ...children)`.

Full prose catalog: `ReferenceManual/13-built-in-functions.html` and `MaldaLang/BuiltIns/`.

## What exists at the top level

Knowing *what to look for* is most of the problem. These names are globals; everything else
you call is either a built-in function or a class you construct with `new`.

| Global | Role |
|--------|------|
| `math` | Arithmetic, rounding, trig, random. Also `math.PI`, `math.E`, `math.TAU`, `math.INF`, `math.NaN` |
| `str` | String operations: case, trim, split/join, regex, hashing, base64 |
| `io` | Console, files, paths, environment, git |
| `AnsiConsole` | Rich terminal output: `markupLine`, `markup`, `table`, `panel`, `tree`, `status`, `prompt`, `progress` |
| `ui` | Server-driven UI composition (web/full-stack apps) |
| `result` / `option` | `Result` and `Option` constructors and combinators |
| `grounded` | `grounded.wrap(value, citations?)` — payload plus `{ source, id?, span? }` |
| `cap` | `cap.fileRead` / `httpGet` / `mcpCall` / `shell` — unforgeable tokens; `cap.confine` then `cap.read` / `fetch` / `invoke` / `run`. Scaffold: `malda new agent` |
| `trace` | `trace.span` / `trace.journal` / `trace.lastUsage` — run journal |
| `expect` / `stream` / `race` / `firstOk` | Eval assertion (`malda eval` runs `suite` cases), chunked output, structured concurrency. Cassettes: `MALDA_RECORD` / `MALDA_REPLAY` / `MALDA_REPLAY_STRICT` |

Built-in classes you instantiate with `new`: `LLMClient`, `OpenRouterClient`,
`LlamaCppClient`, `LlamaEmbedder`, `Agent`, `CodingAgent`, `MALDACodingAgent`, `DevAgent`,
`GitAgent`, `HumanAgent`, `Tool`, `Conversation`, `VectorDB`, `GraphMemory`, `SqliteClient`,
`PostgresClient`, `SqlServerClient`, `HttpServer`, `RestServer`, `RestClient`, `LLMServer`,
`MCPClient`, `MCPServer`, `ACPClient`, `ACPServer`, `ACPAgentTool`, `HTMLCache`,
`SerialConnection`, `ArduinoConnection`, `OnnxModel`.

## I/O and basics

| Call | Role |
|------|------|
| `io.print(x)` | Console output, appends a newline. There is **no** `println` |
| `io.input(prompt?)` | Read one line from stdin |
| `sleep(ms)` | Real-time delay (prefer over busy loops) |
| `string(x)` / `int(x)` / `float(x)` / `bool(x)` | Coerce. `toIntOr(x, fallback)` / `toIntOrNull(x)` do not throw |
| `str.text(x)` / `str.trimText(x)` | Null-safe coerce / trim (`null` → `""`; unlike `string(null)` → `"null"`) |
| `io.getEnvOr(name, default?)` | Env lookup that never returns `null` (default `""`) |
| `str.length(s)`, array `.length`, indexing `a[i]` | Size and access |

## Strings / JSON

| Call | Role |
|------|------|
| `parseJSON(text)` | Parse a JSON string → object/array |
| `toJSON(value)` | Serialize to a JSON string |
| `str.upper/lower/trim/split/join/replace` | Common string ops |
| `str.repeat(s, count)` | Repeat a string; `count` must be an integer or a **whole-valued** float |
| `+` / `$"…"` | Concatenation, or `$`-prefixed interpolation (`$"n={n}"`). Plain `"n={n}"` prints the braces literally. Prompt bodies interpolate without `$` |

`parseJson` (lowercase `s`) is a **different** built-in — a schema-validating parser for LLM
output. Do not reach for it to read JSON.

## Arrays / maps

Arrays use **member-style** methods (`items.append(x)`), not free functions. That is a
different convention from `str.length(s)` / `math.sqrt(x)`. There is no `arr` namespace —
`arr.append(history, x)` and `arr.length(history)` do not exist. In
[`malda-builtins.tsv`](malda-builtins.tsv) the preferred-call column writes these as
`<array>.append` / `<array>.pop` / `<array>.shift` to mark a method on the receiver.

| Pattern | Role |
|---------|------|
| `[1, 2, 3]` | Array literal |
| `dict { "a": 1 }` | Dict literal |
| `{ "a": 1 }` | Object literal (common in APIs) |
| index `items[i]`, member `obj.field` | Access |
| `items.length` | Element count — a **property**, not a call (`items.length()` errors). Also `str.length(items)` |
| `items.append(x)` | Append one item (method on the array) |
| `items.pop()` / `items.shift()` | Remove last / first element |
| `items.except(other)` | New array of values that are not in `other` (order/duplicates kept) |

## Math and randomness

| Call | Role |
|------|------|
| `math.abs/round/floor/ceil/sqrt/pow/min/max/sum/average` | Arithmetic |
| `math.zeros(n)` / `math.zeros(rows, cols)` | 1D or 2D nested array of `0.0`; each 2D row is a fresh array |
| `math.dot` / `matmul` / `transpose` | Vector dot; 2D@2D / 2D@1D / 1D@2D; 2D transpose |
| `math.sigmoid` / `tanh` / `softmax` | Same functions as `nn.sigmoid` / `tanh` / `softmax`. `nn.relu`, `nn.mse`, and `nn.crossEntropyFromLogits` are only on `nn` |
| `nn.dense` / `denseBackward` | One dense layer. Weights are `[in, out]`. Backward needs the forward `pre` when the activation is not `linear` |
| `new Dense` / `new Sequential` / `nn.sequential` | `Dense.forward` takes a vector or a `[batch, inFeatures]` matrix. `new Sequential` stacks any layer with `forward` and `backward`, including a nested `Sequential` or a class you write (`sgd` / `train` / `eval` optional). `train()` and `eval()` call the same method on every child that has it. `nn.sequential` builds only `Dense` from `[in, out, activation?, scale?]` rows. `fit(inputs, targets, epochs, lr, loss?, batchSize?, shuffle?)` is SGD (`mse` or `crossEntropy`). `batchSize` defaults to 1 (one sample at a time; a vector output). A larger batch stacks samples and returns one row per sample. `shuffle` follows `math.seed`. Not a tape and not Adam. Every built-in layer has `state()` / `load(state)`: load into a net built the same way. `grads()` copies the last `backward` in that shape; a parameterized layer throws until `backward`. `BatchNorm2D` omits `runningMean` / `runningVar`. An embedding `table` gradient is zeros except the selected row |
| `new Parallel` / `new Identity` | Same input to every branch. `merge` is `add` (same shape; backward sends the same upstream and sums the input gradients) or `concat` (vectors, or the channel axis of a CHW or NCHW map; backward splits that axis). `train()` and `eval()` walk the branches. `Identity` returns the input and has no weights. No tape |
| `new Conv` / `Embedding` / `Rnn` / `LayerNorm` / `Attention` / `SelfAttention` | Same contract as `Dense`: `forward`, `backward`, `sgd`. `SelfAttention(dim, scale?)` projects with `wq` / `wk` / `wv` (`[dim, dim]`); sequence length is the row count. `Attention(length, dim, scale?)` is unchanged. No tape |
| `new Conv2D` / `MaxPool2D` / `AvgPool2D` / `Flatten` / `GlobalAvgPool2D` / `GlobalMaxPool2D` / `BatchNorm2D` / `Dropout` / `Dropout2D` / `Activation` | Spatial layers, plus `Dropout` on a vector, a matrix, or any nested numeric tensor. CHW when `input[0][0][0]` is a number; NCHW when it is a row. `Flatten` turns CHW into one vector and NCHW into `[batch, features]`. Same `forward` / `backward` / `sgd` contract. No tape |
| `nn.leakyRelu` / `elu` / `gelu` / `silu` / `softplus` | Extra activations (scalar or elementwise). `dRelu` / `dSigmoid` / … are derivatives of the pre-activation |
| `nn.mseGrad` / `softmaxGrad` | `pred - target`, and `softmax(logits) - oneHot(target)`. `mseGrad` is not the gradient of averaged `mse` |
| `math.floor` / `round` / `ceil` / `sqrt` | Always return a **float**; whole-valued results coerce at integer sinks (`repeat`, indexes, …) |
| `math.randomInt(min, max)` | Random integer, **both endpoints included** |
| `math.random()` / `math.randomFloat(min, max)` | Random floats |
| `math.seed(n)` | Pin the sequence so a run is reproducible and testable |
| `math.anneal(initial, cost, neighbor, options?)` | Simulated annealing; `cost`/`neighbor` (and optional `cooling`) are lambdas |

## AnsiConsole

| Call | Role |
|------|------|
| `AnsiConsole.markupLine(text)` | Markup + trailing newline |
| `AnsiConsole.markup(text)` | Markup, **no** trailing newline |
| `AnsiConsole.panel(body, title?, border?)` | Bordered box; body and title parse markup |
| `AnsiConsole.table(rows, title?, columns?)` | Table; **cell values and headers parse markup too** |
| `AnsiConsole.tree(label, items?)` | Tree; items are strings or `{ "label", "children"? }` |
| `AnsiConsole.status(message, action?)` | Spinner around optional 0-arg callback |
| `AnsiConsole.progress(callback)` | `ctx.addTask` / `increment` / `isFinished` |
| `AnsiConsole.prompt(config)` | Interactive `{ type, message, defaultValue? }` — not pipe-friendly |

`io.getEnv(name)` returns **`null`** when unset (not `""`). See the TSV `returns` column.

Markup tags (Spectre.Console): styles `bold`, `dim`, `italic`, `underline`, `strikethrough`;
colours `black`, `red`, `green`, `yellow`, `blue`, `magenta`, `cyan`, `white`, `grey` /
`gray`, plus `bright*` forms (`brightred`, …); close with `[/]`. Combine as
`[bold blue]…[/]`. Double a bracket to print it literally: `[[` / `]]`.

`panel` `borderStyle` values that mean something: `"rounded"`, `"double"`, `"heavy"`.
Anything else silently becomes square. Piped / redirected output also collapses Unicode
borders to square — see [`malda-gotchas.md`](malda-gotchas.md).

## Files / OS (when needed)

`io.readFile`, `io.writeFile`, `io.copyFile`, `io.pathExists`, `io.pathJoin`, `io.isPathUnder`, `io.listDirectory`, `io.glob`,
`io.grep`, `io.getEnv`, and the `io.git*` family. PDF text (digital layer, no OCR):
`pdf.extractText(path, password?)` (CallBuiltIn name `extractPdfText`) and
`doc.extractText(path)` for `.docx` (CallBuiltIn name `extractDocxText`). Grep the TSV for
exact arguments rather than guessing.

## HTTP / web

| Pattern | Role |
|---------|------|
| `@GET("/path")` / `@POST(...)` | REST handlers on functions |
| `@PAGE("/path")` | HTML/page handler (route-first HTML strings) |
| `RedirectTo(url)` | Redirect response helper (see web examples) |
| `http.enableSession(secret)` / `disableSession` | Signed session cookie; `req.session` get/set/flash |
| `http.enableCsrf(secret)` + `csrfField(...)` | Cookie + form `_csrf` must match (see gotchas) |
| `http.mount(restServer)` | Serve API + UI on one `HttpServer` port (`new RestServer()` defers port) |
| `bindForm` / `formErrors` / `pageLayout` | CSRF-aware forms and simple `@PAGE` chrome |
| `enqueueJob` / `claimJob` / `completeJob` / `failJob` / `getJob` / `listJobs` | Lightweight job queue in `./.malda/jobs.db` or `MALDA_JOBS_CONNECTION` (not durable workflows) |

### Server-driven UI (`ui.*`)

Prefer this when building component trees (not raw HTML pages). There is **no JSX** and no
HTML-string children — compose nodes with `ui.*` helpers.

| Pattern | Role |
|---------|------|
| `ui.control(props, children?, key?)` | V2 signature for controls (`ui.button`, `ui.column`, `ui.text`, …). `props` is an object/dict |
| `ui.mount(root, sessionId?)` / `ui.render(root, sessionId?)` | Mount or diff a tree; returns a patch envelope |
| `ui.mountEnvelope(root, sessionId?, options?)` | Mount + snapshot + resync helper in one call |
| `ui.dispatchEvent(event, sessionId?, sequence?)` / `ui.pullEvent(sessionId?)` | Client → server event queue. `sessionId` is always 2nd; `sequence` is optional 3rd |
| `ui.run(state, view, update, sessionId?)` | Mount `view(state)`, then `state = update(state, event)` + render per event; `update` returning `null` stops it and `ui.run` returns the last state |
| `ui.state` / `ui.getState` / `ui.setState` / `ui.pinState` (or `componentState*`) | Server-side component state (peek vs get-or-create; pin = no TTL/LRU) |
| `component Name(...) { … }` + `@ACTION` / `@LIVE` | Full-stack component model (see Reference Manual) |

Use `@PAGE` + `pageLayout` for route-first HTML; use `ui.*` (+ optional `component`) for
tree/patch UI. Grep `malda-builtins.tsv` for a control name (`uiButton`, `uiDataGrid`, …);
call it as `ui.button(...)`, `ui.dataGrid(...)`.

API reference: `ReferenceManual/26-web-ui.html` (start at `25-web-ui-hub.html`).
Runnable shapes: `docs/llm/few-shot/19_ui_tree.malda`, `Examples/Web/ui_*.malda`,
`Templates/fullstack/`.

See also `Examples/Web/auth_cookie_login.malda`, `Examples/Web/form_validate_flash.malda`
(CSRF + `bindForm` + `validate` + flash), and `docs/tutorials/fullstack-sessions-auth.md`.

## AI

| Pattern | Role |
|---------|------|
| `prompt name(args) { user: "..."; }` | Prompt declaration |
| `prompt name(args) -> SchemaName { … }` + `await` | Typed prompt Mode A: no `gather:` → `response_format` + schema appendix + GBNF on in-process GGUF + validate/repair. Mode B (`tools:`) sends the same format/appendix with tools (no GBNF); if the backend rejects tools+json_schema, retry once without format. Mode C: `gather:` + `-> Type` — tool round then typed extract |
| `new OpenRouterClient(...)` / `LLMClient` | LLM clients (see `Examples/Prompts`, `Examples/AI_LLM`). OpenRouter: set `httpReferer` / `appTitle` / `appCategories` for app attribution stats. |
| `new Agent(...)` / `CodingAgent` | Agents + tools |

Structured await example: `Examples/Prompts/schema_prompt_structured.malda`
(and few-shot `docs/llm/few-shot/18_schema_prompt.malda`). Sum-type intents:
`Examples/Prompts/sum_type_intent_prompt.malda` (few-shot `20_sum_type_prompt.malda`).
Closed APIs: `Examples/Prompts/api_program_calc.malda` (`runProgram`; few-shot `21_api_program.malda`).
Typed `prompt … -> program(Api)` + `evalPrompt` fixture: `docs/llm/few-shot/28_api_program_prompt.malda`.
Durable: `step result = runProgram(prog)` — `docs/llm/few-shot/29_runprogram_in_step.malda`,
`Examples/Workflows/runprogram_in_step.malda`.
`validate("Intent", dict)` leaves a tagged dict; `asVariant("Intent", dict)` yields a variant for `match` (few-shot `25_as_variant.malda`).
`evalPrompt(instance, fixture)` fixture-tests a typed `PromptInstance` without an LLM (few-shot `27_eval_prompt.malda`).
`malda eval` runs `suite` / `case` / `expect` (ordinary `malda run` skips suites). Cassettes:
`MALDA_RECORD` / `MALDA_REPLAY` / `MALDA_REPLAY_STRICT` — few-shots `43_`–`48_`, chapter 24.

## Actors

| Pattern | Role |
|---------|------|
| `actor Name { message ...; on ... {} }` | Actor type |
| `spawn Name()` | Start actor |
| `send target.msg(args)` | Message send |
| `reply(value)` | Reply from handler |
| `sleep(ms)` | Allow async processing in demos |
