// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System.Collections;
using MaldaLang.Interpreter;

/// <summary>
/// Transpiled <c>math.dot</c> / <c>matmul</c> and <c>nn.dense</c> enter here with the
/// values the expression already produced, and leave as those same shapes
/// (<c>double</c>, <c>List&lt;object&gt;</c>, dictionary). The numeric kernels are the ones
/// the interpreter uses.
/// </summary>
public static class NeuralFast
{
    public static object? Dot(object? a, object? b)
    {
        var left = Vector("dot", a, "first");
        var right = Vector("dot", b, "second");
        if (left.Length == 0 || right.Length == 0 || left.Length != right.Length)
            throw new RuntimeException("dot() expects two non-empty numeric vectors of the same length");
        return NeuralKernels.Dot(left, right);
    }

    public static object? MatMul(object? a, object? b)
    {
        var leftMatrix = IsMatrix(a);
        var rightMatrix = IsMatrix(b);
        if (!leftMatrix && !IsVector(a))
            throw new RuntimeException("matmul() expects numeric vectors or 2D matrices");
        if (!rightMatrix && !IsVector(b))
            throw new RuntimeException("matmul() expects numeric vectors or 2D matrices");
        if (leftMatrix && rightMatrix)
        {
            var left = Matrix("matmul", a, "first");
            var right = Matrix("matmul", b, "second");
            if (left.Length == 0 || right.Length == 0 || left[0].Length == 0 || right[0].Length == 0)
                throw new RuntimeException("matmul() expects non-empty matrices");
            if (left[0].Length != right.Length)
                throw new RuntimeException("matmul() inner dimensions must match");
            var product = new double[left.Length * right[0].Length];
            NeuralKernels.Gemm(NeuralKernels.PackRows(left), left.Length, right.Length, NeuralKernels.PackRows(right), right[0].Length, product, ReadOnlySpan<double>.Empty);
            return Rows(NeuralKernels.UnpackRows(product, left.Length, right[0].Length));
        }

        if (leftMatrix)
        {
            var left = Matrix("matmul", a, "first");
            var vector = Vector("matmul", b, "second");
            if (left.Length == 0 || left[0].Length == 0 || vector.Length == 0)
                throw new RuntimeException("matmul() expects non-empty matrices");
            if (left[0].Length != vector.Length)
                throw new RuntimeException("matmul() inner dimensions must match");
            var product = new double[left.Length];
            NeuralKernels.Gemm(NeuralKernels.PackRows(left), left.Length, vector.Length, vector, 1, product, ReadOnlySpan<double>.Empty);
            return ListOf(product);
        }

        var row = Vector("matmul", a, "first");
        var matrix = Matrix("matmul", b, "second");
        if (row.Length == 0 || matrix.Length == 0 || matrix[0].Length == 0)
            throw new RuntimeException("matmul() expects non-empty matrices");
        if (row.Length != matrix.Length)
            throw new RuntimeException("matmul() inner dimensions must match");
        var wide = new double[matrix[0].Length];
        NeuralKernels.Gemm(row, 1, row.Length, NeuralKernels.PackRows(matrix), matrix[0].Length, wide, ReadOnlySpan<double>.Empty);
        return ListOf(wide);
    }

    public static object? Nn(string name, params object?[] args)
    {
        return name switch
        {
            "dense" => Dense(args),
            "denseBackward" => DenseBackward(args),
            "relu" or "sigmoid" or "tanh" => Map(name, args),
            _ => throw new RuntimeException($"Unknown nn method: {name}")
        };
    }

    private static object? Dense(object?[] args)
    {
        if (args.Length < 2 || args.Length > 4)
            throw new RuntimeException("dense() expects 2 to 4 arguments: (x, weights, bias?, activation?)");
        object? biasValue = null;
        string? activation = null;
        if (args.Length >= 3)
        {
            if (args[2] is string named)
            {
                if (args.Length > 3)
                    throw new RuntimeException("dense() activation is the last argument");
                activation = named;
            }
            else
            {
                biasValue = args[2];
                if (args.Length == 4)
                {
                    if (args[3] is not string act)
                        throw new RuntimeException("dense() activation must be a string");
                    activation = act;
                }
            }
        }

