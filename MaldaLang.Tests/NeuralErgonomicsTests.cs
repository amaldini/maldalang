// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

namespace MaldaLang.Tests;

/// <summary>N19: N-D <c>Dropout</c> and projected <c>SelfAttention</c>.</summary>
[Collection("Sequential")]
public class NeuralErgonomicsTests : TestBase
{
    private const string Probe = """
        var drop = new Dropout(0.0);
        var v = drop.forward([1.0, 2.0]);
        var back = drop.backward([8.0, 9.0]);
        var m = drop.forward([[3.0, 4.0], [5.0, 6.0]]);
        var chw = drop.forward([[[7.0, 8.0]]]);
        var nchw = drop.forward([[[[9.0]]]]);
        var deep = drop.forward([[[[[10.0]]]]]);
        print(int(v[1]));
        print(int(back[0]));
        print(int(m[1][0]));
        print(int(chw[0][0][1]));
        print(int(nchw[0][0][0][0]));
        print(int(deep[0][0][0][0][0]));

        var held = new Dropout(0.5);
        held.eval();
        print(int(held.forward([4.0])[0]));
        print(held.training);
        print(held.grads()["type"]);

        var dense = new Dense(1, 1, "linear", 0.0);
        dense.weights[0][0] = 2.0;
        dense.bias[0] = 0.0;
        var net = new Sequential([dense, new Dropout(0.0)]);
        print(int(net.forward([3.0])[0]));
        net.eval();
        print(net.layers[1].training);

        var head = new SelfAttention(1, 1.0);
        head.wq[0][0] = 2.0;
        head.wk[0][0] = 0.0;
        head.wv[0][0] = 3.0;
        var plain = head.forward([[1.0], [1.0]]);
        var one = head.forward([[4.0]]);
        var causal = head.forward([[1.0], [1.0]], [[1.0, 0.0], [0.0, 1.0]]);
        print(int(plain[0][0]));
        print(int(plain[1][0]));
        print(int(one[0][0]));
        print(int(causal[0][0]));
        print(int(causal[1][0]));
        print(int(head.probs[0][1] * 1000));
        head.forward([[1.0], [1.0]]);
        var dInput = head.backward([[1.0], [0.0]]);
        print(int(dInput[0][0] * 10));
        print(int(dInput[1][0] * 10));
        var g = head.grads();
        print(int(g["wv"][0][0]));
        print(int(g["wq"][0][0]));
        head.sgd(1.0);
        print(int(head.wv[0][0]));
        print(int(head.wq[0][0]));
        print(int(head.wk[0][0]));
        print(head.state()["type"]);
        var copy = new SelfAttention(1, 1.0);
        copy.load(head.state());
        print(int(copy.wv[0][0]));

        math.seed(7);
        var train = new Dropout(0.5);
        var masked = train.forward([1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0]);
        var grad = train.backward([1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0]);
        var zeros = 0;
        var kept = 0;
        var same = true;
        for (var i = 0; i < masked.length; i = i + 1) {
            if (int(masked[i]) == 0) {
                zeros = zeros + 1;
            }
            if (int(masked[i]) == 2) {
                kept = kept + 1;
            }
            if (int(masked[i]) != int(grad[i])) {
                same = false;
            }
        }
        print(zeros > 0 && kept > 0 && same);

        try {
            var bad = new Dropout(1.0);
            print(bad.p);
        } catch (e) {
            print("p");
        }
        try {
            var early = new Dropout(0.0);
            early.backward([1.0]);
        } catch (e) {
            print("back");
        }
        try {
            var badHead = new SelfAttention(1, 1.0);
            badHead.forward([1.0]);
        } catch (e) {
            print("matrix");
        }
        """;

    private static readonly string[] Expected =
    {
        "2", "8", "5", "8", "9", "10",
        "4", "false", "Dropout",
        "6", "false",
        "3", "3", "12", "3", "3", "0",
        "15", "15", "1", "0",
        "2", "2", "0", "SelfAttention", "2",
        "true",
        "p", "back", "matrix"
    };

    [Fact]
    public void Layers_MatchTheLocalGradients()
    {
        var output = RunProgram(Probe).Replace("\r", "").Trim().Split('\n');
        Assert.Equal(Expected, output);
    }

    [Fact]
    public void Layers_MatchInTranspiledMode()
    {
        var interpreted = RunProgram(Probe).Replace("\r", "");
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(Probe);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted, transpiled.StdOut.Replace("\r", ""));
    }

    [Fact]
    public void Layers_MatchJavaScript()
    {
        InterpretJsPair.AssertSameFromSource(Probe, "dropout and self-attention");
    }

    /// <summary>
    /// The C# interpreter and the transpiler share one RNG. JavaScript draws a
    /// different sequence from the same seed, so the exact mask is not a
    /// cross-backend contract; the shared probe only requires a mixed mask
    /// whose backward repeats it.
    /// </summary>
    [Fact]
    public void SeededDropout_MatchesAcrossCsharpBackends()
    {
        const string seeded = """
            math.seed(7);
            var train = new Dropout(0.5);
            var masked = train.forward([1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0]);
            var grad = train.backward([1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0]);
            for (var i = 0; i < masked.length; i = i + 1) {
                print(int(masked[i]));
            }
            for (var j = 0; j < grad.length; j = j + 1) {
                print(int(grad[j]));
            }
            """;

        var interpreted = RunProgram(seeded).Replace("\r", "");
        Assert.Equal("0\n2\n2\n0\n0\n2\n0\n2\n0\n2\n2\n0\n0\n2\n0\n2", interpreted.Trim());
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(seeded);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted.Trim(), transpiled.StdOut.Replace("\r", "").Trim());
    }
}
