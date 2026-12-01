// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

namespace MaldaLang.Tests;

/// <summary>
/// N17: a batch stays a batch through Flatten and Dense, and fit can group samples.
/// </summary>
[Collection("Sequential")]
public class NeuralBatchTests : TestBase
{
    private const string Program = """
        print(int(nn.mse([[2.0, 0.0], [0.0, 0.0]], [[0.0, 0.0], [0.0, 0.0]])));

        var layer = new Dense(1, 1, "linear", 0.0);
        layer.weights[0][0] = 2.0;
        layer.bias[0] = 1.0;
        var batch = layer.forward([[1.0], [3.0]]);
        print(int(batch[0][0]));
        print(int(batch[1][0]));
        var dInput = layer.backward([[1.0], [1.0]]);
        print(int(dInput[0][0]));
        print(int(dInput[1][0]));
        layer.sgd(0.5);
        print(int(layer.weights[0][0]));
        print(int(layer.bias[0]));

        var flat = new Flatten();
        var rows = flat.forward([
            [[[1.0, 2.0], [3.0, 4.0]]],
            [[[5.0, 6.0], [7.0, 8.0]]]
        ]);
        print(rows.length);
        print(rows[0].length);
        print(int(rows[1][3]));
        var restored = flat.backward([[10.0, 20.0, 30.0, 40.0], [50.0, 60.0, 70.0, 80.0]]);
        print(int(restored[1][0][1][1]));
        var chw = flat.forward([[[1.0, 2.0], [3.0, 4.0]]]);
        print(chw.length);
        print(int(chw[3]));

        var online = new Sequential([new Dense(1, 1, "linear", 0.0)]);
        var inputs = [[1.0], [3.0]];
        var targets = [2.0, 6.0];
        print(int(online.fit(inputs, targets, 1, 0.5)));
        print(int(online.layers[0].weights[0][0]));
        print(int(online.layers[0].bias[0]));

        var grouped = new Sequential([new Dense(1, 1, "linear", 0.0)]);
        print(int(grouped.fit(inputs, targets, 1, 0.5, "mse", 2, false)));
        print(int(grouped.layers[0].weights[0][0]));
        print(int(grouped.layers[0].bias[0]));

        var pictures = new Sequential([new Flatten(), new Dense(4, 1, "linear", 0.0)]);
        pictures.layers[1].weights[0][0] = 1.0;
        pictures.layers[1].weights[1][0] = 1.0;
        pictures.layers[1].weights[2][0] = 1.0;
        pictures.layers[1].weights[3][0] = 1.0;
        pictures.layers[1].bias[0] = 0.0;
        var imageLoss = pictures.fit([
            [[[1.0, 0.0], [0.0, 0.0]]],
            [[[0.0, 1.0], [0.0, 0.0]]]
        ], [1.0, 1.0], 1, 0.0, "mse", 2, false);
        print(int(imageLoss));
        var scored = pictures.forward([
            [[[1.0, 0.0], [0.0, 0.0]]],
            [[[0.0, 1.0], [1.0, 0.0]]]
        ]);
        print(scored.length);
        print(int(scored[0][0]));
        print(int(scored[1][0]));

        var norm = new Sequential([new BatchNorm2D(1), new Flatten()]);
        var ny = norm.forward([
            [[[0.0, 0.0], [0.0, 0.0]]],
            [[[2.0, 2.0], [2.0, 2.0]]]
        ]);
        print(ny.length);
        print(ny[0].length);
        print(ny[0][0] < 0);
        print(ny[1][0] > 0);

        function train(shuffle) {
            math.seed(7);
            var net = new Sequential([new Dense(1, 1, "linear", 0.0)]);
            var xs = [[0.0], [1.0], [2.0], [3.0], [4.0], [5.0], [6.0], [7.0]];
            var ys = [0.0, 1.0, 0.0, 1.0, 0.0, 1.0, 0.0, 1.0];
            net.fit(xs, ys, 1, 0.5, "mse", 1, shuffle);
            return net.layers[0].weights[0][0];
        }
        var still = train(false);
        var mixed = train(true);
        var again = train(true);
        print(mixed == again);
        print(still != mixed);
        """;

    private static readonly string[] Expected =
    [
        "1",
        "3", "7", "2", "2", "0", "0",
        "2", "4", "8", "80", "4", "4",
        "4", "4", "2",
        "20", "10", "4",
        "0", "2", "1", "2",
        "2", "4", "true", "true",
        "true", "true"
    ];

    [Fact]
    public void Batch_FlowsThroughFlattenAndDense()
    {
        var output = RunProgram(Program).Replace("\r", "").Trim().Split('\n');
        Assert.Equal(Expected, output.Select(line => line.Trim()).ToArray());
    }

    [Fact]
    public void Batch_MatchesInTranspiledMode()
    {
        var interpreted = RunProgram(Program).Replace("\r", "");
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(Program);
        Assert.Equal(0, transpiled.ExitCode);
        Assert.Equal(interpreted, transpiled.StdOut.Replace("\r", ""));
    }

    [Fact]
    public void Batch_MatchesJavaScript()
    {
        InterpretJsPair.AssertSameFromSource(Program, "neural batch pipeline");
    }
}
