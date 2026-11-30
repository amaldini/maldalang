// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

namespace MaldaLang.Tests;

/// <summary>
/// The four error paths that used to disagree across backends. The interpreter is the
/// contract: out-of-range reads and division by zero throw a fixed message, a write past
/// the end pads with null, and <c>int()</c> of a non-integer string returns 0.
/// </summary>
[Collection("Sequential")]
public class BackendErrorPathParityTests
{
    private const string Source = """
        var a = [1, 2, 3];
        try { io.print(a[3]); } catch (e) { io.print("read-past " + e); }
        try { io.print(a[-1]); } catch (e) { io.print("read-neg " + e); }
        try { io.print("abc"[0]); } catch (e) { io.print("str0 " + e); }
        try { io.print("abc"[5]); } catch (e) { io.print("str5 " + e); }
        try { io.print(a[1.5]); } catch (e) { io.print("frac " + e); }
        io.print(a[1.0]);
        try { io.print(5 / 0); } catch (e) { io.print("div " + e); }
        try { io.print(5 % 0); } catch (e) { io.print("mod " + e); }
        try { io.print(5.0 / 0.0); } catch (e) { io.print("divf " + e); }
        try { io.print(5.0 % 0.0); } catch (e) { io.print("modf " + e); }
        var z = 0.0;
        try { a[0] /= z; } catch (e) { io.print("diveq " + e); }
        io.print(int("abc"));
        io.print(int(""));
        io.print(int("12x"));
        io.print(int(" 7 "));
        io.print(int("3.5"));
        io.print(int("1e3"));
        io.print(int("-42"));
        io.print(int(3.9));
        io.print(int(-3.9));
        try { io.print(int(true)); } catch (e) { io.print("int-bool " + e); }
        try { io.print(int(null)); } catch (e) { io.print("int-null " + e); }
        io.print(int(1e20));
        var b = [1, 2, 3];
        b[5] = 9;
        io.print(b);
        io.print(b.length);
        try { b[-1] = 1; } catch (e) { io.print("write-neg " + e); }
        try { b[9] += 1; } catch (e) { io.print("write-compound " + e); }
        try { "abc"[0] = "Z"; } catch (e) { io.print("write-str " + e); }
        """;

    [Fact]
    public void Interpreter_MatchesTheContract()
    {
        var output = TestBase.CaptureInterpretAsync(Source).GetAwaiter().GetResult();
        Assert.Contains("read-past Array index out of bounds.", output);
        Assert.Contains("read-neg Array index out of bounds.", output);
        Assert.Contains("str0 Only arrays can be indexed with integers, or objects/dictionaries can be indexed with strings.", output);
        Assert.Contains("str5 Only arrays can be indexed with integers, or objects/dictionaries can be indexed with strings.", output);
        Assert.Contains("frac Array index must be an integer.", output);
        Assert.Contains("div Division by zero.", output);
        Assert.Contains("mod Division by zero.", output);
        Assert.Contains("divf Division by zero.", output);
        Assert.Contains("modf Division by zero.", output);
        Assert.Contains("diveq Division by zero.", output);
        Assert.Contains("int-bool Cannot convert to int", output);
        Assert.Contains("int-null Cannot convert to int", output);
        Assert.Contains("-2147483648", output);
        Assert.Contains("write-neg Array index out of bounds.", output);
        Assert.Contains("write-compound Array index out of bounds.", output);
        Assert.Contains("write-str Only arrays can be indexed.", output);
        Assert.Contains("[1, 2, 3, null, null, 9]", output);
    }

    [Fact]
    public void CsharpTranspile_MatchesInterpreter()
    {
        InterpretTranspilePair.AssertSameFromSource(Source, "backend-error-paths");
    }

    [Fact]
    public void JavaScript_MatchesInterpreter()
    {
        InterpretJsPair.AssertSameFromSource(Source, "backend-error-paths-js");
    }
}
