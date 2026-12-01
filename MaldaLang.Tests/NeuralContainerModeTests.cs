// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

namespace MaldaLang.Tests;

/// <summary>
/// N16: <c>train()</c> / <c>eval()</c> walk containers, and a user class is a layer.
/// </summary>
[Collection("Sequential")]
public class NeuralContainerModeTests : TestBase
{
    private const string Program = """
        class Scale {
            var steps = 0;
            function forward(x) {
                return [x[0] * 2.0];
            }
            function backward(upstream) {
                return [upstream[0] * 3.0];
            }
            function sgd(lr) {
                this.steps = this.steps + 1;
            }
        }

        class Pass {
            function forward(x) {
                return [x[0] + 1.0];
            }
            function backward(upstream) {
                return upstream;
            }
        }

        class Gate {
            var open = true;
            function forward(x) {
                return x;
            }
            function backward(upstream) {
                return upstream;
            }
            function train() {
                this.open = true;
            }
            function eval() {
                this.open = false;
            }
        }

        var scale = new Scale();
        var net = new Sequential([scale, new Pass()]);
        print(int(net.forward([3.0])[0]));
        print(int(net.backward([1.0])[0]));
        net.sgd(0.5);
        print(scale.steps);

        var added = new Parallel([new Scale(), new Pass()], "add");
        print(int(added.forward([4.0])[0]));
        print(int(added.backward([1.0])[0]));

        var drop = new Dropout2D(0.5);
        var gate = new Gate();
        var inner = new Sequential([drop, new Pass()]);
        var parallel = new Parallel([inner, gate], "concat");
        var outer = new Sequential([parallel]);
        print(drop.training);
        print(gate.open);
        outer.eval();
        print(drop.training);
        print(gate.open);
        outer.train();
        print(drop.training);
        print(gate.open);

        try {
            outer.state();
        } catch (e) {
            print(string(e));
        }
        """;

    private static readonly string[] Expected =
    {
        "7",
        "3",
        "1",
        "13",
        "4",
        "true",
        "true",
        "false",
        "false",
        "true",
        "true",
        "state() unsupported layer type: Pass"
    };

    [Fact]
    public void Containers_PropagateModeAndCallUserLayers()
    {
        var output = RunProgram(Program).Replace("\r", "").Trim().Split('\n');
        Assert.Equal(Expected, output.Select(line => line.Trim()).ToArray());
    }

    [Fact]
    public void Containers_MatchInTranspiledMode()
    {
        var interpreted = RunProgram(Program).Replace("\r", "");
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(Program);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted, transpiled.StdOut.Replace("\r", ""));
    }

    [Fact]
    public void Containers_MatchJavaScript()
    {
        InterpretJsPair.AssertSameFromSource(Program, "neural container mode");
    }
}
