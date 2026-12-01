// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System;
using System.Numerics;

/// <summary>
/// Flat storage and the inner products for <c>math.dot</c>, <c>math.matmul</c>, and <c>nn.dense</c>.
/// Each output cell still adds along the inner index from 0, so a vectorized
/// <c>i, k, j</c> product matches the scalar loop bit for bit.
/// </summary>
internal static class NeuralKernels
{
    internal static double Dot(ReadOnlySpan<double> left, ReadOnlySpan<double> right)
    {
        Span<double> product = left.Length <= 64
            ? stackalloc double[left.Length]
            : new double[left.Length];
        var index = 0;
        var width = Vector<double>.Count;
        if (Vector.IsHardwareAccelerated && left.Length >= width)
        {
            for (; index <= left.Length - width; index += width)
            {
                var value = new Vector<double>(left.Slice(index, width)) * new Vector<double>(right.Slice(index, width));
                value.CopyTo(product.Slice(index, width));
            }
        }

        for (; index < left.Length; index++)
            product[index] = left[index] * right[index];
        var sum = 0.0;
        for (var i = 0; i < product.Length; i++)
            sum += product[i];
        return sum;
    }

    /// <summary>
    /// <c>dest[i, j] = bias[j] + sum_k a[i, k] * b[k, j]</c>. <paramref name="bias"/> is empty
    /// when the product starts at zero. <paramref name="a"/> is row-major <c>aRows * aCols</c>,
    /// <paramref name="b"/> is row-major <c>aCols * bCols</c>, and <paramref name="dest"/> is
    /// row-major <c>aRows * bCols</c>.
    /// </summary>
    internal static void Gemm(
        ReadOnlySpan<double> a,
        int aRows,
        int aCols,
        ReadOnlySpan<double> b,
        int bCols,
        Span<double> dest,
        ReadOnlySpan<double> bias)
    {
        var width = Vector<double>.Count;
        var vectorized = Vector.IsHardwareAccelerated && bCols >= width;
        for (var row = 0; row < aRows; row++)
        {
            var acc = dest.Slice(row * bCols, bCols);
            if (bias.Length == bCols)
                bias.CopyTo(acc);
            else
                acc.Clear();

            var aRow = a.Slice(row * aCols, aCols);
            for (var k = 0; k < aCols; k++)
            {
                var factor = aRow[k];
                var bRow = b.Slice(k * bCols, bCols);
                var column = 0;
                if (vectorized)
                {
                    var scale = new Vector<double>(factor);
                    for (; column <= bCols - width; column += width)
                    {
                        var sum = new Vector<double>(acc.Slice(column, width));
                        var values = new Vector<double>(bRow.Slice(column, width));
                        (sum + scale * values).CopyTo(acc.Slice(column, width));
                    }
                }

                for (; column < bCols; column++)
                    acc[column] += factor * bRow[column];
            }
        }
    }

    internal static double[] Pack(List<List<double>> rows)
    {
        var cols = rows[0].Count;
        var flat = new double[rows.Count * cols];
        for (var row = 0; row < rows.Count; row++)
        {
            var source = rows[row];
            for (var col = 0; col < cols; col++)
                flat[row * cols + col] = source[col];
        }

        return flat;
    }

    internal static double[] PackRows(double[][] rows)
    {
        var cols = rows[0].Length;
        var flat = new double[rows.Length * cols];
        for (var row = 0; row < rows.Length; row++)
        {
            var source = rows[row];
            source.CopyTo(flat.AsSpan(row * cols, cols));
        }

        return flat;
    }

    internal static double[][] UnpackRows(double[] flat, int rows, int cols)
    {
        var result = new double[rows][];
        for (var row = 0; row < rows; row++)
        {
            var line = new double[cols];
            flat.AsSpan(row * cols, cols).CopyTo(line);
            result[row] = line;
        }

        return result;
    }
}

/// <summary>Rank-4 tensor in one <c>T[]</c>, indexed <c>[i, j, k, l]</c> in storage order.</summary>
internal sealed class Flat4<T>
{
    internal readonly T[] Data;

    internal Flat4(int n0, int n1, int n2, int n3)
    {
        N0 = n0;
        N1 = n1;
        N2 = n2;
        N3 = n3;
        Data = new T[checked(n0 * n1 * n2 * n3)];
    }

    internal int N0 { get; }

    internal int N1 { get; }

    internal int N2 { get; }

    internal int N3 { get; }

    internal T this[int i, int j, int k, int l]
    {
        get => Data[(((i * N1) + j) * N2 + k) * N3 + l];
        set => Data[(((i * N1) + j) * N2 + k) * N3 + l] = value;
    }

    internal int GetLength(int axis) => axis switch
    {
        0 => N0,
        1 => N1,
        2 => N2,
        3 => N3,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
}

/// <summary>Rank-2 tensor in one <c>T[]</c>.</summary>
internal sealed class Flat2<T>
{
    internal readonly T[] Data;

    internal Flat2(int n0, int n1)
    {
        N0 = n0;
        N1 = n1;
        Data = new T[checked(n0 * n1)];
    }

    internal int N0 { get; }

    internal int N1 { get; }

    internal T this[int i, int j]
    {
        get => Data[i * N1 + j];
        set => Data[i * N1 + j] = value;
    }

    internal int GetLength(int axis) => axis switch
    {
        0 => N0,
        1 => N1,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
}