        activation = Normalize("dense", activation);
        var weights = Matrix("dense", args[1], "weights");
        if (weights.Length == 0 || weights[0].Length == 0)
            throw new RuntimeException("dense() expects non-empty weights");
        var bias = Bias("dense", biasValue, weights[0].Length);
        if (IsMatrix(args[0]))
        {
            var batch = Matrix("dense", args[0], "x");
            if (batch[0].Length != weights.Length)
                throw new RuntimeException("dense() inner dimensions must match");
            var flat = new double[batch.Length * bias.Length];
            NeuralKernels.Gemm(NeuralKernels.PackRows(batch), batch.Length, weights.Length, NeuralKernels.PackRows(weights), bias.Length, flat, bias);
            var pre = NeuralKernels.UnpackRows(flat, batch.Length, bias.Length);
            return Dict(("pre", Rows(pre)), ("out", Rows(Activate(activation, pre))));
        }

        var vector = Vector("dense", args[0], "x");
        if (vector.Length == 0)
            throw new RuntimeException("dense() expects non-empty input");
        if (vector.Length != weights.Length)
            throw new RuntimeException("dense() inner dimensions must match");
        var preRow = new double[bias.Length];
        NeuralKernels.Gemm(vector, 1, vector.Length, NeuralKernels.PackRows(weights), bias.Length, preRow, bias);
        var dest = new double[preRow.Length];
        NnStdLib.MapActivation(activation ?? "linear", preRow, dest, derivative: false);
        return Dict(("pre", ListOf(preRow)), ("out", ListOf(dest)));
    }

    private static object? DenseBackward(object?[] args)
    {
        if (args.Length < 3 || args.Length > 5)
            throw new RuntimeException("denseBackward() expects 3 to 5 arguments: (x, weights, upstream, activation?, pre?)");
        string? activation = null;
        object? preValue = null;
        if (args.Length >= 4)
        {
            if (args[3] is not string named)
                throw new RuntimeException("denseBackward() activation must be a string");
            activation = named;
            if (args.Length == 5)
                preValue = args[4];
        }

        activation = Normalize("denseBackward", activation);
        if (activation != null && preValue == null)
            throw new RuntimeException("denseBackward() pre is required when activation is not linear");
        var weights = Matrix("denseBackward", args[1], "weights");
        var outFeatures = weights[0].Length;
        if (IsMatrix(args[0]))
        {
            var batch = Matrix("denseBackward", args[0], "x");
            if (batch[0].Length != weights.Length)
                throw new RuntimeException("denseBackward() inner dimensions must match");
            var upstream = Matrix("denseBackward", args[2], "upstream");
            if (upstream.Length != batch.Length || upstream[0].Length != outFeatures)
                throw new RuntimeException("denseBackward() upstream shape must match the layer output");
            var pre = preValue == null ? upstream : Matrix("denseBackward", preValue, "pre");
            if (preValue != null && (pre.Length != upstream.Length || pre[0].Length != upstream[0].Length))
                throw new RuntimeException("denseBackward() pre shape must match upstream");
            var dZ = Scale(activation, pre, upstream);
            var batchT = new double[weights.Length * batch.Length];
            for (var i = 0; i < weights.Length; i++)
            {
                for (var b = 0; b < batch.Length; b++)
                    batchT[i * batch.Length + b] = batch[b][i];
            }

            var dWFlat = new double[weights.Length * outFeatures];
            NeuralKernels.Gemm(batchT, weights.Length, batch.Length, NeuralKernels.PackRows(dZ), outFeatures, dWFlat, ReadOnlySpan<double>.Empty);
            var dBias = new double[outFeatures];
            for (var j = 0; j < outFeatures; j++)
            {
                var sum = 0.0;
                for (var b = 0; b < dZ.Length; b++)
                    sum += dZ[b][j];
                dBias[j] = sum;
            }

            var weightT = new double[outFeatures * weights.Length];
            for (var j = 0; j < outFeatures; j++)
            {
                for (var i = 0; i < weights.Length; i++)
                    weightT[j * weights.Length + i] = weights[i][j];
            }

            var dInputFlat = new double[batch.Length * weights.Length];
            NeuralKernels.Gemm(NeuralKernels.PackRows(dZ), batch.Length, outFeatures, weightT, weights.Length, dInputFlat, ReadOnlySpan<double>.Empty);
            return Dict(
                ("dInput", Rows(NeuralKernels.UnpackRows(dInputFlat, batch.Length, weights.Length))),
                ("dWeights", Rows(NeuralKernels.UnpackRows(dWFlat, weights.Length, outFeatures))),
                ("dBias", ListOf(dBias)));
        }

