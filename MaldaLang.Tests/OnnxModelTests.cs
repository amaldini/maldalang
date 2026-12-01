// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

using MaldaLang.BuiltIns;
using MaldaLang.Interpreter;
using MaldaLang.Tests.Planning;
using Xunit;

namespace MaldaLang.Tests;

[Collection("Sequential")]
public class OnnxModelTests : TestBase
{
    [Fact]
    public void Constructor_RejectsMissingFile()
    {
        var ex = Assert.Throws<RuntimeException>(() =>
            new OnnxModelInstance(Path.Combine(Path.GetTempPath(), "malda-missing-onnx-" + Guid.NewGuid() + ".onnx")));
        Assert.Contains("not found", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IdentityFixture_InspectsAndRuns()
    {
        var path = PlanningPaths.ResolveRepoPath("Examples", "AI_Theory", "data", "identity.onnx");
        Assert.True(File.Exists(path), path);
        var output = RunProgram(
            "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
            "print(model.inputs()[0].name);\n" +
            "print(model.outputs()[0].name);\n" +
            "var y = model.run({ \"X\": [[1.0, 2.0], [3.0, 4.0]] }).Y;\n" +
            "print(y[0][0]);\n" +
            "print(y[1][1]);\n").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("X", output[0].Trim());
        Assert.Equal("Y", output[1].Trim());
        Assert.Equal("1", output[2].Trim());
        Assert.Equal("4", output[3].Trim());
    }

    [Fact]
    public void IdentityFixture_MatchesInTranspiledMode()
    {
        var path = PlanningPaths.ResolveRepoPath("Examples", "AI_Theory", "data", "identity.onnx");
        var source =
            "var y = new OnnxModel(" + ToMaldaString(path) + ").run({ \"X\": [[5.0, 6.0], [7.0, 8.0]] }).Y;\n" +
            "print(y[0][1]);\n" +
            "print(y[1][0]);\n";
        var interpreted = RunProgram(source);
        var transpiled = TranspiledTestRunner.CompileAndRunFromSource(source);
        Assert.True(transpiled.ExitCode == 0, $"ExitCode={transpiled.ExitCode}\nStdErr={transpiled.StdErr}\nStdOut={transpiled.StdOut}");
        Assert.Equal(interpreted.Replace("\r", ""), transpiled.StdOut.Replace("\r", ""));
    }

    [Fact]
    public void SourceRequiresOnnxRuntime_DetectsOnnxModel()
    {
        Assert.True(MaldaLang.Compiler.Compiler.SourceRequiresOnnxRuntime("var m = new OnnxModel(\"m.onnx\");"));
        Assert.False(MaldaLang.Compiler.Compiler.SourceRequiresOnnxRuntime("print(\"hello\");"));
    }

    [Fact]
    public void IdentityEncoder_MatchesTheCheckedInFixture()
    {
        var path = PlanningPaths.ResolveRepoPath("Examples", "AI_Theory", "data", "identity.onnx");
        Assert.Equal(File.ReadAllBytes(path), IdentityOnnx(1, new[] { 2, 2 }));
    }

    [Fact]
    public void RankAndElementTypes_RoundTrip()
    {
        var dir = CreateTempDirectory("onnx21_");
        try
        {
            var models = new (string Name, int Element, int[] Shape)[]
            {
                ("f3", 1, new[] { 2, 2, 2 }),
                ("f4", 1, new[] { 1, 2, 1, 2 }),
                ("i32", 6, new[] { 1, 2 }),
                ("i64", 7, new[] { 1 }),
                ("f64", 11, new[] { 1 }),
                ("bits", 9, new[] { 1, 2 })
            };
            foreach (var model in models)
                File.WriteAllBytes(Path.Combine(dir, model.Name + ".onnx"), IdentityOnnx(model.Element, model.Shape));

            var identity = PlanningPaths.ResolveRepoPath("Examples", "AI_Theory", "data", "identity.onnx");
            var output = RunProgram(RankProbe(dir, identity))
                .Replace("\r", "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .ToArray();

            Assert.Equal(new[]
            {
                "System.Single", "2", "2", "2", "6",
                "2", "4",
                "System.Int32", "8",
                "System.Int64", "9",
                "System.Double", "true",
                "false",
                "System.Boolean", "true", "false",
                "open"
            }, output);
        }
        finally
        {
            SafeDeleteDirectory(dir);
        }
    }

    [Fact]
    public void RankAndElementTypes_MatchInTranspiledMode()
    {
        var dir = CreateTempDirectory("onnx21t_");
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "f3.onnx"), IdentityOnnx(1, new[] { 2, 2, 2 }));
            File.WriteAllBytes(Path.Combine(dir, "f64.onnx"), IdentityOnnx(11, new[] { 1 }));
            var source =
                "var y = new OnnxModel(" + ToMaldaString(Path.Combine(dir, "f3.onnx")) +
                ").run({ \"X\": [[[1.0, 2.0], [3.0, 4.0]], [[5.0, 6.0], [7.0, 8.0]]] }).Y;\n" +
                "print(int(y[1][0][1]));\n" +
                "var same = new OnnxModel(" + ToMaldaString(Path.Combine(dir, "f64.onnx")) +
                ").run({ \"X\": [0.1] }).Y;\n" +
                "print(same[0] == 0.1);\n";
            var interpreted = RunProgram(source);
            var transpiled = TranspiledTestRunner.CompileAndRunFromSource(source);
            Assert.True(transpiled.ExitCode == 0, $"ExitCode={transpiled.ExitCode}\nStdErr={transpiled.StdErr}\nStdOut={transpiled.StdOut}");
            Assert.Equal(interpreted.Replace("\r", ""), transpiled.StdOut.Replace("\r", ""));
        }
        finally
        {
            SafeDeleteDirectory(dir);
        }
    }

