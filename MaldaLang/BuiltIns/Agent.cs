// Copyright (c) 2026 Andrea Maldini
// SPDX-License-Identifier: MIT OR Apache-2.0

namespace MaldaLang.BuiltIns;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MaldaLang.BuiltIns.MCP;
using MaldaLang.Interpreter;
using MaldaLang.Runtime;
using MaldaLang.Runtime.Tracing;
using ValueType = MaldaLang.Interpreter.ValueType;

public class AgentInstance : ObjectInstance
{
    private static readonly Dictionary<string, GraphMemoryInstance> SharedMemoriesByPath = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object SharedMemoryLock = new();
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Instructions { get; set; } = "";
    public virtual string Kind => "Agent";
    
    /// <summary>
    /// Optional trace session identifier associated with this agent instance.
    /// When set and tracing is enabled, all conversation activity will be
    /// recorded under this session.
    /// </summary>
    public string? SessionId { get; private set; }
    
    /// <summary>
    /// Indicates whether tracing has been enabled for this agent.
    /// </summary>
    public bool TraceEnabled => SessionId != null;

    /// <summary>
    /// Path of the <c>.malda-trace.jsonl</c> file when <see cref="EnableTracing"/> opened one.
    /// </summary>
    public string? TraceFilePath { get; private set; }
    
    private ConversationInstance? _conversation;
    private ObjectInstance? _completeClient;
    private List<ToolInstance> _tools = new();
    protected GraphMemoryInstance? _memory;
    protected Interpreter? _interpreter;
    private bool _autoRememberOnThink = true;
    private bool _injectMemoryOnThink = true;
    private bool _memoryProgressToolsAdded;
    private bool _memoryToolsAdded;
    private bool _skillToolsAdded;
    private bool _mcpDiscoveryToolsAdded;
    private readonly HashSet<string> _activatedSkills = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _sessionLines = new();
    private string? _memoryScope;
    private string? _memoryScopeParent;
    private List<string>? _memoryScopeHierarchy;
    private bool _memoryQueryRerankEnabled;
    private string? _memoryQueryRerankMode;
    private string? _memoryQueryRerankModelPath;
    private int? _memoryQueryRerankTopK;
    private string? _memoryPath;
    private List<string> _lastInjectedNodeIds = new();
    
    public AgentInstance() : base(null)
    {
    }
    
    public override RuntimeValue Get(string name, ClassDefinition? accessingClass = null)
    {
        // Handle property access
        if (name == "name")
            return RuntimeValue.String(Name);
        if (name == "role")
            return RuntimeValue.String(Role);
        if (name == "instructions")
            return RuntimeValue.String(Instructions);
        if (name == "kind")
            return RuntimeValue.String(Kind);
        
        // Handle method access - create a FunctionValue wrapper
        if (name == "think" || name == "addTool" || name == "getConversation" || name == "reset" ||
            name == "addToolByName" || name == "addAllTools" || name == "getAvailableTools" || name == "addSubAgent" ||
            name == "enableMemory" || name == "useMemory" || name == "getMemory" || name == "saveMemory" || name == "remember" ||
            name == "setAutoRememberOnThink" || name == "setInjectMemoryOnThink" || name == "setMemoryScope" || name == "setMemoryScopeParent" || name == "setMemoryScopeHierarchy" || name == "setMemoryRerank" || name == "addMemoryProgressTools" || name == "addMemoryTools" || name == "addSkillTools" || name == "addMcpDiscoveryTools" || name == "saveSessionFacts" ||
            name == "setContextTrimHandoff" || name == "getEstimatedContextTokens" || name == "enableTracing")
        {
            var wrapper = new FunctionValue(null, null, false, null);
            wrapper.BuiltInInstance = this;
            wrapper.BuiltInMethod = name;
            return RuntimeValue.Function(wrapper);
        }
        
        // Handle memory property access
        if (name == "memory")
        {
            return _memory != null ? RuntimeValue.Object(_memory) : RuntimeValue.Null();
        }
        
        throw new Exception($"Undefined property '{name}' on Agent.");
    }
    
    public void Initialize(string name, string role, string instructions, LLMClientInstance? client, LlamaCppClientInstance? llamaClient, LLMClientBridge.LLMClientBridgeInstance? bridgeClient, IInputProvider? inputProvider = null)
    {
        Name = name;
        Role = role;
        Instructions = instructions;
        
        var systemPrompt = $"You are {name}, a {role}.\n\n{instructions}";
        if (client != null)
            _completeClient = client;
        else if (llamaClient != null)
            _completeClient = llamaClient;
        else
            _completeClient = bridgeClient;
        _conversation = new ConversationInstance();
        _conversation.Initialize(client, llamaClient, bridgeClient, systemPrompt, inputProvider);
        
        // Set agent name on conversation for dashboard reporting & tracing
        _conversation.AgentName = name;
        if (SessionId != null)
        {
            _conversation.SessionId = SessionId;
        }
        
        // Report agent creation to dashboard (non-blocking)
        try
        {
            AgentDashboardService.Instance.ReportAgentCreated(name, role);
        }
        catch
        {
            // Silently ignore - dashboard reporting should not affect agent initialization
        }
    }
    
    /// <summary>
    /// Enables tracing for this agent and its underlying conversation.
    /// This can be called by host code or custom MALDA tooling to record
    /// LLM calls, tool calls, and other activity for later replay/analysis.
    /// </summary>
    /// <param name="traceName">Optional human-friendly name for the session (defaults to agent name).</param>
    /// <param name="baseDirectory">
    /// Optional base directory for trace files. If null or empty, a default
    /// <c>traces</c> directory under the current working directory is used.
    /// </param>
    public void EnableTracing(string? traceName = null, string? baseDirectory = null)
    {
        if (TraceEnabled)
        {
            if (TraceFilePath == null && TraceManager.Current is FileTraceWriter existing)
                TraceFilePath = existing.FilePath;
            return;
        }
        
        // Start or reuse the current agent session.
        var name = traceName ?? Name;
        var ctx = AgentSession.Current ?? AgentSession.Start(name, null);
        SessionId = ctx.SessionId;
        
        // Propagate session id to the conversation if it already exists.
        if (_conversation != null)
        {
            _conversation.SessionId = SessionId;
        }
        
        // Configure a file-based trace writer if tracing is not already enabled.
        if (!TraceManager.Current.IsEnabled)
        {
            var dir = string.IsNullOrWhiteSpace(baseDirectory)
                ? TracingConfig.BaseDirectory
                : baseDirectory!;
            
            try
            {
                var writer = new FileTraceWriter(dir, SessionId);
                TraceFilePath = writer.FilePath;
                TraceManager.EnableTracing(writer);
            }
            catch
            {
                // If tracing cannot be initialized, fail silently so agent
                // behavior is not affected.
            }
        }
    }
    
    // Overload for backward compatibility
    public void Initialize(string name, string role, string instructions, LLMClientInstance? client, IInputProvider? inputProvider = null)
    {
        Initialize(name, role, instructions, client, null, null, inputProvider);
    }
    
    public RuntimeValue AddTool(ToolInstance tool)
    {
        _tools.Add(tool);
        if (_conversation != null)
        {
            _conversation.AddTool(tool);
        }
        return RuntimeValue.Null();
    }

    protected void AppendToSystemPrompt(string text)
    {
        _conversation?.AppendToSystemPrompt(text);
    }
    