        var vector = Vector("denseBackward", args[0], "x");
        if (vector.Length == 0)
            throw new RuntimeException("denseBackward() expects non-empty input");
        if (vector.Length != weights.Length)
            throw new RuntimeException("denseBackward() inner dimensions must match");
        var upstreamRow = Vector("denseBackward", args[2], "upstream");
        if (upstreamRow.Length != outFeatures)
            throw new RuntimeException("denseBackward() upstream shape must match the layer output");
        var preRow = preValue == null ? upstreamRow : Vector("denseBackward", preValue, "pre");
        if (preValue != null && preRow.Length != upstreamRow.Length)
            throw new RuntimeException("denseBackward() pre shape must match upstream");
        var dZRow = new double[outFeatures];
        NnStdLib.MapActivation(activation ?? "linear", preRow, dZRow, derivative: true);
        for (var j = 0; j < outFeatures; j++)
            dZRow[j] *= upstreamRow[j];
        var dW = new double[weights.Length][];
        for (var i = 0; i < weights.Length; i++)
        {
            dW[i] = new double[outFeatures];
            for (var j = 0; j < outFeatures; j++)
                dW[i][j] = vector[i] * dZRow[j];
        }

        var transposed = new double[outFeatures * weights.Length];
        for (var j = 0; j < outFeatures; j++)
        {
            for (var i = 0; i < weights.Length; i++)
                transposed[j * weights.Length + i] = weights[i][j];
        }

        var dInput = new double[weights.Length];
        NeuralKernels.Gemm(dZRow, 1, outFeatures, transposed, weights.Length, dInput, ReadOnlySpan<double>.Empty);
        return Dict(("dInput", ListOf(dInput)), ("dWeights", Rows(dW)), ("dBias", ListOf(dZRow)));
    }

    private static object? Map(string name, object?[] args)
    {
        if (args.Length != 1)
            throw new RuntimeException($"{name}() expects 1 argument: (x)");
        if (IsNumber(args[0]))
            return Scalar(name, Number(name, args[0]));
        if (IsMatrix(args[0]))
        {
            var matrix = Matrix(name, args[0], "first");
            var mapped = new double[matrix.Length][];
            for (var i = 0; i < matrix.Length; i++)
            {
                mapped[i] = new double[matrix[i].Length];
                NnStdLib.MapActivation(name, matrix[i], mapped[i], derivative: false);
            }

            return Rows(mapped);
        }

        var vector = Vector(name, args[0], "first");
        var dest = new double[vector.Length];
        NnStdLib.MapActivation(name, vector, dest, derivative: false);
        return ListOf(dest);
    }

    private static double[][] Activate(string? activation, double[][] pre)
    {
        var result = new double[pre.Length][];
        for (var i = 0; i < pre.Length; i++)
        {
            result[i] = new double[pre[i].Length];
            NnStdLib.MapActivation(activation ?? "linear", pre[i], result[i], derivative: false);
        }

        return result;
    }

    private static double[][] Scale(string? activation, double[][] pre, double[][] upstream)
    {
        var result = new double[upstream.Length][];
        for (var i = 0; i < upstream.Length; i++)
        {
            result[i] = new double[upstream[i].Length];
            NnStdLib.MapActivation(activation ?? "linear", pre[i], result[i], derivative: true);
            for (var j = 0; j < result[i].Length; j++)
                result[i][j] *= upstream[i][j];
        }

        return result;
    }

