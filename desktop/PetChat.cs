using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

internal static class PalColors
{
    public static readonly Brush Background = Brush(9, 18, 29);
    public static readonly Brush Panel = Brush(14, 29, 43);
    public static readonly Brush Field = Brush(11, 25, 39);
    public static readonly Brush Line = Brush(44, 79, 98);
    public static readonly Brush Cyan = Brush(112, 230, 236);
    public static readonly Brush Text = Brush(231, 244, 252);
    public static readonly Brush Muted = Brush(155, 184, 205);

    private static Brush Brush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static Border Card(UIElement child, Brush background, Brush edge, double radius, Thickness padding)
    {
        return new Border { Child = child, Background = background, BorderBrush = edge,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), Padding = padding };
    }
}

public sealed class PetReplyBubble
{
    private static readonly TimeSpan AfterSpeech = TimeSpan.FromSeconds(3);
    private readonly Popup popup;
    private readonly TextBlock message;
    private readonly StackPanel shortcuts = new StackPanel { Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 7, 0, 0), Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer timer = new DispatcherTimer();
    private TaskCompletionSource<bool> desktopApproval;
    private bool agentReply;
    private bool workApproval;

    public bool IsOpen { get { return popup.IsOpen; } }
    internal bool HasPendingApproval { get { return desktopApproval != null || workApproval; } }

    public PetReplyBubble(FrameworkElement pet)
    {
        message = new TextBlock { Foreground = PalColors.Text, TextWrapping = TextWrapping.Wrap,
            FontSize = 14, LineHeight = 20, MaxWidth = 272, FontFamily = new FontFamily("Microsoft YaHei UI") };
        var shell = new StackPanel();
        var content = new StackPanel();
        content.Children.Add(new ScrollViewer { Content = message, MaxHeight = SystemParameters.WorkArea.Height * .48,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        content.Children.Add(shortcuts);
        var panel = new DockPanel();
        var pulse = new Border
        {
            Width = 3, Height = 15, Background = PalColors.Cyan, CornerRadius = new CornerRadius(1),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 10, 0)
        };
        DockPanel.SetDock(pulse, Dock.Left);
        panel.Children.Add(pulse);
        panel.Children.Add(content);
        shell.Children.Add(PalColors.Card(panel, PalColors.Background, PalColors.Cyan, 7, new Thickness(11, 8, 13, 9)));
        shell.Children.Add(new Polygon
        {
            Points = new PointCollection { new Point(0, 0), new Point(6, 5), new Point(12, 0) },
            Fill = PalColors.Background, Stroke = PalColors.Cyan, StrokeThickness = 1,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0)
        });
        popup = new Popup
        {
            Child = shell, PlacementTarget = pet, Placement = PlacementMode.Custom,
            AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, StaysOpen = true,
            Focusable = false
        };
        popup.CustomPopupPlacementCallback = (popupSize, targetSize, offset) => new[]
        {
            new CustomPopupPlacement(new Point((targetSize.Width - popupSize.Width) / 2,
                targetSize.Height * .207 - popupSize.Height), PopupPrimaryAxis.Horizontal)
        };
        timer.Tick += delegate { Hide(); };
    }

    public void Show(string text)
    {
        if (String.IsNullOrWhiteSpace(text)) return;
        agentReply = false;
        workApproval = false;
        DismissDesktopApproval();
        shortcuts.Visibility = Visibility.Collapsed;
        ((UIElement)popup.Child).IsHitTestVisible = false;
        message.Text = text;
        popup.IsOpen = true;
        timer.Stop();
        timer.Interval = TimeSpan.FromSeconds(Math.Max(7, Math.Min(25, text.Length / 7.0)));
        timer.Start();
    }

    internal void ShowAgentReply(string text)
    {
        if (String.IsNullOrWhiteSpace(text)) return;
        if (!agentReply)
        {
            workApproval = false;
            DismissDesktopApproval();
            shortcuts.Children.Clear();
            var dismiss = Shortcut("收起", false);
            dismiss.Click += delegate { Hide(); };
            shortcuts.Children.Add(dismiss);
            shortcuts.Visibility = Visibility.Visible;
            ((UIElement)popup.Child).IsHitTestVisible = true;
        }
        timer.Stop();
        agentReply = true;
        message.Text = text;
        popup.IsOpen = true;
    }

    internal void AgentReadingFinished(string text)
    {
        if (!agentReply || !popup.IsOpen || message.Text != text) return;
        timer.Stop();
        timer.Interval = AfterSpeech;
        timer.Start();
    }

    internal void HoldForReading()
    {
        if (!popup.IsOpen) return;
        timer.Stop();
    }

    internal void ReadingFinished(string text)
    {
        if (agentReply || !popup.IsOpen || message.Text != text) return;
        timer.Stop();
        timer.Interval = AfterSpeech;
        timer.Start();
    }

