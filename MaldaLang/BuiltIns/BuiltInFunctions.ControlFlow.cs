// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Security.Cryptography;
using System.Globalization;
using MaldaLang;
using MaldaLang.Parser;
using MaldaLang.Runtime;
using MaldaLang.Parser.AST.Declarations;
using MaldaLang.Interpreter;
using MaldaLang.Runtime.Profiling;
using MaldaLang.Runtime.UI;
using MaldaLang.Runtime.Tracing;
using MaldaLang.Runtime.Jobs;
using MaldaLang.Runtime.Workflows;
using MaldaLang.IDE;
using MaldaLang.Testing;
using ValueType = MaldaLang.Interpreter.ValueType;
using Spectre.Console;
using Spectre.Console.Rendering;
using Markdig;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using DocumentFormat.OpenXml.Packaging;

public static partial class BuiltInFunctions
{
    private static RuntimeValue BuiltInAll(List<RuntimeValue> args)
    {
        // all(tasks...) best-effort structured concurrency:
        // - Accepts either a single array argument or multiple arguments
        // - Each element/argument is treated as a task; non-task values are treated as already completed
        // - Returns a Task RuntimeValue whose result is an array of results in input order
        //
        // Best-effort semantics:
        // - All child tasks are awaited; no cancellation is requested on failure
        // - If one or more tasks fail, the first error is rethrown after all have completed
        //
        // Note: this function only composes existing tasks; it does not start them itself.

        // Normalize arguments into a flat list of RuntimeValues
        List<RuntimeValue> taskValues;
        if (args.Count == 1 && args[0].Type == ValueType.Array)
        {
            taskValues = args[0].AsArray();
        }
        else
        {
            taskValues = args;
        }

        var taskList = new List<Task<RuntimeValue>>(taskValues.Count);

        foreach (var v in taskValues)
        {
            if (v.Type == ValueType.Task)
            {
                taskList.Add(v.AsTask());
            }
            else
            {
                // Treat non-task values as already-completed tasks
                taskList.Add(System.Threading.Tasks.Task.FromResult(v));
            }
        }

        async Task<RuntimeValue> ImplAsync()
        {
            if (taskList.Count == 0)
            {
                return RuntimeValue.Array(new List<RuntimeValue>());
            }

            var tasks = taskList.ToArray();

            var results = new List<RuntimeValue>(tasks.Length);
            foreach (var task in tasks)
            {
                try
                {
                    results.Add(await task.ConfigureAwait(false));
                }
                catch (Exception ex)
                {
                    results.Add(AgentErrorStdLib.Upstream(0, ex.Message));
                }
            }

            return RuntimeValue.Array(results);
        }

        return RuntimeValue.Task(ImplAsync());
    }

    private static RuntimeValue BuiltInReply(List<RuntimeValue> args, Interpreter interpreter)
    {
        if (args.Count != 1)
            throw new Exception("reply() expects exactly 1 argument.");

        var currentActor = interpreter.GetCurrentActor();
        if (currentActor == null)
            throw new Exception("reply() can only be called from within an actor message handler.");

        var currentMessage = interpreter.GetCurrentMessage();
        if (currentMessage == null)
            throw new Exception("reply() can only be used while handling a message.");

        if (currentMessage.Sender == null)
            throw new Exception("reply() cannot be used when there is no sender to reply to.");

        var replyTo = currentMessage.Sender;
        var payload = args[0];
        if (replyTo.Instance.Home != currentActor.Home)
            payload = WorkerBoundary.Cross(payload, (currentActor.Home ?? replyTo.Instance.Home!).Actor.Name);

        // Create reply message with correlation id pointing back to the original request
        var replyMessage = new Message(
            payload,
            sender: new ActorReference(currentActor, currentActor.Id),
            handlerName: null,
            correlationId: currentMessage.Id,
            arguments: new List<RuntimeValue> { payload });

        replyTo.Instance.Mailbox.Send(replyMessage);

        return RuntimeValue.Null();
    }
    
    // ========== Error Handling & Control Flow ==========
    
    private static RuntimeValue BuiltInExit(List<RuntimeValue> args)
    {
        BuiltInArity.Require("exit", args, 0, 1, "code?");
        int exitCode = 0;
        if (args.Count > 0)
        {
            if (args[0].Type == ValueType.Integer)
                exitCode = args[0].AsInteger();
            else
                throw new Exception("exit() code must be an integer");
        }
        System.Environment.Exit(exitCode);
        return RuntimeValue.Null(); // Never reached
    }
    
    private static RuntimeValue BuiltInError(List<RuntimeValue> args)
    {
        if (args.Count != 1) throw new Exception("error() expects 1 argument: (message)");
        if (args[0].Type != ValueType.String)
            throw new Exception("error() message must be a string");
        
        var message = args[0].AsString();
        throw new RuntimeException(message);
    }
    
