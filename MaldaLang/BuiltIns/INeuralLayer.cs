// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System.Collections.Generic;
using System.Reflection;
using MaldaLang.Interpreter;
using ValueType = MaldaLang.Interpreter.ValueType;

/// <summary>
/// Dispatch contract for the host neural layers. A MALDA class with
/// <c>forward</c> / <c>backward</c> is not this interface: containers call it by those methods.
/// The interface stays internal so a transpiled program cannot implement it; generated code
/// reaches the host layers through <see cref="NeuralLayerDispatch"/>.
/// </summary>
internal interface INeuralLayer
{
    string LayerType { get; }

    IReadOnlyList<string> ParameterNames => [];

    /// <summary>
    /// Tensors <c>grads()</c> copies, in <see cref="ParameterNames"/> order.
    /// Buffers that are not differentiated (BatchNorm running statistics) are left out.
    /// Empty when the layer stores no gradient.
    /// </summary>
    IReadOnlyList<string> GradientNames => ParameterNames;

    /// <summary>
    /// The gradient stored by the last <c>backward</c> for <paramref name="name"/>, or null.
    /// <c>grads()</c> deep-copies the returned value.
    /// </summary>
    RuntimeValue? ParameterGradient(string name) => null;

    /// <summary><c>layers</c> for <c>Sequential</c>, <c>branches</c> for <c>Parallel</c>, otherwise none.</summary>
    string? ChildrenKey => null;

    RuntimeValue CallMethod(string methodName, List<RuntimeValue> args, Interpreter? interpreter = null);
}

internal static class NeuralParameterNames
{
    internal static readonly string[] WeightsBias = ["weights", "bias"];
    internal static readonly string[] Kernel = ["kernel"];
    internal static readonly string[] Table = ["table"];
    internal static readonly string[] Rnn = ["weightsXh", "weightsHh", "bias"];
    internal static readonly string[] GammaBeta = ["gamma", "beta"];
    internal static readonly string[] QueryKey = ["query", "key"];
    internal static readonly string[] SelfAttention = ["wq", "wk", "wv"];
    internal static readonly string[] BatchNorm = ["gamma", "beta", "runningMean", "runningVar"];
}

/// <summary>
/// One entry for every host neural layer. Transpiled programs call <see cref="IsLayer"/> and
/// <see cref="Call"/>; containers call <see cref="CallChild"/> so a user class is a layer too.
/// </summary>
public static class NeuralLayerDispatch
{
    public static bool IsLayer(ObjectInstance instance) => instance is INeuralLayer;

    public static RuntimeValue Call(ObjectInstance instance, string methodName, List<RuntimeValue> args, Interpreter? interpreter = null)
    {
        if (instance is not INeuralLayer layer)
            throw new RuntimeException($"Not a neural layer: {instance.GetType().Name}");
        return layer.CallMethod(methodName, args, interpreter);
    }

    internal static RuntimeValue CallChild(ObjectInstance layer, string methodName, List<RuntimeValue> args, string owner, Interpreter? interpreter)
    {
        if (layer is INeuralLayer neural)
            return neural.CallMethod(methodName, args, interpreter);
        if (!HasMethod(layer, methodName))
            throw new RuntimeException($"{owner}() layer must have a {methodName}() method");
        return CallUser(layer, methodName, args, owner, interpreter);
    }

    internal static bool HasMethod(ObjectInstance layer, string name)
    {
        if (layer is DotNetObjectInstance dot)
        {
            return dot.TargetType
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Any(method => method.Name == name);
        }

        RuntimeValue method;
        try
        {
            method = layer.Get(name);
        }
        catch (RuntimeException ex) when (ex.Message.StartsWith("Undefined property", StringComparison.Ordinal))
        {
            return false;
        }

        return method.Type == ValueType.Function;
    }