    internal void FollowPet()
    {
        if (!popup.IsOpen) return;
        // WPF only recalculates an open popup's placement when a placement property changes.
        double offset = popup.HorizontalOffset;
        popup.HorizontalOffset = offset + 1;
        popup.HorizontalOffset = offset;
    }

    internal void HideWorkApproval()
    {
        if (workApproval) Hide();
    }

    internal void ShowWithSources(string text, IReadOnlyList<PetChatProtocol.WebSource> sources)
    {
        Show(text);
        if (sources.Count == 0) return;
        shortcuts.Children.Clear();
        for (int i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            var link = Shortcut("来源 " + (i + 1), false);
            link.ToolTip = source.Title + " · " + source.Address.Host;
            link.Click += delegate
            {
                try { PetDesktop.Launch(source.Address.AbsoluteUri); }
                catch (System.ComponentModel.Win32Exception) { Show("无法打开来源，请检查默认浏览器。"); }
            };
            shortcuts.Children.Add(link);
        }
        shortcuts.Visibility = Visibility.Visible;
        ((UIElement)popup.Child).IsHitTestVisible = true;
        timer.Interval = TimeSpan.FromSeconds(25);
    }

    public void ShowApproval(string text, Action open)
    {
        DismissDesktopApproval();
        ShowChoices(text, "前往确认", "稍后", () => { Hide(); open(); }, Hide);
        workApproval = true;
    }

    internal Task<bool> ConfirmDesktop(string text)
    {
        DismissDesktopApproval();
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        desktopApproval = approval;
        ShowChoices(text, "确认执行", "取消", () =>
        {
            if (desktopApproval != approval) return;
            desktopApproval = null;
            Hide();
            approval.TrySetResult(true);
        }, Hide);
        timer.Interval = TimeSpan.FromSeconds(30);
        timer.Start();
        return approval.Task;
    }

    private static Button Shortcut(string title, bool primary)
    {
        return new Button { Content = title, Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(0, 0, 8, 0), Background = primary ? PalColors.Cyan : PalColors.Panel,
            Foreground = primary ? PalColors.Background : PalColors.Text,
            BorderBrush = primary ? PalColors.Cyan : PalColors.Line };
    }

    private void ShowChoices(string text, string accept, string cancel, Action yes, Action no)
    {
        agentReply = false;
        workApproval = false;
        timer.Stop();
        message.Text = text;
        shortcuts.Children.Clear();
        var view = Shortcut(accept, true);
        var later = Shortcut(cancel, false);
        view.Click += delegate { yes(); };
        later.Click += delegate { no(); };
        shortcuts.Children.Add(view);
        shortcuts.Children.Add(later);
        shortcuts.Visibility = Visibility.Visible;
        ((UIElement)popup.Child).IsHitTestVisible = true;
        popup.IsOpen = true;
    }

    public void Hide()
    {
        agentReply = false;
        workApproval = false;
        timer.Stop();
        popup.IsOpen = false;
        DismissDesktopApproval();
    }

    private void DismissDesktopApproval()
    {
        var pending = desktopApproval;
        desktopApproval = null;
        if (pending != null) pending.TrySetResult(false);
    }

