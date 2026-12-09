using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Speech.Synthesis;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

public sealed class PalPreferences
{
    private static readonly string file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EX-PAL", "preferences.bin");

    public string ApiKey { get; set; }
    public string ScheduledTasks { get; set; }
    public bool UseWorkBuddyChat { get; set; }
    public string WorkBuddyModel { get; set; }
    public bool UseAgentChat { get; set; }
    public string AgentWorkspace { get; set; }
    public bool QuickAgent { get; set; }
    public bool QuickAgentVoice { get; set; }
    public bool UseCompatibleChat { get; set; }
    public string CompatibleEndpoint { get; set; }
    public string CompatibleModel { get; set; }
    public string CompatibleKey { get; set; }
    public bool ChatTools { get; set; }
    public bool WebSearch { get; set; }
    public string BraveSearchKey { get; set; }
    public bool DesktopActions { get; set; }
    public bool DesktopWithoutConfirmation { get; set; }
    public string PersonaPrompt { get; set; }
    public bool ReadReplies { get; set; }
    public bool VoiceAutoSend { get; set; }
    public string VoiceName { get; set; }
    public int VoiceRate { get; set; }
    public bool AutoActions { get; set; }
    public bool FollowWork { get; set; }
    public bool FollowMusic { get; set; }
    public bool FollowGames { get; set; }
    public bool FollowVideo { get; set; }
    public string ExtraGames { get; set; }
    public double Size { get; set; }
    public double Angle { get; set; }
    public Dictionary<string, string> WorkMotions { get; set; }

    internal static readonly string[] WorkPhases = { "Thinking", "Working", "Waiting", "Done", "Failed" };
    internal static readonly string[] WorkLabels = { "思考", "工作中", "等待确认", "完成", "出错" };
    private static readonly string[] WorkDefaults = { "curious", "shimmy", "peek", "cheer", "surprise" };

    public PalPreferences()
    {
        ApiKey = "";
        WorkBuddyModel = PetWorkBuddyChat.DefaultModel;
        AgentWorkspace = "";
        QuickAgent = true;
        QuickAgentVoice = true;
        CompatibleEndpoint = "https://tokenhub.tencentmaas.com/plan/v3/chat/completions";
        ReadReplies = true;
        AutoActions = true;
        FollowWork = true;
        FollowMusic = true;
        FollowGames = true;
        FollowVideo = true;
        WorkMotions = new Dictionary<string, string>();
        Size = 260;
    }

    public string MotionFor(string phase)
    {
        string chosen;
        if (WorkMotions != null && WorkMotions.TryGetValue(phase, out chosen) && chosen != null && chosen != "music" &&
            PetApp.Labels.ContainsKey(chosen))
            return chosen;
        int index = Array.IndexOf(WorkPhases, phase);
        return index < 0 ? "idle" : WorkDefaults[index];
    }

    public static PalPreferences Load()
    {
        try
        {
            if (File.Exists(file))
            {
                byte[] secret = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                return new JavaScriptSerializer().Deserialize<PalPreferences>(Encoding.UTF8.GetString(secret))
                    ?? new PalPreferences();
            }
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is CryptographicException || ex is ArgumentException ||
                  ex is InvalidOperationException || ex is UnauthorizedAccessException)) throw;
        }
        return new PalPreferences { ApiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? "" };
    }

    internal void Save()
    {
        byte[] json = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(this));
        byte[] secret = ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(staging, secret);
            if (File.Exists(file)) File.Replace(staging, file, null);
            else File.Move(staging, file);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}

public sealed class PetSettings : Window
{
    private const string runPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string runName = "EX-PAL";