    [Fact]
    public void UnsupportedElementType_NamesTheType()
    {
        var dir = CreateTempDirectory("onnx21u_");
        try
        {
            var path = Path.Combine(dir, "u8.onnx");
            File.WriteAllBytes(path, IdentityOnnx(2, new[] { 1, 2 }));
            var ex = Assert.Throws<RuntimeException>(() => RunProgram(
                "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
                "model.run({ \"X\": [[1, 2]] });\n"));
            Assert.Contains("unsupported element type", ex.Message, StringComparison.Ordinal);
            Assert.Contains("Byte", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            SafeDeleteDirectory(dir);
        }
    }

    [Fact]
    public void RaggedFeed_IsRejected()
    {
        var path = PlanningPaths.ResolveRepoPath("Examples", "AI_Theory", "data", "identity.onnx");
        var ex = Assert.Throws<RuntimeException>(() => RunProgram(
            "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
            "model.run({ \"X\": [[1.0, 2.0], [3.0]] });\n"));
        Assert.Contains("rectangular", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Close_IsIdempotentAndBlocksLaterCalls()
    {
        var path = PlanningPaths.ResolveRepoPath("Examples", "AI_Theory", "data", "identity.onnx");
        var opened = RunProgram(
            "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
            "model.close();\n" +
            "model.close();\n" +
            "print(model.modelPath);\n");
        Assert.Contains("identity.onnx", opened.Replace("\r", ""), StringComparison.Ordinal);

        var ex = Assert.Throws<RuntimeException>(() => RunProgram(
            "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
            "model.close();\n" +
            "model.inputs();\n"));
        Assert.Contains("closed", ex.Message, StringComparison.Ordinal);

        ex = Assert.Throws<RuntimeException>(() => RunProgram(
            "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
            "model.close();\n" +
            "model.outputs();\n"));
        Assert.Contains("closed", ex.Message, StringComparison.Ordinal);

        ex = Assert.Throws<RuntimeException>(() => RunProgram(
            "var model = new OnnxModel(" + ToMaldaString(path) + ");\n" +
            "model.close();\n" +
            "model.run({ \"X\": [[1.0, 0.0], [0.0, 1.0]] });\n"));
        Assert.Contains("closed", ex.Message, StringComparison.Ordinal);
    }

    static string RankProbe(string dir, string floatIdentity)
    {
        string Model(string name) => ToMaldaString(Path.Combine(dir, name + ".onnx"));
        return
            "var f3 = new OnnxModel(" + Model("f3") + ");\n" +
            "print(f3.inputs()[0].type);\n" +
            "var y3 = f3.run({ \"X\": [[[1.0, 2.0], [3.0, 4.0]], [[5.0, 6.0], [7.0, 8.0]]] }).Y;\n" +
            "print(y3.length);\n" +
            "print(y3[0].length);\n" +
            "print(y3[0][0].length);\n" +
            "print(int(y3[1][0][1]));\n" +
            "var y4 = new OnnxModel(" + Model("f4") + ").run({ \"X\": [[[[1.0, 2.0]], [[3.0, 4.0]]]] }).Y;\n" +
            "print(y4[0].length);\n" +
            "print(int(y4[0][1][0][1]));\n" +
            "var i32 = new OnnxModel(" + Model("i32") + ");\n" +
            "print(i32.inputs()[0].type);\n" +
            "print(int(i32.run({ \"X\": [[7, 8]] }).Y[0][1]));\n" +
            "var i64 = new OnnxModel(" + Model("i64") + ");\n" +
            "print(i64.inputs()[0].type);\n" +
            "print(int(i64.run({ \"X\": [9] }).Y[0]));\n" +
            "var f64 = new OnnxModel(" + Model("f64") + ");\n" +
            "print(f64.inputs()[0].type);\n" +
            "print(f64.run({ \"X\": [0.1] }).Y[0] == 0.1);\n" +
            "var wide = new OnnxModel(" + ToMaldaString(floatIdentity) + ").run({ \"X\": [[0.1, 0.0], [0.0, 0.0]] }).Y;\n" +
            "print(wide[0][0] == 0.1);\n" +
            "var bits = new OnnxModel(" + Model("bits") + ");\n" +
            "print(bits.inputs()[0].type);\n" +
            "var flags = bits.run({ \"X\": [[true, false]] }).Y;\n" +
            "print(flags[0][0]);\n" +
            "print(flags[0][1]);\n" +
            "bits.close();\n" +
            "bits.close();\n" +
            "print(\"open\");\n";
    }

    /// <summary>Minimal Identity graph. Element types follow the ONNX TensorProto enum.</summary>
    static byte[] IdentityOnnx(int elementType, int[] shape)
    {
        var input = ValueInfo("X", elementType, shape);
        var output = ValueInfo("Y", elementType, shape);
        var node = Proto(FieldString(1, "X"), FieldString(2, "Y"), FieldString(4, "Identity"));
        var graph = Proto(
            FieldBytes(1, node),
            FieldString(2, "identity"),
            FieldBytes(11, input),
            FieldBytes(12, output));
        var opset = Proto(FieldString(1, ""), FieldVarint(2, 13));
        return Proto(FieldVarint(1, 8), FieldString(2, "malda-test"), FieldBytes(7, graph), FieldBytes(8, opset));
    }

    static byte[] ValueInfo(string name, int elementType, int[] shape)
    {
        var dims = new List<byte>();
        foreach (var dim in shape)
            dims.AddRange(FieldBytes(1, FieldVarint(1, dim)));
        var tensor = Proto(FieldVarint(1, elementType), FieldBytes(2, dims.ToArray()));
        var type = FieldBytes(1, tensor);
        return Proto(FieldString(1, name), FieldBytes(2, type));
    }

    static byte[] Proto(params byte[][] parts)
    {
        var length = 0;
        foreach (var part in parts)
            length += part.Length;
        var body = new byte[length];
        var cursor = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, body, cursor, part.Length);
            cursor += part.Length;
        }

        return body;
    }

    static byte[] FieldString(int field, string text) => FieldBytes(field, System.Text.Encoding.UTF8.GetBytes(text));

    static byte[] FieldBytes(int field, byte[] payload)
    {
        var key = Varint((field << 3) | 2);
        var length = Varint(payload.Length);
        var body = new byte[key.Length + length.Length + payload.Length];
        Buffer.BlockCopy(key, 0, body, 0, key.Length);
        Buffer.BlockCopy(length, 0, body, key.Length, length.Length);
        Buffer.BlockCopy(payload, 0, body, key.Length + length.Length, payload.Length);
        return body;
    }

    static byte[] FieldVarint(int field, int value)
    {
        var key = Varint((field << 3) | 0);
        var payload = Varint(value);
        var body = new byte[key.Length + payload.Length];
        Buffer.BlockCopy(key, 0, body, 0, key.Length);
        Buffer.BlockCopy(payload, 0, body, key.Length, payload.Length);
        return body;
    }

    static byte[] Varint(int value)
    {
        var bytes = new List<byte>(4);
        var rest = (uint)value;
        while (true)
        {
            var piece = (byte)(rest & 0x7F);
            rest >>= 7;
            if (rest != 0)
                bytes.Add((byte)(piece | 0x80));
            else
            {
                bytes.Add(piece);
                return bytes.ToArray();
            }
        }
    }

    static string ToMaldaString(string path) =>
        "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
