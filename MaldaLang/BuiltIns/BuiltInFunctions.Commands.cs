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
    private static RuntimeValue BuiltInCreateRunCommandTool(List<RuntimeValue> args)
    {
        BuiltInArity.Require("createRunCommandTool", args, 0, 2, "workingDir?, shellCap?");
        var workingDir = "";
        CapabilityToken? shellCap = null;
        if (args.Count == 1)
        {
            if (CapStdLib.TryGetToken(args[0], out _))
                shellCap = CapStdLib.RequireToken(args[0], CapabilityToken.KindShell, "createRunCommandTool");
            else if (args[0].Type == ValueType.String)
                workingDir = args[0].AsString();
        }
        else if (args.Count == 2)
        {
            if (args[0].Type == ValueType.String)
                workingDir = args[0].AsString();
            if (args[1].Type != ValueType.Null)
                shellCap = CapStdLib.RequireToken(args[1], CapabilityToken.KindShell, "createRunCommandTool");
        }
        return BuiltInTools.CreateRunCommandTool(workingDir, shellCap);
    }
    
    private sealed class RunCommandControlOptions
    {
        public string? StopFilePath { get; init; }
        public string? StreamAgent { get; init; }
        public string? StreamFormat { get; init; }
        public string? StreamItemId { get; init; }
        public string? StreamLogFile { get; init; }
        public bool WantsStreaming => !string.IsNullOrWhiteSpace(StreamAgent) || !string.IsNullOrWhiteSpace(StreamLogFile);
    }

    private static (Dictionary<string, string>? Environment, RunCommandControlOptions Control) ExtractCommandOptionsAndEnvironment(RuntimeValue envValue)
    {
        if (envValue.Type != ValueType.Object)
            throw new Exception("runCommand() environment must be an object");

        if (envValue.AsObject() is not JsonObject jsonObject)
            throw new Exception("runCommand() environment must be a plain object");

        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        string? stopFilePath = null;
        string? streamAgent = null;
        string? streamFormat = null;
        string? streamItemId = null;
        string? streamLogFile = null;

        foreach (var (key, value) in jsonObject.GetProperties())
        {
            if (value.Type == ValueType.Null)
                continue;

            var strVal = value.Type == ValueType.String ? value.AsString() : value.ToString() ?? "";
            switch (key)
            {
                case "__stopFile":
                    if (!string.IsNullOrWhiteSpace(strVal))
                        stopFilePath = strVal.Trim();
                    continue;
                case "__streamAgent":
                    if (!string.IsNullOrWhiteSpace(strVal))
                        streamAgent = strVal.Trim();
                    continue;
                case "__streamFormat":
                    if (!string.IsNullOrWhiteSpace(strVal))
                        streamFormat = strVal.Trim();
                    continue;
                case "__streamItem":
                    if (!string.IsNullOrWhiteSpace(strVal))
                        streamItemId = strVal.Trim();
                    continue;
                case "__streamLogFile":
                    if (!string.IsNullOrWhiteSpace(strVal))
                        streamLogFile = strVal.Trim();
                    continue;
            }

            environment[key] = strVal;
        }

        var control = new RunCommandControlOptions
        {
            StopFilePath = stopFilePath,
            StreamAgent = streamAgent,
            StreamFormat = streamFormat,
            StreamItemId = streamItemId,
            StreamLogFile = streamLogFile
        };
        return (environment.Count == 0 ? null : environment, control);
    }

    private static void EmitCliStreamEvent(
        RunCommandControlOptions control,
        object logLock,
        string eventType,
        string message,
        string? toolName,
        string streamKind)
    {
        if (string.IsNullOrWhiteSpace(message) && string.IsNullOrWhiteSpace(toolName))
            return;

        var agent = string.IsNullOrWhiteSpace(control.StreamAgent) ? "CliAgent" : control.StreamAgent!;
        if (!string.IsNullOrWhiteSpace(control.StreamAgent))
        {
            AgentDashboardService.Instance.ReportCliOutput(
                agent,
                eventType,
                message,
                control.StreamItemId,
                toolName,
                streamKind);
        }

        if (!string.IsNullOrWhiteSpace(control.StreamLogFile))
        {
            try
            {
                var lineObj = new
                {
                    agent,
                    itemId = control.StreamItemId ?? "",
                    eventType,
                    toolName = toolName ?? "",
                    stream = streamKind,
                    message
                };
                var lineJson = System.Text.Json.JsonSerializer.Serialize(lineObj) + System.Environment.NewLine;
                lock (logLock)
                {
                    var dir = Path.GetDirectoryName(control.StreamLogFile);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.AppendAllText(control.StreamLogFile!, lineJson, System.Text.Encoding.UTF8);
                }
            }
            catch
            {
                // Never fail command execution due to stream log I/O.
            }
        }
    }

    private static void HandleCliStreamLine(
        string rawLine,
        string streamKind,
        RunCommandControlOptions control,
        object logLock)
    {
        var trimmed = rawLine?.Trim() ?? "";
        if (trimmed.Length == 0)
            return;

        var fmt = (control.StreamFormat ?? "").Trim().ToLowerInvariant();
        if (streamKind == "stdout" && trimmed.StartsWith("{", StringComparison.Ordinal))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    var evType = root.TryGetProperty("type", out var tEl) && tEl.ValueKind == System.Text.Json.JsonValueKind.String
                        ? tEl.GetString() ?? ""
                        : "";

                    // Claude stream-json assistant events (tool_use & text blocks)
                    if (string.Equals(evType, "assistant", StringComparison.OrdinalIgnoreCase) &&
                        root.TryGetProperty("message", out var msgEl) &&
                        msgEl.ValueKind == System.Text.Json.JsonValueKind.Object &&
                        msgEl.TryGetProperty("content", out var contentEl) &&
                        contentEl.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        var emittedAny = false;
                        foreach (var block in contentEl.EnumerateArray())
                        {
                            if (block.ValueKind != System.Text.Json.JsonValueKind.Object)
                                continue;
                            var bType = block.TryGetProperty("type", out var bt) && bt.ValueKind == System.Text.Json.JsonValueKind.String
                                ? bt.GetString() ?? ""
                                : "";
                            if (string.Equals(bType, "tool_use", StringComparison.OrdinalIgnoreCase))
                            {
                                var tName = block.TryGetProperty("name", out var nEl) && nEl.ValueKind == System.Text.Json.JsonValueKind.String
                                    ? nEl.GetString() ?? "tool"
                                    : "tool";
                                var argSummary = "";
                                if (block.TryGetProperty("input", out var inEl) && inEl.ValueKind == System.Text.Json.JsonValueKind.Object)
                                {
                                    foreach (var k in new[] { "file_path", "path", "command", "pattern", "query", "description" })
                                    {
                                        if (inEl.TryGetProperty(k, out var vEl) && vEl.ValueKind == System.Text.Json.JsonValueKind.String)
                                        {
                                            argSummary = vEl.GetString() ?? "";
                                            break;
                                        }
                                    }
                                    if (string.IsNullOrEmpty(argSummary))
                                    {
                                        var rawIn = inEl.GetRawText();
                                        argSummary = rawIn.Length > 200 ? rawIn.Substring(0, 200) + "..." : rawIn;
                                    }
                                }
                                EmitCliStreamEvent(control, logLock, "tool_call", argSummary, tName, streamKind);
                                emittedAny = true;
                            }
                            else if (string.Equals(bType, "text", StringComparison.OrdinalIgnoreCase) &&
                                     block.TryGetProperty("text", out var txtEl) &&
                                     txtEl.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                var txt = txtEl.GetString()?.Trim() ?? "";
                                if (txt.Length > 0)
                                {
                                    EmitCliStreamEvent(control, logLock, "think", txt, null, streamKind);
                                    emittedAny = true;
                                }
                            }
                        }
                        if (emittedAny)
                            return;
                    }

                    // Codex JSONL events (item.started / item.completed / turn.completed)
                    if (fmt == "codex-jsonl" || evType.StartsWith("item.", StringComparison.OrdinalIgnoreCase) || evType.StartsWith("turn.", StringComparison.OrdinalIgnoreCase))
                    {
                        if (root.TryGetProperty("item", out var itemEl) && itemEl.ValueKind == System.Text.Json.JsonValueKind.Object)
                        {
                            var itemType = itemEl.TryGetProperty("type", out var itEl) && itEl.ValueKind == System.Text.Json.JsonValueKind.String
                                ? itEl.GetString() ?? ""
                                : "";
                            if (itemEl.TryGetProperty("command", out var cmdEl) && cmdEl.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                EmitCliStreamEvent(control, logLock, "tool_call", cmdEl.GetString() ?? "", string.IsNullOrEmpty(itemType) ? "shell" : itemType, streamKind);
                                return;
                            }
                            if (itemEl.TryGetProperty("text", out var itTxtEl) && itTxtEl.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                var itTxt = itTxtEl.GetString()?.Trim() ?? "";
                                if (itTxt.Length > 0)
                                {
                                    EmitCliStreamEvent(control, logLock, "think", itTxt, null, streamKind);
                                    return;
                                }
                            }
                        }
                        if (string.Equals(evType, "turn.failed", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(evType, "error", StringComparison.OrdinalIgnoreCase))
                        {
                            var errTxt = root.TryGetProperty("message", out var eEl) && eEl.ValueKind == System.Text.Json.JsonValueKind.String
                                ? eEl.GetString() ?? trimmed
                                : trimmed;
                            EmitCliStreamEvent(control, logLock, "cli_output", errTxt, null, streamKind);
                            return;
                        }
                    }

                    // Claude/Gemini final result line
                    if (string.Equals(evType, "result", StringComparison.OrdinalIgnoreCase) ||
                        root.TryGetProperty("result", out _))
                    {
                        var resText = root.TryGetProperty("result", out var rEl) && rEl.ValueKind == System.Text.Json.JsonValueKind.String
                            ? rEl.GetString() ?? ""
                            : "";
                        var summary = string.IsNullOrWhiteSpace(resText)
                            ? "CLI result received"
                            : (resText.Length > 260 ? resText.Substring(0, 260) + "..." : resText);
                        EmitCliStreamEvent(control, logLock, "cli_output", summary, null, streamKind);
                        return;
                    }
                }
            }
            catch
            {
                // Fall back to emitting raw line text below.
            }
        }

        EmitCliStreamEvent(control, logLock, "cli_output", trimmed, null, streamKind);
    }

    private static async Task<string> ReadStreamLinesAsync(
        StreamReader reader,
        string streamKind,
        RunCommandControlOptions control,
        object logLock)
    {
        var sb = new System.Text.StringBuilder();
        var first = true;
        while (true)
        {
            var line = await reader.ReadLineAsync().ConfigureAwait(false);
            if (line == null)
                break;
            if (!first)
                sb.Append('\n');
            first = false;
            sb.Append(line);
            if (control.WantsStreaming)
            {
                HandleCliStreamLine(line, streamKind, control, logLock);
            }
        }
        return sb.ToString();
    }

    private static void TryKillProcessTree(System.Diagnostics.Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch
        {
            try
            {
                process.Kill();
            }
            catch
            {
            }
        }
    }

    private static void ApplyCommandEnvironment(System.Diagnostics.ProcessStartInfo startInfo, Dictionary<string, string>? extraEnvironment)
    {
        if (extraEnvironment == null)
            return;

        foreach (var (key, value) in extraEnvironment)
            startInfo.Environment[key] = value;
    }
    
    // Command execution function
    private static RuntimeValue BuiltInRunCommand(List<RuntimeValue> args)
    {
        if (args.Count == 0)
            throw new Exception("runCommand() expects at least 1 argument: command (string)");

        if (CapStdLib.TryGetToken(args[0], out _))
            return CapStdLib.Run(args, interpreter: null);

        if (args[0].Type != ValueType.String)
            throw new Exception("runCommand() expects at least 1 argument: command (string)");

        Dictionary<string, string>? extraEnvironment = null;
        var controlOptions = new RunCommandControlOptions();
        if (args.Count > 1 && args[^1].Type == ValueType.Object)
        {
            (extraEnvironment, controlOptions) = ExtractCommandOptionsAndEnvironment(args[^1]);
            args = args.Take(args.Count - 1).ToList();
        }
        
        var command = args[0].AsString();
        if (string.IsNullOrWhiteSpace(command))
            throw new Exception("runCommand() command cannot be empty");
        
        // Safety check: blocked commands and shell wrappers
        var commandName = Path.GetFileNameWithoutExtension(command).ToLowerInvariant();
        if (CommandApprovalPolicy.DeniedAlwaysCommands.Contains(commandName))
        {
            var errorObj = new JsonObject();
            errorObj.Set("exitCode", RuntimeValue.Integer(-1));
            errorObj.Set("stdout", RuntimeValue.String(""));
            errorObj.Set("stderr", RuntimeValue.String($"Error: Command '{commandName}' is not allowed for security reasons"));
            return RuntimeValue.Object(errorObj);
        }

        if (CommandApprovalPolicy.ShellWrapperCommands.Contains(commandName) && !CommandExecutionContext.IsUserApproved)
        {
            var errorObj = new JsonObject();
            errorObj.Set("exitCode", RuntimeValue.Integer(-1));
            errorObj.Set("stdout", RuntimeValue.String(""));
            errorObj.Set("stderr", RuntimeValue.String(
                $"Error: Command '{commandName}' requires user approval. The run_command tool will prompt when an interactive UI is available."));
            return RuntimeValue.Object(errorObj);
        }
        
        // Safety check: Validate command path if it's an absolute path
        if (Path.IsPathRooted(command))
        {
            try
            {
                var normalizedCommandPath = Path.GetFullPath(command);
                
                // Check for path traversal attempts
                if (command.Contains("..") || command.Contains("~"))
                {
                    var errorObj = new JsonObject();
                    errorObj.Set("exitCode", RuntimeValue.Integer(-1));
                    errorObj.Set("stdout", RuntimeValue.String(""));
                    errorObj.Set("stderr", RuntimeValue.String($"Error: Command path contains suspicious characters (path traversal attempt)"));
                    return RuntimeValue.Object(errorObj);
                }
                
                // Check if the file exists (for absolute paths)
                if (!File.Exists(normalizedCommandPath))
                {
                    var errorObj = new JsonObject();
                    errorObj.Set("exitCode", RuntimeValue.Integer(-1));
                    errorObj.Set("stdout", RuntimeValue.String(""));
                    errorObj.Set("stderr", RuntimeValue.String($"Error: Command executable not found: '{normalizedCommandPath}'"));
                    return RuntimeValue.Object(errorObj);
                }
            }
            catch (Exception ex)
            {
                var errorObj = new JsonObject();
                errorObj.Set("exitCode", RuntimeValue.Integer(-1));
                errorObj.Set("stdout", RuntimeValue.String(""));
                errorObj.Set("stderr", RuntimeValue.String($"Error: Invalid command path: {ex.Message}"));
                return RuntimeValue.Object(errorObj);
            }
        }
        
        // Parse optional arguments
        List<string>? commandArgs = null;
        string? workingDirectory = null;
        int? timeoutMs = null;
        var detached = false;
        
        if (args.Count > 1 && args[1].Type == ValueType.Array)
        {
            var argsArray = args[1].AsArray();
            commandArgs = new List<string>();
            foreach (var arg in argsArray)
            {
                if (arg.Type == ValueType.String)
                    commandArgs.Add(arg.AsString());
            }
        }
        
        if (args.Count > 2 && args[2].Type == ValueType.String)
        {
            workingDirectory = args[2].AsString();
        }
        
        if (args.Count > 3 && args[3].Type == ValueType.Integer)
        {
            timeoutMs = (int)args[3].AsInteger();
            if (timeoutMs <= 0)
                timeoutMs = null;
        }
        else if (args.Count > 3 && args[3].Type == ValueType.Boolean)
        {
            detached = args[3].AsBoolean();
        }

        if (args.Count > 4 && args[4].Type == ValueType.Boolean)
        {
            detached = args[4].AsBoolean();
        }

        timeoutMs = RunCommandShellHelper.ResolveTimeoutMs(command, timeoutMs);
        
        var shellError = RunCommandShellHelper.ValidateAndNormalize(command, commandArgs);
        if (shellError != null)
            return shellError;
        
        // Safety check: Maximum timeout limit (1 hour = 3600000ms)
        const int maxTimeoutMs = 3600000;
        if (timeoutMs.HasValue && timeoutMs.Value > maxTimeoutMs)
        {
            var errorObj = new JsonObject();
            errorObj.Set("exitCode", RuntimeValue.Integer(-1));
            errorObj.Set("stdout", RuntimeValue.String(""));
            errorObj.Set("stderr", RuntimeValue.String($"Error: Timeout cannot exceed {maxTimeoutMs}ms (1 hour)"));
            return RuntimeValue.Object(errorObj);
        }

        if (detached && timeoutMs.HasValue)
        {
            var errorObj = new JsonObject();
            errorObj.Set("exitCode", RuntimeValue.Integer(-1));
            errorObj.Set("stdout", RuntimeValue.String(""));
            errorObj.Set("stderr", RuntimeValue.String("Error: timeout is not supported in detached mode"));
            return RuntimeValue.Object(errorObj);
        }
        
        // Safety check: Validate and normalize working directory
        string finalWorkingDirectory;
        try
        {
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                // Resolve to absolute path to prevent path traversal
                finalWorkingDirectory = Path.GetFullPath(workingDirectory);
                
                // Verify the directory exists
                if (!Directory.Exists(finalWorkingDirectory))
                {
                    var errorObj = new JsonObject();
                    errorObj.Set("exitCode", RuntimeValue.Integer(-1));
                    errorObj.Set("stdout", RuntimeValue.String(""));
                    errorObj.Set("stderr", RuntimeValue.String($"Error: Working directory does not exist: '{finalWorkingDirectory}'"));
                    return RuntimeValue.Object(errorObj);
                }
            }
            else
            {
                finalWorkingDirectory = System.Environment.CurrentDirectory;
            }
        }
        catch (Exception ex)
        {
            var errorObj = new JsonObject();
            errorObj.Set("exitCode", RuntimeValue.Integer(-1));
            errorObj.Set("stdout", RuntimeValue.String(""));
            errorObj.Set("stderr", RuntimeValue.String($"Error: Invalid working directory: {ex.Message}"));
            return RuntimeValue.Object(errorObj);
        }
        
        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            var pseudoResult = RunCommandPseudo.TryExecute(command, commandArgs, finalWorkingDirectory);
            if (pseudoResult != null)
            {
                stopwatch.Stop();
                return pseudoResult;
            }
            
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = command,
                WorkingDirectory = finalWorkingDirectory,
                RedirectStandardOutput = !detached,
                RedirectStandardError = !detached,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            if (commandArgs != null)
            {
                foreach (var arg in commandArgs)
                    startInfo.ArgumentList.Add(arg);
            }

            ApplyCommandEnvironment(startInfo, extraEnvironment);
            
            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process == null)
            {
                var errorObj = new JsonObject();
                errorObj.Set("exitCode", RuntimeValue.Integer(-1));
                errorObj.Set("stdout", RuntimeValue.String(""));
                errorObj.Set("stderr", RuntimeValue.String($"Error: Failed to start process '{command}'"));
                
                // Trace failed process start
                try
                {
                    TraceManager.Record(
                        TraceEventType.RunCommand,
                        new
                        {
                            command,
                            arguments = commandArgs,
                            workingDirectory = finalWorkingDirectory,
                            exitCode = -1,
                            stdout = "",
                            stderr = $"Error: Failed to start process '{command}'",
                            durationMs = (int?)stopwatch.ElapsedMilliseconds
                        });
                }
                catch
                {
                    // Tracing must never interfere with normal execution
                }
                
                return RuntimeValue.Object(errorObj);
            }

            if (detached)
            {
                stopwatch.Stop();
                var detachedObj = new JsonObject();
                detachedObj.Set("exitCode", RuntimeValue.Integer(0));
                detachedObj.Set("stdout", RuntimeValue.String(""));
                detachedObj.Set("stderr", RuntimeValue.String(""));
                detachedObj.Set("detached", RuntimeValue.Boolean(true));
                detachedObj.Set("pid", RuntimeValue.Integer(process.Id));

                try
                {
                    TraceManager.Record(
                        TraceEventType.RunCommand,
                        new
                        {
                            command,
                            arguments = commandArgs,
                            workingDirectory = finalWorkingDirectory,
                            exitCode = 0,
                            stdout = "",
                            stderr = "",
                            durationMs = (int?)stopwatch.ElapsedMilliseconds,
                            detached = true,
                            pid = process.Id
                        });
                }
                catch
                {
                    // Tracing must never interfere with normal execution
                }

                return RuntimeValue.Object(detachedObj);
            }
            
            // Read output asynchronously to avoid deadlocks (line-by-line when live streaming is enabled)
            var streamLogLock = new object();
            Task<string> stdoutTask = controlOptions.WantsStreaming
                ? ReadStreamLinesAsync(process.StandardOutput, "stdout", controlOptions, streamLogLock)
                : process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = controlOptions.WantsStreaming
                ? ReadStreamLinesAsync(process.StandardError, "stderr", controlOptions, streamLogLock)
                : process.StandardError.ReadToEndAsync();

            // Wait for process with optional timeout and optional cooperative stop-file cancellation
            bool exited = false;
            bool cancelled = false;
            if (!string.IsNullOrWhiteSpace(controlOptions.StopFilePath))
            {
                while (true)
                {
                    if (File.Exists(controlOptions.StopFilePath))
                    {
                        cancelled = true;
                        TryKillProcessTree(process);
                        break;
                    }
                    if (timeoutMs.HasValue && stopwatch.ElapsedMilliseconds >= timeoutMs.Value)
                    {
                        TryKillProcessTree(process);
                        break;
                    }
                    var waitSlice = 150;
                    if (timeoutMs.HasValue)
                    {
                        var remaining = (int)Math.Max(1, timeoutMs.Value - stopwatch.ElapsedMilliseconds);
                        waitSlice = Math.Min(waitSlice, remaining);
                    }
                    if (process.WaitForExit(waitSlice))
                    {
                        exited = true;
                        break;
                    }
                }
            }
            else if (timeoutMs.HasValue)
            {
                exited = process.WaitForExit(timeoutMs.Value);
                if (!exited)
                {
                    TryKillProcessTree(process);
                }
            }
            else
            {
                process.WaitForExit();
                exited = true;
            }

            if (cancelled)
            {
                stopwatch.Stop();
                var partialOut = stdoutTask.Wait(1500) ? (stdoutTask.Result ?? "") : "";
                var partialErr = stderrTask.Wait(1500) ? (stderrTask.Result ?? "") : "";
                var cancelObj = new JsonObject();
                cancelObj.Set("exitCode", RuntimeValue.Integer(-2));
                cancelObj.Set("cancelled", RuntimeValue.Boolean(true));
                cancelObj.Set("stdout", RuntimeValue.String(partialOut));
                cancelObj.Set("stderr", RuntimeValue.String(string.IsNullOrWhiteSpace(partialErr) ? "Stopped by user" : partialErr));

                try
                {
                    TraceManager.Record(
                        TraceEventType.RunCommand,
                        new
                        {
                            command,
                            arguments = commandArgs,
                            workingDirectory = finalWorkingDirectory,
                            exitCode = -2,
                            cancelled = true,
                            stdout = partialOut,
                            stderr = "Stopped by user",
                            durationMs = (int?)stopwatch.ElapsedMilliseconds
                        });
                }
                catch
                {
                    // Tracing must never interfere with normal execution
                }

                return RuntimeValue.Object(cancelObj);
            }

            if (!exited)
            {
                stopwatch.Stop();
                var partialOut = stdoutTask.Wait(1000) ? (stdoutTask.Result ?? "") : "";
                var timeoutObj = new JsonObject();
                timeoutObj.Set("exitCode", RuntimeValue.Integer(-1));
                timeoutObj.Set("stdout", RuntimeValue.String(partialOut));
                timeoutObj.Set("stderr", RuntimeValue.String($"Error: Command timed out after {timeoutMs}ms"));

                // Trace timeout
                try
                {
                    TraceManager.Record(
                        TraceEventType.RunCommand,
                        new
                        {
                            command,
                            arguments = commandArgs,
                            workingDirectory = finalWorkingDirectory,
                            exitCode = -1,
                            stdout = partialOut,
                            stderr = $"Error: Command timed out after {timeoutMs}ms",
                            durationMs = (int?)stopwatch.ElapsedMilliseconds
                        });
                }
                catch
                {
                    // Tracing must never interfere with normal execution
                }

                return RuntimeValue.Object(timeoutObj);
            }

            // Wait for output reading to complete
            var stdout = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            stopwatch.Stop();

            var resultObj = new JsonObject();
            resultObj.Set("exitCode", RuntimeValue.Integer(process.ExitCode));
            resultObj.Set("cancelled", RuntimeValue.Boolean(false));
            resultObj.Set("stdout", RuntimeValue.String(stdout ?? ""));
            resultObj.Set("stderr", RuntimeValue.String(stderr ?? ""));
            
            // Trace successful command execution
            try
            {
                TraceManager.Record(
                    TraceEventType.RunCommand,
                    new
                    {
                        command,
                        arguments = commandArgs,
                        workingDirectory = finalWorkingDirectory,
                        exitCode = process.ExitCode,
                        stdout = stdout ?? "",
                        stderr = stderr ?? "",
                        durationMs = (int?)stopwatch.ElapsedMilliseconds
                    });
            }
            catch
            {
                // Tracing must never interfere with normal execution
            }
            
            return RuntimeValue.Object(resultObj);
        }
        catch (Exception ex)
        {
            var errorObj = new JsonObject();
            errorObj.Set("exitCode", RuntimeValue.Integer(-1));
            errorObj.Set("stdout", RuntimeValue.String(""));
            errorObj.Set("stderr", RuntimeValue.String($"Error executing command: {ex.Message}"));
            
            // Trace execution error
            try
            {
                TraceManager.Record(
                    TraceEventType.RunCommand,
                    new
                    {
                        command,
                        arguments = commandArgs,
                        workingDirectory = finalWorkingDirectory,
                        exitCode = -1,
                        stdout = "",
                        stderr = $"Error executing command: {ex.Message}",
                        durationMs = (int?)null
                    });
            }
            catch
            {
                // Tracing must never interfere with normal execution
            }
            
            return RuntimeValue.Object(errorObj);
        }
    }
    
    /// <summary>
    /// Rewrites interpreter failures that mean the program needs the JavaScript backend
    /// so the coding agent switches to compile_malda mode js instead of rewriting the file.
    /// </summary>
    internal static string DescribeBrowserOnlyRunFailure(string message)
    {
        if (string.IsNullOrEmpty(message) || !IsBrowserOnlyRuntimeFailure(message))
            return message;
        return "JavaScript-only API (game.*, dom.*, or three.*). run_malda executes the interpreter and cannot play a browser game. Verify with compile_malda mode \"js\". Interpreter and C# transpile are not proof a game runs. Original: " + message;
    }

    private static bool IsBrowserOnlyRuntimeFailure(string message)
    {
        if (message.Contains("only available in browser-hosted JavaScript runtime", StringComparison.Ordinal))
            return true;
        return message.Contains("Undefined variable 'dom'", StringComparison.Ordinal)
            || message.Contains("Undefined variable 'game'", StringComparison.Ordinal)
            || message.Contains("Undefined variable 'three'", StringComparison.Ordinal);
    }
}
