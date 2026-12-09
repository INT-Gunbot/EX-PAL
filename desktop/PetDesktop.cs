using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class PetDesktopAction
{
    internal readonly string Description;
    private readonly Func<string> execute;

    internal PetDesktopAction(string description, Func<string> execute)
    {
        Description = description;
        this.execute = execute;
    }

    internal string Execute()
    {
        try { return execute(); }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                  ex is InvalidOperationException || ex is ArgumentException || ex is COMException ||
                  ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)) throw;
            return "Windows 无法完成这项操作，请检查目标是否可用。";
        }
    }
}

internal static class PetDesktop
{
    private static readonly Dictionary<string, string> apps = new Dictionary<string, string>
    {
        { "notepad", "记事本" }, { "calculator", "计算器" }, { "paint", "画图" },
        { "browser", "浏览器" }, { "desktop", "桌面" }, { "documents", "文档" },
        { "downloads", "下载文件夹" }, { "notes", "帕尔笔记" }
    };
    // Common sites, so "浏览器打开哔哩哔哩" lands on the site itself instead of a search page.
    private static readonly Dictionary<string, string> sites = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "哔哩哔哩", "https://www.bilibili.com/" }, { "b站", "https://www.bilibili.com/" },
        { "bilibili", "https://www.bilibili.com/" }, { "youtube", "https://www.youtube.com/" },
        { "油管", "https://www.youtube.com/" }, { "谷歌", "https://www.google.com/" },
        { "google", "https://www.google.com/" }, { "百度", "https://www.baidu.com/" },
        { "bing", "https://cn.bing.com/" }, { "必应", "https://cn.bing.com/" },
        { "知乎", "https://www.zhihu.com/" }, { "微博", "https://weibo.com/" },
        { "github", "https://github.com/" }, { "淘宝", "https://www.taobao.com/" },
        { "京东", "https://www.jd.com/" }, { "小红书", "https://www.xiaohongshu.com/" },
        { "抖音", "https://www.douyin.com/" }, { "网易云音乐", "https://music.163.com/" },
        { "贴吧", "https://tieba.baidu.com/" }, { "豆瓣", "https://www.douban.com/" },
        { "维基百科", "https://zh.wikipedia.org/" }
    };
    private static readonly Guid downloadsId = new Guid("374DE290-123F-4565-9164-39C4925E467B");
    internal const string FilePickerFilter =
        "文档、图片和媒体|*.pdf;*.txt;*.md;*.csv;*.docx;*.xlsx;*.pptx;*.odt;*.ods;*.odp;*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp;*.mp3;*.wav;*.flac;*.m4a;*.mp4;*.mkv;*.webm;*.mov;*.zip;*.7z;*.blend";
    private static readonly HashSet<string> fileExtensions = new HashSet<string>(
        FilePickerFilter.Split('|')[1].Split(';').Select(pattern => pattern.Substring(1)), StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> commandHosts = new HashSet<string>(new[]
        { "cmd.exe", "powershell.exe", "pwsh.exe", "wt.exe", "bash.exe", "wsl.exe", "mshta.exe",
          "rundll32.exe", "regsvr32.exe", "wscript.exe", "cscript.exe", "regedit.exe" }, StringComparer.OrdinalIgnoreCase);
    internal static string[] Targets { get { return apps.Keys.ToArray(); } }

    internal static PetDesktopAction Direct(string message)
    {
        string error;
        return Direct(message, out error);
    }

    internal static PetDesktopAction Direct(string message, out string error)
    {
        error = null;
        string question = message.Trim().TrimEnd('。', '！', '!', '？', '?');
        var web = BrowserAction(message);
        if (web != null) return web;
        foreach (var app in apps)
        {
            if (question == "打开" + app.Value || question == "帮我打开" + app.Value)
                return OpenAction(app.Key);
        }
        if (question == "打开下载" || question == "帮我打开下载") return OpenAction("downloads");
        if (message.StartsWith("/笔记 ", StringComparison.Ordinal))
        {
            int separator = message.IndexOf('|', 4);
            if (separator > 0)
                return NoteAction(message.Substring(4, separator - 4).Trim(),
                    message.Substring(separator + 1).Trim(), NotesDirectory);
        }
        string target = question.StartsWith("帮我打开", StringComparison.Ordinal) ? question.Substring(4).Trim()
            : question.StartsWith("打开", StringComparison.Ordinal) ? question.Substring(2).Trim() : null;
        if (target != null)
        {
            foreach (string kind in new[] { "网页", "网站", "网址", "链接" })
            {
                if (!target.StartsWith(kind, StringComparison.Ordinal)) continue;
                return WebPageAction(WebAddress(target.Substring(kind.Length)));
            }
        }
        if (String.IsNullOrEmpty(target)) return null;
        if (target.StartsWith("文件", StringComparison.Ordinal))
        {
            target = target.Substring(2).TrimStart(' ', '：', ':');
            return FindDocument(target, out error);
        }
        string unquoted = Unquote(target);
        if (!target.Contains("://") && (target.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 ||
            unquoted.IndexOfAny(Path.GetInvalidPathChars()) < 0 &&
            fileExtensions.Contains(Path.GetExtension(unquoted) ?? "")))
            return FindDocument(target, out error);
        bool namedApp = target.StartsWith("应用", StringComparison.Ordinal);
        if (namedApp) target = target.Substring(2).TrimStart(' ', '：', ':');
        if (target.Length <= 90 && target.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        {
            var application = InstalledApp(target, out error);
            if (application != null || namedApp || (NormalizeApp(target) == "QQ音乐" || NormalizeApp(target) == "网易云音乐")) return application;
            error = null;
        }
        string directTarget = Unquote(target);
        Uri address = WebUrl(directTarget);
        if (address != null) return WebPageAction(address.AbsoluteUri);
        string site;
        if (sites.TryGetValue(directTarget, out site)) return WebPageAction(site);
        if (LooksLikeDomain(directTarget)) return WebPageAction("https://" + directTarget);
        return null;
    }

    internal static PetDesktopAction Parse(PetChatProtocol.ToolCall call)
    {
        if (String.IsNullOrEmpty(call.Arguments) || call.Arguments.Length > 12000) return null;
        Dictionary<string, object> fields;
        try { fields = new JavaScriptSerializer().DeserializeObject(call.Arguments) as Dictionary<string, object>; }
        catch (ArgumentException) { return null; }
        if (fields == null) return null;
        object target, title, content, name;
        if (call.Name == "open_windows_target" && fields.Count == 1 && fields.TryGetValue("target", out target))
            return OpenAction(target as string);
        if (call.Name == "save_pal_note" && fields.Count == 2 && fields.TryGetValue("title", out title) &&
            fields.TryGetValue("content", out content))
            return NoteAction(title as string, content as string, NotesDirectory);
        string ignored;
        if (call.Name == "open_installed_app" && fields.Count == 1 && fields.TryGetValue("name", out name))
            return InstalledApp(name as string, out ignored);
        return null;
    }

    internal static bool IsCloudMusicRequest(string message)
    {
        string request = message.Trim().TrimEnd('。', '！', '!', '？', '?');
        return request == "打开网易云" || request == "打开网易云音乐" ||
            request == "帮我打开网易云" || request == "帮我打开网易云音乐";
    }

    private static string NormalizeApp(string name)
    {
        string trimmed = String.Concat((name ?? "").Where(c => !Char.IsWhiteSpace(c))).ToUpperInvariant();
        if (trimmed == "网易云" || trimmed == "CLOUDMUSIC") return "网易云音乐";
        return trimmed == "扣扣音乐" || trimmed == "企鹅音乐" ? "QQ音乐" : trimmed;
    }

    private static bool IsLaunchableApp(string id)
    {
        return !String.IsNullOrEmpty(id) && id.Length <= 512 &&
            !commandHosts.Contains(Path.GetFileName(id)) &&
            id.IndexOf("WindowsTerminal", StringComparison.OrdinalIgnoreCase) < 0 &&
            id.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) < 0;
    }

    private static T WithApp<T>(string name, string id, Func<dynamic, string, string, T> use)
    {
        object shell = null, folder = null, items = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
            folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
            if (folder == null) return default(T);
            items = ((dynamic)folder).Items();
            if (items == null) return default(T);
            string key = NormalizeApp(name);
            int count = ((dynamic)items).Count;
            for (int i = 0; i < count; i++)
            {
                object item = ((dynamic)items).Item(i);
                try
                {
                    if (item == null) continue;
                    string label = ((dynamic)item).Name;
                    if (NormalizeApp(label) != key) continue;
                    string appId = ((dynamic)item).Path;
                    if ((id == null || appId == id) && IsLaunchableApp(appId))
                        return use(item, label, appId);
                }
                finally { ReleaseShell(item); }
            }
            return default(T);
        }
        finally
        {
            ReleaseShell(items);
            ReleaseShell(folder);
            ReleaseShell(shell);
        }
    }

    private static void ReleaseShell(object item)
    {
        if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
    }

    private static readonly Dictionary<string, DateTime> lastPlayerLaunch =
        new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

    private static string PlayerExecutable(string id, string processName)
    {
        const string programFiles = "{6D809377-6AF0-444B-8957-A3773F02200E}";
        const string programFilesX86 = "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}";
        if (String.IsNullOrWhiteSpace(id) || !String.Equals(Path.GetFileName(id), processName + ".exe", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var folder in new[] {
            new KeyValuePair<string, Environment.SpecialFolder>(programFiles, Environment.SpecialFolder.ProgramFiles),
            new KeyValuePair<string, Environment.SpecialFolder>(programFilesX86, Environment.SpecialFolder.ProgramFilesX86) })
        {
            string prefix = folder.Key + "\\";
            if (!id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            string relative = id.Substring(prefix.Length);
            if (Path.IsPathRooted(relative) || relative.Split('\\').Contains("..")) return null;
            string path = Path.Combine(Environment.GetFolderPath(folder.Value), relative);
            return File.Exists(path) ? path : null;
        }
        return null;
    }

    internal static PetDesktopAction InstalledApp(string name, out string error)
    {
        error = "开始菜单里找不到这个应用。请使用应用在开始菜单里的完整名称。";
        if (String.IsNullOrWhiteSpace(name) || name.Length > 90 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Any(Char.IsControl)) return null;
        try
        {
            return WithApp<PetDesktopAction>(name, null, (item, label, id) => new PetDesktopAction("打开应用「" + label + "」？", () =>
                WithApp<string>(label, id, (current, currentName, currentId) =>
                {
                    string player = NormalizeApp(currentName);
                    string processName = player == "网易云音乐" ? "cloudmusic" : player == "QQ音乐" ? "QQMusic" : null;
                    if (processName != null)
                    {
                        var running = Process.GetProcessesByName(processName);
                        try
                        {
                            if (running.Length != 0) return currentName + "已在运行。若窗口未显示，请查看系统托盘。";
                        }
                        finally { foreach (var process in running) process.Dispose(); }
                        DateTime previous;
                        if (lastPlayerLaunch.TryGetValue(processName, out previous) &&
                            DateTime.UtcNow - previous < TimeSpan.FromSeconds(15))
                            return "刚提交过启动请求，请等" + currentName + "打开。";
                        string executable = PlayerExecutable(currentId, processName);
                        if (executable == null) current.InvokeVerb();
                        else using (Process.Start(new ProcessStartInfo(executable) {
                            UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(executable)
                        })) { }
                        lastPlayerLaunch[processName] = DateTime.UtcNow;
                        return "已请求启动" + currentName + "。";
                    }
                    current.InvokeVerb();
                    return "已打开" + currentName + "。";
                }) ?? "找不到刚才确认的应用，请重试。"));
        }
        catch (Exception ex)
        {
            if (!(ex is COMException || ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)) throw;
            error = "Windows 暂时无法读取开始菜单应用。";
            return null;
        }
    }

    private static string Unquote(string value)
    {
        return value.Trim().Trim('"', '“', '”', '「', '」');
    }

    private static PetDesktopAction FindDocument(string input, out string error)
    {
        error = "请说出文件名，或输入完整路径；也可以右键帕尔选择「打开文件…」。";
        string target = Unquote(input);
        if (String.IsNullOrWhiteSpace(target) || target.Length > 2048) return null;
        if (target.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
        if (Path.IsPathRooted(target) || target.Contains(":") || target.Contains("\\") || target.Contains("/"))
            return LocalFile(target, out error);

        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Downloads() };
        var matches = new List<string>();
        foreach (string folder in roots.Where(path => !String.IsNullOrEmpty(path) && Directory.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                foreach (string path in Directory.EnumerateFiles(folder))
                    if (fileExtensions.Contains(Path.GetExtension(path)) &&
                        (String.Equals(Path.GetFileName(path), target, StringComparison.OrdinalIgnoreCase) ||
                         String.Equals(Path.GetFileNameWithoutExtension(path), target, StringComparison.OrdinalIgnoreCase)))
                        matches.Add(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (matches.Count == 1) return LocalFile(matches[0], out error);
        error = matches.Count > 1 ? "找到了同名文件，请用完整路径或右键选择文件。"
            : "在桌面、文档和下载的顶层没有找到这个文件。可输入完整路径或右键选择文件。";
        return null;
    }

    internal static PetDesktopAction LocalFile(string input, out string error)
    {
        error = "请选择存在的本地文档、图片、音视频、压缩包或 Blender 文件。";
        string path = Unquote(input);
        if (path.Length < 4 || path.Length > 2048 || path[1] != ':' ||
            (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0 ||
            !Char.IsLetter(path[0]) || path.Any(Char.IsControl)) return null;
        try
        {
            path = Path.GetFullPath(path);
            var drive = new DriveInfo(Path.GetPathRoot(path));
            if (drive.DriveType == DriveType.Network || !File.Exists(path) ||
                !fileExtensions.Contains(Path.GetExtension(path))) return null;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is ArgumentException || ex is NotSupportedException || ex is UnauthorizedAccessException)) throw;
            return null;
        }
        string selected = path;
        return new PetDesktopAction("打开文件？\n" + selected, () =>
        {
            if (!File.Exists(selected)) return "文件已经移动或删除。";
            Launch(selected);
            return "已打开「" + Path.GetFileName(selected) + "」。";
        });
    }

    private static bool LooksLikeDomain(string value)
    {
        return Regex.IsMatch(value ?? "", @"^[A-Za-z0-9][A-Za-z0-9.-]*\.[A-Za-z]{2,}(/[^\s]*)?$");
    }

    private static PetDesktopAction WebPageAction(string url)
    {
        Uri address = WebUrl(url);
        if (address == null) return null;
        string shown = address.AbsoluteUri;
        return new PetDesktopAction("打开网页？\n" + shown, () =>
        {
            Launch(shown);
            return "已打开 " + address.Host + "。";
        });
    }

    private static PetDesktopAction BrowserAction(string message)
    {
        string text = (message ?? "").Trim();
        string remainder = null;
        foreach (string lead in new[] { "用浏览器", "在浏览器里", "在浏览器中", "浏览器" })
        {
            if (!text.StartsWith(lead, StringComparison.Ordinal)) continue;
            remainder = text.Substring(lead.Length).Trim().TrimStart('在', '里', '中', ' ', '，', ',', '：', ':');
            break;
        }
        if (remainder == null) return null;
        foreach (string verb in new[] { "帮我打开", "帮我访问", "打开一下", "打开", "访问", "进去", "看看", "看一下", "逛一逛", "搜索一下", "搜索", "搜一下" })
        {
            if (!remainder.StartsWith(verb, StringComparison.Ordinal)) continue;
            remainder = remainder.Substring(verb.Length).Trim();
            break;
        }
        return WebPageAction(WebAddress(remainder));
    }

    private static string WebAddress(string target)
    {
        string value = (target ?? "").Trim().TrimEnd('。', '！', '!', '？', '?').Trim();
        if (value.Length == 0) return "https://cn.bing.com/";
        Uri uri = WebUrl(value);
        if (uri != null) return uri.AbsoluteUri;
        if (value.IndexOf("://", StringComparison.Ordinal) >= 0) return null;
        string site;
        if (sites.TryGetValue(value, out site)) return site;
        foreach (var pair in sites)
            if (pair.Key.Length >= 2 && value.IndexOf(pair.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                return pair.Value;
        if (LooksLikeDomain(value)) return "https://" + value;
        return "https://cn.bing.com/search?q=" + Uri.EscapeDataString(value);
    }

    private static PetDesktopAction OpenAction(string target)
    {
        string label;
        if (target == null || !apps.TryGetValue(target, out label)) return null;
        return new PetDesktopAction("打开" + label + "？", () =>
        {
            string path;
            switch (target)
            {
                case "notepad": path = Path.Combine(Environment.SystemDirectory, "notepad.exe"); break;
                case "calculator": path = Path.Combine(Environment.SystemDirectory, "calc.exe"); break;
                case "paint": path = Path.Combine(Environment.SystemDirectory, "mspaint.exe"); break;
                case "browser": path = "https://www.bing.com/"; break;
                case "desktop": path = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); break;
                case "documents": path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); break;
                case "downloads": path = Downloads(); break;
                case "notes":
                    path = NotesDirectory();
                    Directory.CreateDirectory(path);
                    break;
                default: throw new InvalidOperationException();
            }
            if (String.IsNullOrWhiteSpace(path)) throw new DirectoryNotFoundException();
            Launch(path);
            return "已打开" + label + "。";
        });
    }

    internal static Uri WebUrl(string value)
    {
        Uri uri;
        return !String.IsNullOrEmpty(value) && value.Length <= 2048 &&
            Uri.TryCreate(value, UriKind.Absolute, out uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
            uri.UserInfo.Length == 0 && uri.HostNameType != UriHostNameType.Unknown
            ? uri : null;
    }

    internal static void Launch(string path)
    {
        using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
    }

    private static string Downloads()
    {
        IntPtr path;
        Guid folder = downloadsId;
        int result = SHGetKnownFolderPath(ref folder, 0, IntPtr.Zero, out path);
        try { return result == 0 ? Marshal.PtrToStringUni(path) : null; }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string NotesDirectory()
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (String.IsNullOrEmpty(desktop)) throw new DirectoryNotFoundException();
        return Path.Combine(desktop, "帕尔笔记");
    }

    private static PetDesktopAction NoteAction(string title, string content, Func<string> directory)
    {
        if (String.IsNullOrWhiteSpace(title) || String.IsNullOrWhiteSpace(content) ||
            title.Length > 48 || content.Length > 4000 ||
            title.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            title.Any(c => Char.IsControl(c) || Char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
            return null;
        title = title.Trim().TrimEnd('.');
        if (title.Length == 0) return null;
        string preview = content.Length > 90 ? content.Substring(0, 90) + "…" : content;
        return new PetDesktopAction("保存笔记「" + title + "」到桌面的「帕尔笔记」？\n" + preview, () =>
        {
            string folder = directory();
            Directory.CreateDirectory(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The notes directory points to another location.");
            string name = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + title + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt";
            using (var stream = new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(true)))
                writer.Write(content);
            return "已保存到桌面 → 帕尔笔记 → " + name;
        });
    }

    internal static void Verify()
    {
        var invalid = new PetChatProtocol.ToolCall { Name = "open_windows_target", Arguments = "{\"target\":\"cmd.exe\"}" };
        if (Parse(invalid) != null || WebUrl("file:///C:/test") != null ||
            WebUrl("https://user@example.com/") != null || Direct("打开计算器") == null ||
            NoteAction("../outside", "测试", () => Path.GetTempPath()) != null)
            throw new InvalidDataException("Desktop tool allowlist failed.");

        string path = Path.Combine(Path.GetTempPath(), "ex-pal-note-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var note = NoteAction("测试", "第一行\n第二行", () => path);
            if (Directory.Exists(path)) throw new InvalidDataException("Note ran before confirmation.");
            if (!note.Execute().Contains("已保存") ||
                File.ReadAllText(Directory.GetFiles(path, "*.txt").Single()) != "第一行\n第二行")
                throw new InvalidDataException("Confirmed note was not saved.");
            string error;
            string document = Directory.GetFiles(path, "*.txt").Single();
            if (LocalFile(document, out error) == null ||
                LocalFile(document + ":extra.txt", out error) != null ||
                LocalFile(Environment.SystemDirectory + "\\cmd.exe", out error) != null ||
                Direct("打开文件 Z:\\not-found.pdf", out error) != null || error == null ||
                NormalizeApp("扣扣音乐") != NormalizeApp("Q Q 音乐"))
                throw new InvalidDataException("Local document or named application validation failed.");
        }
        finally
        {
            if (Directory.Exists(path))
            {
                foreach (string file in Directory.GetFiles(path, "*.txt")) File.Delete(file);
                Directory.Delete(path);
            }
        }
    }
}