    public RuntimeValue Think(RuntimeValue promptOrInstance)
    {
        if (_conversation == null)
            return RuntimeValue.Null();
        
        string prompt;
        string? systemPrompt = null;
        IReadOnlyList<PromptAttachment>? attachments = null;
        
        // Check if it's a PromptInstance
        RuntimeValue? responseFormat = null;
        LlmRequestOverrides? requestOverrides = null;
        if (promptOrInstance.Type == ValueType.Object && promptOrInstance.AsObject() is PromptInstance promptInst)
        {
            prompt = promptInst.User;
            systemPrompt = promptInst.System;
            responseFormat = promptInst.ResponseFormatSchema;
            requestOverrides = BuildLlmRequestOverrides(promptInst);
            attachments = promptInst.Attachments;

            // Set system prompt if provided
            if (systemPrompt != null)
            {
                _conversation.SetSystemPrompt(systemPrompt);
            }

            if (promptInst.Examples != null && promptInst.Examples.Count > 0)
            {
                foreach (var example in promptInst.Examples)
                {
                    _conversation.AddUserMessage(example.Input);
                    _conversation.AddAssistantMessage(example.Output);
                }
            }
        }
        else if (promptOrInstance.Type == ValueType.String)
        {
            prompt = promptOrInstance.AsString();
        }
        else
        {
            throw new Exception("think() expects a string or PromptInstance argument.");
        }

        // Remember the raw user text. Memory injection appends prior facts, and those
        // facts must not be stored again or each turn nests the previous prompt.
        var userText = prompt;
        try
        {
            CaptureStatedName(userText);
            if (_memoryToolsAdded && !_autoRememberOnThink)
                NoteSessionLine(userText);
        }
        catch
        {
            // A failed save must not block the turn.
        }
        
        // Report think() call to dashboard (non-blocking)
        try
        {
            AgentDashboardService.Instance.ReportAgentThink(Name, prompt);
        }
        catch
        {
            // Silently ignore - dashboard reporting should not affect agent execution
        }
        
        // If memory is enabled, query for relevant context and inject into prompt.
        // malda agent turns this off and exposes recall_memory instead.
        if (_memory != null && _injectMemoryOnThink)
        {
            try
            {
                var queryOptions = new JsonObject();
                queryOptions.Set("recentCount", RuntimeValue.Integer(0));
                queryOptions.Set("hybrid", RuntimeValue.Boolean(false));
                queryOptions.Set("minScore", RuntimeValue.Float(0.5));
                queryOptions.Set("excludeType", RuntimeValue.String("episodic"));
                queryOptions.Set("synapse", RuntimeValue.Boolean(true));
                queryOptions.Set("activation", RuntimeValue.Boolean(true));
                queryOptions.Set("diversity", RuntimeValue.Float(0.3));
                queryOptions.Set("hybridLexical", RuntimeValue.Boolean(true));
                queryOptions.Set("lexicalWeight", RuntimeValue.Float(0.25));
                if (_lastInjectedNodeIds.Count > 0)
                {
                    var excluded = new List<RuntimeValue>();
                    foreach (var id in _lastInjectedNodeIds)
                        excluded.Add(RuntimeValue.String(id));
                    queryOptions.Set("excludeNodeIds", RuntimeValue.Array(excluded));
                }
                var memoryScope = ResolveMemoryScope();
                if (!string.IsNullOrWhiteSpace(memoryScope))
                {
                    queryOptions.Set("scope", RuntimeValue.String(memoryScope));
                    var hierarchy = BuildMemoryScopeHierarchy(memoryScope);
                    if (hierarchy.Count > 0)
                    {
                        var hierarchyValues = hierarchy.Select(RuntimeValue.String).ToList();
                        queryOptions.Set("scopeHierarchy", RuntimeValue.Array(hierarchyValues));
                    }
                }
                ApplyMemoryQueryRerank(queryOptions);
                var semanticContext = _memory.CallMethod("query", new List<RuntimeValue>
                {
                    RuntimeValue.String(prompt),
                    RuntimeValue.Integer(5),
                    RuntimeValue.Object(queryOptions)
                }, _interpreter!);
                var recentArgs = new List<RuntimeValue>
                {
                    RuntimeValue.Integer(3)
                };
                if (!string.IsNullOrWhiteSpace(memoryScope))
                    recentArgs.AddRange(new[]
                    {
                        RuntimeValue.String(""),
                        RuntimeValue.String(""),
                        RuntimeValue.String(memoryScope!)
                    });
                var recentContext = _memory.CallMethod("getRecent", recentArgs, _interpreter!);
                
                var mergedMemories = MergeWorkingMemory(semanticContext, recentContext);
                if (GraphMemoryInstance.IsUserIdentityQuestion(userText))
                {
                    var identityHits = RecallNodes(userText, 5);
                    if (identityHits.Count > 0)
                        mergedMemories = PrependUniqueMemories(identityHits, mergedMemories);
                }
                var injectedNodeIds = new List<string>();
                var memorySuffix = BuildWorkingMemorySuffix(mergedMemories, injectedNodeIds);
                if (memorySuffix != null)
                {
                    prompt += memorySuffix;
                    _lastInjectedNodeIds = injectedNodeIds;
                }
                else
                {
                    _lastInjectedNodeIds.Clear();
                }
            }
            catch
            {
                // Silently ignore memory query errors - don't break agent execution
            }
        }
        else if (_memory != null && LooksLikeMemoryQuestion(userText))
        {
            try
            {
                var recalled = RecallPromptSuffix(userText);
                if (!string.IsNullOrEmpty(recalled))
                    prompt += recalled;
            }
            catch
            {
                // A missed lookup must not block the turn.
            }
        }

        var clock = DateTimeOffset.Now;
        if (LooksLikeClockQuestion(userText))
            prompt += FormatClockSuffix(clock);
        RefreshClock(clock);

        _conversation.AddUserMessage(prompt, attachments);
        var timeoutMs = promptOrInstance.Type == ValueType.Object &&
                        promptOrInstance.AsObject() is PromptInstance boundedPrompt &&
                        boundedPrompt.WithinTimeoutMs is > 0
            ? boundedPrompt.WithinTimeoutMs.Value
            : ConversationInstance.ResolveThinkTimeoutMs();
        ConversationInstance.ThinkDeadlineUtc = timeoutMs > 0
            ? DateTime.UtcNow.AddMilliseconds(timeoutMs)
            : null;
        var thinkBudget = promptOrInstance.Type == ValueType.Object &&
                          promptOrInstance.AsObject() is PromptInstance budgetPrompt
            ? budgetPrompt.Budget
            : null;
        var pushedThinkBudget = thinkBudget != null && thinkBudget.HasAnyBound;
        if (pushedThinkBudget)
            ResourceBoundsContext.Push(thinkBudget!, Name);
        RuntimeValue response;
        try
        {
            response = _conversation.Send(responseFormat, requestOverrides);
        }
        finally
        {
            ConversationInstance.ThinkDeadlineUtc = null;
            if (pushedThinkBudget)
                ResourceBoundsContext.Pop();
        }
        
        // After getting response, optionally remember the interaction
        if (_autoRememberOnThink && _memory != null && response.Type == ValueType.Object)
        {
            try
            {
                var responseObj = response.AsObject();
                if (responseObj is JsonObject jsonObj)
                {
                    var content = jsonObj.Get("content");
                    if (content.Type == ValueType.String && !IsLlmTransportError(content.AsString()))
                    {
                        var metadata = new JsonObject();
                        metadata.Set("type", RuntimeValue.String("episodic"));
                        metadata.Set("source", RuntimeValue.String("agent"));
                        var memoryScope = ResolveMemoryScope();
                        if (!string.IsNullOrWhiteSpace(memoryScope))
                            metadata.Set("scope", RuntimeValue.String(memoryScope));
                        _memory.CallMethod("remember", new List<RuntimeValue> 
                        { 
                            RuntimeValue.String(TruncateMemoryText(userText, MaxInjectedMemoryLineChars)),
                            RuntimeValue.String(TruncateMemoryText(content.AsString(), MaxInjectedMemoryLineChars)),
                            RuntimeValue.Object(metadata)
                        }, _interpreter!);
                    }
                }
            }
            catch
            {
                // Silently ignore memory storage errors
            }
        }
        
        return response;
    }
    