    internal void VerifyDesktopApproval()
    {
        var canceled = ConfirmDesktop("测试操作");
        ((Button)shortcuts.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var accepted = ConfirmDesktop("测试操作");
        ((Button)shortcuts.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (canceled.Result || !accepted.Result || IsOpen)
            throw new InvalidOperationException("Desktop confirmation bubble failed.");
    }

    internal void VerifyAgentReading()
    {
        ShowAgentReply("Agent 正在生成回复…");
        ShowAgentReply("朗读中的回复");
        FollowPet();
        AgentReadingFinished("上一条回复");
        if (!IsOpen || timer.IsEnabled) throw new InvalidOperationException("Agent reply dismissed before reading finished.");
        AgentReadingFinished("朗读中的回复");
        if (!IsOpen || !timer.IsEnabled || timer.Interval.TotalSeconds != 3)
            throw new InvalidOperationException("Agent reply did not stay for three seconds after reading.");
        ((Button)shortcuts.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (IsOpen || timer.IsEnabled) throw new InvalidOperationException("Agent reply could not be dismissed manually.");

        Show("普通回复");
        HoldForReading();
        FollowPet();
        HideWorkApproval();
        if (!IsOpen || timer.IsEnabled) throw new InvalidOperationException("Normal reply dismissed during reading.");
        ReadingFinished("普通回复");
        FollowPet();
        if (!IsOpen || !timer.IsEnabled || timer.Interval.TotalSeconds != 3)
            throw new InvalidOperationException("Normal reply did not stay for three seconds after reading.");
        Hide();
    }
}

public sealed class PetChat : Window
{
    private static readonly HttpClient client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 1024 * 1024 };
    private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
    private readonly List<Dictionary<string, string>> history = new List<Dictionary<string, string>>();
    private readonly List<object> apiHistory = new List<object>();
    private readonly PalPreferences preferences;
    private readonly Action<string> playAction;
    private Tuple<Uri, string, string, bool> historyProvider;
    private string historyMode;
    private string previousWeatherQuestion;
    private readonly TextBox input = new TextBox { MaxLength = 2000 };
    private readonly TextBlock placeholder = new TextBlock { Text = "说点什么…", IsHitTestVisible = false,
        Foreground = PalColors.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
    private readonly MenuItem mic = new MenuItem { Header = "语音输入" };
    private readonly Button micButton = new Button
    {
        Content = "\uE720", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15,
        Width = 31, Height = 27, VerticalAlignment = VerticalAlignment.Center,
        Padding = new Thickness(0), Margin = new Thickness(7, 0, 0, 0), Background = PalColors.Field,
        Foreground = PalColors.Cyan, BorderBrush = PalColors.Line
    };
    private SpeechRecognitionEngine recognizer;
    private readonly PetSpeech voice;
    private bool listening;
    private bool voiceStopping;
    private bool discardVoice;
    private bool blankAtVoiceStart;
    private bool sending;
    private bool closed;
    internal bool IsEngaged { get { return IsVisible || sending; } }
    internal bool IsBusy { get { return sending || listening; } }
    public event Action<string> ReplyReceived;
    internal event Action<string> AgentReplyReceived;
    internal event Action<string> AgentReadingCompleted;
    internal event Action ReplyReadingStarted;
    internal event Action<string> ReplyReadingCompleted;
    internal event Action<string, IReadOnlyList<PetChatProtocol.WebSource>> WebReplyReceived;
    internal Func<string, Task<bool>> ConfirmDesktopAction;

    public PetChat(Window owner, PalPreferences preferences, Action<string> playAction, Action<int> moveMouth)
    {
        this.preferences = preferences;
        this.playAction = playAction;
        voice = new PetSpeech(moveMouth);
        System.Threading.Tasks.Task.Run(() => PetSpeech.WarmupWorker());
        Owner = owner;
        Title = "EX-PAL 对话输入";
        Width = 260;
        Height = 40;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        input.Background = Brushes.Transparent;
        input.Foreground = PalColors.Text;
        input.CaretBrush = input.SelectionBrush = PalColors.Cyan;
        input.FontSize = placeholder.FontSize = 14;
        input.FontFamily = placeholder.FontFamily = new FontFamily("Microsoft YaHei UI");
        input.BorderThickness = new Thickness(0);
        input.Padding = new Thickness(2, 0, 0, 0);
        input.VerticalContentAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(input, "对话输入，按 Enter 发送");
        var editor = new Grid();
        editor.Children.Add(input);
        editor.Children.Add(placeholder);
        var panel = new DockPanel();
        DockPanel.SetDock(micButton, Dock.Right);
        panel.Children.Add(micButton);
        panel.Children.Add(new Border
        {
            Width = 3, Height = 15, Background = PalColors.Cyan, CornerRadius = new CornerRadius(1),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
        });
        panel.Children.Add(editor);
        Content = PalColors.Card(panel, PalColors.Background, PalColors.Cyan, 7, new Thickness(11, 0, 13, 0));

        var inputMenu = new ContextMenu();
        inputMenu.Items.Add(mic);
        input.ContextMenu = inputMenu;
        mic.Click += delegate { ToggleMic(); };
        micButton.Click += delegate { ToggleMic(); };
        UpdateMic();
        input.TextChanged += delegate
        {
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        PreviewKeyDown += async (sender, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                DismissInput();
            }
            else if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                ToggleMic();
            }
            else if (e.Key == Key.Enter && input.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                await SendAsync();
            }
        };
        PreviewMouseDown += (sender, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            DismissInput();
        };
        Closed += delegate
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            if (recognizer != null) recognizer.Dispose();
            voice.Dispose();
        };
    }

    public void OpenInput()
    {
        PlaceNextToPet();
        if (!IsVisible) Show();
        Activate();
        input.Focus();
    }

    internal void PlaceNextToPet()
    {
        var owner = Owner;
        var work = SystemParameters.WorkArea;
        double left = owner.Left + owner.Width * .78;
        if (left + Width > work.Right) left = owner.Left + owner.Width * .20 - Width;
        Left = Math.Max(work.Left, Math.Min(work.Right - Width, left));
        Top = Math.Max(work.Top, Math.Min(work.Bottom - Height, owner.Top + owner.Height * .27));
    }

    internal void DismissInput()
    {
        if (listening && recognizer != null)
        {
            discardVoice = true;
            voiceStopping = true;
            try { recognizer.RecognizeAsyncCancel(); }
            catch (InvalidOperationException) { }
        }
        Hide();
    }

    private void Notify(string text)
    {
        var notify = ReplyReceived;
        if (notify != null) notify(text);
    }

    public void VerifyBubbleFlow()
    {
        if (!(Content is Border) || !IsVisible || !micButton.IsVisible ||
            System.Windows.Automation.AutomationProperties.GetName(micButton) != "开始语音输入")
            throw new InvalidOperationException("Chat input or microphone button was not shown.");
        Notify("你好，有什么想聊的？");
    }
    private System.Threading.Tasks.Task SendAsync() { return SendQuestionAsync(input.Text.Trim()); }

    internal async System.Threading.Tasks.Task SendScheduledAsync(string task)
    {
        try { await SendQuestionAsync(task, true); }
        catch (Exception) { Notify("定时任务执行失败，请检查对话设置后重试。"); }
    }

    private async System.Threading.Tasks.Task SendQuestionAsync(string question, bool scheduled = false)
    {
        if (sending || listening || question.Length == 0) return;
        if (history.Count == 0)
        {
            try { history.AddRange(PetChatLog.Recent(8)); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException ||
                      ex is FormatException || ex is ArgumentException)) throw;
            }
        }
        string query = PetWebSearch.Query(question);
        bool nativeSearch = !preferences.UseAgentChat && !preferences.UseWorkBuddyChat &&
            preferences.UseCompatibleChat && preferences.WebSearch &&
            !String.IsNullOrWhiteSpace(preferences.CompatibleKey) && PetChatProtocol.SupportsDeepSeekWeb(
                PetChatProtocol.CompatibleUri(preferences.CompatibleEndpoint), preferences.CompatibleModel);
        if (query != null && (query.Length == 0 || query.Length > 400 || !nativeSearch || !String.IsNullOrWhiteSpace(preferences.BraveSearchKey)))
        {
            await SearchAsync(question, query);
            return;
        }
        if (!preferences.DesktopActions && PetDesktop.IsCloudMusicRequest(question))
        {
            Notify("请先在设置里开启「允许电脑操作」，再打开网易云音乐。");
            return;
        }
        string localError = null;
        var direct = preferences.DesktopActions ? PetDesktop.Direct(question, out localError) : null;
        if (localError != null && direct == null)
        {
            Notify(localError);
            return;
        }
        if (direct != null)
        {
            sending = true;
            Hide();
            try { await RunDesktopAction(direct, question, scheduled); }
            finally { sending = false; }
            return;
        }
        if (preferences.UseAgentChat)
        {
            await SendAgentAsync(question);
            return;
        }
        if (preferences.UseWorkBuddyChat)
        {
            await SendWorkBuddyAsync(question);
            return;
        }
        bool compatible = preferences.UseCompatibleChat;
        string apiKey = ((compatible ? preferences.CompatibleKey : preferences.ApiKey) ?? "").Trim();
        string model = compatible ? preferences.CompatibleModel : PetChatProtocol.OpenAiModel;
        Uri endpoint = compatible ? PetChatProtocol.CompatibleUri(preferences.CompatibleEndpoint)
                                  : new Uri(PetChatProtocol.OpenAiEndpoint);
        if (apiKey.Length == 0 || endpoint == null || String.IsNullOrWhiteSpace(model))
        {
            Notify("请在右键菜单的「设置」里填写当前聊天服务的连接信息。");
            return;
        }
        bool webEnabled = compatible && preferences.WebSearch && PetChatProtocol.SupportsDeepSeekWeb(endpoint, model);
        var provider = Tuple.Create(endpoint, model, apiKey, webEnabled);
        if (historyMode != "api" || !provider.Equals(historyProvider))
        {
            apiHistory.Clear();
            previousWeatherQuestion = null;
        }
        historyMode = "api";
        historyProvider = provider;
        sending = true;
        Hide();