    private static double Scalar(string name, double x) => name switch
    {
        "relu" => x > 0.0 ? x : 0.0,
        "sigmoid" => x < -20.0 ? 0.0 : x > 20.0 ? 1.0 : 1.0 / (1.0 + Math.Exp(-x)),
        "tanh" => Math.Tanh(x),
        _ => throw new RuntimeException($"{name}() expects a number or a numeric array")
    };

    private static string? Normalize(string name, string? activation)
    {
        if (activation == null || activation == "linear")
            return null;
        if (activation is "relu" or "leakyRelu" or "elu" or "gelu" or "silu" or "softplus" or "sigmoid" or "tanh")
            return activation;
        throw new RuntimeException($"{name}() unknown activation '{activation}'; expected relu, leakyRelu, elu, gelu, silu, softplus, sigmoid, tanh, or linear");
    }

    private static double[] Bias(string name, object? biasValue, int outFeatures)
    {
        if (biasValue == null)
            return new double[outFeatures];
        var bias = Vector(name, biasValue, "bias");
        if (bias.Length != outFeatures)
            throw new RuntimeException($"{name}() bias length must match the output size");
        return bias;
    }

    private static Dictionary<string, object?> Dict(params (string Key, object? Value)[] entries)
    {
        var dict = new Dictionary<string, object?>(entries.Length);
        foreach (var (key, value) in entries)
            dict[key] = value;
        return dict;
    }

    private static List<object> ListOf(double[] values)
    {
        var list = new List<object>(values.Length);
        foreach (var value in values)
            list.Add(value);
        return list;
    }

    private static List<object> Rows(double[][] rows)
    {
        var list = new List<object>(rows.Length);
        foreach (var row in rows)
            list.Add(ListOf(row));
        return list;
    }

    private static bool IsNumber(object? value) =>
        value is int or long or double or float || value is RuntimeValue rv && rv.Type is ValueType.Integer or ValueType.Float;

    private static bool IsVector(object? value)
    {
        if (value is not IList items || items.Count == 0)
            return value is IList;
        return IsNumber(items[0]);
    }

    private static bool IsMatrix(object? value)
    {
        if (value is not IList rows || rows.Count == 0)
            return false;
        return rows[0] is IList;
    }

    private static double Number(string name, object? value)
    {
        switch (value)
        {
            case int n:
                return n;
            case long n:
                return n;
            case double n:
                return n;
            case float n:
                return n;
            case RuntimeValue rv when rv.Type == ValueType.Integer:
                return rv.AsInteger();
            case RuntimeValue rv when rv.Type == ValueType.Float:
                return rv.AsFloat();
            default:
                throw new RuntimeException($"{name}() expects numeric values");
        }
    }

    private static string Tail(string name, string which) =>
        name is "dot" or "matmul" ? $"{which} argument" : which;

    private static double[] Vector(string name, object? value, string which)
    {
        if (value is not IList items)
            throw new RuntimeException($"{name}() expects a numeric vector as {Tail(name, which)}");
        var vector = new double[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is IList)
                throw new RuntimeException($"{name}() expects a numeric vector as {Tail(name, which)}");
            vector[i] = Number(name, items[i]);
        }

        return vector;
    }

    private static double[][] Matrix(string name, object? value, string which)
    {
        if (value is not IList rows)
            throw new RuntimeException($"{name}() expects a 2D numeric matrix as {Tail(name, which)}");
        var matrix = new double[rows.Count][];
        var width = -1;
        for (var r = 0; r < rows.Count; r++)
        {
            if (rows[r] is not IList cells)
                throw new RuntimeException($"{name}() expects a 2D numeric matrix as {Tail(name, which)}");
            if (width < 0)
                width = cells.Count;
            else if (cells.Count != width)
                throw new RuntimeException(name is "dot" or "matmul"
                    ? $"{name}() matrix rows must have the same length"
                    : $"{name}() matrix rows must have the same length");
            matrix[r] = new double[cells.Count];
            for (var c = 0; c < cells.Count; c++)
                matrix[r][c] = Number(name, cells[c]);
        }

        return matrix;
    }
}
