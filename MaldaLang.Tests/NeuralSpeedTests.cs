// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using Xunit;

namespace MaldaLang.Tests;

/// <summary>N20: the conv weight cache notices a later write.</summary>
[Collection("Sequential")]
public class NeuralSpeedTests : TestBase
{
    [Fact]
    public void ConvWeightEdit_IsVisibleOnTheNextForward()
    {
        var output = RunProgram("""
            var conv = new Conv2D(1, 1, 1, 1, "valid", 0.0);
            conv.weights[0][0][0][0] = 2.0;
            conv.bias[0] = 0.0;
            var first = conv.forward([[[4.0]]]);
            conv.weights[0][0][0][0] = 3.0;
            var second = conv.forward([[[4.0]]]);
            print(int(first[0][0][0]));
            print(int(second[0][0][0]));
            """).Replace("\r", "").Trim().Split('\n');

        Assert.Equal(new[] { "8", "12" }, output);
    }
}
