// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using MaldaLang.Interpreter;
using ValueType = MaldaLang.Interpreter.ValueType;

/// <summary>
/// Host-only ONNX inspect + forward. Not a trainer.
/// </summary>
public sealed class OnnxModelInstance : ObjectInstance, IDisposable
{
    private InferenceSession? _session;
    private readonly string _modelPath;
    private bool _closed;

    public OnnxModelInstance(string modelPath) : base(null)
    {
        if (string.IsNullOrWhiteSpace(modelPath))
            throw new RuntimeException("OnnxModel() expects 1 argument: (path)");

        var resolved = ResolveModelPath(modelPath);
        if (resolved == null || !File.Exists(resolved))
            throw new RuntimeException($"OnnxModel() model file not found: {modelPath}");

        _modelPath = resolved;
        try
        {
            _session = new InferenceSession(resolved);
        }
        catch (Exception ex)
        {
            throw new RuntimeException($"OnnxModel() failed to load '{resolved}': {ex.Message}");
        }
    }

    public string ModelPath => _modelPath;

    public override RuntimeValue Get(string name, ClassDefinition? accessingClass = null)
    {
        if (name == "modelPath")
            return RuntimeValue.String(_modelPath);
        if (name is "inputs" or "outputs" or "run" or "close")
        {
            var wrapper = new FunctionValue(null, null, false, null);
            wrapper.BuiltInInstance = this;
            wrapper.BuiltInMethod = name;
            return RuntimeValue.Function(wrapper);
        }

        throw new RuntimeException($"Undefined property '{name}' on OnnxModel.");
    }

    public RuntimeValue inputs() => Inputs();

    public RuntimeValue outputs() => Outputs();

    public RuntimeValue run(object? feeds) =>
        Run(new List<RuntimeValue> { RuntimeHelpersToValue(feeds) });

    public RuntimeValue close() => Close(new List<RuntimeValue>());

    public RuntimeValue CallMethod(string methodName, List<RuntimeValue> args, Interpreter? interpreter = null)
    {
        return methodName switch
        {
            "inputs" => Inputs(),
            "outputs" => Outputs(),
            "run" => Run(args),
            "close" => Close(args),
            _ => throw new RuntimeException($"Undefined method '{methodName}' on OnnxModel.")
        };
    }

    public RuntimeValue Inputs()
    {
        RequireOpen();
        return Describe(_session!.InputMetadata);
    }

    public RuntimeValue Outputs()
    {
        RequireOpen();
        return Describe(_session!.OutputMetadata);
    }

    public RuntimeValue Run(List<RuntimeValue> args)
    {
        RequireOpen();
        if (args.Count != 1)
            throw new RuntimeException("OnnxModel.run() expects 1 argument: (feeds)");
        var feeds = ReadFeeds(args[0]);
        if (feeds.Count == 0)
            throw new RuntimeException("OnnxModel.run() expects a non-empty feeds object");

        var named = new List<NamedOnnxValue>();
        foreach (var (name, tensor) in feeds)
        {
            if (!_session!.InputMetadata.TryGetValue(name, out var meta))
                throw new RuntimeException($"OnnxModel.run() unknown input '{name}'");
            named.Add(ToNamedValue(name, tensor, meta));
        }

        try
        {
            using var results = _session!.Run(named);
            var output = new DictionaryInstance();
            foreach (var result in results)
                output.Set(result.Name, TensorToValue(result));

            return RuntimeValue.Object(output);
        }
        catch (Exception ex) when (ex is not RuntimeException)
        {
            throw new RuntimeException($"OnnxModel.run() failed: {ex.Message}");
        }
    }

    public RuntimeValue Close(List<RuntimeValue> args)
    {
        if (args.Count != 0)
            throw new RuntimeException("OnnxModel.close() expects 0 arguments");
        Dispose();
        return RuntimeValue.Null();
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        _session?.Dispose();
        _session = null;
    }

    void RequireOpen()
    {
        if (_closed || _session is null)
            throw new RuntimeException("OnnxModel is closed");
    }

