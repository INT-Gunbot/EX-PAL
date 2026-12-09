using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Chat backend that drives the WorkBuddy-bundled CodeBuddy CLI in print mode.
/// Uses the user's existing WorkBuddy sign-in and quota; no API key is stored.
/// </summary>
internal static class PetWorkBuddyChat
{
    internal const string DefaultModel = "hy4flash-free";
    internal const string SignInHelp = "WorkBuddy CLI 需要单独授权。请点「登录 CLI」，完成浏览器授权后再测试连接。";

    private static string InstalledCli()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "npm", "node_modules", "@tencent-ai", "codebuddy-code", "bin", "codebuddy");
    }

    internal static string OpenCliLogin()
    {
        string script = InstalledCli();
        string node = NodePath();
        if (!File.Exists(script) || node == null)
            return "请先按 WorkBuddy 官方安装指南安装独立 CLI，再点「登录 CLI」。";
        try
        {
            using (Process.Start(new ProcessStartInfo(node, Quote(script))
                { UseShellExecute = true, WorkingDirectory = Path.GetTempPath() })) { }
            return "请在 CLI 窗口按提示登录，完成后回来测试连接。";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "无法启动 WorkBuddy CLI，请检查安装。";
        }
    }

    private static readonly Regex ActionMark = new Regex(@"<\s*action\s*:\s*([A-Za-z0-9_-]+)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string ScriptPath()
    {
        string overridePath = Environment.GetEnvironmentVariable("EX_PAL_CLI_SCRIPT");
        if (!String.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath)) return overridePath;
        if (File.Exists(InstalledCli())) return InstalledCli();
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "WorkBuddy", "resources", "app.asar.unpacked", "cli", "bin", "codebuddy");
    }

    private static string NodePath()
    {
        string overridePath = Environment.GetEnvironmentVariable("EX_PAL_CLI_NODE");
        if (!String.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath)) return overridePath;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string root = Path.Combine(home, ".workbuddy", "binaries", "node", "versions");
        if (Directory.Exists(root))
        {
            var candidates = Directory.GetDirectories(root)
                .OrderByDescending(dir => Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)
                .Select(dir => Path.Combine(dir, "node.exe"))
                .Where(File.Exists).ToList();
            if (candidates.Count != 0) return candidates[0];
        }
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string fallback = Path.Combine(programFiles, "nodejs", "node.exe");
        return File.Exists(fallback) ? fallback : null;
    }

    internal static bool Available(out string error)
    {
        string node = NodePath();
        string script = ScriptPath();
        if (node == null || !File.Exists(script))
        {
            error = "未找到 WorkBuddy 自带的 CLI，请确认 WorkBuddy 已安装。";
            return false;
        }
        error = null;
        return true;
    }

    private static string Quote(string value)
    {
        if (value == null) value = "";
        var text = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '"')
            {
                text.Append('\\', slashes * 2 + 1);
                text.Append('"');
            }
            else
            {
                text.Append('\\', slashes);
                text.Append(c);
            }
            slashes = 0;
        }
        text.Append('\\', slashes * 2);
        return text.Append('"').ToString();
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally { listener.Stop(); }
    }

    private static string HistoryText(IEnumerable<Dictionary<string, string>> history)
    {
        var lines = new StringBuilder();
        foreach (var item in history)
        {
            string role, content;
            if (item == null || !item.TryGetValue("role", out role) || !item.TryGetValue("content", out content)) continue;
            lines.Append(role == "user" ? "用户：" : "帕尔：").Append(content).Append('\n');
        }
        return lines.ToString();
    }

    /// <summary>
    /// Runs one non-interactive CLI turn. Returns the bubble text; action markers
    /// are stripped and forwarded to playAction. This method blocks: call it from a worker task.
    /// </summary>
    internal static string Reply(string question, IEnumerable<Dictionary<string, string>> history,
        string persona, string model, Action<string> playAction, out string error, int timeoutMs = 120000)
    {
        error = null;
        string node = NodePath(), script = ScriptPath();
        if (node == null || !File.Exists(script))
        {
            error = "未找到 WorkBuddy 自带的 CLI，请确认 WorkBuddy 已安装。";
            return null;
        }
        if (String.IsNullOrWhiteSpace(model)) model = DefaultModel;
        if (String.IsNullOrWhiteSpace(persona)) persona = PetChatProtocol.DefaultPersona;

        string workDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EX-PAL", "chatbridge");
        try { Directory.CreateDirectory(workDir); }
        catch (IOException) { workDir = Path.GetTempPath(); }
        string systemFile = Path.Combine(workDir, "system.txt");

        var actions = PetApp.Labels.Where(pair => pair.Key != "music" && pair.Key != "idle")
            .Select(pair => pair.Key + "=" + pair.Value).ToArray();
        var instructions = new StringBuilder();
        instructions.Append(persona.Trim()).Append('\n');
        instructions.Append("回复会显示在桌宠气泡里并可能被朗读，通常控制在 80 字以内，少用 Markdown。\n");
        instructions.Append("仅当用户明确要求播放桌宠动作时，在回复最后一行写 <action:动作ID>。");
        instructions.Append("可选动作：").Append(String.Join("；", actions)).Append('。');
        try { File.WriteAllText(systemFile, instructions.ToString(), new UTF8Encoding(false)); }
        catch (IOException) { error = "无法写入临时人设文件。"; return null; }

        var prompt = new StringBuilder();
        string past = HistoryText(history);
        if (past.Length != 0) prompt.Append("以下是之前的对话，请接着回复最后一句：\n").Append(past);
        prompt.Append("用户：").Append(question);

        string id = "expal-pet-" + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);
        string args = Quote(script) + " -p --port " + FreePort().ToString(CultureInfo.InvariantCulture) +
            " --session-id " + Quote(id) + " --no-session-persistence --model " + Quote(model) +
            " --tools \"\" --system-prompt-file " + Quote(systemFile) + " " + Quote(prompt.ToString());

        var start = new ProcessStartInfo
        {
            FileName = node,
            Arguments = args,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.StandardOutputEncoding = Encoding.UTF8;
        start.StandardErrorEncoding = Encoding.UTF8;
        // A pet launched from Explorer has a clean environment. When launched from a
        // WorkBuddy terminal, inherited session variables can collide with the CLI daemon.
        foreach (string key in start.Environment.Keys.Cast<string>()
            .Where(k => k.StartsWith("CODEBUDDY_", StringComparison.Ordinal) ||
                        k.StartsWith("WORKBUDDY_", StringComparison.Ordinal)).ToList())
            start.Environment.Remove(key);
        // This build only ships the lite-wb bundle. Without this switch the CLI tries
        // to load a missing dist/codebuddy module and exits before reading any input.
        if (script.IndexOf("app.asar.unpacked", StringComparison.OrdinalIgnoreCase) >= 0)
            start.Environment["CODEBUDDY_FORCE_LITE_WB_BUNDLE"] = "1";

        string stdout = "", stderr = "";
        try
        {
            using (var process = new Process { StartInfo = start })
            {
                if (!process.Start()) { error = "无法启动 WorkBuddy CLI。"; return null; }
                var outTask = process.StandardOutput.ReadToEndAsync();
                var errTask = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    error = "WorkBuddy 回复超时，请重试。";
                    return null;
                }
                stdout = outTask.Result ?? "";
                stderr = errTask.Result ?? "";
                if ((stdout + stderr).IndexOf("Authentication required", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    error = SignInHelp;
                    return null;
                }
                if (process.ExitCode != 0 && String.IsNullOrWhiteSpace(stdout))
                {
                    error = "WorkBuddy CLI 退出码 " + process.ExitCode + "。";
                    return null;
                }
            }
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)) throw;
            error = "无法运行 WorkBuddy CLI：" + ex.Message;
            return null;
        }

        string combined = stdout + "\n" + stderr;
        if (combined.IndexOf("EADDRINUSE", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            error = "CLI 本地端口被占用，请稍后重试。";
            return null;
        }

        string text = String.Join("\n", stdout.Split('\n')
            .Where(line => line.IndexOf("fetch config failed", StringComparison.OrdinalIgnoreCase) < 0 &&
                           line.IndexOf("at file:///", StringComparison.Ordinal) < 0)
            .Select(line => line.TrimEnd('\r'))).Trim();
        if (text.Length == 0) { error = "WorkBuddy 这次没有返回文字，请重试。"; return null; }

        string action = null;
        Match mark = ActionMark.Match(text);
        if (mark.Success)
        {
            string candidate = mark.Groups[1].Value;
            if (candidate != "music" && candidate != "idle" && PetApp.Labels.ContainsKey(candidate)) action = candidate;
            text = ActionMark.Replace(text, "").Trim();
        }
        if (action != null && playAction != null) playAction(action);
        if (text.Length == 0) text = "好呀。";
        return text;
    }

    internal static void Verify()
    {
        string error;
        Available(out error);
        string sample = "好的，我来陪你。<action:wave>";
        var mark = ActionMark.Match(sample);
        if (!mark.Success || mark.Groups[1].Value != "wave" ||
            ActionMark.Replace(sample, "").Trim() != "好的，我来陪你。")
            throw new InvalidDataException("WorkBuddy action marker parsing failed.");
        if (Quote("a\"b\\c") != "\"a\\\"b\\c\"")
            throw new InvalidDataException("WorkBuddy CLI argument quoting failed.");
    }
}
