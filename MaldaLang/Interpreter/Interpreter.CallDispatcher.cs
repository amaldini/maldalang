// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.Interpreter;

using MaldaLang.BuiltIns;
using MaldaLang.Parser.AST.Declarations;
using MaldaLang.Parser.AST.Expressions;

public partial class Interpreter
{
    /// <summary>
    /// Walks the superclass chain for the nearest constructor, mirroring the implicit
    /// constructor forwarding a class without its own constructor performs. Returns null when
    /// no ancestor declares a constructor, in which case <c>super(...)</c> is a no-op.
    /// </summary>
    private static FunctionValue? FindNearestConstructor(ClassDefinition? classDefinition)
    {
        for (var current = classDefinition; current != null; current = current.Superclass)
        {
            if (current.Constructor != null)
                return current.Constructor;
        }
        return null;
    }

    /// <summary>
    /// Starts an async call for <c>async expr</c> on a forked <see cref="InterpreterActivation"/>.
    /// Hot-started tasks run until their first await on the current interpreter thread; the
    /// incomplete <c>Task</c> keeps the callee activation via <c>AsyncLocal</c>, while this
    /// thread restores the caller so the next <c>var</c> binding is not stored on the callee.
    /// </summary>
    private RuntimeValue WrapCallAsTask(Func<Task<RuntimeValue>> startCall)
    {
        var caller = GetActivation();
        try
        {
            SetActivation(caller.ForkForTask());
            return RuntimeValue.Task(startCall());
        }
        finally
        {
            SetActivation(caller);
        }
    }

