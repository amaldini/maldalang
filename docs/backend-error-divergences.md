# Backend error paths

**Status:** decided — the interpreter is the contract, and C# and JavaScript throw or return the same text  
**Decided:** 2026-11-30

These four cases used to disagree. They no longer do. A program that catches the error and prints it sees the same line on every backend.

| Case | Behavior on every backend |
|------|---------------------------|
| Read out of range: `[1, 2, 3][3]`, `a[-1]` | throws `Array index out of bounds.` |
| Index a string: `"abc"[0]`, `"abc"[5]` | throws `Only arrays can be indexed with integers, or objects/dictionaries can be indexed with strings.` A write throws `Only arrays can be indexed.` |
| Index that is not a whole number: `a[1.5]`, `a["1"]` | throws `Array index must be an integer.` `a[1.0]` is index 1 |
| Division by zero: `5 / 0`, `5 % 0`, `5.0 / 0`, `a[0] /= 0` | throws `Division by zero.` |
| `int("abc")`, `int("")`, `int("3.5")`, `int("1e3")` | `0`. `int(" 7 ")` is `7`, `int("-42")` is `-42`, `int(3.9)` is `3` |
| `int(true)`, `int(null)` | throws `Cannot convert to int` |
| `int(1e20)` | `-2147483648`, the unchecked 32-bit cast (`int.MinValue`), including a non-finite float |
| Write past the end: `a[5] = 9` on a 3-item array | pads with `null`, so the array is `[…, null, null, 9]`. A negative index throws `Array index out of bounds.`, and so does `a[9] += 1`, because the read happens first |

`int()` of a bad string returns `0` on purpose. `toIntOrNull` is how a program tells a bad input from a real zero. The earlier note that the interpreter threw on `int("abc")` was already out of date when this decision was written: the builtin, the spec (§7.4) and the reference manual all return `0`.

`ErrorPathStatement` in `MaldaLang.Tests/Fuzz/BackendFuzzProgramGenerator.cs` generates the array, division and `int(string)` cases. `BackendErrorPathParityTests` locks the messages above, including the string index and `int(true)` / `int(null)`, which the fuzzer does not draw.

Where to look:

- Interpreter: `Interpreter.Expressions.cs` and `Interpreter.Lvalues.cs` (index), `Interpreter.Operators.cs` (division), `BuiltInFunctions.Conversion.cs` (`int()`).
- C#: `RequireArrayIndex` and `IntBuiltin` in the transpiled `RuntimeHelpers` (`CSharpTranspiler.RuntimeHelpers.cs`) and in `MaldaLang.Compiler/RuntimeHelpers.cs`.
- JavaScript: `getIndex` / `setIndex`, `divide` / `modulo` and `intBuiltin` in `Examples/Web/wwwroot/malda-js-runtime.js`.