    internal static void PropagateMode(IEnumerable<ObjectInstance> layers, string method, string owner, Interpreter? interpreter)
    {
        var args = new List<RuntimeValue>();
        foreach (var layer in layers)
        {
            if (HasMethod(layer, method))
                CallChild(layer, method, args, owner, interpreter);
        }
    }

    private static RuntimeValue CallUser(ObjectInstance layer, string methodName, List<RuntimeValue> args, string owner, Interpreter? interpreter)
    {
        if (layer is DotNetObjectInstance dot)
            return CallDotNet(dot, methodName, args, owner);

        if (interpreter == null)
            throw new RuntimeException($"{owner}.{methodName}() on a user layer needs an interpreter");

        var method = layer.Get(methodName);
        if (method.Type != ValueType.Function)
            throw new RuntimeException($"{owner}() layer {methodName}() must be a function");
        return interpreter.CallFunctionAsync(method.AsFunction(), args, layer).GetAwaiter().GetResult();
    }

    private static RuntimeValue CallDotNet(DotNetObjectInstance dot, string methodName, List<RuntimeValue> args, string owner)
    {
        var method = dot.TargetType
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(candidate => candidate.Name == methodName && candidate.GetParameters().Length == args.Count);
        if (method == null)
            throw new RuntimeException($"{owner}() layer must have a {methodName}() method");

        var invokeArgs = new object?[args.Count];
        for (var i = 0; i < args.Count; i++)
            invokeArgs[i] = ToLayerArgument(args[i]);

        object? result;
        try
        {
            result = method.Invoke(dot.Target, invokeArgs);
        }
        catch (TargetInvocationException ex)
        {
            throw new RuntimeException(ex.InnerException?.Message ?? ex.Message);
        }

        if (result is Task task)
        {
            task.GetAwaiter().GetResult();
            result = task.GetType().IsGenericType
                ? task.GetType().GetProperty("Result")?.GetValue(task)
                : null;
        }

        return FromLayerResult(result);
    }

    // A transpiled method indexes with GetArray, which accepts List<RuntimeValue> and List<object>.
    private static object? ToLayerArgument(RuntimeValue value)
    {
        return value.Type switch
        {
            ValueType.Integer => value.AsInteger(),
            ValueType.Float => value.AsFloat(),
            ValueType.Boolean => value.AsBoolean(),
            ValueType.String => value.AsString(),
            ValueType.Null => null,
            ValueType.Array => value.AsArray(),
            ValueType.Object => value.AsObject() is DotNetObjectInstance dot ? dot.Target : value.AsObject(),
            _ => value
        };
    }

    private static RuntimeValue FromLayerResult(object? value)
    {
        if (value == null)
            return RuntimeValue.Null();
        if (value is RuntimeValue runtime)
            return runtime;
        if (value is int i)
            return RuntimeValue.Integer(i);
        if (value is long l)
            return RuntimeValue.Integer((int)l);
        if (value is short or byte)
            return RuntimeValue.Integer(Convert.ToInt32(value));
        if (value is double d)
            return RuntimeValue.Float(d);
        if (value is float f)
            return RuntimeValue.Float(f);
        if (value is bool b)
            return RuntimeValue.Boolean(b);
        if (value is string s)
            return RuntimeValue.String(s);
        if (value is List<RuntimeValue> runtimeList)
            return RuntimeValue.Array(new List<RuntimeValue>(runtimeList));
        if (value is List<object> objects)
        {
            var list = new List<RuntimeValue>(objects.Count);
            foreach (var item in objects)
                list.Add(FromLayerResult(item));
            return RuntimeValue.Array(list);
        }
        if (value is ObjectInstance instance)
            return RuntimeValue.Object(instance);
        if (value is System.Collections.IEnumerable enumerable and not string)
        {
            var list = new List<RuntimeValue>();
            foreach (var item in enumerable)
                list.Add(FromLayerResult(item));
            return RuntimeValue.Array(list);
        }

        return RuntimeValue.Object(new DotNetObjectInstance(value));
    }
}
