// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Linq;
using System.Threading;
using MaldaLang.Interpreter;
using MaldaLang.Parser.AST.Declarations;
using MaldaLang.Parser.AST.Expressions;
using System.IO;
using MaldaLang.BuiltIns.LLMClientBridge.RateLimiting;

public partial class HttpServerInstance
{
    private void LoadStaticFiles()
    {
        lock (_cacheLock)
        {
            _staticFileCache.Clear();
            
            if (!Directory.Exists(_webDirectory))
            {
                // Web directory doesn't exist - that's okay, just no static files
                return;
            }
            
            // Recursively load all files from web directory
            LoadDirectory(_webDirectory, _webDirectory);
        }
    }
    
    private void LoadDirectory(string directory, string baseDirectory)
    {
        try
        {
            // Load files in current directory
            foreach (var file in Directory.GetFiles(directory))
            {
                try
                {
                    var fileInfo = new FileInfo(file);
                    var relativePath = Path.GetRelativePath(baseDirectory, file).Replace('\\', '/');
                    
                    // Normalize path to start with /
                    if (!relativePath.StartsWith("/"))
                        relativePath = "/" + relativePath;
                    
                    var content = File.ReadAllBytes(file);
                    var contentType = GetContentType(file);
                    
                    _staticFileCache[relativePath] = new CachedFile(content, contentType, fileInfo.LastWriteTime);
                }
                catch
                {
                    // Skip files that can't be read
                    continue;
                }
            }
            
            // Recursively load subdirectories
            foreach (var subdir in Directory.GetDirectories(directory))
            {
                LoadDirectory(subdir, baseDirectory);
            }
        }
        catch
        {
            // Skip directories that can't be accessed
        }
    }
    
    private string GetContentType(string filePath)
    {
        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        return extension switch
        {
            ".html" => "text/html; charset=utf-8",
            ".htm" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".mjs" => "application/javascript; charset=utf-8",
            ".map" => "application/json; charset=utf-8",
            ".wasm" => "application/wasm",
            ".json" => "application/json; charset=utf-8",
            ".png" => "image/png",
            ".jpg" => "image/jpeg",
            ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            ".webp" => "image/webp",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            ".mp3" => "audio/mpeg",
            ".ogg" => "audio/ogg",
            ".txt" => "text/plain; charset=utf-8",
            ".xml" => "application/xml; charset=utf-8",
            _ => "application/octet-stream"
        };
    }

    private void WriteJsonRuntimeValue(HttpListenerResponse response, RuntimeValue payload, HttpListenerRequest? request = null)
    {
        var body = RuntimeValueToJson(payload);
        var bytes = Encoding.UTF8.GetBytes(body);
        response.ContentType = "application/json; charset=utf-8";
        WebRuntimeHelpers.WriteHttpListenerBody(response, bytes, request);
    }