    internal const int MaxInjectedMemoryLineChars = 1500;
    internal const int MaxInjectedMemoryChars = 6000;

    /// <summary>
    /// Appends a bounded memory block. Each line and the whole block are capped so a
    /// single oversized fact (or a fact that already contains older prompts) cannot
    /// blow the provider context window.
    /// </summary>
    internal static string? BuildWorkingMemorySuffix(IReadOnlyList<RuntimeValue> memories, List<string> injectedNodeIds)
    {
        injectedNodeIds.Clear();
        if (memories == null || memories.Count == 0)
            return null;

        var body = new System.Text.StringBuilder();
        var used = 0;
        foreach (var mem in memories)
        {
            var line = GraphMemoryInstance.FormatMemoryLine(mem);
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var room = MaxInjectedMemoryChars - used;
            if (room <= 0)
                break;
            if (line.Length > MaxInjectedMemoryLineChars)
                line = line.Substring(0, MaxInjectedMemoryLineChars) + "...";
            if (line.Length > room)
            {
                var take = Math.Max(0, room - 3);
                line = (take > 0 ? line.Substring(0, take) : "") + "...";
            }

            body.Append("- ").AppendLine(line);
            used += line.Length;

            if (mem.Type == ValueType.Object && mem.AsObject() is JsonObject memObj)
            {
                var nodeId = memObj.Get("nodeId", null);
                if (nodeId != null && nodeId.Type == ValueType.String && !string.IsNullOrWhiteSpace(nodeId.AsString()))
                    injectedNodeIds.Add(nodeId.AsString());
            }
        }

        if (body.Length == 0)
            return null;

        var suffix = new System.Text.StringBuilder();
        suffix.AppendLine();
        suffix.AppendLine("[Relevant memories from past interactions:]");
        suffix.Append(body);
        return suffix.ToString();
    }