        string weatherContext = previousWeatherQuestion;
        bool weather = PetChatProtocol.IsWeatherQuestion(question);
        bool weatherFollowUp = !weather && PetChatProtocol.IsWeatherFollowUp(question, weatherContext);
        if (weather) previousWeatherQuestion = question;
        else if (!weatherFollowUp) previousWeatherQuestion = null;
        var message = Message("user", weatherFollowUp ?
            "接着前一条天气问题（" + weatherContext + "），请联网核实我现在问的地点或时间，并列明来源：" + question :
            query == null ? question : "请联网搜索：" + query);
        var turn = new List<object>(apiHistory) { message };
        bool web = webEnabled && (query != null || weather || weatherFollowUp || PetChatProtocol.WantsWeb(question) ||
            (apiHistory.LastOrDefault() is Dictionary<string, object> && question.Contains("刚才的网页")));
        bool tools = preferences.ChatTools && !web;
        bool desktop = preferences.DesktopActions && !web;
        if (!web)
            for (int i = 1; i < turn.Count - 1; i += 2)
            {
                var previousWeb = turn[i] as Dictionary<string, object>;
                if (previousWeb != null) turn[i] = Message("assistant", previousWeb["content"] as string ?? "");
            }
        string persona = preferences.PersonaPrompt;
        bool played = false;
        try
        {
            for (int round = 0; round <= 2; round++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                    request.Content = new StringContent(PetChatProtocol.RequestBody(
                        compatible, model, turn, tools, round == 2, persona, web, desktop),
                        Encoding.UTF8, "application/json");
                    using (var response = await client.SendAsync(request, lifetime.Token))
                    {
                        if (closed) return;
                        if (!response.IsSuccessStatusCode)
                        {
                            string error = ErrorStatus(response.StatusCode);
                            if (web && response.StatusCode == HttpStatusCode.BadRequest)
                            {
                                string detail = PetChatProtocol.ErrorDetail(await response.Content.ReadAsStringAsync());
                                if (!String.IsNullOrWhiteSpace(detail))
                                {
                                    detail = detail.Replace(apiKey, "[已隐藏]");
                                    error = "DeepSeek 联网请求失败：" + detail.Substring(0, Math.Min(detail.Length, 155));
                                }
                            }
                            Notify(error);
                            return;
                        }
                        var reply = PetChatProtocol.Parse(compatible, await response.Content.ReadAsStringAsync());
                        if (closed) return;
                        if (reply.Calls.Count != 0)
                        {
                            if (!(tools || desktop) || round == 2 || reply.Calls.Count > 3 ||
                                reply.Calls.Any(call => String.IsNullOrWhiteSpace(call.Id)) ||
                                reply.Calls.Select(call => call.Id).Distinct().Count() != reply.Calls.Count)
                            {
                                Notify("这轮工具调用已停止，请试试把请求拆成一步。");
                                return;
                            }
                            turn.AddRange(reply.Continuation);
                            foreach (var call in reply.Calls)
                            {
                                if (call.Name == "open_windows_target" || call.Name == "open_installed_app" ||
                                    call.Name == "save_pal_note")
                                {
                                    var requested = desktop && preferences.DesktopActions ? PetDesktop.Parse(call) : null;
                                    if (requested != null)
                                    {
                                        await RunDesktopAction(requested, question);
                                        return;
                                    }
                                    turn.Add(PetChatProtocol.ToolResult(compatible, call.Id, "电脑操作不可用或参数不受支持。"));
                                    continue;
                                }
                                if (!tools || !preferences.ChatTools)
                                {
                                    turn.Add(PetChatProtocol.ToolResult(compatible, call.Id, "帕尔工具未启用。"));
                                    continue;
                                }
                                string result = PetChatProtocol.RunTool(call, action =>
                                {
                                    if (played) return false;
                                    playAction(action);
                                    played = true;
                                    return true;
                                });
                                turn.Add(PetChatProtocol.ToolResult(compatible, call.Id, result));
                            }
                            continue;
                        }
                        if (web && reply.Sources.Count == 0)
                        {
                            Notify("这次联网没有返回可核实的网页来源。可以换个关键词，或提供要查的链接。");
                            return;
                        }
                        if (reply.Text.Length == 0)
                        {
                            Notify("这次没有收到文字回复，可以再试一次。");
                            return;
                        }
                        if (web && reply.WebMessage != null)
                        {
                            // Keep the latest signed web context without accumulating page payloads.
                            for (int i = 1; i < apiHistory.Count; i += 2)
                            {
                                var previousWeb = apiHistory[i] as Dictionary<string, object>;
                                if (previousWeb != null) apiHistory[i] = Message("assistant", previousWeb["content"] as string ?? "");
                            }
                        }
                        apiHistory.Add(message);
                        apiHistory.Add((web ? reply.WebMessage : null) as object ?? Message("assistant", reply.Text));
                        if (apiHistory.Count > 16) apiHistory.RemoveRange(0, 2);
                        PetChatLog.Append("api", "user", question, null);
                        PetChatLog.Append("api", "assistant", reply.Text, null);
                        if (web && reply.Sources.Count != 0 && WebReplyReceived != null)
                            WebReplyReceived(reply.Text, reply.Sources);
                        else Notify(reply.Text);
                        if (input.Text.Trim() == question) input.Clear();
                        SpeakReply(reply.Text);
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (!(ex is HttpRequestException || ex is OperationCanceledException ||
                  ex is ArgumentException || ex is FormatException || ex is InvalidOperationException)) throw;
            if (!closed) Notify("请求未完成。请检查网络或密钥后重试。");
        }
        finally
        {
            sending = false;
        }
    }

    private async Task SearchAsync(string question, string query)
    {
        if (query.Length == 0 || query.Length > 400)
        {
            Notify("请输入 1–400 字的搜索关键词，例如 /搜索 今天的天气。");
            return;
        }
        string key = (preferences.BraveSearchKey ?? "").Trim();
        sending = true;
        Hide();
        try
        {
            if (key.Length == 0)
            {
                PetDesktop.Launch(PetWebSearch.Address(query, false).AbsoluteUri);
                Notify("已在浏览器中打开必应搜索。");
            }
            else
            {
                Notify("正在联网搜索…");
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
                using (var request = new HttpRequestMessage(HttpMethod.Get, PetWebSearch.Address(query, true)))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    request.Headers.Add("X-Subscription-Token", key);
                    using (var response = await client.SendAsync(request, timeout.Token))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            Notify("搜索服务返回 HTTP " + (int)response.StatusCode + "。请检查搜索密钥或额度。");
                            return;
                        }
                        var results = PetWebSearch.Parse(await response.Content.ReadAsStringAsync());
                        if (closed) return;
                        if (results.Count == 0) Notify("没有找到网页结果，可换个关键词再试。");
                        else if (WebReplyReceived != null) WebReplyReceived(String.Join("\n", results.Select(
                            (result, index) => (index + 1) + ". " + result.Title)), results);
                    }
                }
            }
            if (input.Text.Trim() == question) input.Clear();
        }
        catch (Exception ex)
        {
            if (!(ex is HttpRequestException || ex is OperationCanceledException || ex is FormatException ||
                  ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)) throw;
            if (!closed) Notify("搜索未完成，请检查网络、搜索设置或默认浏览器后重试。");
        }
        finally { sending = false; }
    }

    private async Task RunDesktopAction(PetDesktopAction requested, string question, bool scheduled = false)
    {
        var confirm = ConfirmDesktopAction;
        if (closed || !preferences.DesktopActions) return;
        if (!scheduled && (confirm == null || !await confirm(requested.Description))) return;
        if (closed || !preferences.DesktopActions) return;
        string result = requested.Execute();
        Notify(result);
        if (input.Text.Trim() == question) input.Clear();
    }

    private async System.Threading.Tasks.Task SendWorkBuddyAsync(string question)
    {
        string error;
        if (!PetWorkBuddyChat.Available(out error))
        {
            Notify(error);
            return;
        }
        if (historyMode != "workbuddy")
        {
            if (!(historyMode == null && history.Count > 0)) history.Clear();
            historyMode = "workbuddy";
            historyProvider = null;
        }
        sending = true;
        Hide();
        var message = Message("user", question);
        var turn = history.ToList();
        try
        {
            string reply = await System.Threading.Tasks.Task.Run(() =>
                PetWorkBuddyChat.Reply(question, turn, preferences.PersonaPrompt,
                    String.IsNullOrWhiteSpace(preferences.WorkBuddyModel) ? PetWorkBuddyChat.DefaultModel : preferences.WorkBuddyModel,
                    action =>
                    {
                        if (!preferences.ChatTools) return;
                        playAction(action);
                    }, out error));
            if (closed) return;
            if (reply == null)
            {
                Notify(String.IsNullOrWhiteSpace(error) ? "WorkBuddy 这一轮没有回复，请重试。" : error);
                return;
            }
            history.Add(message);
            history.Add(Message("assistant", reply));
            if (history.Count > 16) history.RemoveRange(0, 2);
            PetChatLog.Append("workbuddy", "user", question, null);
            PetChatLog.Append("workbuddy", "assistant", reply, null);
            Notify(reply);
            if (input.Text.Trim() == question) input.Clear();
            SpeakReply(reply);
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is InvalidOperationException || ex is ArgumentException ||
                  ex is System.ComponentModel.Win32Exception)) throw;
            if (!closed) Notify("WorkBuddy 对话未完成，请稍后重试。");
        }
        finally { sending = false; }
    }

    private void SpeakReply(string text)
    {
        if (!preferences.ReadReplies || String.IsNullOrWhiteSpace(text)) return;
        var started = ReplyReadingStarted;
        if (started != null) started();
        voice.Speak(text, preferences.VoiceName, preferences.VoiceRate, finished: () =>
        {
            var completed = ReplyReadingCompleted;
            if (completed != null) completed(text);
        });
    }

    private async System.Threading.Tasks.Task SendAgentAsync(string question)
    {
        string error;
        if (!PetDeepSeekAgentChat.Available(out error))
        {
            Notify(error);
            return;
        }
        if (historyMode != "agent")
        {
            if (!(historyMode == null && history.Count > 0)) history.Clear();
            historyMode = "agent";
            historyProvider = null;
        }
        sending = true;
        Hide();
        voice.Stop();
        var showAgent = AgentReplyReceived;
        if (showAgent != null) showAgent("正在连接 DeepSeek Agent…");
        bool acceptingProgress = true;
        string renderedFinal = null;
        var openMark = new Regex(@"<\s*open\s*:\s*([^>\s]+)\s*>", RegexOptions.IgnoreCase);
        Action<string> publishFinal = text =>
        {
            if (text == renderedFinal) return;
            renderedFinal = text;
            if (showAgent != null) showAgent(text);
            if (!preferences.ReadReplies) return;
            string selectedVoice = preferences.QuickAgentVoice ? PetSpeech.QuickMandarin : preferences.VoiceName;
            voice.Speak(text, selectedVoice, preferences.VoiceRate, finished: () =>
            {
                var finished = AgentReadingCompleted;
                if (finished != null) finished(text);
            });
        };
        var message = Message("user", question);
        var turn = history.ToList();
        try
        {
            string reply = await System.Threading.Tasks.Task.Run(() =>
                PetDeepSeekAgentChat.Reply(question, turn, preferences.PersonaPrompt, preferences.AgentWorkspace,
                    action =>
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!closed && preferences.ChatTools) playAction(action);
                        }));
                    }, out error, 180000, (text, final) => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (closed || !acceptingProgress) return;
                        text = openMark.Replace(text, "").Trim();
                        if (String.IsNullOrWhiteSpace(text)) return;
                        if (final) publishFinal(text);
                        else if (showAgent != null) showAgent(text);
                    })), preferences.QuickAgent));
            acceptingProgress = false;
            if (closed) return;
            if (reply == null)
            {
                Notify(String.IsNullOrWhiteSpace(error) ? "Agent 这一轮没有回复，请重试。" : error);
                return;
            }
            string openUrl = null;
            var open = openMark.Match(reply);
            if (open.Success)
            {
                openUrl = open.Groups[1].Value.Trim();
                reply = openMark.Replace(reply, "").Trim();
                if (reply.Length == 0) reply = "好的。";
            }
            history.Add(message);
            history.Add(Message("assistant", reply));
            if (history.Count > 16) history.RemoveRange(0, 2);
            publishFinal(reply);
            if (openUrl != null) OpenWebPage(openUrl);
            if (input.Text.Trim() == question) input.Clear();
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is InvalidOperationException || ex is ArgumentException ||
                  ex is System.ComponentModel.Win32Exception)) throw;
            if (!closed) Notify("Agent 对话未完成，请稍后重试。");
        }
        finally { acceptingProgress = false; sending = false; }
    }

    private void OpenWebPage(string address)
    {
        Uri url = PetDesktop.WebUrl(address);
        if (url == null)
        {
            Notify("网址不太对，没能打开：" + address);
            return;
        }
        if (!preferences.DesktopActions)
        {
            Notify("已在设置里关闭桌面操作，网址是：" + url.AbsoluteUri);
            return;
        }
        try { PetDesktop.Launch(url.AbsoluteUri); }
        catch (System.ComponentModel.Win32Exception) { Notify("浏览器没能打开，网址是：" + url.AbsoluteUri); }
    }

    private static Dictionary<string, string> Message(string role, string content)
    {
        return new Dictionary<string, string> { { "role", role }, { "content", content } };
    }

    private static string ErrorStatus(HttpStatusCode code)
    {
        if (code == HttpStatusCode.Unauthorized) return "密钥未通过验证，请检查后重试。";
        if (code == HttpStatusCode.PaymentRequired) return "聊天服务余额不足，请检查 API 账户。";
        if ((int)code == 429) return "API 暂时限流，或项目额度不足。";
        if ((int)code == 403 || code == HttpStatusCode.NotFound) return "该项目无法访问聊天模型，请检查 API 项目权限。";
        if (code == HttpStatusCode.BadRequest) return "聊天服务不接受这次请求，请检查模型 ID 和工具调用设置。";
        return "聊天 API 请求失败（HTTP " + (int)code + "）。";
    }

    private static RecognizerInfo ChineseRecognizer()
    {
        return SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(r => r.Culture.Name == "zh-CN");
    }

    private void ToggleMic()
    {
        if (sending || voiceStopping) return;
        if (listening)
        {
            voiceStopping = true;
            UpdateMic();
            try { recognizer.RecognizeAsyncStop(); }
            catch (InvalidOperationException) { }
            return;
        }
        BeginVoiceInput();
    }

    internal void BeginVoiceInput()
    {
        if (sending || listening || closed) return;
        try
        {
            if (recognizer == null)
            {
                var info = ChineseRecognizer();
                if (info == null)
                {
                    Notify("Windows 尚未安装简体中文语音识别。");
                    return;
                }
                recognizer = new SpeechRecognitionEngine(info);
                recognizer.LoadGrammar(new DictationGrammar());
                recognizer.InitialSilenceTimeout = TimeSpan.FromSeconds(7);
                recognizer.EndSilenceTimeout = TimeSpan.FromSeconds(.9);
                recognizer.RecognizeCompleted += (sender, e) =>
                {
                    string words = !e.Cancelled && e.Error == null && e.Result != null ? e.Result.Text : "";
                    bool canceled = e.Cancelled;
                    Dispatcher.BeginInvoke(new Action(async () => await FinishVoiceInput(words, canceled)));
                };
            }
            voice.Stop();
            blankAtVoiceStart = String.IsNullOrWhiteSpace(input.Text);
            discardVoice = false;
            recognizer.SetInputToDefaultAudioDevice();
            recognizer.RecognizeAsync(RecognizeMode.Single);
            listening = true;
            placeholder.Text = "正在听，请说话…";
            UpdateMic();
        }
        catch (Exception ex)
        {
            if (!(ex is InvalidOperationException || ex is ArgumentException ||
                  ex is NotSupportedException || ex is System.Runtime.InteropServices.COMException)) throw;
            if (recognizer != null) recognizer.Dispose();
            recognizer = null;
            listening = voiceStopping = false;
            UpdateMic();
            Notify("无法启动中文语音识别，请检查麦克风或语音组件。");
        }
    }

    private async Task FinishVoiceInput(string words, bool canceled)
    {
        if (closed) return;
        canceled |= discardVoice;
        listening = voiceStopping = false;
        if (recognizer != null)
        {
            try { recognizer.SetInputToNull(); }
            catch (InvalidOperationException) { }
        }
        UpdateMic();
        placeholder.Text = !canceled && IsVisible && words.Length == 0 ? "未识别到文字，请重试…" : "说点什么…";
        if (!IsVisible || canceled || String.IsNullOrWhiteSpace(words)) return;
        bool autoSend = preferences.VoiceAutoSend && blankAtVoiceStart && String.IsNullOrWhiteSpace(input.Text);
        string combined = input.Text + words;
        input.Text = combined.Substring(0, Math.Min(input.MaxLength, combined.Length));
        input.CaretIndex = input.Text.Length;
        input.Focus();
        if (autoSend) await SendAsync();
    }

    private void UpdateMic()
    {
        string label = voiceStopping ? "正在结束语音输入" : listening ? "结束语音输入" : "开始语音输入";
        mic.Header = label;
        micButton.Content = listening ? "\uE71A" : "\uE720";
        micButton.Background = listening ? PalColors.Cyan : PalColors.Field;
        micButton.Foreground = listening ? PalColors.Background : PalColors.Cyan;
        micButton.ToolTip = label + "（Ctrl + M）";
        System.Windows.Automation.AutomationProperties.SetName(micButton, label);
    }

    internal static void ApplyVoice(SpeechSynthesizer synthesizer, string name, int rate)
    {
        var available = synthesizer.GetInstalledVoices().Where(item => item.Enabled).Select(item => item.VoiceInfo).ToArray();
        var selected = available.FirstOrDefault(item => item.Name == name) ??
            available.FirstOrDefault(item => item.Culture.Name == "zh-CN") ??
            available.FirstOrDefault(item => item.Culture.TwoLetterISOLanguageName == "zh") ??
            available.FirstOrDefault();
        if (selected != null && synthesizer.Voice.Name != selected.Name)
            synthesizer.SelectVoice(selected.Name);
        synthesizer.Rate = Math.Max(-4, Math.Min(4, rate));
    }

    internal void StopSpeech() { voice.Stop(); }

    public static void VerifyLocalSpeechAndProtocol()
    {
        string sample = "{\"output\":[{\"type\":\"reasoning\"},{\"content\":[{\"type\":\"output_text\",\"text\":\"你好，我是帕尔。\"}]}]}";
        string reply = PetChatProtocol.Parse(false, sample).Text;
        if (reply != "你好，我是帕尔。" || !PetChatProtocol.RequestBody(false, PetChatProtocol.OpenAiModel,
            new List<object> { Message("user", "你好") }, false, false).Contains("\"store\":false"))
            throw new InvalidDataException("OpenAI response parsing or request body failed.");
        PetChatProtocol.Verify();
        PetWorkBuddyChat.Verify();
        PetDeepSeekAgentChat.Verify();
        using (var synthesizer = new SpeechSynthesizer())
        using (var wave = new MemoryStream())
        {
            ApplyVoice(synthesizer, "Unavailable test voice", 0);
            var chosen = synthesizer.GetInstalledVoices().FirstOrDefault(item => item.Enabled &&
                item.VoiceInfo.Culture.Name == "zh-CN");
            if (chosen == null) throw new InvalidDataException("Windows Mandarin synthesis is unavailable.");
            ApplyVoice(synthesizer, chosen.VoiceInfo.Name, -2);
            if (synthesizer.Voice.Name != chosen.VoiceInfo.Name || synthesizer.Rate != -2)
                throw new InvalidDataException("Windows speech settings did not apply.");
            synthesizer.SetOutputToWaveStream(wave);
            synthesizer.Speak(reply);
            if (wave.Length < 1000) throw new InvalidDataException("Windows speech synthesis produced no audio.");
            var mouths = PetSpeech.ReadMouths(wave.ToArray());
            if (mouths.Distinct().Count() != 3)
                throw new InvalidDataException("Speech did not drive three mouth shapes.");
        }
        var info = ChineseRecognizer();
        if (info == null) throw new InvalidOperationException("No Chinese speech recognizer is installed.");
        using (var local = new SpeechRecognitionEngine(info)) local.LoadGrammar(new DictationGrammar());
    }
}