    private void SerializeHtmlResponse(
        HttpListenerResponse response,
        RuntimeValue result,
        HttpListenerRequest request,
        string path,
        RequestContextInstance? requestContext = null,
        ResponseContextInstance? pipelineResponse = null)
    {
        if (result.Type == ValueType.Object && result.AsObject() is ResponseContextInstance responseContext)
        {
            if (requestContext != null)
            {
                SessionRuntime.CommitSession(requestContext, responseContext, IsRequestSecure(request));
            }
            responseContext.ApplyTo(response, _pathBase, request);
            return;
        }

        if (requestContext != null && pipelineResponse != null)
        {
            SessionRuntime.CommitSession(requestContext, pipelineResponse, IsRequestSecure(request));
            if (pipelineResponse.HasHeaders)
            {
                pipelineResponse.ApplyHeadersTo(response, _pathBase);
            }
        }

        if (WebRuntimeHelpers.TryGetStandardErrorPayload(result, out _, out var errorStatusCode))
        {
            WriteErrorResult(response, result, errorStatusCode, request, path);
            return;
        }

        // Check if result is a structured response envelope (json / status+body / redirect / 204).
        // Accept JsonObject and DictionaryInstance (transpile object literals).
        if (result.Type == ValueType.Object)
        {
            var obj = result.AsObject();
            if (obj is JsonObject or DictionaryInstance)
            {
                try
                {
                    if (HasObjectProperty(obj, "json"))
                    {
                        var statusCode = 200;
                        if (HasObjectProperty(obj, "status"))
                        {
                            var statusVal = obj.Get("status", null);
                            if (statusVal != null && statusVal.Type == ValueType.Integer)
                            {
                                statusCode = statusVal.AsInteger();
                            }
                        }

                        ApplyEnvelopeHeaders(response, obj, out _);
                        response.StatusCode = statusCode;
                        WriteJsonRuntimeValue(response, obj.Get("json", null), request);
                        return;
                    }

                    if (HasObjectProperty(obj, "status"))
                    {
                        var statusValue = obj.Get("status", null);
                        if (statusValue != null && statusValue.Type == ValueType.Integer)
                        {
                            var statusCode = statusValue.AsInteger();
                            response.StatusCode = statusCode;

                            ApplyEnvelopeHeaders(response, obj, out var explicitContentType);

                            if (HasObjectProperty(obj, "contentType"))
                            {
                                var ctVal = obj.Get("contentType", null);
                                if (ctVal != null && ctVal.Type == ValueType.String && !string.IsNullOrWhiteSpace(ctVal.AsString()))
                                {
                                    explicitContentType = ctVal.AsString();
                                }
                            }

                            // RedirectLocation can reset HttpListenerResponse to 302.
                            // Re-apply the explicit status so POST actions can return 303 See Other.
                            response.StatusCode = statusCode;

                            // For redirects (3xx), send minimal body
                            if (statusCode >= 300 && statusCode < 400)
                            {
                                var bodyValue = HasObjectProperty(obj, "body") ? obj.Get("body", null) : null;
                                if (bodyValue != null && bodyValue.Type == ValueType.String && !string.IsNullOrEmpty(bodyValue.AsString()))
                                {
                                    WriteHtmlResponse(response, bodyValue.AsString(), request);
                                }
                                else
                                {
                                    var location = response.RedirectLocation ?? string.Empty;
                                    WriteHtmlResponse(response, WebRuntimeHelpers.BuildRedirectHtml(location), request);
                                }
                                return;
                            }

                            // 204 No Content / 304 Not Modified without a body
                            if ((statusCode == 204 || statusCode == 304) && !HasObjectProperty(obj, "body"))
                            {
                                WebRuntimeHelpers.WriteHttpListenerBody(response, Array.Empty<byte>(), request);
                                return;
                            }

                            // Get body for non-redirect responses
                            if (HasObjectProperty(obj, "body"))
                            {
                                var body = obj.Get("body", null);
                                if (body != null && body.Type == ValueType.String)
                                {
                                    if (!string.IsNullOrWhiteSpace(explicitContentType))
                                    {
                                        var bytes = Encoding.UTF8.GetBytes(body.AsString());
                                        response.ContentType = explicitContentType;
                                        WebRuntimeHelpers.WriteHttpListenerBody(response, bytes, request);
                                    }
                                    else
                                    {
                                        WriteHtmlResponse(response, body.AsString(), request);
                                    }
                                    return;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Not a status/json envelope object, continue with normal serialization
                }
            }
        }
        
        // Simple return - treat as HTML string
        if (result.Type == ValueType.String)
        {
            response.StatusCode = 200;
            WriteHtmlResponse(response, result.AsString(), request);
        }
        else
        {
            // For non-string results, convert to JSON and wrap in HTML
            response.StatusCode = 200;
            var json = RuntimeValueToJson(result);
            var escapedJson = System.Net.WebUtility.HtmlEncode(json);
            var html = $"<html><head><title>Data</title></head><body><pre>{escapedJson}</pre></body></html>";
            WriteHtmlResponse(response, html, request);
        }
    }
    
    private void WriteHtmlResponse(HttpListenerResponse response, string html, HttpListenerRequest? request = null)
    {
        // Full documents get the form AJAX helper so @ACTION + componentFragment
        // can patch a target without a classic navigation to the action URL.
        // Fragment bodies (no doctype/html shell) are left untouched.
        if (LooksLikeFullHtmlDocument(html))
        {
            html = InjectAjaxHelper(html);
        }

        var bytes = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        WebRuntimeHelpers.WriteHttpListenerBody(response, bytes, request);
    }

    private static bool HasObjectProperty(ObjectInstance obj, string key)
    {
        foreach (var existing in obj.GetAllKeys())
        {
            if (string.Equals(existing, key, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private void ApplyEnvelopeHeaders(HttpListenerResponse response, ObjectInstance envelope, out string? explicitContentType)
    {
        explicitContentType = null;
        if (!HasObjectProperty(envelope, "headers"))
            return;

        var headersValue = envelope.Get("headers", null);
        if (headersValue == null || headersValue.Type != ValueType.Object)
            return;

        var headersObj = headersValue.AsObject();
        foreach (var key in headersObj.GetAllKeys())
        {
            var headerVal = headersObj.Get(key, null);
            if (headerVal.Type != ValueType.String)
                continue;

            if (key.Equals("Location", StringComparison.OrdinalIgnoreCase))
            {
                WebRuntimeHelpers.ApplyRedirectLocation(response, headerVal.AsString(), _pathBase);
            }
            else if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                explicitContentType = headerVal.AsString();
            }
            else if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            else
            {
                response.Headers[key] = headerVal.AsString();
            }
        }
    }

    private static bool LooksLikeFullHtmlDocument(string html)
    {
        if (string.IsNullOrEmpty(html))
            return false;

        // Fast path: fragment payloads from componentFragment() are inner HTML only.
        return html.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
               || html.Contains("<html", StringComparison.OrdinalIgnoreCase);
    }
    
    private string RuntimeValueToJson(RuntimeValue value)
    {
        return value.Type switch
        {
            ValueType.Object => RuntimeObjectToJson(value.AsObject()),
            ValueType.Array => RuntimeArrayToJson(value.AsArray()),
            ValueType.String => JsonSerializer.Serialize(value.AsString()),
            ValueType.Integer => value.AsInteger().ToString(CultureInfo.InvariantCulture),
            ValueType.Float => FormatJsonFloat(value.AsFloat()),
            ValueType.Boolean => value.AsBoolean() ? "true" : "false",
            ValueType.Null => "null",
            _ => "null"
        };
    }

    private static string FormatJsonFloat(double value) =>
        double.IsNaN(value) || double.IsInfinity(value)
            ? "null"
            : value.ToString("G17", CultureInfo.InvariantCulture);
    
    private string RuntimeObjectToJson(ObjectInstance obj)
    {
        if (obj is JsonObject jsonObj)
        {
            var props = jsonObj.GetProperties();
            var jsonProps = new List<string>();
            foreach (var kvp in props)
            {
                var key = JsonSerializer.Serialize(kvp.Key);
                var val = RuntimeValueToJson(kvp.Value);
                jsonProps.Add($"{key}:{val}");
            }
            return "{" + string.Join(",", jsonProps) + "}";
        }
        if (obj is DictionaryInstance dictObj)
        {
            var jsonProps = new List<string>();
            foreach (var kvp in dictObj.Entries)
            {
                var key = JsonSerializer.Serialize(kvp.Key);
                var val = RuntimeValueToJson(kvp.Value);
                jsonProps.Add($"{key}:{val}");
            }
            return "{" + string.Join(",", jsonProps) + "}";
        }
        var keys = obj.GetAllKeys();
        var fallbackProps = new List<string>();
        foreach (var keyName in keys)
        {
            var key = JsonSerializer.Serialize(keyName);
            var val = RuntimeValueToJson(obj.Get(keyName, null));
            fallbackProps.Add($"{key}:{val}");
        }
        if (fallbackProps.Count > 0)
        {
            return "{" + string.Join(",", fallbackProps) + "}";
        }
        return "{}";
    }
    
    private string RuntimeArrayToJson(List<RuntimeValue> array)
    {
        var items = array.Select(RuntimeValueToJson).ToList();
        return "[" + string.Join(",", items) + "]";
    }
    
    private void RegisterStaticMount(string urlPrefix, string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(urlPrefix))
            throw new Exception("serveStatic() urlPrefix must be a non-empty string");
        if (string.IsNullOrWhiteSpace(directoryPath))
            throw new Exception("serveStatic() directoryPath must be a non-empty string");

        var normPrefix = urlPrefix.Trim().Replace('\\', '/');
        if (!normPrefix.StartsWith("/", StringComparison.Ordinal))
            normPrefix = "/" + normPrefix;
        if (normPrefix.Length > 1 && normPrefix.EndsWith("/", StringComparison.Ordinal))
            normPrefix = normPrefix.TrimEnd('/');

        var fullRoot = Path.GetFullPath(directoryPath.Trim());
        lock (_staticMountsLock)
        {
            _staticMounts.RemoveAll(m => string.Equals(m.Prefix, normPrefix, StringComparison.OrdinalIgnoreCase));
            _staticMounts.Add(new StaticMount(normPrefix, fullRoot));
            _staticMounts.Sort((a, b) => b.Prefix.Length.CompareTo(a.Prefix.Length));
        }
    }

    internal bool TryResolveStaticMountFile(string requestPath, out string fullFilePath, out string contentType)
    {
        fullFilePath = string.Empty;
        contentType = string.Empty;

        StaticMount[] mounts;
        lock (_staticMountsLock)
        {
            if (_staticMounts.Count == 0)
                return false;
            mounts = _staticMounts.ToArray();
        }

        string decodedPath;
        try
        {
            decodedPath = Uri.UnescapeDataString(requestPath ?? "/");
        }
        catch
        {
            return false;
        }

        if (decodedPath.IndexOf('\0') >= 0 || decodedPath.Contains('\\'))
            return false;

        foreach (var mount in mounts)
        {
            string rel;
            if (mount.Prefix == "/")
            {
                rel = decodedPath.TrimStart('/');
            }
            else if (decodedPath.StartsWith(mount.Prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                rel = decodedPath[(mount.Prefix.Length + 1)..];
            }
            else if (string.Equals(decodedPath, mount.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                rel = "index.html";
            }
            else
            {
                continue;
            }

            if (string.IsNullOrEmpty(rel) || rel.EndsWith("/", StringComparison.Ordinal))
            {
                rel += "index.html";
            }

            var segments = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(seg => seg == ".." || seg == "." || seg.Contains(':')))
            {
                return false;
            }

            if (!Directory.Exists(mount.RootDirectory))
                continue;

            var candidate = Path.GetFullPath(Path.Combine(mount.RootDirectory, Path.Combine(segments)));
            var rootWithSep = mount.RootDirectory.EndsWith(Path.DirectorySeparatorChar)
                ? mount.RootDirectory
                : mount.RootDirectory + Path.DirectorySeparatorChar;
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!candidate.StartsWith(rootWithSep, pathComparison))
            {
                return false;
            }

            if (File.Exists(candidate))
            {
                fullFilePath = candidate;
                contentType = GetContentType(candidate);
                return true;
            }
        }

        return false;
    }

    private bool TryServeStaticFile(string path, HttpListenerResponse response, HttpListenerRequest? request = null, bool isHead = false)
    {
        if (TryResolveStaticMountFile(path, out var mountedFile, out var mountedContentType))
        {
            var info = new FileInfo(mountedFile);
            var etag = $"\"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}\"";
            response.Headers["Cache-Control"] = "no-cache";
            response.Headers["ETag"] = etag;

            var ifNoneMatch = request?.Headers["If-None-Match"];
            if (!string.IsNullOrWhiteSpace(ifNoneMatch) &&
                string.Equals(ifNoneMatch.Trim(), etag, StringComparison.Ordinal))
            {
                response.StatusCode = 304;
                response.ContentLength64 = 0;
                return true;
            }

            response.ContentType = mountedContentType;
            response.StatusCode = 200;
            if (isHead)
            {
                response.ContentLength64 = info.Length;
                return true;
            }

            var bytes = File.ReadAllBytes(mountedFile);
            WebRuntimeHelpers.WriteHttpListenerBody(response, bytes, request);
            return true;
        }

        // Normalize path
        if (path == "/")
        {
            path = "/index.html";
        }
        
        lock (_cacheLock)
        {
            if (_staticFileCache.TryGetValue(path, out var cachedFile))
            {
                response.ContentType = cachedFile.ContentType;
                response.StatusCode = 200;
                if (isHead)
                {
                    response.ContentLength64 = cachedFile.Content.Length;
                    return true;
                }
                WebRuntimeHelpers.WriteHttpListenerBody(response, cachedFile.Content, request);
                return true;
            }
        }
        
        return false;
    }
    
    private void WriteErrorResponse(HttpListenerResponse response, int statusCode, string message, HttpListenerRequest? request = null)
    {
        var escapedMessage = System.Net.WebUtility.HtmlEncode(message);
        var html = $"<html><head><title>{statusCode}</title></head><body><h1>{statusCode}</h1><p>{escapedMessage}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        response.StatusCode = statusCode;
        response.ContentType = "text/html; charset=utf-8";
        WebRuntimeHelpers.WriteHttpListenerBody(response, bytes, request);
    }

    private void WriteErrorResult(
        HttpListenerResponse response,
        RuntimeValue payload,
        int statusCode,
        HttpListenerRequest request,
        string path)
    {
        if (ShouldWriteJsonError(request, path, statusCode))
        {
            response.StatusCode = statusCode;
            WriteJsonRuntimeValue(response, payload, request);
            return;
        }

        response.StatusCode = statusCode;
        var message = statusCode >= 500
            ? "Internal server error"
            : WebRuntimeHelpers.TryGetErrorMessage(payload, out var extractedMessage)
                ? extractedMessage
                : "Request failed.";
        WriteErrorResponse(response, statusCode, message, request);
    }

    private void HandleError(HttpListenerResponse response, Exception ex, string correlationId, HttpListenerRequest request)
    {
        var normalized = RuntimeDiagnostics.PreserveContext(ex, _interpreter);
        if (normalized is WebRuntimeException webRuntimeException && webRuntimeException.StatusCode < 500)
        {
            // Expected client/auth failures — keep console readable.
            Console.Error.WriteLine(
                $"HttpServer [{correlationId}] {webRuntimeException.StatusCode} {webRuntimeException.ErrorCode}: {webRuntimeException.Message}");
        }
        else
        {
            Console.Error.WriteLine($"HttpServer Error [{correlationId}]");
            Console.Error.WriteLine(RuntimeDiagnostics.FormatExceptionForConsole(ex, _interpreter));
        }

        var path = request.Url?.AbsolutePath ?? "/";
        var payload = WebRuntimeHelpers.CreateErrorFromException(
            normalized,
            correlationId,
            out var statusCode,
            WebRuntimeHelpers.ShouldIncludeDebugDiagnostics());
        WriteErrorResult(response, payload, statusCode, request, path);
    }

    private static bool ShouldWriteJsonError(HttpListenerRequest request, string path, int statusCode)
    {
        return WantsJsonResponse(request, path) || statusCode == 401 || statusCode == 403 || statusCode == 429;
    }

    private static bool WantsJsonResponse(HttpListenerRequest request, string path)
    {
        var accept = request.Headers["Accept"] ?? string.Empty;
        return path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) ||
               accept.Contains("application/json", StringComparison.OrdinalIgnoreCase);
    }
    
    private void SetHTML(string html)
    {
        _setHtmlContent = html;
    }
}
