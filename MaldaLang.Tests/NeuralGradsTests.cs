// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

using MaldaLang.Tests.Planning;

namespace MaldaLang.Tests;

/// <summary>N18: <c>grads()</c> copies the last backward in the same tree as <c>state()</c>.</summary>
[Collection("Sequential")]
public class NeuralGradsTests : TestBase
{
    private const string Program = """
        class Pass {
            function forward(x) {
                return x;
            }
            function backward(upstream) {
                return upstream;
            }
        }

        function rank(value) -> int {
            if (typeOf(value) != "array") {
                return 0;
            }
            return 1 + rank(value[0]);
        }

        var bare = new Dense(1, 1, "linear", 0.0);
        try {
            bare.grads();
        } catch (e) {
            print(string(e));
        }
        try {
            bare.grads(1);
        } catch (e) {
            print(string(e));
        }

        var cold = new Sequential([new Dense(1, 1, "linear", 0.0), new Identity()]);
        try {
            cold.grads();
        } catch (e) {
            print(string(e));
        }

        var id = new Identity();
        print(id.grads()["type"] + " " + string(id.grads().containsKey("weights")));
        var pools = new Sequential([new Flatten(), new Dropout2D(0.0), new Activation("relu")]);
        print(pools.grads()["layers"][0]["type"] + " " + pools.grads()["layers"][2]["type"]);

        var dense = new Dense(1, 1, "linear", 0.0);
        dense.weights[0][0] = 2.0;
        dense.bias[0] = 0.0;
        dense.forward([3.0]);
        dense.backward([1.0]);
        var copied = dense.grads();
        copied["weights"][0][0] = 0.0;
        print(string(int(copied["bias"][0])) + " " + string(int(dense.grads()["weights"][0][0])));
        dense.sgd(1.0);
        print(string(int(dense.weights[0][0])));

        var left = new Dense(1, 1, "linear", 0.0);
        left.weights[0][0] = 2.0;
        left.bias[0] = 0.0;
        var net = new Sequential([new Parallel([left, new Identity()], "add")]);
        net.forward([4.0]);
        net.backward([1.0]);
        var branches = net.grads()["layers"][0]["branches"];
        print(branches[0]["type"] + " " + string(int(branches[0]["weights"][0][0])) + " " + branches[1]["type"]);

        var embed = new Embedding(3, 2, 0.0);
        embed.forward(1);
        embed.backward([0.5, -0.25]);
        var table = embed.grads()["table"];
        print(string(int(table[0][0])) + " " + string(int(table[1][0] * 4.0)) + " " + string(int(table[1][1] * 4.0)) + " " + string(int(table[2][1])));

        var conv = new Conv(1, 0.0);
        conv.forward([[2.0]]);
        conv.backward([[1.0]]);
        print("conv " + string(int(conv.grads()["kernel"][0][0])));

        var conv2 = new Conv2D(1, 1, 1, 1, "valid", 0.0);
        conv2.forward([[[1.0, 2.0], [3.0, 4.0]]]);
        conv2.backward([[[1.0, 1.0], [1.0, 1.0]]]);
        print("conv2d " + string(rank(conv2.state()["weights"])) + " " + string(rank(conv2.grads()["weights"])) + " " + string(int(conv2.grads()["bias"][0])) + " " + string(int(conv2.grads()["weights"][0][0][0][0])));

        var bn = new BatchNorm2D(1);
        bn.forward([[[[1.0, 3.0]]]]);
        bn.backward([[[[1.0, 0.0]]]]);
        var batch = bn.grads();
        print("batch " + string(batch.containsKey("gamma")) + " " + string(batch.containsKey("beta")) + " " + string(batch.containsKey("runningMean")) + " " + string(batch.containsKey("runningVar")));

        var rnn = new Rnn(1, 1, "linear", 0.0);
        rnn.forward([[1.0]]);
        rnn.backward([[1.0]]);
        print("rnn " + string(rnn.grads().containsKey("weightsXh")) + " " + string(rnn.grads().containsKey("weightsHh")) + " " + string(rnn.grads().containsKey("bias")));

        var norm = new LayerNorm(2);
        norm.forward([1.0, 3.0]);
        norm.backward([1.0, 0.0]);
        print("norm " + string(norm.grads()["gamma"].length) + " " + string(norm.grads()["beta"].length));

        var head = new Attention(1, 1);
        head.forward([[1.0]]);
        head.backward([[1.0]]);
        print("attention " + string(head.grads().containsKey("query")) + " " + string(head.grads().containsKey("key")));

        var custom = new Sequential([new Pass()]);
        try {
            custom.grads();
        } catch (e) {
            print(string(e));
        }
        """;

    private static readonly string[] Expected =
    {
        "Dense.grads() requires backward() first",
        "Dense.grads() expects no arguments",
        "Dense.grads() requires backward() first",
        "Identity false",
        "Flatten Activation",
        "1 3",
        "-1",
        "Dense 4 Identity",
        "0 2 -1 0",
        "conv 2",
        "conv2d 4 4 4 10",
        "batch true true false false",
        "rnn true true true",
        "norm 2 2",
        "attention true true",
        "grads() unsupported layer type: Pass"
    };

    [Fact]
    public void Grads_CopiesTheLastBackward()
    {
        var lines = RunProgram(Program).Replace("\r", "").Trim().Split('\n');
        Assert.Equal(Expected, lines.Select(line => line.Trim()).ToArray());
    }

    [Fact]
    public void Grads_MatchesInTranspiledMode()
    {
        var interpreted = RunProgram(Program);
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(Program);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted.Replace("\r", ""), transpiled.StdOut.Replace("\r", ""));
    }

    [Fact]
    public void Grads_MatchesJavaScript()
    {
        InterpretJsPair.AssertSameFromSource(Program, "neural grads");
    }

    [Fact]
    public void AdamGradsExample_PrintsOk()
    {
        var path = PlanningPaths.ResolveRepoFile("Examples", "AI_Theory", "adam_grads.malda");
        var output = RunProgram(File.ReadAllText(path));
        Assert.Contains("adam grads ok", output);
    }
}