    static RuntimeValue Describe(IReadOnlyDictionary<string, NodeMetadata> metadata)
    {
        var list = new List<RuntimeValue>(metadata.Count);
        foreach (var (name, info) in metadata)
        {
            var row = new DictionaryInstance();
            row.Set("name", RuntimeValue.String(name));
            row.Set("type", RuntimeValue.String(info.ElementType.ToString()));
            var shape = new List<RuntimeValue>(info.Dimensions.Length);
            foreach (var dim in info.Dimensions)
                shape.Add(RuntimeValue.Integer(dim));
            row.Set("shape", RuntimeValue.Array(shape));
            list.Add(RuntimeValue.Object(row));
        }

        return RuntimeValue.Array(list);
    }

    static Dictionary<string, TensorValue> ReadFeeds(RuntimeValue value)
    {
        if (value.Type != ValueType.Object)
            throw new RuntimeException("OnnxModel.run() expects a feeds object mapping input names to arrays");

        var obj = value.AsObject();
        var feeds = new Dictionary<string, TensorValue>(StringComparer.Ordinal);
        foreach (var key in obj.GetAllKeys())
            feeds[key] = ReadTensor(obj.Get(key, null), key);

        return feeds;
    }

    static TensorValue ReadTensor(RuntimeValue value, string name)
    {
        var shape = new List<int>();
        var numbers = new List<double>();
        var flags = new List<bool>();
        var sawBool = false;
        var sawNumber = false;
        var leafDepth = -1;
        ReadRank(value, shape, 0, numbers, flags, ref sawBool, ref sawNumber, ref leafDepth, name);
        if (sawBool && sawNumber)
            throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a nested numeric array");
        return new TensorValue(shape.ToArray(), numbers.ToArray(), flags.ToArray(), sawBool);
    }

    static void ReadRank(
        RuntimeValue value,
        List<int> shape,
        int depth,
        List<double> numbers,
        List<bool> flags,
        ref bool sawBool,
        ref bool sawNumber,
        ref int leafDepth,
        string name)
    {
        if (value.Type != ValueType.Array)
            throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a nested numeric array");

        var items = value.AsArray();
        if (items.Count == 0)
            throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a nested numeric array");

        if (shape.Count == depth)
            shape.Add(items.Count);
        else if (shape[depth] != items.Count)
            throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a rectangular tensor");

        var nested = items[0].Type == ValueType.Array;
        if (!nested)
        {
            if (leafDepth < 0)
                leafDepth = depth;
            else if (leafDepth != depth)
                throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a rectangular tensor");
        }

        foreach (var item in items)
        {
            if (nested)
            {
                if (item.Type != ValueType.Array)
                    throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a rectangular tensor");
                ReadRank(item, shape, depth + 1, numbers, flags, ref sawBool, ref sawNumber, ref leafDepth, name);
                continue;
            }

            if (item.Type == ValueType.Array)
                throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a rectangular tensor");
            if (item.Type == ValueType.Boolean)
            {
                sawBool = true;
                flags.Add(item.AsBoolean());
                continue;
            }

            sawNumber = true;
            numbers.Add(AsNumeric(item, name));
        }
    }

    static NamedOnnxValue ToNamedValue(string name, TensorValue tensor, NodeMetadata meta)
    {
        var type = meta.ElementType;
        if (type == typeof(bool))
        {
            if (!tensor.IsBool)
                throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a nested boolean array");
            return NamedOnnxValue.CreateFromTensor(name, new DenseTensor<bool>(tensor.Bools, tensor.Shape));
        }

        if (tensor.IsBool)
            throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a nested numeric array");

        if (type == typeof(float))
        {
            var values = new float[tensor.Numbers.Length];
            for (var i = 0; i < values.Length; i++)
                values[i] = (float)tensor.Numbers[i];
            return NamedOnnxValue.CreateFromTensor(name, new DenseTensor<float>(values, tensor.Shape));
        }

        if (type == typeof(double))
            return NamedOnnxValue.CreateFromTensor(name, new DenseTensor<double>(tensor.Numbers, tensor.Shape));

        if (type == typeof(int))
        {
            var values = new int[tensor.Numbers.Length];
            for (var i = 0; i < values.Length; i++)
                values[i] = ToInt32(tensor.Numbers[i], name);
            return NamedOnnxValue.CreateFromTensor(name, new DenseTensor<int>(values, tensor.Shape));
        }

        if (type == typeof(long))
        {
            var values = new long[tensor.Numbers.Length];
            for (var i = 0; i < values.Length; i++)
                values[i] = ToInt64(tensor.Numbers[i], name);
            return NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(values, tensor.Shape));
        }