    private static RuntimeValue BuiltInAssert(List<RuntimeValue> args)
    {
        if (args.Count < 1 || args.Count > 2) throw new Exception("assert() expects 1-2 arguments: (condition, message?)");
        
        var condition = args[0];
        var isTrue = condition.IsTruthy();
        
        if (!isTrue)
        {
            var message = args.Count > 1 && args[1].Type == ValueType.String 
                ? args[1].AsString() 
                : "Assertion failed";
            throw new RuntimeException(message);
        }
        
        return RuntimeValue.Null();
    }

    private static RuntimeValue BuiltInExpect(List<RuntimeValue> args)
    {
        BuiltInArity.Require("expect", args, 1, 2, "condition, message?");
        if (!args[0].IsTruthy())
        {
            var message = args.Count > 1 && args[1].Type == ValueType.String
                ? args[1].AsString()
                : "Expectation failed";
            throw new RuntimeException(message);
        }

        return RuntimeValue.Null();
    }

    private static RuntimeValue BuiltInAssertEq(List<RuntimeValue> args)
    {
        BuiltInArity.Require("assertEq", args, 2, 3, "actual, expected, message?");
        var actual = args[0];
        var expected = args[1];
        if (!AreAssertValuesEqual(actual, expected))
        {
            var prefix = args.Count > 2 && args[2].Type == ValueType.String && !string.IsNullOrEmpty(args[2].AsString())
                ? args[2].AsString() + ": "
                : "assertEq failed: ";
            throw new RuntimeException($"{prefix}expected {FormatAssertValue(expected)}, got {FormatAssertValue(actual)}");
        }

        return RuntimeValue.Null();
    }

    private static RuntimeValue BuiltInAssertNeq(List<RuntimeValue> args)
    {
        BuiltInArity.Require("assertNeq", args, 2, 3, "actual, unexpected, message?");
        var actual = args[0];
        var unexpected = args[1];
        if (AreAssertValuesEqual(actual, unexpected))
        {
            var prefix = args.Count > 2 && args[2].Type == ValueType.String && !string.IsNullOrEmpty(args[2].AsString())
                ? args[2].AsString() + ": "
                : "assertNeq failed: ";
            throw new RuntimeException($"{prefix}expected value different from {FormatAssertValue(unexpected)}");
        }

        return RuntimeValue.Null();
    }

    private static RuntimeValue BuiltInAssertThrows(List<RuntimeValue> args, Interpreter? interpreter)
    {
        BuiltInArity.Require("assertThrows", args, 1, 3, "fn, expectedSubstring?, message?");
        if (args[0].Type != ValueType.Function)
            throw new RuntimeException("assertThrows() expects a function as its first argument");
        if (interpreter == null)
            throw new RuntimeException("assertThrows() requires an interpreter");

        string? expectedSubstring = null;
        if (args.Count >= 2 && args[1].Type != ValueType.Null)
        {
            if (args[1].Type != ValueType.String)
                throw new RuntimeException("assertThrows() expectedSubstring must be a string or null");
            expectedSubstring = args[1].AsString();
        }

        string? customMessage = null;
        if (args.Count >= 3 && args[2].Type == ValueType.String && !string.IsNullOrEmpty(args[2].AsString()))
        {
            customMessage = args[2].AsString();
        }

        var fn = args[0].AsFunction();
        string? caughtMessage = null;
        var threw = false;
        try
        {
            interpreter.CallFunctionAsync(fn, new List<RuntimeValue>()).GetAwaiter().GetResult();
        }
        catch (MALDAException maldaEx)
        {
            threw = true;
            caughtMessage = maldaEx.Value.Type == ValueType.String
                ? maldaEx.Value.AsString()
                : maldaEx.Value.ToString();
        }
        catch (Exception ex)
        {
            threw = true;
            var root = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null
                ? tie.InnerException
                : ex;
            caughtMessage = root is MALDAException innerMalda
                ? (innerMalda.Value.Type == ValueType.String ? innerMalda.Value.AsString() : innerMalda.Value.ToString())
                : root.Message;
        }

        var prefix = customMessage != null ? customMessage + ": " : "assertThrows failed: ";
        if (!threw)
        {
            throw new RuntimeException($"{prefix}expected function to throw, but it completed without error");
        }

        caughtMessage ??= string.Empty;
        if (!string.IsNullOrEmpty(expectedSubstring) &&
            !caughtMessage.Contains(expectedSubstring, StringComparison.Ordinal))
        {
            throw new RuntimeException($"{prefix}expected error containing \"{expectedSubstring}\", got \"{caughtMessage}\"");
        }

        return RuntimeValue.String(caughtMessage);
    }