    internal static bool HasStartup()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(runPath))
            return key != null && key.GetValue(runName) is string;
    }

    private static void SetStartup(bool enable)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(runPath))
        {
            if (enable)
                key.SetValue(runName, "\"" + System.Reflection.Assembly.GetEntryAssembly().Location + "\"", RegistryValueKind.String);
            else key.DeleteValue(runName, false);
        }
    }

    public PetSettings(Window owner, PalPreferences preferences, double size, double angle, Action<int> moveMouth)
    {
        Owner = owner;
        Title = "EX-PAL 设置";
        Width = Math.Min(670, SystemParameters.WorkArea.Width - 32);
        Height = Math.Min(570, SystemParameters.WorkArea.Height - 44);
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Background = PalColors.Background;
        Foreground = PalColors.Text;
        var layout = new DockPanel { Margin = new Thickness(16) };
        Content = layout;
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        var navigation = new ListBox { Width = 125, Margin = new Thickness(0, 0, 12, 0),
            Background = PalColors.Panel, BorderBrush = PalColors.Line, Foreground = PalColors.Text,
            Padding = new Thickness(5), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetName(navigation, "设置分类");
        DockPanel.SetDock(navigation, Dock.Left);
        layout.Children.Add(navigation);
        var page = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        layout.Children.Add(page);
        var panels = new List<StackPanel>();
        var generalPage = AddPage(navigation, panels, "桌宠与外观");
        var panel = AddPage(navigation, panels, "对话与模型");
        var voicePage = AddPage(navigation, panels, "语音");
        var webPage = AddPage(navigation, panels, "联网搜索");
        var integrationsPage = AddPage(navigation, panels, "联动与动作");
        var schedulePage = AddPage(navigation, panels, "定时任务");
        schedulePage.Children.Add(new TextBlock
        {
            Text = "帕尔运行时，每天到点把事务交给当前对话后端。左侧填写时间，右侧填写任务。",
            Foreground = PalColors.Muted, TextWrapping = TextWrapping.Wrap
        });
        var scheduleRows = new StackPanel();
        var scheduledEntries = new List<Tuple<ComboBox, ComboBox, TextBox>>();
        schedulePage.Children.Add(scheduleRows);
        Func<TimeSpan, string, TextBox> addScheduledEntry = (time, text) =>
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var hour = ScheduleTimePicker(24, time.Hours, "小时");
            var minute = ScheduleTimePicker(60, time.Minutes, "分钟");
            var task = new TextBox { Text = text, MinWidth = 100, Margin = new Thickness(6, 0, 6, 0) };
            System.Windows.Automation.AutomationProperties.SetName(task, "事务");
            var remove = new Button { Content = "删除", Padding = new Thickness(6, 2, 6, 2) };
            var entry = Tuple.Create(hour, minute, task);
            remove.Click += delegate { scheduledEntries.Remove(entry); scheduleRows.Children.Remove(row); };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(hour);
            row.Children.Add(new TextBlock { Text = ":", VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(3, 0, 3, 0), Foreground = PalColors.Text });
            row.Children.Add(minute);
            row.Children.Add(task);
            scheduledEntries.Add(entry);
            scheduleRows.Children.Add(row);
            return task;
        };
        foreach (var task in PetSchedule.Parse(preferences.ScheduledTasks) ??
            new List<KeyValuePair<TimeSpan, string>>())
            addScheduledEntry(task.Key, task.Value);
        var addTask = new Button { Content = "+ 新增任务", HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 8, 0, 0) };
        addTask.Click += delegate { addScheduledEntry(DateTime.Now.TimeOfDay, "").Focus(); };
        schedulePage.Children.Add(addTask);

        navigation.SelectionChanged += delegate
        {
            if (navigation.SelectedIndex < 0) return;
            page.Content = panels[navigation.SelectedIndex];
            page.ScrollToTop();
        };
        navigation.SelectedIndex = 0;
        var agentChat = Option("用本机 DeepSeek Agent 对话（可读写文件、执行任务，需已装 DeepSeek Harness）",
            preferences.UseAgentChat);
        panel.Children.Add(agentChat);
        var agentPanel = new StackPanel();
        var agentWorkspace = AddChatField(agentPanel, "Agent 工作目录（留空用「文档」）", preferences.AgentWorkspace);
        var quickAgent = Option("Agent 快速模式（DeepSeek Flash · 关闭深度思考）", preferences.QuickAgent);
        agentPanel.Children.Add(quickAgent);
        agentPanel.Children.Add(new TextBlock
        {
            Text = "首次对话自动建立 Agent 会话并在之后沿用；会话记录在 %USERPROFILE%\\.dsh\\sessions，"
                + "对话镜像在 " + PetDeepSeekAgentChat.LogDirectory() + "。",
            Foreground = PalColors.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        });
        panel.Children.Add(agentPanel);
        var workbuddy = Option("用 WorkBuddy 对话（共用登录额度，无需 API 密钥）", preferences.UseWorkBuddyChat);
        panel.Children.Add(workbuddy);
        var buddyPanel = new StackPanel();
        buddyPanel.Children.Add(new TextBlock { Text = "模型 ID（hy4flash-free 免费，其他模型消耗积分）",
            Foreground = PalColors.Muted });
        var buddyModel = AddChatField(buddyPanel, "WorkBuddy 模型 ID",
            String.IsNullOrWhiteSpace(preferences.WorkBuddyModel) ? PetWorkBuddyChat.DefaultModel : preferences.WorkBuddyModel);
        var buddyStatus = new TextBlock
        {
            Text = "首次使用请登录 WorkBuddy CLI。测试连接会用所选模型发送一句简短消息。",
            Foreground = PalColors.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        };
        var buddyButtons = new StackPanel { Orientation = Orientation.Horizontal };
        var openBuddy = new Button { Content = "登录 CLI", Padding = new Thickness(8, 4, 8, 4) };
        var testBuddy = new Button { Content = "测试连接", Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(8, 0, 0, 0) };
        openBuddy.Click += delegate { buddyStatus.Text = PetWorkBuddyChat.OpenCliLogin(); };
        testBuddy.Click += async delegate
        {
            string testModel = buddyModel.Text.Trim();
            if (testModel.Length == 0) { buddyStatus.Text = "请填写 WorkBuddy 模型 ID。"; return; }
            testBuddy.IsEnabled = false;
            buddyStatus.Text = "正在等待 WorkBuddy 回复…";
            try
            {
                buddyStatus.Text = await System.Threading.Tasks.Task.Run(() =>
                {
                    string error;
                    string reply = PetWorkBuddyChat.Reply("只回复 OK。", new Dictionary<string, string>[0], "", testModel, null, out error, 30000);
                    return String.IsNullOrWhiteSpace(reply) ? error ?? "未收到回复，请重试。" : "连接成功，可以保存设置。";
                });
            }
            catch (Exception)
            {
                buddyStatus.Text = "连接测试失败，请确认 WorkBuddy 正在运行后重试。";
            }
            finally { testBuddy.IsEnabled = true; }
        };
        buddyButtons.Children.Add(openBuddy);
        buddyButtons.Children.Add(testBuddy);
        buddyPanel.Children.Add(buddyButtons);
        buddyPanel.Children.Add(buddyStatus);
        panel.Children.Add(buddyPanel);
        var compatible = Option("使用 OpenAI 兼容服务（例如腾讯云 Token Plan）", preferences.UseCompatibleChat);
        panel.Children.Add(compatible);
        var openAi = new StackPanel();
        openAi.Children.Add(new TextBlock { Text = "OpenAI API 密钥", Foreground = PalColors.Muted });
        var key = new PasswordBox { Password = preferences.ApiKey ?? "", MaxLength = 512,
            Background = PalColors.Field, Foreground = PalColors.Text, BorderBrush = PalColors.Line,
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 5, 0, 5) };
        openAi.Children.Add(key);
        panel.Children.Add(openAi);
        var custom = new StackPanel();
        var endpoint = AddChatField(custom, "Chat Completions 完整 HTTPS 地址", preferences.CompatibleEndpoint);
        var model = AddChatField(custom, "模型 ID（填写服务控制台提供的 ID）", preferences.CompatibleModel);
        custom.Children.Add(new TextBlock { Text = "兼容服务 API 密钥", Foreground = PalColors.Muted });
        var compatibleKey = new PasswordBox { Password = preferences.CompatibleKey ?? "", MaxLength = 512,
            Background = PalColors.Field, Foreground = PalColors.Text, BorderBrush = PalColors.Line,
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 5, 0, 5) };
        custom.Children.Add(compatibleKey);
        panel.Children.Add(custom);
        Action updateProvider = () =>
        {
            bool useAgent = agentChat.IsChecked == true;
            bool useBuddy = workbuddy.IsChecked == true;
            bool useCustom = compatible.IsChecked == true;
            agentPanel.Visibility = useAgent ? Visibility.Visible : Visibility.Collapsed;
            buddyPanel.Visibility = useBuddy && !useAgent ? Visibility.Visible : Visibility.Collapsed;
            openAi.Visibility = useAgent || useBuddy || useCustom ? Visibility.Collapsed : Visibility.Visible;
            custom.Visibility = useCustom && !useBuddy && !useAgent ? Visibility.Visible : Visibility.Collapsed;
            compatible.IsEnabled = !useAgent && !useBuddy;
            workbuddy.IsEnabled = !useAgent;
        };
        agentChat.Checked += delegate { updateProvider(); };
        agentChat.Unchecked += delegate { updateProvider(); };
        compatible.Checked += delegate { updateProvider(); };
        compatible.Unchecked += delegate { updateProvider(); };
        workbuddy.Checked += delegate { updateProvider(); };
        workbuddy.Unchecked += delegate { updateProvider(); };
        updateProvider();
        panel.Children.Add(new TextBlock { Text = "每次对话使用一个后端。双选时优先 DeepSeek Agent。要用 WorkBuddy 对话，请先取消勾选 DeepSeek Agent。两者的工作状态可以同时跟随。",
            TextWrapping = TextWrapping.Wrap, Foreground = PalColors.Muted, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(new TextBlock { Text = "密钥由当前 Windows 用户加密保存。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Foreground = PalColors.Muted });
        var tools = Option("允许对话调用帕尔工具（所选模型需支持工具调用）", preferences.ChatTools);
        panel.Children.Add(tools);
        var webSearch = Option("DeepSeek 联网搜索与阅读链接（deepseek-flash）", preferences.WebSearch);
        webPage.Children.Add(webSearch);
        webPage.Children.Add(new TextBlock { Text = "启用 DeepSeek 原生联网需使用官方接口和 deepseek-flash。输入 /搜索 加关键词，可直接搜索。",
            Foreground = PalColors.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        webPage.Children.Add(new TextBlock { Text = "Brave Search API 密钥（可选）", Foreground = PalColors.Text });
        var braveKey = new PasswordBox { Password = preferences.BraveSearchKey ?? "", MaxLength = 512,
            Background = PalColors.Field, Foreground = PalColors.Text, BorderBrush = PalColors.Line,
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 5, 0, 9) };
        System.Windows.Automation.AutomationProperties.SetName(braveKey, "Brave Search API 密钥");
        webPage.Children.Add(braveKey);
        webPage.Children.Add(new TextBlock { Text = "填入密钥后，直接搜索会在气泡中显示最多三条网页结果。没有可用的搜索接口时，会打开浏览器搜索。",
            Foreground = PalColors.Muted, TextWrapping = TextWrapping.Wrap });
        var desktopActions = Option("允许电脑操作", preferences.DesktopActions);
        panel.Children.Add(desktopActions);
        var desktopWithoutConfirmation = Option("免确认执行电脑操作", preferences.DesktopWithoutConfirmation);
        desktopWithoutConfirmation.IsEnabled = desktopActions.IsChecked == true;
        desktopActions.Checked += delegate { desktopWithoutConfirmation.IsEnabled = true; };
        desktopActions.Unchecked += delegate
        {
            desktopWithoutConfirmation.IsChecked = false;
            desktopWithoutConfirmation.IsEnabled = false;
        };
        panel.Children.Add(desktopWithoutConfirmation);
        panel.Children.Add(new TextBlock { Text = "人设提示词", Foreground = PalColors.Cyan,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 5) });
        var persona = new TextBox
        {
            Text = String.IsNullOrWhiteSpace(preferences.PersonaPrompt) ? PetChatProtocol.DefaultPersona : preferences.PersonaPrompt,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 2000,
            Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = PalColors.Field, Foreground = PalColors.Text, CaretBrush = PalColors.Cyan,
            BorderBrush = PalColors.Line, Padding = new Thickness(8, 5, 8, 5)
        };
        System.Windows.Automation.AutomationProperties.SetName(persona, "人设提示词");
        panel.Children.Add(persona);
        panel.Children.Add(new TextBlock { Text = "写下帕尔的身份、性格或说话方式。留空并保存会恢复默认人设。",
            Foreground = PalColors.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 12) });
        var read = new CheckBox { Content = "朗读回复", IsChecked = preferences.ReadReplies,
            Foreground = PalColors.Text, Margin = new Thickness(0, 0, 0, 9) };
        var auto = new CheckBox { Content = "连续待机 30 秒后自动播放一个动作", IsChecked = preferences.AutoActions,
            Foreground = PalColors.Text, Margin = new Thickness(0, 0, 0, 12) };
        var follow = Option("跟随 Codex、WorkBuddy 和 DSH 的工作状态", preferences.FollowWork);
        var music = Option("QQ 音乐或网易云音乐播放时联动", preferences.FollowMusic);
        var games = Option("前台游戏联动", preferences.FollowGames);
        bool priorStartup = HasStartup();
        var startup = Option("登录 Windows 时自动启动 EX-PAL", priorStartup);
        voicePage.Children.Add(read);
        var quickAgentVoice = Option("Agent 优先使用低延迟的 Windows 普通话音色", preferences.QuickAgentVoice);
        voicePage.Children.Add(quickAgentVoice);
        var voiceAutoSend = Option("语音输入结束后自动发送（输入框为空时）", preferences.VoiceAutoSend);
        voicePage.Children.Add(voiceAutoSend);
        var voices = new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>("", PetSpeech.HasReferenceVoice ? "帕尔参考音色（本机）" : "自动（优先普通话）"),
            new KeyValuePair<string, string>(PetSpeech.WindowsDefault, "Windows 自动（优先普通话）")
        };
        var localVoices = new List<KeyValuePair<string, string>>();
        if (PetSpeech.HasPiperHuayan)
            localVoices.Add(new KeyValuePair<string, string>(PetSpeech.PiperHuayan, "华言 · 普通话女声"));
        if (PetSpeech.HasYunxiVoice)
        {
            foreach (var pair in PetSpeech.KokoroMandarinVoices)
            {
                if (pair.Key == 50) continue;
                localVoices.Add(new KeyValuePair<string, string>(PetSpeech.KokoroPrefix + pair.Key, pair.Value + " · 普通话"));
            }
            localVoices.Add(new KeyValuePair<string, string>(PetSpeech.Yunxi, "云希 · 普通话男声（快速）"));
        }
        voices.InsertRange(0, localVoices);
        if (PetSpeech.HasEdgeVoice)
        {
            var online = new List<KeyValuePair<string, string>>();
            if (PetSpeech.HasYunxiVoice)
                online.Add(new KeyValuePair<string, string>(PetSpeech.LocalBilingual,
                    "云扬 · 本机中文 / 庆太 · 在线日语（中日自动，本机优先）"));
            online.Add(new KeyValuePair<string, string>(PetSpeech.EdgeBilingual, "云扬 / 庆太 · 在线男声（中日自动）"));
            online.Add(new KeyValuePair<string, string>(PetSpeech.EdgeKeita, "庆太 · 在线男声（日语）"));
            online.Add(new KeyValuePair<string, string>(PetSpeech.EdgeYunyang, "云扬 · 在线男声（中文）"));
            online.Add(new KeyValuePair<string, string>(PetSpeech.EdgeYunjian, "云健 · 在线男声（中文）"));
            voices.InsertRange(0, online);
        }
        string quickMandarin = PetSpeech.QuickMandarinName;
        if (!String.IsNullOrEmpty(quickMandarin))
            voices.Insert(0, new KeyValuePair<string, string>(PetSpeech.QuickMandarin, quickMandarin + " · 低延迟"));
        VoiceInfo[] installedVoices;
        using (var speaker = new SpeechSynthesizer())
        {
            installedVoices = speaker.GetInstalledVoices().Where(item => item.Enabled)
                .Select(item => item.VoiceInfo).OrderByDescending(item => item.Culture.TwoLetterISOLanguageName == "zh")
                .ToArray();
        }
        voices.AddRange(installedVoices.Select(item =>
            new KeyValuePair<string, string>(item.Name, item.Name + " · " + item.Culture.Name)));
        var voiceRow = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var preview = new Button { Content = "试听", Padding = new Thickness(10, 3, 10, 3),
            Background = PalColors.Panel, Foreground = PalColors.Text, BorderBrush = PalColors.Line,
            Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(preview, Dock.Right);
        voiceRow.Children.Add(preview);
        var voice = new ComboBox { ItemsSource = voices, DisplayMemberPath = "Value", SelectedValuePath = "Key",
            SelectedValue = voices.Any(item => item.Key == preferences.VoiceName) ? preferences.VoiceName : "" };
        System.Windows.Automation.AutomationProperties.SetName(voice, "朗读声音");
        voiceRow.Children.Add(voice);
        voicePage.Children.Add(voiceRow);
        var rate = AddSlider(voicePage, "朗读语速", -4, 4, preferences.VoiceRate, 1, "");
        integrationsPage.Children.Add(auto);
        integrationsPage.Children.Add(follow);
        integrationsPage.Children.Add(music);
        var video = Option("播放视频时吃爆米花", preferences.FollowVideo);
        integrationsPage.Children.Add(video);
        integrationsPage.Children.Add(games);
        var extraGames = AddChatField(integrationsPage, "补充游戏 EXE 文件名（用逗号分隔）", preferences.ExtraGames);
        extraGames.IsEnabled = games.IsChecked == true;
        games.Checked += delegate { extraGames.IsEnabled = true; };
        games.Unchecked += delegate { extraGames.IsEnabled = false; };
        generalPage.Children.Add(startup);
        var motions = new StackPanel { Margin = new Thickness(0, 5, 0, 6) };
        var selectors = new ComboBox[PalPreferences.WorkPhases.Length];
        for (int i = 0; i < selectors.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 5) };
            var name = new TextBlock { Text = PalPreferences.WorkLabels[i], Width = 80,
                VerticalAlignment = VerticalAlignment.Center, Foreground = PalColors.Muted };
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            var select = new ComboBox { ItemsSource = PetApp.Labels.Where(item => item.Key != "music").ToArray(), DisplayMemberPath = "Value",
                SelectedValuePath = "Key", SelectedValue = preferences.MotionFor(PalPreferences.WorkPhases[i]) };
            row.Children.Add(select);
            motions.Children.Add(row);
            selectors[i] = select;
        }
        integrationsPage.Children.Add(new Expander { Header = "工作状态对应动作", Foreground = PalColors.Cyan,
            Margin = new Thickness(0, 0, 0, 8), Content = motions });
        var scale = AddSlider(generalPage, "大小", 140, 520, size, 10, " px");
        var heading = AddSlider(generalPage, "朝向", 0, 360, angle, 1, "°");
        var status = new TextBlock { Foreground = PalColors.Cyan, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 4) };
        footer.Children.Add(status);
        var previewVoice = new PetSpeech(moveMouth);
        preview.Click += delegate
        {
            string choice = voice.SelectedValue as string;
            var selected = installedVoices.SingleOrDefault(item => item.Name == choice);
            string language = selected == null ? "zh" : selected.Culture.TwoLetterISOLanguageName;
            status.Text = "";
            previewVoice.Speak(language == "zh" ? "收到。我是帕尔，随时待命。" :
                language == "ja" ? "こんにちは、パルです。" : "Hello, I am PAL.",
                choice, (int)rate.Value, message => status.Text = message);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 9, 0, 0) };
        var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Thickness(14, 4, 14, 4),
            Background = PalColors.Panel, Foreground = PalColors.Text, BorderBrush = PalColors.Line };
        var save = new Button { Content = "保存", IsDefault = true, Padding = new Thickness(14, 4, 14, 4),
            Margin = new Thickness(9, 0, 0, 0), Background = PalColors.Cyan, Foreground = PalColors.Background };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        footer.Children.Add(buttons);
        save.Click += delegate
        {
            bool useBuddy = workbuddy.IsChecked == true;
            bool useAgent = agentChat.IsChecked == true;
            string agentError;
            if (useAgent && !PetDeepSeekAgentChat.Available(out agentError))
            {
                navigation.SelectedIndex = 1;
                status.Text = agentError;
                return;
            }
            if (useBuddy && String.IsNullOrWhiteSpace(buddyModel.Text))
            {
                navigation.SelectedIndex = 1;
                status.Text = "请填写 WorkBuddy 模型 ID。";
                return;
            }
            if (!useBuddy && !useAgent && compatible.IsChecked == true && (PetChatProtocol.CompatibleUri(endpoint.Text.Trim()) == null ||
                String.IsNullOrWhiteSpace(model.Text) || String.IsNullOrWhiteSpace(compatibleKey.Password)))
            {
                navigation.SelectedIndex = 1;
                status.Text = "请填写完整的 HTTPS 接口地址、模型 ID 和兼容服务密钥。";
                return;
            }
            var scheduleLines = new List<string>();
            foreach (var entry in scheduledEntries)
            {
                int hour, minute;
                if (!Int32.TryParse(entry.Item1.Text, out hour) || hour < 0 || hour > 23 ||
                    !Int32.TryParse(entry.Item2.Text, out minute) || minute < 0 || minute > 59 ||
                    String.IsNullOrWhiteSpace(entry.Item3.Text))
                {
                    status.Text = "请填写事务，小时须为 0–23，分钟须为 0–59。";
                    return;
                }
                scheduleLines.Add(new TimeSpan(hour, minute, 0).ToString(@"hh\:mm") + " | " + entry.Item3.Text.Trim());
            }
            var chosen = new PalPreferences { ScheduledTasks = String.Join("\n", scheduleLines), ApiKey = key.Password.Trim(), UseWorkBuddyChat = useBuddy && !useAgent,
                WorkBuddyModel = buddyModel.Text.Trim(), UseAgentChat = useAgent,
                AgentWorkspace = agentWorkspace.Text.Trim(), QuickAgent = quickAgent.IsChecked == true,
                UseCompatibleChat = compatible.IsChecked == true && !useBuddy && !useAgent,
                CompatibleEndpoint = endpoint.Text.Trim(), CompatibleModel = model.Text.Trim(),
                CompatibleKey = compatibleKey.Password.Trim(), ChatTools = tools.IsChecked == true,
                WebSearch = webSearch.IsChecked == true, BraveSearchKey = braveKey.Password.Trim(),
                DesktopActions = desktopActions.IsChecked == true,
                DesktopWithoutConfirmation = desktopActions.IsChecked == true && desktopWithoutConfirmation.IsChecked == true,
                PersonaPrompt = persona.Text.Trim(),
                ReadReplies = read.IsChecked == true, VoiceAutoSend = voiceAutoSend.IsChecked == true,
                QuickAgentVoice = quickAgentVoice.IsChecked == true,
                VoiceName = voice.SelectedValue as string ?? "",
                VoiceRate = (int)rate.Value,
                AutoActions = auto.IsChecked == true, FollowWork = follow.IsChecked == true,
                FollowMusic = music.IsChecked == true, FollowGames = games.IsChecked == true, FollowVideo = video.IsChecked == true,
                ExtraGames = extraGames.Text.Trim(), Size = scale.Value, Angle = heading.Value % 360 };
            for (int i = 0; i < selectors.Length; i++)
                chosen.WorkMotions[PalPreferences.WorkPhases[i]] = selectors[i].SelectedValue as string ??
                    preferences.MotionFor(PalPreferences.WorkPhases[i]);
            try
            {
                chosen.Save();
                if ((startup.IsChecked == true) != priorStartup) SetStartup(startup.IsChecked == true);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException)) throw;
                status.Text = "无法保存设置，请确认 Windows 用户目录可写。";
                return;
            }
            preferences.ScheduledTasks = chosen.ScheduledTasks;
            preferences.ApiKey = chosen.ApiKey;
            preferences.UseWorkBuddyChat = chosen.UseWorkBuddyChat;
            preferences.WorkBuddyModel = chosen.WorkBuddyModel;
            preferences.UseAgentChat = chosen.UseAgentChat;
            preferences.AgentWorkspace = chosen.AgentWorkspace;
            preferences.QuickAgent = chosen.QuickAgent;
            preferences.QuickAgentVoice = chosen.QuickAgentVoice;
            preferences.UseCompatibleChat = chosen.UseCompatibleChat;
            preferences.CompatibleEndpoint = chosen.CompatibleEndpoint;
            preferences.CompatibleModel = chosen.CompatibleModel;
            preferences.CompatibleKey = chosen.CompatibleKey;
            preferences.ChatTools = chosen.ChatTools;
            preferences.WebSearch = chosen.WebSearch;
            preferences.BraveSearchKey = chosen.BraveSearchKey;
            preferences.DesktopActions = chosen.DesktopActions;
            preferences.DesktopWithoutConfirmation = chosen.DesktopWithoutConfirmation;
            preferences.PersonaPrompt = chosen.PersonaPrompt;
            preferences.ReadReplies = chosen.ReadReplies;
            preferences.VoiceAutoSend = chosen.VoiceAutoSend;
            preferences.VoiceName = chosen.VoiceName;
            preferences.VoiceRate = chosen.VoiceRate;
            preferences.AutoActions = chosen.AutoActions;
            preferences.FollowWork = chosen.FollowWork;
            preferences.FollowMusic = chosen.FollowMusic;
            preferences.FollowGames = chosen.FollowGames;
            preferences.FollowVideo = chosen.FollowVideo;
            preferences.ExtraGames = chosen.ExtraGames;
            preferences.WorkMotions = chosen.WorkMotions;
            preferences.Size = chosen.Size;
            preferences.Angle = chosen.Angle;
            DialogResult = true;
        };
        Closed += delegate
        {
            key.Clear();
            compatibleKey.Clear();
            braveKey.Clear();
            previewVoice.Dispose();
        };
    }

    private static ComboBox ScheduleTimePicker(int count, int value, string name)
    {
        var picker = new ComboBox { IsEditable = true, Width = 54, MaxDropDownHeight = 200,
            ItemsSource = Enumerable.Range(0, count).Select(number => number.ToString("D2")).ToArray(),
            SelectedIndex = value };
        System.Windows.Automation.AutomationProperties.SetName(picker, name);
        return picker;
    }

    private static StackPanel AddPage(ListBox navigation, List<StackPanel> panels, string title)
    {
        navigation.Items.Add(new ListBoxItem { Content = title, Padding = new Thickness(8, 9, 5, 9) });
        var panel = new StackPanel { Margin = new Thickness(9, 5, 12, 6) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 22, Foreground = PalColors.Cyan,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 18) });
        panels.Add(panel);
        return panel;
    }

    private static TextBox AddChatField(Panel panel, string label, string value)
    {
        panel.Children.Add(new TextBlock { Text = label, Foreground = PalColors.Muted });
        var input = new TextBox { Text = value ?? "", MaxLength = 1024, Background = PalColors.Field,
            Foreground = PalColors.Text, CaretBrush = PalColors.Cyan, BorderBrush = PalColors.Line,
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 5, 0, 7) };
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        panel.Children.Add(input);
        return input;
    }

    private static CheckBox Option(string text, bool value)
    {
        return new CheckBox { Content = text, IsChecked = value, Foreground = PalColors.Text,
            Margin = new Thickness(0, 0, 0, 9) };
    }

    private static Slider AddSlider(StackPanel panel, string name, double minimum, double maximum,
                                    double value, double tick, string unit)
    {
        var description = new TextBlock { Foreground = PalColors.Muted };
        var slider = new Slider { Minimum = minimum, Maximum = maximum, Value = value, TickFrequency = tick,
            IsSnapToTickEnabled = true, Margin = new Thickness(0, 1, 0, 8) };
        Action update = () => description.Text = name + "  " + Math.Round(slider.Value) + unit;
        slider.ValueChanged += delegate { update(); };
        update();
        panel.Children.Add(description);
        panel.Children.Add(slider);
        return slider;
    }
}
