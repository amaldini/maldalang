// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using MaldaLang.Runtime;
using Xunit;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class RunCommandEnvironmentTests : TestBase
{
    [Fact]
    public void RunCommand_TrailingObject_PassesEnvironmentToChildProcess()
    {
        var tempDir = CreateTempDirectory("run_cmd_env_");
        try
        {
            var scriptPath = Path.Combine(tempDir, "print-env.cmd");
            File.WriteAllText(scriptPath, "@echo off\r\necho MALDA_CHANGED_FILES=%MALDA_CHANGED_FILES%\r\n");

            var env = new JsonObject();
            env.Set("MALDA_CHANGED_FILES", RuntimeValue.String("src/a.cs,src/b.cs"));

            using (CommandExecutionContext.EnterUserApprovedScope())
            {
                var result = BuiltInFunctions.CallBuiltIn(
                    "runCommand",
                    new List<RuntimeValue>
                    {
                        RuntimeValue.String("cmd.exe"),
                        RuntimeValue.Array(new List<RuntimeValue>
                        {
                            RuntimeValue.String("/c"),
                            RuntimeValue.String(scriptPath)
                        }),
                        RuntimeValue.String(tempDir),
                        RuntimeValue.Object(env)
                    },
                    null);

                var obj = result.AsObject();
                Assert.Equal(0, (int)obj.Get("exitCode").AsInteger());
                var stdout = obj.Get("stdout").AsString();
                Assert.Contains("src/a.cs,src/b.cs", stdout);
            }
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void RunCommand_StopFile_KillsProcessTreeAndMarksCancelled()
    {
        var tempDir = CreateTempDirectory("run_cmd_stop_");
        try
        {
            var stopFile = Path.Combine(tempDir, ".agent-stop");
            var opts = new JsonObject();
            opts.Set("__stopFile", RuntimeValue.String(stopFile));

            // Create the stop file shortly after process launch
            _ = Task.Run(async () =>
            {
                await Task.Delay(350);
                File.WriteAllText(stopFile, "stop");
            });

            var sw = Stopwatch.StartNew();
            using (CommandExecutionContext.EnterUserApprovedScope())
            {
                var result = BuiltInFunctions.CallBuiltIn(
                    "runCommand",
                    new List<RuntimeValue>
                    {
                        RuntimeValue.String("cmd.exe"),
                        RuntimeValue.Array(new List<RuntimeValue>
                        {
                            RuntimeValue.String("/c"),
                            RuntimeValue.String("ping -n 30 127.0.0.1 >nul")
                        }),
                        RuntimeValue.String(tempDir),
                        RuntimeValue.Object(opts)
                    },
                    null);
                sw.Stop();

                var obj = result.AsObject();
                Assert.True(obj.Get("cancelled").AsBoolean());
                Assert.Equal(-2, (int)obj.Get("exitCode").AsInteger());
                Assert.True(sw.ElapsedMilliseconds < 8000, $"Expected fast cooperative cancel, took {sw.ElapsedMilliseconds}ms");
            }
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void RunCommand_StreamFormat_ParsesClaudeStreamJsonAndStripsControlKeysFromEnv()
    {
        var tempDir = CreateTempDirectory("run_cmd_stream_");
        try
        {
            var scriptPath = Path.Combine(tempDir, "emit-stream.cmd");
            var streamLogPath = Path.Combine(tempDir, "stream.jsonl");
            var sampleFile = Path.Combine(tempDir, "sample.jsonl");
            File.WriteAllLines(sampleFile, new[]
            {
                "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Edit\",\"input\":{\"file_path\":\"src/app.ts\"}},{\"type\":\"text\",\"text\":\"Updating app.ts\"}]}}",
                "{\"type\":\"result\",\"result\":\"All done\",\"total_cost_usd\":0.02}"
            });
            File.WriteAllText(scriptPath,
                "@echo off\r\n" +
                "type \"" + sampleFile + "\"\r\n" +
                "if defined __streamAgent echo LEAKED_CONTROL_KEY\r\n");

            var opts = new JsonObject();
            opts.Set("__streamAgent", RuntimeValue.String("Coder"));
            opts.Set("__streamFormat", RuntimeValue.String("claude-stream-json"));
            opts.Set("__streamItem", RuntimeValue.String("F1"));
            opts.Set("__streamLogFile", RuntimeValue.String(streamLogPath));

            using (CommandExecutionContext.EnterUserApprovedScope())
            {
                var result = BuiltInFunctions.CallBuiltIn(
                    "runCommand",
                    new List<RuntimeValue>
                    {
                        RuntimeValue.String("cmd.exe"),
                        RuntimeValue.Array(new List<RuntimeValue>
                        {
                            RuntimeValue.String("/c"),
                            RuntimeValue.String(scriptPath)
                        }),
                        RuntimeValue.String(tempDir),
                        RuntimeValue.Object(opts)
                    },
                    null);

                var obj = result.AsObject();
                Assert.Equal(0, (int)obj.Get("exitCode").AsInteger());
                Assert.False(obj.Get("cancelled").AsBoolean());
                var stdout = obj.Get("stdout").AsString();
                Assert.Contains("\"All done\"", stdout);
                Assert.DoesNotContain("LEAKED_CONTROL_KEY", stdout);

                Assert.True(File.Exists(streamLogPath));
                var logText = File.ReadAllText(streamLogPath);
                Assert.Contains("\"eventType\":\"tool_call\"", logText);
                Assert.Contains("\"toolName\":\"Edit\"", logText);
                Assert.Contains("src/app.ts", logText);
                Assert.Contains("\"eventType\":\"think\"", logText);
                Assert.Contains("Updating app.ts", logText);
                Assert.Contains("\"eventType\":\"cli_output\"", logText);
            }
        }
        finally
        {
            SafeDeleteDirectory(tempDir);
        }
    }
}