        throw new RuntimeException($"OnnxModel.run() feed '{name}' has unsupported element type {type}");
    }

    static RuntimeValue TensorToValue(DisposableNamedOnnxValue result)
    {
        var value = result.Value;
        if (value is Tensor<float> floats)
            return PackTensor(floats.Dimensions.ToArray(), Map(floats, item => RuntimeValue.Float(item)));
        if (value is Tensor<double> doubles)
            return PackTensor(doubles.Dimensions.ToArray(), Map(doubles, item => RuntimeValue.Float(item)));
        if (value is Tensor<int> ints)
            return PackTensor(ints.Dimensions.ToArray(), Map(ints, item => RuntimeValue.Integer(item)));
        if (value is Tensor<long> longs)
            return PackTensor(longs.Dimensions.ToArray(), Map(longs, item => RuntimeValue.Float(item)));
        if (value is Tensor<bool> flags)
            return PackTensor(flags.Dimensions.ToArray(), Map(flags, item => RuntimeValue.Boolean(item)));

        var typeName = value?.GetType().ToString() ?? "null";
        throw new RuntimeException($"OnnxModel.run() output '{result.Name}' has unsupported element type {typeName}");
    }

    static List<RuntimeValue> Map<T>(Tensor<T> tensor, Func<T, RuntimeValue> cell)
    {
        var cells = new List<RuntimeValue>(checked((int)tensor.Length));
        foreach (var value in tensor)
            cells.Add(cell(value));
        return cells;
    }

    static RuntimeValue PackTensor(int[] dims, List<RuntimeValue> cells)
    {
        if (dims.Length == 0)
            return cells.Count == 1 ? cells[0] : RuntimeValue.Array(cells);

        long product = 1;
        foreach (var dim in dims)
        {
            if (dim < 0)
                return RuntimeValue.Array(cells);
            product *= dim;
        }

        if (product != cells.Count)
            return RuntimeValue.Array(cells);

        var cursor = 0;
        return Nest(dims, 0, cells, ref cursor);
    }

    static RuntimeValue Nest(int[] dims, int axis, List<RuntimeValue> cells, ref int cursor)
    {
        var list = new List<RuntimeValue>(dims[axis]);
        if (axis == dims.Length - 1)
        {
            for (var i = 0; i < dims[axis]; i++)
                list.Add(cells[cursor++]);
            return RuntimeValue.Array(list);
        }

        for (var i = 0; i < dims[axis]; i++)
            list.Add(Nest(dims, axis + 1, cells, ref cursor));
        return RuntimeValue.Array(list);
    }

    static int ToInt32(double value, string name)
    {
        var truncated = Math.Truncate(value);
        if (truncated < int.MinValue || truncated > int.MaxValue)
            throw new RuntimeException($"OnnxModel.run() feed '{name}' has a value outside int32");
        return (int)truncated;
    }

    static long ToInt64(double value, string name)
    {
        var truncated = Math.Truncate(value);
        try
        {
            return (long)truncated;
        }
        catch (OverflowException)
        {
            throw new RuntimeException($"OnnxModel.run() feed '{name}' has a value outside int64");
        }
    }

    static double AsNumeric(RuntimeValue value, string name)
    {
        if (value.Type == ValueType.Integer)
            return value.AsInteger();
        if (value.Type == ValueType.Float)
            return value.AsFloat();
        throw new RuntimeException($"OnnxModel.run() feed '{name}' must be a nested numeric array");
    }

    static string? ResolveModelPath(string modelPath)
    {
        var trimmed = CrossEncoderOnnxModels.ExpandMaldaPath(modelPath);
        if (string.IsNullOrWhiteSpace(trimmed))
            return null;
        if (File.Exists(trimmed))
            return trimmed;
        if (Directory.Exists(trimmed))
        {
            var candidate = Path.Combine(trimmed, "model.onnx");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    static RuntimeValue RuntimeHelpersToValue(object? feeds)
    {
        if (feeds is RuntimeValue runtime)
            return runtime;
        if (feeds is ObjectInstance obj)
            return RuntimeValue.Object(obj);
        throw new RuntimeException("OnnxModel.run() expects a feeds object mapping input names to arrays");
    }

    readonly record struct TensorValue(int[] Shape, double[] Numbers, bool[] Bools, bool IsBool);
}