    private static bool AreAssertValuesEqual(RuntimeValue a, RuntimeValue b)
    {
        if (a.Type == ValueType.Null && b.Type == ValueType.Null)
            return true;
        if (a.Type == ValueType.Null || b.Type == ValueType.Null)
            return false;

        if ((a.Type == ValueType.Integer || a.Type == ValueType.Float) &&
            (b.Type == ValueType.Integer || b.Type == ValueType.Float))
        {
            var da = a.Type == ValueType.Integer ? (double)a.AsInteger() : a.AsFloat();
            var db = b.Type == ValueType.Integer ? (double)b.AsInteger() : b.AsFloat();
            return da == db;
        }

        if (a.Type != b.Type)
            return false;

        switch (a.Type)
        {
            case ValueType.Boolean:
                return a.AsBoolean() == b.AsBoolean();
            case ValueType.String:
                return string.Equals(a.AsString(), b.AsString(), StringComparison.Ordinal);
            case ValueType.Array:
            {
                var arrA = a.AsArray();
                var arrB = b.AsArray();
                if (arrA.Count != arrB.Count)
                    return false;
                for (var i = 0; i < arrA.Count; i++)
                {
                    if (!AreAssertValuesEqual(arrA[i], arrB[i]))
                        return false;
                }
                return true;
            }
            case ValueType.Variant:
            {
                var va = a.AsVariant();
                var vb = b.AsVariant();
                if (va.Tag != vb.Tag || va.Payload.Count != vb.Payload.Count)
                    return false;
                for (var i = 0; i < va.Payload.Count; i++)
                {
                    if (!AreAssertValuesEqual(va.Payload[i], vb.Payload[i]))
                        return false;
                }
                return true;
            }
            case ValueType.Object:
            {
                var objA = a.AsObject();
                var objB = b.AsObject();
                if (ReferenceEquals(objA, objB))
                    return true;
                var mapA = GetAssertObjectEntries(objA);
                var mapB = GetAssertObjectEntries(objB);
                var bothPlainLike = (objA is DictionaryInstance || objA is JsonObject || objA.Class == null) &&
                                    (objB is DictionaryInstance || objB is JsonObject || objB.Class == null);
                if (!bothPlainLike && objA.Class != objB.Class)
                    return false;
                if (mapA.Count != mapB.Count)
                    return false;
                foreach (var kvp in mapA)
                {
                    if (!mapB.TryGetValue(kvp.Key, out var otherVal) || !AreAssertValuesEqual(kvp.Value, otherVal))
                        return false;
                }
                return true;
            }
            default:
                return Equals(a.Value, b.Value);
        }
    }

    private static Dictionary<string, RuntimeValue> GetAssertObjectEntries(ObjectInstance obj)
    {
        var result = new Dictionary<string, RuntimeValue>(StringComparer.Ordinal);
        if (obj is DictionaryInstance dictObj)
        {
            foreach (var kvp in dictObj.Entries)
                result[kvp.Key] = kvp.Value;
            return result;
        }
        foreach (var key in obj.GetAllKeys())
        {
            if (obj.TryGet(key, out var val, obj.Class) && val != null)
                result[key] = val;
        }
        return result;
    }

    private static string FormatAssertValue(RuntimeValue value)
    {
        return value.Type switch
        {
            ValueType.Null => "null",
            ValueType.String => $"\"{value.AsString()}\"",
            ValueType.Boolean => value.AsBoolean() ? "true" : "false",
            ValueType.Integer => value.AsInteger().ToString(System.Globalization.CultureInfo.InvariantCulture),
            ValueType.Float => value.AsFloat().ToString(System.Globalization.CultureInfo.InvariantCulture),
            ValueType.Array or ValueType.Object => TryFormatJson(value),
            _ => value.ToString()
        };
    }

    private static string TryFormatJson(RuntimeValue value)
    {
        try
        {
            return CallBuiltIn("toJSON", new List<RuntimeValue> { value }, null).AsString();
        }
        catch
        {
            return value.ToString();
        }
    }

    private static RuntimeValue BuiltInRace(List<RuntimeValue> args)
    {
        BuiltInArity.Require("race", args, 1, BuiltInArity.Unbounded, "tasks...");
        var tasks = FlattenTaskArgs(args);
        return RaceOrFirst(tasks, firstOk: false);
    }

    private static RuntimeValue BuiltInFirstOk(List<RuntimeValue> args)
    {
        BuiltInArity.Require("firstOk", args, 1, BuiltInArity.Unbounded, "tasks...");
        var tasks = FlattenTaskArgs(args);
        return RaceOrFirst(tasks, firstOk: true);
    }

    private static List<RuntimeValue> FlattenTaskArgs(List<RuntimeValue> args)
    {
        if (args.Count == 1 && args[0].Type == ValueType.Array)
            return args[0].AsArray();
        return args;
    }

    private static RuntimeValue RaceOrFirst(List<RuntimeValue> taskValues, bool firstOk)
    {
        Exception? firstError = null;
        foreach (var value in taskValues)
        {
            try
            {
                var result = value.Type == ValueType.Task
                    ? value.AsTask().GetAwaiter().GetResult()
                    : value;
                if (!firstOk || result.Type != ValueType.Variant || result.AsVariant().Tag != "Timeout")
                    return result;
            }
            catch (Exception ex)
            {
                firstError ??= ex;
            }
        }

        if (firstError != null)
            throw firstError;
        return RuntimeValue.Null();
    }
}
