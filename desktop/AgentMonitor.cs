using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal enum WorkPhase { Idle, Thinking, Working, Waiting, Done, Failed }

internal sealed class WorkState
{
    public string Source, Path, Options;
    public WorkPhase Phase;
    public DateTime Time;
}

internal sealed class AgentMonitor : IDisposable
{
    private const int Tail = 192 * 1024;
    private readonly ConcurrentDictionary<string, string> changed =
        new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
    private readonly Dictionary<string, WorkState> states = new Dictionary<string, WorkState>(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new object();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Tail };
    private readonly Timer timer;
    private int busy;

    public AgentMonitor()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Watch("Codex", Path.Combine(home, ".codex", "sessions"), "rollout-*.jsonl");
        Watch("WorkBuddy", Path.Combine(home, ".workbuddy", "projects"), "*.jsonl");
        Watch("DSH", Path.Combine(home, ".dsh", "sessions"), "session.v*.jsonl.zstd");
        timer = new Timer(ReadChanges, null, 500, 1000);
    }

    private void Watch(string source, string folder, string filter)
    {
        if (!Directory.Exists(folder)) return;
        try
        {
            var watcher = new FileSystemWatcher(folder, filter) { IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            FileSystemEventHandler enqueue = (sender, e) => changed[e.FullPath] = source;
            watcher.Changed += enqueue;
            watcher.Created += enqueue;
            watcher.Renamed += (sender, e) => changed[e.FullPath] = source;
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    foreach (var file in new DirectoryInfo(folder).EnumerateFiles(filter, SearchOption.AllDirectories)
                        .Where(f => f.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(-30))
                        .OrderByDescending(f => f.LastWriteTimeUtc).Take(5))
                        changed[file.FullName] = source;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            });
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ReadChanges(object value)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return;
        try
        {
            foreach (string path in changed.Keys)
            {
                string source;
                if (!changed.TryRemove(path, out source)) continue;
                try
                {
                    var state = ReadTail(path, source);
                    if (state == null || !IsCurrent(state, DateTime.UtcNow)) continue;
                    lock (gate)
                    {
                        WorkState old;
                        if (states.TryGetValue(path, out old) && old.Time > state.Time) continue;
                        if (state.Phase == WorkPhase.Idle) states.Remove(path);
                        else states[path] = state;
                        if (states.Count > 32)
                            states.Remove(states.Values.OrderBy(s => s.Time).First().Path);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                catch (BadImageFormatException) { }
            }
        }
        finally { Interlocked.Exchange(ref busy, 0); }
    }

    public WorkState Current()
    {
        DateTime now = DateTime.UtcNow;
        lock (gate)
        {
            WorkState latest = null;
            foreach (var state in states.Values)
            {
                if (!IsCurrent(state, now)) continue;
                if (latest == null || (state.Phase == WorkPhase.Waiting && latest.Phase != WorkPhase.Waiting) ||
                    ((state.Phase == WorkPhase.Waiting) == (latest.Phase == WorkPhase.Waiting) &&
                     state.Time > latest.Time)) latest = state;
            }
            return latest;
        }
    }

    private static bool IsCurrent(WorkState state, DateTime now)
    {
        double seconds = (now - state.Time).TotalSeconds;
        if (state.Phase == WorkPhase.Waiting) return seconds < 1800;
        if (state.Phase == WorkPhase.Done || state.Phase == WorkPhase.Failed) return seconds < 8;
        return seconds < 180;
    }

    private WorkState ReadTail(string path, string source)
    {
        bool compressed = source == "DSH";
        byte[] data;
        bool skipFirst;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            double max = compressed ? Tail / 2 : Tail;
            int count = (int)Math.Min(stream.Length, max);
            if (count == 0) return null;
            stream.Position = stream.Length - count;
            skipFirst = stream.Position > 0;
            data = new byte[count];
            for (int offset = 0; offset < count;)
            {
                int n = stream.Read(data, offset, count - offset);
                if (n == 0) return null;
                offset += n;
            }
        }
        IEnumerable<string> rows = compressed ? ZstdLines(data) :
            Encoding.UTF8.GetString(data).Split('\n').Skip(skipFirst ? 1 : 0).Reverse();
        foreach (string line in rows)
        {
            if (line.Length < 12 || line.Length > Tail || line.IndexOf("\"type\"", StringComparison.Ordinal) < 0)
                continue;
            try
            {
                var record = json.DeserializeObject(line) as Dictionary<string, object>;
                if (record == null) continue;
                string options;
                WorkPhase? phase = Classify(source, record, out options);
                if (!phase.HasValue) continue;
                DateTime stamp = TimeOf(Get(record, compressed ? "time" : "timestamp"));
                if (stamp == DateTime.MinValue) continue;
                return new WorkState { Source = source, Path = path, Phase = phase.Value, Time = stamp, Options = options };
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
        return null;
    }

    private static object Get(Dictionary<string, object> obj, string key)
    {
        object value;
        return obj != null && obj.TryGetValue(key, out value) ? value : null;
    }

    private static string Text(Dictionary<string, object> obj, string key) { return Get(obj, key) as string ?? ""; }
    private static Dictionary<string, object> Map(object value) { return value as Dictionary<string, object>; }

    private static DateTime TimeOf(object value)
    {
        if (value is long || value is int)
        {
            try { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(Convert.ToInt64(value)); }
            catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }
        DateTime result;
        return DateTime.TryParse(value as string, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out result)
            ? result.ToUniversalTime() : DateTime.MinValue;
    }

    private WorkPhase? Classify(string source, Dictionary<string, object> record, out string options)
    {
        options = null;
        string type = Text(record, "type");
        if (source == "DSH")
        {
            switch (type)
            {
                case "turn/start": case "step/start": case "approval/decided": return WorkPhase.Thinking;
                case "tool/call": return WorkPhase.Working;
                case "approval/asked": case "question/asked":
                    options = ReadOptions(Get(record, "data")); return WorkPhase.Waiting;
                case "turn/end":
                    string end = Text(Map(Get(Map(Get(record, "data")), "reason")), "kind");
                    if (end == "error" || end == "failed") return WorkPhase.Failed;
                    return end == "cancelled" || end == "aborted" || end == "interrupted" ? WorkPhase.Idle : WorkPhase.Done;
                default: return null;
            }
        }
        if (source == "Codex")
        {
            var payload = Map(Get(record, "payload"));
            string kind = Text(payload, "type");
            if (type == "event_msg")
            {
                switch (kind)
                {
                    case "task_started": case "turn_started": return WorkPhase.Thinking;
                    case "task_complete": case "turn_complete": return WorkPhase.Done;
                    case "turn_aborted": return WorkPhase.Idle;
                    case "error": return WorkPhase.Failed;
                    case "exec_approval_request": case "apply_patch_approval_request": case "request_user_input":
                        options = ReadOptions(payload); return WorkPhase.Waiting;
                }
            }
            if (type != "response_item") return null;
            if (kind == "function_call" || kind == "custom_tool_call")
                return Invoke(Text(payload, "name"), Get(payload, "arguments") ?? Get(payload, "input"), out options);
            if (kind == "function_call_output" || kind == "custom_tool_call_output" || kind == "reasoning")
                return WorkPhase.Thinking;
            return null;
        }
        switch (type)
        {
            case "function_call": return Invoke(Text(record, "name"), Get(record, "arguments"), out options);
            case "permission_request": case "approval_request": case "ask_user_question":
                options = ReadOptions(record); return WorkPhase.Waiting;
            case "reasoning": return WorkPhase.Thinking;
            case "function_call_result": return WorkPhase.Thinking;
            case "error": return WorkPhase.Failed;
            case "message":
                if (Text(record, "role") == "user") return WorkPhase.Thinking;
                string status = Text(record, "status");
                if (status == "failed" || status == "error") return WorkPhase.Failed;
                if (status == "completed" && Text(record, "role") == "assistant") return WorkPhase.Done;
                return null;
            default: return null;
        }
    }

    private WorkPhase Invoke(string name, object args, out string options)
    {
        options = null;
        if (name.EndsWith("request_user_input", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("request_user_input_async", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("AskUserQuestion", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("request_user_takeover", StringComparison.OrdinalIgnoreCase))
        {
            options = ReadOptions(args);
            return WorkPhase.Waiting;
        }
        return WorkPhase.Working;
    }

    private string ReadOptions(object value)
    {
        var text = value as string;
        if (text != null && text.Length < 24000)
        {
            try { value = json.DeserializeObject(text); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        var root = Map(value);
        var questions = Get(root, "questions") as object[];
        var opts = Get(root, "options") as object[];
        if (opts == null && questions != null && questions.Length > 0)
            opts = Get(Map(questions[0]), "options") as object[];
        if (opts == null) return null;
        string[] labels = opts.Select(o => o as string ?? Text(Map(o), "label"))
            .Select(label => new string(label.Where(c => !Char.IsControl(c)).Take(32).ToArray()).Trim())
            .Where(label => label.Length != 0).Take(4).ToArray();
        return labels.Length > 0 ? String.Join(" / ", labels) : null;
    }

    private static IEnumerable<string> ZstdLines(byte[] data)
    {
        // The DSH session log appends one compressed frame at a time.
        byte[] output = new byte[128 * 1024];
        for (int at = data.Length - 5; at >= 0; at--)
        {
            if (data[at] != 0x28 || data[at+1] != 0xB5 || data[at+2] != 0x2F || data[at+3] != 0xFD)
            {
                continue;
            }
            string block = Inflate(data, output, at);
            if (block == null) continue;
            foreach (var line in block.Split('\n').Reverse()) yield return line;
        }
    }

    private static unsafe string Inflate(byte[] source, byte[] output, int offset)
    {
        fixed (byte* inPtr = &source[offset], outPtr = output)
        {
            UIntPtr length = FindFrame(inPtr, (UIntPtr)(uint)(source.Length - offset));
            if (IsError(length) != 0) return null;
            UIntPtr read = Decompress(outPtr, (UIntPtr)(uint)output.Length, inPtr, length);
            if (IsError(read) != 0) return null;
            return Encoding.UTF8.GetString(output, 0, checked((int)read.ToUInt64()));
        }
    }

    [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "ZSTD_findFrameCompressedSize")]
    private static extern unsafe UIntPtr FindFrame(byte* input, UIntPtr count);
    [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "ZSTD_decompress")]
    private static extern unsafe UIntPtr Decompress(byte* output, UIntPtr capacity, byte* input, UIntPtr count);
    [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "ZSTD_isError")]
    private static extern uint IsError(UIntPtr value);

    internal void VerifyFormats()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{\"type\":\"response_item\",\"timestamp\":\"2026-12-06T12:00:00Z\"," +
                "\"payload\":{\"type\":\"function_call\",\"name\":\"request_user_input\",\"arguments\":" +
                "{\"questions\":[{\"options\":[{\"label\":\"继续\"},{\"label\":\"暂缓\"}]}]}}}\n");
            var codex = ReadTail(file, "Codex");
            if (codex == null || codex.Phase != WorkPhase.Waiting || codex.Options != "继续 / 暂缓")
                throw new InvalidDataException("Codex approval adapter failed.");
            File.WriteAllText(file, "{\"type\":\"function_call\",\"timestamp\":\"2026-12-06T12:00:00Z\",\"name\":\"Bash\"}\n");
            var buddy = ReadTail(file, "WorkBuddy");
            if (buddy == null || buddy.Phase != WorkPhase.Working)
                throw new InvalidDataException("WorkBuddy adapter failed.");
            File.WriteAllBytes(file, Convert.FromBase64String(
                "KLUv/SBNaQIAeyJ0eXBlIjogImFwcHJvdmFsL2Fza2VkIiwgInRpbWUiOiAxNzk2NTE4ODAwMDAwLCAiZGF0YSI6IHsiaWQiOiAiZml4dHVyZSJ9fQo="));
            var dsh = ReadTail(file, "DSH");
            if (dsh == null || dsh.Phase != WorkPhase.Waiting)
                throw new InvalidDataException("DSH compressed approval adapter failed.");
        }
        finally { File.Delete(file); }
    }

    public void Dispose()
    {
        timer.Dispose();
        foreach (var watcher in watchers) watcher.Dispose();
    }
}
