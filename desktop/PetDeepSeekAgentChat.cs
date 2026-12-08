using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>
/// Chat backend that drives the DeepSeek Harness one-shot agent
/// (<c>dsh headless --json</c> pointed at the installed app).
/// The agent owns a durable Session under %USERPROFILE%\.dsh\sessions, so PAL only has
/// to remember which Session belongs to the current pet conversation and mirror the
/// visible exchange into %LOCALAPPDATA%\EX-PAL\chat for browsing.
/// </summary>
internal static class PetDeepSeekAgentChat
{
    internal sealed class Session
    {
        public string SessionId { get; set; }
        public string Cwd { get; set; }
        public long UpdatedAt { get; set; }
    }

    private static readonly Regex ActionMark = new Regex(@"<\s*action\s*:\s*([A-Za-z0-9_-]+)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BlankLines = new Regex(@"[ \t]*\r?\n[ \t]*\r?\n+", RegexOptions.Compiled);

    private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static string AppRoot()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EX-PAL");
    }

    /// <summary>Directory holding the browsable chat mirrors (one JSONL file per day).</summary>
    internal static string LogDirectory()
    {
        return Path.Combine(AppRoot(), "chat");
    }

    private static string SessionFile()
    {
        return Path.Combine(AppRoot(), "agent-session.json");
    }