    internal static bool LooksLikeMemoryQuestion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return MemoryQuestionPattern.IsMatch(text);
    }

    /// <summary>One line, so a later edit after it survives the next refresh.</summary>
    internal const string ClockPrefix = "[Current local date and time:] ";

    internal static string FormatClockFact(DateTimeOffset now)
    {
        var en = now.ToString("dddd, d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        var it = now.ToString("dddd d MMMM yyyy", CultureInfo.GetCultureInfo("it-IT"));
        var iso = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var offset = now.ToString("zzz", CultureInfo.InvariantCulture);
        return en + " (" + it + ", " + iso + ", UTC" + offset + "). Use this clock for today's date and the current time. Do not invent a date.";
    }

    internal static string FormatClockSuffix(DateTimeOffset now)
    {
        return "\n" + ClockPrefix + FormatClockFact(now) + "\n";
    }

    internal static string WithClock(string? systemPrompt, DateTimeOffset now)
    {
        var text = systemPrompt ?? "";
        var line = ClockPrefix + FormatClockFact(now);
        var start = text.IndexOf(ClockPrefix, StringComparison.Ordinal);
        if (start < 0)
            return text.Length == 0 ? line : text.TrimEnd() + "\n\n" + line;
        var end = text.IndexOf('\n', start);
        if (end < 0)
            end = text.Length;
        return text.Substring(0, start) + line + text.Substring(end);
    }

    private static readonly System.Text.RegularExpressions.Regex ClockQuestionPattern = new(
        @"\b(?:" +
        @"che\s+giorno\s+e'?(?:\s+oggi)?" +
        @"|che\s+giorno\s+oggi" +
        @"|che\s+giorno\s+siamo" +
        @"|oggi\s+che\s+giorno" +
        @"|che\s+data(?:\s+e'?)?(?:\s+oggi)?" +
        @"|data\s+di\s+oggi" +
        @"|che\s+ore\s+sono" +
        @"|che\s+ora\s+e" +
        @"|qual\s*'?\s*e\s+(?:la\s+)?data" +
        @"|what\s+day\s+is\s+(?:it|today)" +
        @"|what(?:'s|\s+is)\s+(?:the\s+)?(?:date|time|day)" +
        @"|what\s+time\s+is\s+it" +
        @"|today'?s\s+date" +
        @"|current\s+(?:date|time|day)" +
        @")\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase
        | System.Text.RegularExpressions.RegexOptions.CultureInvariant
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static bool LooksLikeClockQuestion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return ClockQuestionPattern.IsMatch(FoldClockText(text));
    }

    private static string FoldClockText(string text)
    {
        var folded = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            folded.Append(ch switch
            {
                'à' or 'á' or 'â' or 'ä' => 'a',
                'À' or 'Á' or 'Â' or 'Ä' => 'A',
                'è' or 'é' or 'ê' or 'ë' => 'e',
                'È' or 'É' or 'Ê' or 'Ë' => 'E',
                'ì' or 'í' or 'î' or 'ï' => 'i',
                'Ì' or 'Í' or 'Î' or 'Ï' => 'I',
                'ò' or 'ó' or 'ô' or 'ö' => 'o',
                'Ò' or 'Ó' or 'Ô' or 'Ö' => 'O',
                'ù' or 'ú' or 'û' or 'ü' => 'u',
                'Ù' or 'Ú' or 'Û' or 'Ü' => 'U',
                '\u2019' or '`' => '\'',
                _ => ch
            });
        }
        return folded.ToString();
    }

    private void RefreshClock(DateTimeOffset now)
    {
        if (_conversation == null)
            return;
        _conversation.SetSystemPrompt(WithClock(_conversation.SystemPromptText, now));
    }

    internal const string UserNameCategory = GraphMemoryInstance.UserNameCategory;

    private static readonly System.Text.RegularExpressions.Regex StatedNamePattern = new(
        @"(?:\b(?:mi\s+chiamo|il\s+mio\s+nome\s+(?:è|e)(?![\p{L}])|chiamami|my\s+name\s+is|i\s+am\s+called|call\s+me|l['’]?utente\s+si\s+chiama|the\s+user(?:['’]s)?\s+name\s+is)\b|(?:^|\n)\s*(?:si\s+chiama|nome\s*[:=]))\s*[:\-–]?\s*(?<name>[^\r\n]+)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase
        | System.Text.RegularExpressions.RegexOptions.CultureInvariant
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex NameWordPattern = new(
        @"^[\p{L}][\p{L}'’\-]{1,40}$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly HashSet<string> NameStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "e", "ed", "ma", "però", "pero", "per", "perché", "perche", "and", "but",
        "please", "grazie", "thanks", "ok", "okay", "che", "the", "a", "an"
    };

    private static readonly System.Text.RegularExpressions.Regex AsksForUserNamePattern = new(
        @"\b(come mi chiamo|il mio nome|what(?:'s| is) my name)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase
        | System.Text.RegularExpressions.RegexOptions.CultureInvariant
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static string? TryExtractStatedName(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var match = StatedNamePattern.Match(text);
        if (!match.Success)
            return null;
        var words = new List<string>();
        foreach (var piece in match.Groups["name"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var word = piece.Trim('"', '\'', '`', '.', ',', ';', ':', '!', '?', '“', '”');
            if (word.Length == 0)
                continue;
            if (NameStopWords.Contains(word))
                break;
            if (!NameWordPattern.IsMatch(word))
                break;
            words.Add(word);
            if (words.Count == 4)
                break;
        }
        return words.Count == 0 ? null : string.Join(" ", words);
    }

    internal static bool AsksForUserName(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return AsksForUserNamePattern.IsMatch(text);
    }

    internal static string FormatUserNameFact(string name) => "The user's name is " + name + ".";

    internal void CaptureStatedName(string? userText)
    {
        if (_memory == null)
            return;
        var name = TryExtractStatedName(userText);
        if (name == null)
            return;
        var fact = FormatUserNameFact(name);
        var scope = ResolveMemoryScope();
        if (string.Equals(_memory.FindCategoryFact(UserNameCategory, scope), fact, StringComparison.Ordinal))
            return;
        _memory.ReplaceCategoryFact(UserNameCategory, fact, scope);
    }

    internal string? LookupUserNameFact(string? userText)
    {
        if (_memory == null || !AsksForUserName(userText))
            return null;
        return _memory.FindCategoryFact(UserNameCategory, ResolveMemoryScope());
    }

    private string? RecallPromptSuffix(string userText)
    {
        var recalled = QueryMemoryForQuestion(userText);
        var nameFact = LookupUserNameFact(userText);
        if (string.IsNullOrWhiteSpace(nameFact))
            return recalled;
        if (recalled != null && recalled.Contains(nameFact, StringComparison.Ordinal))
            return recalled;
        if (string.IsNullOrEmpty(recalled))
        {
            return "\n[Looked up because this message refers to something earlier:]\n- " + nameFact + "\n";
        }
        return recalled.TrimEnd() + "\n- " + nameFact + "\n";
    }

    internal const string SessionPendingCategory = "session-pending";
    internal const int MaxSessionLines = 40;
    internal const int MaxSessionLineChars = 500;

    private static readonly HashSet<string> SessionSmallTalk = new(StringComparer.OrdinalIgnoreCase)
    {
        "ciao", "ciao come stai", "hello", "hi", "hey", "grazie", "thanks", "thank you",
        "ok", "okay", "buongiorno", "buonasera", "salve", "exit", "quit"
    };

    internal static bool IsSessionSmallTalk(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;
        var trimmed = text.Trim().TrimEnd('.', '!', '?').Trim();
        return SessionSmallTalk.Contains(trimmed);
    }

    internal static bool SessionLineStatesFact(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var trimmed = text.Trim();
        if (trimmed.Length < 8 || trimmed.EndsWith('?'))
            return false;
        if (IsSessionSmallTalk(trimmed) || AsksForUserName(trimmed))
            return false;
        return true;
    }

    internal void NoteSessionLine(string? userText)
    {
        if (_memory == null || IsSessionSmallTalk(userText))
            return;
        var line = TruncateMemoryText(userText!.Trim(), MaxSessionLineChars);
        if (_sessionLines.Count > 0 && string.Equals(_sessionLines[^1], line, StringComparison.Ordinal))
            return;
        _sessionLines.Add(line);
        if (_sessionLines.Count > MaxSessionLines)
            _sessionLines.RemoveAt(0);
        _memory.ReplaceCategoryFact(SessionPendingCategory, string.Join("\n", _sessionLines), ResolveMemoryScope(), "pending");
    }

    /// <summary>
    /// Writes a short summary of facts the user stated. Returns the number stored,
    /// 0 when the session had nothing new, and -1 when there was nothing to review.
    /// </summary>
    public int SaveSessionFacts() => SaveSessionFacts(null);

    internal int SaveSessionFacts(IReadOnlyList<string>? injectedFacts)
    {
        if (_memory == null)
            return -1;
        var lines = CollectSessionLines();
        if (lines.Count == 0)
            return -1;
        var statements = lines.Where(SessionLineStatesFact).ToList();
        if (statements.Count == 0)
        {
            ClearSessionPending();
            return 0;
        }

        List<string> facts;
        if (injectedFacts != null)
        {
            facts = injectedFacts.Where(fact => !string.IsNullOrWhiteSpace(fact)).Select(fact => fact.Trim()).Take(8).ToList();
        }
        else
        {
            var summarized = TrySummarizeSession(lines);
            facts = summarized ?? statements.Take(6).Select(line => "The user said: " + line).ToList();
        }

        var scope = ResolveMemoryScope();
        var stored = 0;
        foreach (var fact in facts)
        {
            var kept = TruncateMemoryText(fact, MaxSessionLineChars);
            if (kept.Length < 8 || _memory.HasSimilarSemanticFact(kept, scope))
                continue;
            var metadata = new JsonObject();
            metadata.Set("type", RuntimeValue.String("semantic"));
            metadata.Set("source", RuntimeValue.String("session"));
            metadata.Set("category", RuntimeValue.String("told-by-user"));
            if (!string.IsNullOrWhiteSpace(scope))
                metadata.Set("scope", RuntimeValue.String(scope));
            _memory.CallMethod("remember", new List<RuntimeValue>
            {
                RuntimeValue.String(kept),
                RuntimeValue.Object(metadata)
            }, _interpreter!);
            stored++;
        }
        ClearSessionPending();
        return stored;
    }

    private List<string> CollectSessionLines()
    {
        if (_sessionLines.Count > 0)
            return _sessionLines.ToList();
        var pending = _memory?.FindCategoryFact(SessionPendingCategory, ResolveMemoryScope());
        if (string.IsNullOrWhiteSpace(pending))
            return new List<string>();
        return pending.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private void ClearSessionPending()
    {
        _sessionLines.Clear();
        _memory?.ForgetCategory(SessionPendingCategory, ResolveMemoryScope());
    }

    private List<string>? TrySummarizeSession(List<string> lines)
    {
        if (_completeClient == null || _interpreter == null)
            return null;
        try
        {
            var known = _memory!.ListSemanticFacts(ResolveMemoryScope(), 12)
                .Select(fact => TruncateMemoryText(fact, 180))
                .ToList();
            var prompt = BuildSessionFactPrompt(lines, known);
            var response = MemoryReflectService.CallClientComplete(_completeClient, prompt, _interpreter);
            var text = response.Type == ValueType.String
                ? response.AsString()
                : response.Type == ValueType.Object && response.AsObject() is JsonObject obj
                    && obj.Get("content", null) is { Type: ValueType.String } content
                    ? content.AsString()
                    : "";
            if (string.IsNullOrWhiteSpace(text) || IsLlmTransportError(text))
                return null;
            return ParseSessionFacts(text);
        }
        catch
        {
            return null;
        }
    }

    internal static string BuildSessionFactPrompt(IReadOnlyList<string> said, IReadOnlyList<string> known)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Extract durable facts the user stated. Reply with JSON only.");
        sb.AppendLine("Format: {\"facts\":[{\"fact\":\"...\",\"confidence\":0.8}]}");
        sb.AppendLine("Keep facts the user told you that are worth remembering later: identity, preferences, plans, decisions, constraints.");
        sb.AppendLine("Skip greetings, small talk, questions that state nothing, and anything already known.");
        sb.AppendLine("One short sentence per fact, in the user's language. At most 8. If nothing new, return {\"facts\":[]}.");
        sb.AppendLine();
        sb.AppendLine("Known:");
        if (known == null || known.Count == 0)
            sb.AppendLine("- (none)");
        else
        {
            foreach (var fact in known)
                sb.Append("- ").AppendLine(fact);
        }
        sb.AppendLine();
        sb.AppendLine("User said:");
        foreach (var line in said)
            sb.Append("- ").AppendLine(line);
        return sb.ToString();
    }

    internal static List<string> ParseSessionFacts(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new List<string>();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
            return new List<string>();
        try
        {
            var parsed = MemoryReflectService.ParseFactsJson(text.Substring(start, end - start + 1));
            return parsed.Select(fact => fact.Fact).Where(fact => !string.IsNullOrWhiteSpace(fact)).Take(8).ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static readonly System.Text.RegularExpressions.Regex MemoryQuestionPattern = new(
        @"\b(ricordi|ti ricordi|come mi chiamo|il mio nome|chi sono|cosa sai di me|cosa sai su di me|who am i|what do you know about me|la volta scorsa|la scorsa volta|cosa ti ho detto|che ti ho detto|ti ho detto|do you remember|what did i (?:tell|say)|what(?:'s| is) my name|last time)\b|l'altra volta",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase
        | System.Text.RegularExpressions.RegexOptions.CultureInvariant
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    private List<RuntimeValue> RecallNodes(string question, int maxResults)
    {
        if (_memory == null || _interpreter == null || string.IsNullOrWhiteSpace(question))
            return new List<RuntimeValue>();
        var results = _memory.CallMethod("recall", new List<RuntimeValue>
        {
            RuntimeValue.String(question),
            RuntimeValue.Integer(maxResults),
            RuntimeValue.Object(BuildRecallOptions())
        }, _interpreter);
        return results.Type == ValueType.Array ? results.AsArray() : new List<RuntimeValue>();
    }

    private JsonObject BuildRecallOptions()
    {
        var options = new JsonObject();
        var memoryScope = ResolveMemoryScope();
        if (!string.IsNullOrWhiteSpace(memoryScope))
            options.Set("scope", RuntimeValue.String(memoryScope));
        var hierarchy = BuildMemoryScopeHierarchy(memoryScope);
        if (hierarchy.Count > 0)
            options.Set("scopeHierarchy", RuntimeValue.Array(hierarchy.Select(RuntimeValue.String).ToList()));
        return options;
    }

    private static List<RuntimeValue> PrependUniqueMemories(List<RuntimeValue> first, List<RuntimeValue> rest)
    {
        var merged = new List<RuntimeValue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(RuntimeValue value)
        {
            var key = GraphMemoryInstance.FormatMemoryLine(value);
            if (string.IsNullOrWhiteSpace(key))
                key = value.ToString() ?? "";
            if (seen.Add(key))
                merged.Add(value);
        }
        foreach (var value in first)
            Add(value);
        foreach (var value in rest)
            Add(value);
        return merged;
    }

    private string? QueryMemoryForQuestion(string question)
    {
        var results = RecallNodes(question, 5);
        if (results.Count == 0)
            return null;
        var injected = new List<string>();
        var suffix = BuildWorkingMemorySuffix(results, injected);
        if (suffix == null)
            return null;
        return suffix.Replace(
            "[Relevant memories from past interactions:]",
            "[Looked up because this message refers to something earlier:]");
    }

    internal static string TruncateMemoryText(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars)
            return text ?? "";
        return text.Substring(0, maxChars) + "...";
    }

    internal static bool IsLlmTransportError(string? content)
    {
        if (string.IsNullOrEmpty(content) || !content.StartsWith("Error: ", StringComparison.Ordinal))
            return false;
        return content.StartsWith("Error: API request failed", StringComparison.Ordinal)
            || content.StartsWith("Error: Exception during", StringComparison.Ordinal)
            || content.StartsWith("Error: LLM client not initialized", StringComparison.Ordinal)
            || content.StartsWith("Error: Unable to get response", StringComparison.Ordinal)
            || content.StartsWith("Error: Invalid API response", StringComparison.Ordinal)
            || content.StartsWith("Error: No choices", StringComparison.Ordinal)
            || content.StartsWith("Error: Server request failed", StringComparison.Ordinal)
            || content.StartsWith("Error: Invalid server response", StringComparison.Ordinal);
    }

    private static List<RuntimeValue> MergeWorkingMemory(RuntimeValue semanticContext, RuntimeValue recentContext)
    {
        var merged = new List<RuntimeValue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        
        void Add(RuntimeValue value)
        {
            var key = GraphMemoryInstance.FormatMemoryLine(value);
            if (seen.Add(key))
                merged.Add(value);
        }
        
        if (recentContext.Type == ValueType.Array)
        {
            foreach (var value in recentContext.AsArray())
                Add(value);
        }
        
        if (semanticContext.Type == ValueType.Array)
        {
            foreach (var value in semanticContext.AsArray())
                Add(value);
        }
        
        return merged;
    }
    
    public RuntimeValue GetConversation()
    {
        return _conversation != null ? RuntimeValue.Object(_conversation) : RuntimeValue.Null();
    }
    
    public RuntimeValue Reset()
    {
        if (_conversation != null)
        {
            _conversation.Clear();
            // Re-add tools
            foreach (var tool in _tools)
            {
                _conversation.AddTool(tool);
            }
        }
        
        // Report agent reset to dashboard (non-blocking)
        try
        {
            AgentDashboardService.Instance.ReportAgentReset(Name);
        }
        catch
        {
            // Silently ignore - dashboard reporting should not affect agent execution
        }
        
        return RuntimeValue.Null();
    }
    
    public RuntimeValue AddToolByName(string toolName)
    {
        var tool = ToolRegistry.Instance.GetTool(toolName);
        if (tool == null)
            throw new Exception($"Tool '{toolName}' not found in registry");
        return AddTool(tool);
    }
    
    public RuntimeValue AddAllTools()
    {
        var allTools = ToolRegistry.Instance.GetAllTools();
        foreach (var tool in allTools.Values)
        {
            AddTool(tool);
        }
        return RuntimeValue.Null();
    }
    
    public RuntimeValue GetAvailableTools()
    {
        var toolNames = ToolRegistry.Instance.GetToolNames();
        var namesList = new List<RuntimeValue>();
        foreach (var name in toolNames)
        {
            namesList.Add(RuntimeValue.String(name));
        }
        return RuntimeValue.Array(namesList);
    }
    
    public RuntimeValue AddSubAgent(AgentInstance subAgent, string toolDescription)
    {
        // Create an AgentToolInstance wrapper with agent name and tool description
        var agentTool = new AgentToolInstance(subAgent, subAgent.Name, toolDescription);
        
        // Add to tools list and conversation
        return AddTool(agentTool);
    }
    
    private static LlmRequestOverrides? BuildLlmRequestOverrides(PromptInstance promptInst)
    {
        HashSet<string>? toolNames = null;
        if (promptInst.Tools != null && promptInst.Tools.Count > 0)
            toolNames = new HashSet<string>(promptInst.Tools, StringComparer.OrdinalIgnoreCase);
        else if (promptInst.Gather != null && promptInst.Gather.Count > 0)
            toolNames = new HashSet<string>(promptInst.Gather, StringComparer.OrdinalIgnoreCase);

        if (promptInst.Model == null
            && !promptInst.Temperature.HasValue
            && !promptInst.MaxTokens.HasValue
            && toolNames == null)
        {
            return null;
        }

        return new LlmRequestOverrides
        {
            Model = promptInst.Model,
            Temperature = promptInst.Temperature,
            MaxTokens = promptInst.MaxTokens,
            ToolNames = toolNames
        };
    }

    public virtual RuntimeValue CallMethod(string methodName, List<RuntimeValue> args)
    {
        EnsureInterpreter();
        switch (methodName)
        {
            case "addTool":
                if (args.Count != 1)
                    throw new Exception("addTool() expects 1 argument (Tool instance or tool name string)");
                // Check if argument is a string (tool name) or Tool instance
                if (args[0].Type == ValueType.String)
                {
                    // Tool name - get from registry
                    return AddToolByName(args[0].AsString());
                }
                else if (args[0].Type == ValueType.Object)
                {
                    // Tool instance
                    var toolObj = args[0].AsObject();
                    if (toolObj is not ToolInstance tool)
                        throw new Exception("addTool() expects a Tool instance or tool name string");
                    return AddTool(tool);
                }
                else
                {
                    throw new Exception("addTool() expects a Tool instance or tool name string");
                }
            
            case "addToolByName":
                if (args.Count != 1 || args[0].Type != ValueType.String)
                    throw new Exception("addToolByName() expects 1 string argument (tool name)");
                return AddToolByName(args[0].AsString());
            
            case "addAllTools":
                if (args.Count != 0)
                    throw new Exception("addAllTools() expects no arguments");
                return AddAllTools();
            
            case "getAvailableTools":
                if (args.Count != 0)
                    throw new Exception("getAvailableTools() expects no arguments");
                return GetAvailableTools();
            
            case "think":
                if (args.Count != 1)
                    throw new Exception("think() expects 1 argument (string or PromptInstance)");
                return Think(args[0]);
            
            case "getConversation":
                return GetConversation();
            
            case "reset":
                return Reset();
            
            case "addSubAgent":
                if (args.Count != 2)
                    throw new Exception("addSubAgent() expects 2 arguments: (Agent instance, tool description string)");
                if (args[0].Type != ValueType.Object)
                    throw new Exception("addSubAgent() first argument must be an Agent instance");
                if (args[1].Type != ValueType.String)
                    throw new Exception("addSubAgent() second argument must be a string (tool description)");
                
                var agentObj = args[0].AsObject();
                if (agentObj is not AgentInstance subAgent)
                    throw new Exception("addSubAgent() first argument must be an Agent instance");
                
                var toolDesc = args[1].AsString();
                return AddSubAgent(subAgent, toolDesc);
            
            case "enableMemory":
                return EnableMemory(args);
            
            case "useMemory":
                return UseMemory(args);
            
            case "getMemory":
                return GetMemory();
            
            case "saveMemory":
                return SaveMemory(args);
            
            case "remember":
                if (args.Count < 1)
                    throw new Exception("remember() expects at least 1 argument (fact, context?)");
                return Remember(args);
            
            case "setAutoRememberOnThink":
                if (args.Count != 1 || args[0].Type != ValueType.Boolean)
                    throw new Exception("setAutoRememberOnThink() expects 1 boolean argument");
                _autoRememberOnThink = args[0].AsBoolean();
                return RuntimeValue.Null();

            case "setInjectMemoryOnThink":
                if (args.Count != 1 || args[0].Type != ValueType.Boolean)
                    throw new Exception("setInjectMemoryOnThink() expects 1 boolean argument");
                _injectMemoryOnThink = args[0].AsBoolean();
                return RuntimeValue.Null();

            case "addMemoryTools":
                if (args.Count != 0)
                    throw new Exception("addMemoryTools() expects no arguments");
                return AddMemoryTools();

            case "saveSessionFacts":
                if (args.Count != 0)
                    throw new Exception("saveSessionFacts() expects no arguments");
                return RuntimeValue.Integer(SaveSessionFacts());

            case "addSkillTools":
                if (args.Count > 1)
                    throw new Exception("addSkillTools() expects at most 1 argument (skills directory)");
                if (args.Count == 1 && args[0].Type != ValueType.String)
                    throw new Exception("addSkillTools() directory must be a string");
                return AddSkillTools(args.Count == 1 ? args[0].AsString() : null);

            case "addMcpDiscoveryTools":
                if (args.Count != 0)
                    throw new Exception("addMcpDiscoveryTools() expects no arguments");
                return AddMcpDiscoveryTools();
            
            case "setMemoryScope":
                if (args.Count != 1 || args[0].Type != ValueType.String)
                    throw new Exception("setMemoryScope() expects 1 string argument (scope)");
                var scopeValue = args[0].AsString();
                _memoryScope = string.IsNullOrWhiteSpace(scopeValue) ? null : scopeValue.Trim();
                return RuntimeValue.Null();

            case "setMemoryScopeParent":
                if (args.Count != 1 || args[0].Type != ValueType.String)
                    throw new Exception("setMemoryScopeParent() expects 1 string argument (parent scope)");
                var parentScopeValue = args[0].AsString();
                _memoryScopeParent = string.IsNullOrWhiteSpace(parentScopeValue) ? null : parentScopeValue.Trim();
                return RuntimeValue.Null();

            case "setMemoryScopeHierarchy":
                if (args.Count != 1 || args[0].Type != ValueType.Array)
                    throw new Exception("setMemoryScopeHierarchy() expects 1 array argument (scope list)");
                _memoryScopeHierarchy = new List<string>();
                foreach (var item in args[0].AsArray())
                {
                    if (item.Type == ValueType.String && !string.IsNullOrWhiteSpace(item.AsString()))
                        _memoryScopeHierarchy.Add(item.AsString().Trim());
                }
                if (_memoryScopeHierarchy.Count == 0)
                    _memoryScopeHierarchy = null;
                return RuntimeValue.Null();

            case "setMemoryRerank":
                if (args.Count < 1 || args[0].Type != ValueType.Boolean)
                    throw new Exception("setMemoryRerank() expects at least 1 boolean argument (enabled)");
                _memoryQueryRerankEnabled = args[0].AsBoolean();
                _memoryQueryRerankMode = null;
                _memoryQueryRerankModelPath = null;
                _memoryQueryRerankTopK = null;
                if (args.Count > 1 && args[1].Type == ValueType.String && !string.IsNullOrWhiteSpace(args[1].AsString()))
                    _memoryQueryRerankMode = args[1].AsString().Trim();
                if (args.Count > 2 && args[2].Type == ValueType.String)
                {
                    var pathArg = args[2].AsString();
                    if (!string.IsNullOrWhiteSpace(pathArg))
                        _memoryQueryRerankModelPath = pathArg.Trim();
                }
                if (args.Count > 3 && args[3].Type == ValueType.Integer)
                    _memoryQueryRerankTopK = args[3].AsInteger();
                return RuntimeValue.Null();
            
            case "addMemoryProgressTools":
                if (args.Count != 0)
                    throw new Exception("addMemoryProgressTools() expects no arguments");
                return AddMemoryProgressTools();

            case "setContextTrimHandoff":
                if (args.Count != 1 || args[0].Type != ValueType.String)
                    throw new Exception("setContextTrimHandoff() expects 1 string argument");
                _conversation?.SetContextTrimHandoffNote(args[0].AsString());
                return RuntimeValue.Null();

            case "getEstimatedContextTokens":
                if (args.Count != 0)
                    throw new Exception("getEstimatedContextTokens() expects no arguments");
                return RuntimeValue.Integer(_conversation?.EstimateContextTokens() ?? 0);

            case "enableTracing":
                if (args.Count > 2)
                    throw new Exception("enableTracing() expects at most 2 arguments (name?, directory?)");
                string? traceName = null;
                string? traceDirectory = null;
                if (args.Count > 0 && args[0].Type == ValueType.String && !string.IsNullOrWhiteSpace(args[0].AsString()))
                    traceName = args[0].AsString();
                if (args.Count > 1 && args[1].Type == ValueType.String && !string.IsNullOrWhiteSpace(args[1].AsString()))
                    traceDirectory = args[1].AsString();
                EnableTracing(traceName, traceDirectory);
                return RuntimeValue.String(TraceFilePath ?? "");
            
            default:
                throw new Exception($"Unknown method: {methodName}");
        }
    }
    
    public void SetInterpreter(Interpreter interpreter)
    {
        _interpreter = interpreter;
        TranspiledBuiltinRuntime.SetInterpreter(interpreter);
        if (_memory != null)
        {
            _memory.SetInterpreter(interpreter);
        }
    }

    protected void EnsureInterpreter()
    {
        if (_interpreter != null)
            return;

        _interpreter = TranspiledBuiltinRuntime.GetOrCreateInterpreter();
        if (_memory != null)
            _memory.SetInterpreter(_interpreter);
    }
    
    public RuntimeValue EnableMemory(List<RuntimeValue> args)
    {
        EnsureInterpreter();
        
        if (args.Count >= 1 && args[0].Type == ValueType.String)
        {
            var pathArg = args[0].AsString();
            if (!string.IsNullOrWhiteSpace(pathArg)
                && !int.TryParse(pathArg, out _)
                && pathArg is not ("single" or "double"))
            {
                return EnableSharedMemoryAtPath(pathArg);
            }
        }
        
        if (_memory == null)
        {
            _memory = new GraphMemoryInstance();
            _memory.SetInterpreter(_interpreter!);
        }
        
        var initArgs = new List<RuntimeValue>();
        if (args.Count >= 1 && args[0].Type == ValueType.Integer)
            initArgs.Add(args[0]);
        if (args.Count >= 2 && args[1].Type == ValueType.String)
            initArgs.Add(args[1]);
        
        _memory.CallMethod("initialize", initArgs, _interpreter!);
        _memoryPath = null;
        return RuntimeValue.Null();
    }
    
    private RuntimeValue EnableSharedMemoryAtPath(string path)
    {
        var normalizedPath = path.Trim();
        lock (SharedMemoryLock)
        {
            if (!SharedMemoriesByPath.TryGetValue(normalizedPath, out _memory))
            {
                _memory = new GraphMemoryInstance();
                _memory.SetInterpreter(_interpreter!);
                _memory.CallMethod("initialize", new List<RuntimeValue>(), _interpreter!);
                
                var basePath = normalizedPath;
                if (File.Exists($"{basePath}.graph.json")
                    || File.Exists($"{basePath}.metadata.json")
                    || File.Exists($"{basePath}.vectordb.bin"))
                {
                    _memory.CallMethod("load", new List<RuntimeValue> { RuntimeValue.String(normalizedPath) }, _interpreter!);
                }
                
                SharedMemoriesByPath[normalizedPath] = _memory;
            }
            else
            {
                _memory.SetInterpreter(_interpreter!);
            }
        }
        
        _memoryPath = normalizedPath;
        return RuntimeValue.Null();
    }
    
    public RuntimeValue SaveMemory(List<RuntimeValue> args)
    {
        if (_memory == null)
            throw new Exception("saveMemory() requires memory — call useMemory() or enableMemory() first");
        
        EnsureInterpreter();
        
        var path = _memoryPath;
        if (args.Count >= 1 && args[0].Type == ValueType.String && !string.IsNullOrWhiteSpace(args[0].AsString()))
            path = args[0].AsString().Trim();
        
        if (string.IsNullOrWhiteSpace(path))
            throw new Exception("saveMemory() requires a path argument or prior enableMemory(path)");
        
        _memory.CallMethod("save", new List<RuntimeValue> { RuntimeValue.String(path) }, _interpreter!);
        _memoryPath = path;
        return RuntimeValue.Null();
    }
    
    /// <summary>
    /// Attaches an existing GraphMemory instance to this agent (shared memory).
    /// Multiple agents can use the same memory instance to share remembered facts.
    /// </summary>
    public RuntimeValue UseMemory(List<RuntimeValue> args)
    {
        if (args.Count != 1)
            throw new Exception("useMemory() expects 1 argument (GraphMemory instance)");
        if (args[0].Type != ValueType.Object)
            throw new Exception("useMemory() expects a GraphMemory instance");
        var obj = args[0].AsObject();
        if (obj is not GraphMemoryInstance graphMemory)
            throw new Exception("useMemory() expects a GraphMemory instance");
        _memory = graphMemory;
        if (_interpreter != null)
            _memory.SetInterpreter(_interpreter);
        return RuntimeValue.Null();
    }
    
    public RuntimeValue GetMemory()
    {
        return _memory != null ? RuntimeValue.Object(_memory) : RuntimeValue.Null();
    }
    
    public RuntimeValue Remember(List<RuntimeValue> args)
    {
        if (_memory == null)
        {
            EnableMemory(new List<RuntimeValue>());
        }
        
        if (_interpreter == null)
            throw new Exception("Interpreter not set for Agent");
        
        return _memory!.CallMethod("remember", EnsureRememberScope(args), _interpreter);
    }
    
    private List<RuntimeValue> EnsureRememberScope(List<RuntimeValue> args)
    {
        var scope = ResolveMemoryScope();
        if (string.IsNullOrWhiteSpace(scope))
            return args;
        
        JsonObject? metadata = null;
        if (args.Count >= 3 && args[2].Type == ValueType.Object && args[2].AsObject() is JsonObject metaWithContext)
            metadata = metaWithContext;
        else if (args.Count >= 2 && args[1].Type == ValueType.Object && args[1].AsObject() is JsonObject metaOnly)
            metadata = metaOnly;
        
        if (metadata != null)
        {
            var existing = metadata.Get("scope", null);
            if (existing != null && existing.Type == ValueType.String && !string.IsNullOrWhiteSpace(existing.AsString()))
                return args;
            metadata.Set("scope", RuntimeValue.String(scope));
            return args;
        }
        
        var meta = new JsonObject();
        meta.Set("scope", RuntimeValue.String(scope));
        if (args.Count >= 2 && args[1].Type != ValueType.Object)
            return new List<RuntimeValue> { args[0], args[1], RuntimeValue.Object(meta) };
        return new List<RuntimeValue> { args[0], RuntimeValue.Object(meta) };
    }
    
    private string? ResolveMemoryScope()
    {
        if (!string.IsNullOrWhiteSpace(_memoryScope))
            return _memoryScope;

        var chatId = System.Environment.GetEnvironmentVariable("MALDA_CHAT_ID");
        if (!string.IsNullOrWhiteSpace(chatId))
            return "chat:" + chatId.Trim();

        return null;
    }

    private void ApplyMemoryQueryRerank(JsonObject queryOptions)
    {
        var enabled = _memoryQueryRerankEnabled;
        if (!enabled)
        {
            var env = System.Environment.GetEnvironmentVariable("MALDA_MEMORY_RERANK");
            enabled = string.Equals(env, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(env, "true", StringComparison.OrdinalIgnoreCase);
        }
        if (!enabled)
            return;

        queryOptions.Set("rerank", RuntimeValue.Boolean(true));

        var mode = _memoryQueryRerankMode;
        if (string.IsNullOrWhiteSpace(mode))
            mode = System.Environment.GetEnvironmentVariable("MALDA_MEMORY_RERANK_MODE");
        if (!string.IsNullOrWhiteSpace(mode))
            queryOptions.Set("rerankMode", RuntimeValue.String(mode.Trim()));

        var modelPath = _memoryQueryRerankModelPath;
        if (string.IsNullOrWhiteSpace(modelPath))
            modelPath = System.Environment.GetEnvironmentVariable("MALDA_MEMORY_RERANK_MODEL_PATH");
        if (!string.IsNullOrWhiteSpace(modelPath))
            queryOptions.Set("rerankModelPath", RuntimeValue.String(modelPath.Trim()));

        if (_memoryQueryRerankTopK.HasValue && _memoryQueryRerankTopK.Value > 0)
            queryOptions.Set("rerankTopK", RuntimeValue.Integer(_memoryQueryRerankTopK.Value));
    }

    private List<string> BuildMemoryScopeHierarchy(string? memoryScope)
    {
        if (_memoryScopeHierarchy != null && _memoryScopeHierarchy.Count > 0)
        {
            var hierarchy = new List<string>();
            if (!string.IsNullOrWhiteSpace(memoryScope)
                && !_memoryScopeHierarchy.Exists(s => string.Equals(s, memoryScope, StringComparison.OrdinalIgnoreCase)))
            {
                hierarchy.Add(memoryScope.Trim());
            }
            foreach (var scope in _memoryScopeHierarchy)
            {
                if (!hierarchy.Exists(s => string.Equals(s, scope, StringComparison.OrdinalIgnoreCase)))
                    hierarchy.Add(scope);
            }
            if (!hierarchy.Exists(s => string.Equals(s, "global", StringComparison.OrdinalIgnoreCase)))
                hierarchy.Add("global");
            return hierarchy;
        }

        var result = new List<string>();
        if (!string.IsNullOrWhiteSpace(memoryScope))
            result.Add(memoryScope.Trim());
        var parent = _memoryScopeParent;
        if (string.IsNullOrWhiteSpace(parent))
            parent = System.Environment.GetEnvironmentVariable("MALDA_MEMORY_SCOPE_PARENT");
        if (!string.IsNullOrWhiteSpace(parent))
            result.Add(parent.Trim());
        result.Add("global");
        return result;
    }
    
    public RuntimeValue AddMemoryProgressTools()
    {
        if (_memory == null)
            throw new Exception("addMemoryProgressTools() requires memory — call useMemory() or enableMemory() first");
        if (_interpreter == null)
            throw new Exception("Interpreter not set for Agent");
        if (_memoryProgressToolsAdded)
            return RuntimeValue.Null();
        
        var memoryScope = ResolveMemoryScope();
        AddTool(MemoryProgressToolInstance.CreateRememberTool(_memory, _interpreter, memoryScope));
        AddTool(MemoryProgressToolInstance.CreateRecallTool(_memory, _interpreter, memoryScope));
        _memoryProgressToolsAdded = true;
        
        AppendToSystemPrompt(
            "\nProgress memory tools: remember_progress(note, type?, phase?) saves notes to GraphMemory; " +
            "recall_progress(query?, maxResults?, phase?) retrieves recent and relevant notes. " +
            "When a memory scope is active, progress notes are scoped automatically.");
        
        return RuntimeValue.Null();
    }

    public RuntimeValue AddMemoryTools()
    {
        if (_memory == null)
            throw new Exception("addMemoryTools() requires memory — call useMemory() or enableMemory() first");
        if (_interpreter == null)
            throw new Exception("Interpreter not set for Agent");
        if (_memoryToolsAdded)
            return RuntimeValue.Null();

        var memoryScope = ResolveMemoryScope();
        var hierarchy = BuildMemoryScopeHierarchy(memoryScope);
        AddTool(MemoryProgressToolInstance.CreateRememberMemoryTool(_memory, _interpreter, memoryScope));
        AddTool(MemoryProgressToolInstance.CreateRecallMemoryTool(_memory, _interpreter, memoryScope, hierarchy));
        _memoryToolsAdded = true;

        AppendToSystemPrompt(
            "\nMemory is not preloaded. remember_memory(note) saves one short fact. " +
            "recall_memory(query) searches saved facts and old episodic turns. " +
            "Call recall_memory only when the user refers to something from earlier. " +
            "Do not call it for greetings or questions that stand alone. " +
            "A name the user states is saved on that turn and recall_memory returns it even when the question uses different words. " +
            "Other facts they state are summarized when the session ends; call recall_memory when a later question depends on something they told you.");

        return RuntimeValue.Null();
    }

    public RuntimeValue AddSkillTools(string? skillsDirectory = null)
    {
        if (_interpreter == null)
            throw new Exception("Interpreter not set for Agent");
        if (_skillToolsAdded)
            return RuntimeValue.Null();

        var directory = string.IsNullOrWhiteSpace(skillsDirectory)
            ? SkillCatalogToolInstance.DefaultSkillsDirectory()
            : skillsDirectory.Trim();
        AddTool(SkillCatalogToolInstance.CreateListTool(this, directory));
        AddTool(SkillCatalogToolInstance.CreateActivateTool(this, _interpreter, directory));
        _skillToolsAdded = true;
        AppendToSystemPrompt(
            "\nSkills are not loaded up front. list_skills shows names and descriptions. " +
            "activate_skill(name) loads one skill when the request needs it.");
        return RuntimeValue.Null();
    }

    public RuntimeValue AddMcpDiscoveryTools()
    {
        if (_mcpDiscoveryToolsAdded)
            return RuntimeValue.Null();

        var catalog = new McpDiscoveryCatalog
        {
            Elicit = question => _conversation?.TryAskUser(question)
        };
        AddTool(McpDiscoveryToolInstance.Search(catalog));
        AddTool(McpDiscoveryToolInstance.Enable(catalog));
        AddTool(McpDiscoveryToolInstance.Call(catalog));
        _mcpDiscoveryToolsAdded = true;
        AppendToSystemPrompt(
            "\nMCP servers are not connected up front. enable_mcp_server(name, command, args) connects one. " +
            "search_mcp_tools(query) returns names and descriptions only. " +
            "Pass detail \"schema\" to load one tool's input schema. " +
            "call_mcp_tool(name, arguments) is the only way to run one, so this tool list stays stable.");
        return RuntimeValue.Null();
    }

    internal IReadOnlyList<string> RegisteredToolNames()
    {
        var names = new List<string>(_tools.Count);
        foreach (var tool in _tools)
            names.Add(tool.Name);
        return names;
    }

    internal bool IsSkillActivated(string name) => _activatedSkills.Contains(name);

    internal void MarkSkillActivated(string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
            _activatedSkills.Add(name.Trim());
    }
}