    private async Task<RuntimeValue> EvaluateCallViaDispatcherAsync(FunctionCallExpression expr, bool returnTask = false)
    {
        ObjectInstance? instance = null;
        RuntimeValue callee;
        string? functionName = null;

        // Left to right, as on C# and JavaScript: the callee (and the receiver of a method call)
        // is evaluated before the arguments, so `make(g)(f())` reads g before f() changes it.
        List<RuntimeValue> arguments;
        async Task<List<RuntimeValue>> EvaluateArgumentsAsync()
        {
            var values = new List<RuntimeValue>(expr.Arguments.Count);
            foreach (var arg in expr.Arguments)
            {
                values.Add(await EvaluateAsync(arg));
            }
            return values;
        }

        if (expr.Callee is MemberAccessExpression memberExpr)
        {
            if (memberExpr.Object is SuperExpression)
            {
                // Resolve against the lexically enclosing class (the one that declares this
                // method), not the runtime class of `this`; otherwise a method declared on B
                // invoked on a C instance would resolve `super` to B itself and recurse.
                var declaringClass = _currentDeclaringClass;
                if (declaringClass == null || declaringClass.Superclass == null)
                    throw new RuntimeException("Cannot use 'super' outside of a class or without a superclass.");
                if (_currentObject == null)
                    throw new RuntimeException("Cannot use 'super' outside of an instance method.");

                var superMethod = declaringClass.Superclass.FindMethod(memberExpr.Member);
                if (superMethod == null)
                    throw new RuntimeException($"Superclass has no method '{memberExpr.Member}'.");

                instance = _currentObject;
                callee = RuntimeValue.Function(superMethod);
            }
            else
            {
                var obj = await EvaluateAsync(memberExpr.Object);
                if (memberExpr.IsNullConditional && obj.Type == ValueType.Null)
                {
                    return returnTask
                        ? RuntimeValue.Task(Task.FromResult(RuntimeValue.Null()))
                        : RuntimeValue.Null();
                }
                if (obj.Type == ValueType.Object)
                {
                    instance = obj.AsObject();
                    callee = instance.Get(memberExpr.Member);
                    if (callee.Type == ValueType.Function
                        && instance.Class != null
                        && instance.Class.MethodAccess.TryGetValue(memberExpr.Member, out var methodAccess)
                        && methodAccess == AccessModifier.Private
                        && _currentClass != instance.Class)
                    {
                        throw new RuntimeException($"Cannot access private method '{memberExpr.Member}' from outside {instance.Class.Name}.");
                    }
                }
                else if (obj.Type == ValueType.Array)
                {
                    var arrayInstance = obj.AsArrayInstance();
                    instance = arrayInstance;
                    callee = arrayInstance.Get(memberExpr.Member);
                }
                else if (obj.Type == ValueType.Class)
                {
                    var klass = obj.AsClass();
                    if (klass.StaticMethods.ContainsKey(memberExpr.Member))
                    {
                        if (klass.StaticMethodAccess.TryGetValue(memberExpr.Member, out var staticMethodAccess)
                            && staticMethodAccess == AccessModifier.Private
                            && _currentClass != klass)
                        {
                            throw new RuntimeException($"Cannot access private static method '{memberExpr.Member}' from outside {klass.Name}.");
                        }
                        callee = RuntimeValue.Function(klass.StaticMethods[memberExpr.Member]);
                    }
                    else
                    {
                        throw new RuntimeException($"Class {klass.Name} has no static method '{memberExpr.Member}'.");
                    }
                }
                else if (obj.Type == ValueType.String && IsStringExtensionMethod(memberExpr.Member))
                {
                    arguments = await EvaluateArgumentsAsync();
                    var args = new List<RuntimeValue> { obj };
                    args.AddRange(arguments);
                    try
                    {
                        if (returnTask)
                            return WrapCallAsTask(() => BuiltInFunctions.CallBuiltInAsync(memberExpr.Member, args, this));
                        return await BuiltInFunctions.CallBuiltInAsync(memberExpr.Member, args, this);
                    }
                    catch (System.Exception ex) when (!(ex is RuntimeException))
                    {
                        throw new RuntimeException(ex.Message);
                    }
                }
                else
                {
                    throw new RuntimeException("Can only call methods on objects and classes.", expr.Line, _currentFile);
                }
            }
        }
        else if (expr.Callee is SuperExpression)
        {
            // Same lexical rule as super.method(): a constructor declared on B must call B's
            // superclass even when constructing a C instance, or this recurses forever.
            var declaringClass = _currentDeclaringClass;
            if (declaringClass == null || declaringClass.Superclass == null)
                throw new RuntimeException("Cannot use 'super' outside of a class or without a superclass.");
            if (_currentObject == null)
                throw new RuntimeException("Cannot use 'super()' outside of a constructor.");

            var superclass = declaringClass.Superclass;
            arguments = await EvaluateArgumentsAsync();

            // Mirror JavaScript: super(...) runs the nearest ancestor constructor, forwarding
            // the arguments. A class without a constructor of its own has an implicit one that
            // forwards to its own superclass, and when no ancestor declares a constructor at
            // all the call is a no-op rather than an error.
            var superConstructor = FindNearestConstructor(superclass);
            if (superConstructor == null)
            {
                return RuntimeValue.Null();
            }

            if (returnTask)
                return WrapCallAsTask(() => CallFunctionAsync(superConstructor, arguments, _currentObject));
            return await CallFunctionAsync(superConstructor, arguments, _currentObject);
        }
        else if (expr.Callee is IdentifierExpression idExpr)
        {
            functionName = idExpr.Name;
            if (!IsBuiltIn(functionName))
            {
                callee = await EvaluateAsync(expr.Callee);
            }
            // A user binding in scope (function, variable, parameter, import) wins over the
            // flat built-in of the same name; otherwise dispatch the built-in directly.
            else if (!TryResolveShadowingBinding(idExpr, out callee))
            {
                arguments = await EvaluateArgumentsAsync();
                try
                {
                    if (returnTask)
                        return WrapCallAsTask(() => BuiltInFunctions.CallBuiltInAsync(functionName, arguments, this));
                    return await BuiltInFunctions.CallBuiltInAsync(functionName, arguments, this);
                }
                catch (System.Exception ex) when (!(ex is RuntimeException))
                {
                    throw new RuntimeException(ex.Message);
                }
            }
        }
        else
        {
            callee = await EvaluateAsync(expr.Callee);
        }

        arguments = await EvaluateArgumentsAsync();

        if (callee.Type == ValueType.Prompt)
        {
            try
            {
                var prompt = callee.AsPrompt();
                if (returnTask)
                    return WrapCallAsTask(() => prompt.Call(arguments, this));
                return await prompt.Call(arguments, this);
            }
            catch (RuntimeException ex)
            {
                // Keep WebRuntimeException identity (status/code) for HTTP error mapping
                // and for Malda try/catch redirects (e.g. ASK askRequireAuth → /login).
                if (ex is WebRuntimeException || ex.Line != null)
                {
                    throw;
                }
                throw new RuntimeException(ex.Message, expr.Line, _currentFile);
            }
        }
        else if (callee.Type == ValueType.Function)
        {
            try
            {
                var func = callee.AsFunction();
                if (func.BuiltInInstance != null && func.BuiltInMethod != null)
                {
                    var methodName = func.BuiltInMethod;
                    if (func.BuiltInInstance is AnsiConsoleInstance &&
                        (methodName == "status" || methodName == "prompt" || methodName == "progress"))
                    {
                        if (returnTask)
                            return WrapCallAsTask(() => CallBuiltInMethodAsync(func.BuiltInInstance, methodName, arguments));
                        return await CallBuiltInMethodAsync(func.BuiltInInstance, methodName, arguments);
                    }
                    if ((func.BuiltInInstance is StdLibModuleInstance &&
                         StdLibModuleInstance.RequiresAsyncCall(methodName)) ||
                        (func.BuiltInInstance is UiFrameworkInstance && methodName == "run"))
                    {
                        if (returnTask)
                            return WrapCallAsTask(() => CallBuiltInMethodAsync(func.BuiltInInstance, methodName, arguments));
                        return await CallBuiltInMethodAsync(func.BuiltInInstance, methodName, arguments);
                    }
                }
                if (returnTask)
                    return WrapCallAsTask(() => CallFunctionAsync(func, arguments, instance));
                return await CallFunctionAsync(func, arguments, instance);
            }
            catch (RuntimeException ex)
            {
                if (ex is WebRuntimeException || ex.Line != null)
                {
                    throw;
                }
                throw new RuntimeException(ex.Message, expr.Line, _currentFile);
            }
        }
        else if (callee.Type == ValueType.Class)
        {
            if (returnTask)
                return WrapCallAsTask(() => CallConstructorAsync(callee.AsClass(), arguments));
            return await CallConstructorAsync(callee.AsClass(), arguments);
        }
        else
        {
            throw new RuntimeException("Can only call functions, prompts, and classes.", expr.Line, _currentFile);
        }
    }
}