    private static string InstallRoot()
    {
        string overridePath = Environment.GetEnvironmentVariable("EX_PAL_DSH_ROOT");
        if (!String.IsNullOrWhiteSpace(overridePath) && Directory.Exists(overridePath.Trim()))
            return overridePath.Trim();
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "DeepSeek Harness");
    }

    private static string HostPath()
    {
        return Path.Combine(InstallRoot(), "DeepSeek Harness.exe");
    }

    private static string CliPath()
    {
        return Path.Combine(InstallRoot(), "resources", "app.asar", "dsh", "node_modules", "@deepseek-ai",
            "dsh-desktop-host", "lib", "cli.js");
    }

    internal static bool Available(out string error)
    {
        if (!File.Exists(HostPath()))
        {
            error = "未找到 DeepSeek Harness，请确认已安装（或用环境变量 EX_PAL_DSH_ROOT 指定安装目录）。";
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>
    /// Fixed agent working directory. The harness records the cwd inside every Session and
    /// refuses to adopt a Session from a different directory, so this must stay stable.
    /// </summary>
    internal static string Workspace(string configured)
    {
        string overridePath = Environment.GetEnvironmentVariable("EX_PAL_AGENT_CWD");
        string chosen = !String.IsNullOrWhiteSpace(overridePath) ? overridePath.Trim()
            : !String.IsNullOrWhiteSpace(configured) ? configured.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        try
        {
            string full = Path.GetFullPath(chosen);
            Directory.CreateDirectory(full);
            return full;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                  ex is NotSupportedException)) throw;
            return null;
        }
    }

    private static string Quote(string value)
    {
        if (String.IsNullOrEmpty(value)) return "\"\"";
        if (value.IndexOf('"') < 0 && value.IndexOf('\\') < 0 && value.IndexOf(' ') < 0 &&
            value.IndexOf('\t') < 0)
            return value;
        var text = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }
            if (c == '"')
            {
                text.Append('\\', slashes * 2 + 1).Append(c);
            }
            else
            {
                if (slashes > 0) text.Append('\\', slashes);
                text.Append(c);
            }
            slashes = 0;
        }
        if (slashes > 0) text.Append('\\', slashes * 2);
        return text.Append('"').ToString();
    }

    private static Session LoadSession(string cwd)
    {
        try
        {
            string path = SessionFile();
            if (!File.Exists(path)) return null;
            var state = new JavaScriptSerializer().Deserialize<Session>(File.ReadAllText(path, Encoding.UTF8));
            if (state == null || String.IsNullOrWhiteSpace(state.SessionId)) return null;
            if (!String.IsNullOrWhiteSpace(state.Cwd) &&
                !String.Equals(state.Cwd.TrimEnd('\\', '/'), cwd.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                return null;
            return state;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                  ex is InvalidOperationException)) throw;
            return null;
        }
    }

    private static void SaveSession(string sessionId, string cwd)
    {
        try
        {
            Directory.CreateDirectory(AppRoot());
            var state = new Session
            {
                SessionId = sessionId,
                Cwd = cwd,
                UpdatedAt = (long)(DateTime.UtcNow - Epoch).TotalMilliseconds
            };
            File.WriteAllText(SessionFile(), new JavaScriptSerializer().Serialize(state),
                new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
        }
    }

    private static void ForgetSession()
    {
        try
        {
            if (File.Exists(SessionFile())) File.Delete(SessionFile());
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
        }
    }

    internal static void AppendLog(string role, string text, string sessionId)
    {
        PetChatLog.Append("agent", role, text, sessionId);
    }

    internal const string MemoryName = "MEMORY.md";

    private const string MemoryTemplate =
        "# 帕尔的长期记忆\n\n" +
        "这里记录跨会话也要记住的事，帕尔可以在聊天里随时读写它。\n\n" +
        "## 要记住的事\n";

    private static readonly string[] MemoryCues = { "记住", "记下", "别忘了", "以后记得", "请牢记" };

    /// <summary>Absolute path of the long-term memory file inside the agent workspace.</summary>
    internal static string MemoryFile(string workspace)
    {
        string folder = Workspace(workspace);
        return folder == null ? null : Path.Combine(folder, MemoryName);
    }

    internal static void EnsureMemory(string workspace)
    {
        try
        {
            string folder = Workspace(workspace);
            if (folder == null) return;
            string file = Path.Combine(folder, MemoryName);
            if (File.Exists(file)) return;
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, MemoryTemplate, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
        }
    }

    private static long MemoryLength(string workspace)
    {
        try
        {
            string file = MemoryFile(workspace);
            return file != null && File.Exists(file) ? new FileInfo(file).Length : 0;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            return 0;
        }
    }

    private static string MemoryDigest(string workspace, int maxChars)
    {
        try
        {
            string file = MemoryFile(workspace);
            if (file == null || !File.Exists(file)) return "";
            string content = File.ReadAllText(file, Encoding.UTF8).Trim();
            if (content.Length > maxChars) content = content.Substring(content.Length - maxChars);
            return content;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            return "";
        }
    }

    /// <summary>True when the owner is asking the pet to keep something for later.</summary>
    internal static bool MemoryRequested(string question)
    {
        if (String.IsNullOrEmpty(question)) return false;
        return MemoryCues.Any(cue => question.IndexOf(cue, StringComparison.Ordinal) >= 0);
    }

    private static void RememberForUser(string question, string workspace)
    {
        try
        {
            string file = MemoryFile(workspace);
            if (file == null) return;
            string text = question.Trim();
            if (text.Length > 300) text = text.Substring(0, 300);
            File.AppendAllText(file,
                "- " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                " 主人让记住：" + text + "\n", new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
        }
    }

    private static string HistoryText(IEnumerable<Dictionary<string, string>> history)
    {
        var lines = new StringBuilder();
        if (history == null) return "";
        foreach (var item in history)
        {
            string role, content;
            if (item == null || !item.TryGetValue("role", out role) || !item.TryGetValue("content", out content))
                continue;
            if (String.IsNullOrWhiteSpace(content)) continue;
            lines.Append(role == "user" ? "主人：" : "帕尔：").Append(content).Append('\n');
        }
        return lines.ToString();
    }

    private static string Prompt(string question, string persona, IEnumerable<Dictionary<string, string>> history,
        bool fresh, string workspace)
    {
        string[] actions = PetApp.Labels.Where(pair => pair.Key != "music" && pair.Key != "idle")
            .Select(pair => pair.Key + "=" + pair.Value).ToArray();
        var text = new StringBuilder();
        text.Append(String.IsNullOrWhiteSpace(persona) ? PetChatProtocol.DefaultPersona : persona.Trim()).Append('\n');
        text.Append("这轮对话显示在桌宠气泡里并可能被朗读，一般控制在 80 字以内，少用 Markdown。\n");
        text.Append("简单问题直接简短回答。闲聊不调用工具；查资料、改文件或执行任务时按需用工具。\n");
        text.Append("长期记忆文件是工作目录下的 ").Append(MemoryName)
            .Append("：主人让你记住事情时，用文件工具把要点写进去；回答旧事不确定时先读它。\n");
        text.Append("主人要求打开网页或网站时，不要在命令行里启动浏览器：在回复最后一行写 <open:完整网址>，网址拿不准就用 https://cn.bing.com/search?q=关键词。\n");
        text.Append("仅当主人明确要求播放桌宠动作时，在回复最后一行写 <action:动作ID>。可选动作：")
            .Append(String.Join("；", actions)).Append("。\n");
        if (fresh)
        {
            string memory = MemoryDigest(workspace, 6000);
            if (memory.Length != 0)
                text.Append("\n以下是长期记忆（").Append(MemoryName).Append("），供参考：\n").Append(memory).Append('\n');
            string past = HistoryText(history);
            if (past.Length != 0) text.Append("\n以下是在别处聊过的内容，请接着它回答：\n").Append(past);
        }
        text.Append("\n主人：").Append(question);
        return text.ToString();
    }

    /// <summary>
    /// The harness accepts DEEPSEEK_API_KEY from the launching environment, and the desktop app
    /// keeps that key under <c>refs:</c> in <c>%USERPROFILE%\.dsh\.credentials.yaml</c>, so the pet
    /// never needs its own API-key setting.
    /// </summary>
    internal static string ParseRefsKey(IEnumerable<string> lines)
    {
        bool inRefs = false;
        foreach (string raw in lines)
        {
            string line = raw ?? "";
            if (line.Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
            if (!Char.IsWhiteSpace(line[0]))
            {
                inRefs = line.StartsWith("refs", StringComparison.Ordinal);
                continue;
            }
            if (!inRefs) continue;
            string trimmed = line.Trim();
            int colon = trimmed.IndexOf(':');
            if (colon <= 0) continue;
            if (trimmed.Substring(0, colon).Trim() != "DEEPSEEK_API_KEY") continue;
            string value = trimmed.Substring(colon + 1).Trim().Trim('"', '\'');
            if (value.Length != 0) return value;
        }
        return null;
    }

    private static string CredentialApiKey()
    {
        string fromEnvironment = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
        if (!String.IsNullOrWhiteSpace(fromEnvironment)) return fromEnvironment.Trim();
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".dsh", ".credentials.yaml");
            if (File.Exists(path)) return ParseRefsKey(File.ReadAllLines(path, Encoding.UTF8));
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)) throw;
        }
        return null;
    }

    private static bool HarnessHomeWritable()
    {
        string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
        string probe = Path.Combine(home, ".write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(home);
            File.WriteAllText(probe, "1");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            return false;
        }
    }

    /// <summary>Runs one agent turn. Returns the exit code, or -1/-2 when the process failed/timed out.</summary>
    private static async System.Threading.Tasks.Task<string> ReadEvents(StreamReader reader, Action<string, bool> progress)
    {
        var output = new StringBuilder();
        string line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            output.AppendLine(line);
            if (progress == null) continue;
            string text, session;
            int tools;
            bool final = false;
            ParseEvents(line, out text, out session, out tools, () => final = true);
            if (!String.IsNullOrWhiteSpace(text))
                progress(ActionMark.Replace(text, "").Trim(), final);
            else if (tools != 0) progress("Agent 正在使用工具…", false);
            else if (session != null) progress("Agent 已连接，正在生成回复…", false);
        }
        return output.ToString();
    }

    private static int Run(string prompt, string cwd, string sessionId, int timeoutMs, Action<string, bool> progress,
        string modelPatch,
        out string stdout, out string stderr)
    {
        stdout = "";
        stderr = "";
        var arguments = new StringBuilder();
        arguments.Append("--expose-internals ").Append(Quote(CliPath())).Append(' ');
        arguments.Append("headless ");
        if (modelPatch != null) arguments.Append("--patch ").Append(Quote(modelPatch)).Append(' ');
        arguments.Append("--json ");
        if (!String.IsNullOrWhiteSpace(sessionId))
            arguments.Append("--session-id ").Append(Quote(sessionId)).Append(' ');
        arguments.Append("-");

        var start = new ProcessStartInfo
        {
            FileName = HostPath(),
            Arguments = arguments.ToString(),
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.StandardOutputEncoding = Encoding.UTF8;
        start.StandardErrorEncoding = Encoding.UTF8;
        start.Environment["ELECTRON_RUN_AS_NODE"] = "1";
        // If PAL was started from inside another DeepSeek Harness agent, the parent's DSH_*
        // environment (profile, session, home) leaks in and the child boots the wrong
        // profile - which it is then denied permission to write. Hand the child a clean one.
        foreach (string name in new List<string>(start.Environment.Keys))
        {
            if (name.StartsWith("DSH_", StringComparison.Ordinal) ||
                name.StartsWith("BILLION_CONTEXT_", StringComparison.Ordinal))
                start.Environment.Remove(name);
        }
        // Some launch contexts deny writes to %USERPROFILE%\.dsh (low-integrity child
        // processes under another sandbox). When the real harness home is not writable,
        // boot the harness from a home inside the workspace, which PAL can always write.
        if (!HarnessHomeWritable())
            start.Environment["DSH_HOME"] = Path.Combine(cwd, ".dsh-home");
        string apiKey = CredentialApiKey();
        if (apiKey != null) start.Environment["DEEPSEEK_API_KEY"] = apiKey;

        using (var process = new Process { StartInfo = start })
        {
            if (!process.Start()) return -1;
            string debugPath = Environment.GetEnvironmentVariable("EX_PAL_AGENT_DEBUG");
            if (!String.IsNullOrWhiteSpace(debugPath))
            {
                try
                {
                    var dump = new StringBuilder();
                    dump.Append("host=").Append(start.FileName).Append('\n');
                    dump.Append("args=").Append(start.Arguments).Append('\n');
                    dump.Append("cwd=").Append(start.WorkingDirectory).Append('\n');
                    dump.Append("user=").Append(Environment.UserName).Append('\n');
                    foreach (var pair in start.Environment)
                        dump.Append(pair.Key).Append('=').Append(pair.Value).Append('\n');
                    File.WriteAllText(debugPath + ".env.txt", dump.ToString(), new UTF8Encoding(false));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            var outputTask = ReadEvents(process.StandardOutput, progress);
            var errorTask = process.StandardError.ReadToEndAsync();
            try
            {
                using (var stdin = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)))
                {
                    stdin.Write(prompt);
                }
            }
            catch (IOException) { }
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                return -2;
            }
            stdout = outputTask.Result ?? "";
            stderr = errorTask.Result ?? "";
            return process.ExitCode;
        }
    }

    /// <summary>Parses the harness's NDJSON event stream (`--json`).</summary>
    internal static void ParseEvents(string stdout, out string text, out string sessionId, out int toolCalls, Action onFinal = null)
    {
        text = "";
        sessionId = null;
        toolCalls = 0;
        if (String.IsNullOrEmpty(stdout)) return;
        var serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        foreach (string raw in stdout.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] != '{') continue;
            Dictionary<string, object> item;
            try
            {
                item = serializer.DeserializeObject(line) as Dictionary<string, object>;
            }
            catch (ArgumentException)
            {
                continue;
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            if (item == null) continue;
            object type;
            item.TryGetValue("type", out type);
            string kind = type as string;
            if (kind == "session")
            {
                object id;
                if (item.TryGetValue("sessionId", out id) && id is string) sessionId = (string)id;
            }
            else if (kind == "text" || kind == "final")
            {
                object part;
                if (item.TryGetValue("text", out part) && part is string) text = (string)part;
                if (kind == "final" && onFinal != null) onFinal();
            }
            else if (kind == "tool_call")
            {
                toolCalls++;
            }
        }
    }

    private static string FirstError(string stderr)
    {
        if (String.IsNullOrWhiteSpace(stderr)) return null;
        foreach (string raw in stderr.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("dsh: ", StringComparison.Ordinal)) line = line.Substring(5).Trim();
            return line.Length > 200 ? line.Substring(0, 200) : line;
        }
        return null;
    }

    internal static string Reply(string question, IEnumerable<Dictionary<string, string>> history, string persona,
        string workspace, Action<string> playAction, out string error, int timeoutMs, Action<string, bool> progress = null,
        bool quick = false)
    {
        error = null;
        if (!Available(out error)) return null;
        string cwd = Workspace(workspace);
        if (cwd == null)
        {
            error = "无法创建 Agent 工作目录，请在设置里换一个位置。";
            return null;
        }

        var state = LoadSession(cwd);
        bool fresh = state == null;
        string sessionId = fresh ? null : state.SessionId;
        EnsureMemory(cwd);
        long memoryBefore = MemoryLength(cwd);
        AppendLog("user", question, sessionId);

        string stdout, stderr;
        string modelPatch = null;
        int exit;
        try
        {
            if (quick)
            {
                modelPatch = Path.Combine(Path.GetTempPath(), "ex-pal-agent-" + Guid.NewGuid().ToString("N") + ".yml");
                File.WriteAllText(modelPatch, "- id: agent-default-model\n  config:\n    provider: deepseek-official\n" +
                    "    model: deepseek-flash\n    reasoningEffort: off\n", new UTF8Encoding(false));
            }
            exit = Run(Prompt(question, persona, history, fresh, cwd), cwd, sessionId, timeoutMs, progress,
                modelPatch, out stdout, out stderr);
        }
        finally
        {
            if (modelPatch != null)
            {
                try { File.Delete(modelPatch); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        if (exit == -1)
        {
            error = "无法启动 DeepSeek Harness。";
            return null;
        }
        if (exit == -2)
        {
            error = "Agent 超时（" + (timeoutMs / 1000).ToString(CultureInfo.InvariantCulture) + " 秒），请重试。";
            return null;
        }

        string text, learned;
        int tools;
        ParseEvents(stdout, out text, out learned, out tools);
        if (exit != 0 && String.IsNullOrWhiteSpace(text))
        {
            string debugPath = Environment.GetEnvironmentVariable("EX_PAL_AGENT_DEBUG");
            if (!String.IsNullOrWhiteSpace(debugPath))
            {
                try { File.WriteAllText(debugPath, stderr ?? "", new UTF8Encoding(false)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            string detail = FirstError(stderr);
            bool stale = detail != null && (detail.IndexOf("does not exist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                detail.IndexOf("was recorded in", StringComparison.OrdinalIgnoreCase) >= 0);
            if (stale && !fresh)
            {
                ForgetSession();
                return Reply(question, history, persona, workspace, playAction, out error, timeoutMs, progress, quick);
            }
            error = detail == null ? "Agent 这一轮没有回复，请重试。" : "Agent 出错：" + detail;
            return null;
        }
        if (String.IsNullOrWhiteSpace(text))
        {
            error = "Agent 这一轮没有返回文字，请重试。";
            return null;
        }

        if (!String.IsNullOrWhiteSpace(learned)) SaveSession(learned, cwd);

        string action = null;
        Match mark = ActionMark.Match(text);
        if (mark.Success)
        {
            string candidate = mark.Groups[1].Value;
            if (candidate != "music" && candidate != "idle" && PetApp.Labels.ContainsKey(candidate))
                action = candidate;
            text = ActionMark.Replace(text, "").Trim();
        }
        text = BlankLines.Replace(text, "\n\n").Trim();
        if (text.Length == 0) text = "好呀。";

        if (MemoryRequested(question) && MemoryLength(cwd) == memoryBefore)
            RememberForUser(question, cwd);

        AppendLog("assistant", text, learned ?? sessionId);
        if (action != null && playAction != null)
        {
            try
            {
                playAction(action);
            }
            catch (InvalidOperationException) { }
        }
        return text;
    }

    internal static void Verify()
    {
        string sample = "{\"type\":\"session\",\"sessionId\":\"session-test\",\"cwd\":\"C:\\\\tmp\"}\n" +
            "{\"type\":\"status\",\"phase\":\"turn_start\"}\n" +
            "{\"type\":\"tool_call\",\"callId\":\"c1\",\"tool\":\"bash\",\"input\":{}}\n" +
            "{\"type\":\"text\",\"text\":\"半成品\"}\n" +
            "{\"type\":\"final\",\"text\":\"好的，我来陪你。<action:wave>\"}\n";
        string text, sessionId;
        int tools;
        ParseEvents(sample, out text, out sessionId, out tools);
        if (text != "好的，我来陪你。<action:wave>" || sessionId != "session-test" || tools != 1)
            throw new InvalidDataException("DeepSeek agent event stream parsing failed.");
        Match mark = ActionMark.Match(text);
        if (!mark.Success || mark.Groups[1].Value != "wave" ||
            ActionMark.Replace(text, "").Trim() != "好的，我来陪你。")
            throw new InvalidDataException("DeepSeek agent action marker parsing failed.");
        if (Quote("a\"b\\c") != "\"a\\\"b\\c\"")
            throw new InvalidDataException("DeepSeek agent argument quoting failed.");
        if (Workspace(Path.GetTempPath()) == null)
            throw new InvalidDataException("DeepSeek agent workspace resolution failed.");
        if (!MemoryRequested("请记住我的生日是十月一日") || MemoryRequested("今天天气怎么样"))
            throw new InvalidDataException("DeepSeek agent memory cue detection failed.");
        if (MemoryFile(Path.GetTempPath()) == null)
            throw new InvalidDataException("DeepSeek agent memory path resolution failed.");
        string refs = ParseRefsKey(new[]
        {
            "version: 1", "records:", "  some-id:", "    kind: grant",
            "refs:", "  DEEPSEEK_API_KEY: sk-test-1234", "  OTHER: x"
        });
        if (refs != "sk-test-1234")
            throw new InvalidDataException("DeepSeek agent credential lookup failed.");
    }
}
