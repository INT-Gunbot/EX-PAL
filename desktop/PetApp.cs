using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed class PetApp : IDisposable
{
    private const string GaiaEpisode = "https://www.bilibili.com/bangumi/play/ep403079?from_spmid=666.25.episode.0";
    private const int ChatHotkeyId = 0x455850;
    private const int VoiceHotkeyId = ChatHotkeyId + 1;
    private bool voiceHotkeyRegistered;
    private const int HotkeyMessage = 0x0312;
    private const uint ModifierControl = 0x0002;
    private const uint NoRepeat = 0x4000;
    private HwndSource hotkeySource;
    private bool hotkeyRegistered;
    internal static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
    {
        {"wave","招手"}, {"nod","点头"}, {"curious","好奇探头"}, {"cheer","开心跳跃"},
        {"sleepy","困倦打盹"}, {"scan","左右巡视"}, {"stretch","伸懒腰"}, {"surprise","受到惊吓"},
        {"dance","摇摆跳舞"}, {"robotdance","机械律动"}, {"chacha","履带恰恰"},
        {"moonwalk","月球漫步"}, {"arcadevictory","街机胜利舞"},
        {"sixseven","67 · 双手交替"}, {"bow","鞠躬致意"}, {"turn","原地转圈"},
        {"glide","履带滑行"}, {"peek","左右探身"}, {"shimmy","抖肩"}, {"music","听音乐"}, {"idle","待机"}
    };
    private static readonly KeyValuePair<FaceExpression, string>[] ExpressionLabels =
    {
        new KeyValuePair<FaceExpression, string>(FaceExpression.Motion, "自动"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Neutral, "平静"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Smile, "笑眼"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Sleepy, "困倦"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Surprise, "惊讶"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Puzzled, "疑惑"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Angry, "生气"),
        new KeyValuePair<FaceExpression, string>(FaceExpression.Sunglasses, "墨镜")
    };

    private readonly PalPreferences preferences = PalPreferences.Load();
    private readonly Window window;
    private readonly Grid surface = new Grid { Background = Brushes.Transparent };
    private readonly Canvas notes = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly TextBlock[] noteGlyphs;
    private readonly PetScene pet;
    private readonly PetReplyBubble bubble;
    private readonly AgentMonitor agents;
    private readonly MediaMonitor media = new MediaMonitor();
    private readonly GameMonitor games = new GameMonitor();
    private readonly PetReminders reminders = new PetReminders(DateTimeOffset.Now, new Random());
    private readonly DispatcherTimer heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch clock = new Stopwatch();
    private readonly string[] sequence = Labels.Keys.Where(name => name != "idle" && name != "music").ToArray();
    private readonly string home;
    private PetChat chat;
    private WorkState previous;
    private FaceExpression selectedExpression;
    private DateTime lastMusic = DateTime.MinValue;
    private DateTime lastOrdinaryWorkCue = DateTime.MinValue;
    private string current = "idle";
    private bool rendering, loop, manual, turning, musicActive, gameActive, videoActive, waitingMotionPending;
    private double startX, startAngle;
    private double idleFrameOrigin, nextIdlePulse;
    private int index, next, count;

    private PetApp(bool test)
    {
        home = AppDomain.CurrentDomain.BaseDirectory;
        pet = new PetScene(Path.Combine(home, "pal-model.bin"));
        pet.Angle = preferences.Angle;
        double size = Math.Max(140, Math.Min(520, preferences.Size));
        Rect work = SystemParameters.WorkArea;
        window = new Window
        {
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
                typeof(PetApp).Assembly.GetManifestResourceStream("PalIcon")),
            Title = "EX-PAL 桌宠", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true,
            Width = size, Height = size, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = work.Right - size - 24, Top = work.Bottom - size - 14, Content = surface
        };
        surface.Children.Add(pet.View);
        noteGlyphs = new[] { "♪", "♫", "♪" }.Select(symbol => new TextBlock
        {
            Text = symbol, FontFamily = new FontFamily("Segoe UI Symbol"), FontWeight = FontWeights.Bold,
            Foreground = PalColors.Cyan, IsHitTestVisible = false, RenderTransform = new TranslateTransform()
        }).ToArray();
        foreach (var note in noteGlyphs) notes.Children.Add(note);
        surface.Children.Add(notes);
        bubble = new PetReplyBubble(surface);
        surface.ContextMenu = BuildMenu();
        window.SourceInitialized += delegate
        {
            var handle = new WindowInteropHelper(window).Handle;
            hotkeyRegistered = RegisterHotKey(handle, ChatHotkeyId, ModifierControl | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.N));
            voiceHotkeyRegistered = RegisterHotKey(handle, VoiceHotkeyId, ModifierControl | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.M));
            hotkeySource = HwndSource.FromHwnd(handle);
            hotkeySource.AddHook(HandleWindowMessage);
        };
        window.LocationChanged += delegate
        {
            bubble.FollowPet();
            if (chat != null && chat.IsVisible) chat.PlaceNextToPet();
        };
        surface.MouseLeftButtonDown += PetMouseDown;
        surface.PreviewMouseDown += PetMiddleClick;
        surface.MouseMove += (sender, e) =>
        {
            if (turning) pet.Angle = startAngle + (e.GetPosition(surface).X - startX) * 1.5;
        };
        surface.MouseLeftButtonUp += delegate { if (turning) surface.ReleaseMouseCapture(); };
        surface.LostMouseCapture += delegate { turning = false; };
        surface.MouseWheel += (sender, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) Resize(window.Width + e.Delta / 6.0);
            else pet.Angle += e.Delta / 12.0;
            e.Handled = true;
        };
        if (!test) agents = new AgentMonitor();
        heartbeat.Tick += delegate { Tick(); };
        window.Closed += delegate { heartbeat.Stop(); Render(false); bubble.Hide(); };
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("对话", OpenChat));
        menu.Items.Add(Item("语音对话", () => { OpenChat(); chat.BeginVoiceInput(); }));
        menu.Items.Add(Item("打开文件…", ChooseDesktopFile));
        menu.Items.Add(Item("设置", () =>
        {
            if (chat != null)
            {
                chat.StopSpeech();
                chat.DismissInput();
            }
            var panel = new PetSettings(window, preferences, window.Width, pet.Angle, pet.SetSpeechMouth);
            if (panel.ShowDialog() != true) return;
            Resize(preferences.Size);
            pet.Angle = preferences.Angle;
            Tick();
        }));
        var actions = new MenuItem { Header = "播放动作" };
        foreach (var action in Labels)
        {
            string name = action.Key;
            if (name == "music") continue;
            actions.Items.Add(Item(action.Value, () => Start(name, false, true)));
        }
        actions.Items.Add(Item("预览游戏动作", () => Start("gamepad", false, true)));
        actions.Items.Add(Item("吃爆米花", () => Start("popcorn", false, true)));
        menu.Items.Add(actions);
        var expressions = new MenuItem { Header = "表情" };
        foreach (var option in ExpressionLabels)
        {
            var expression = option.Key;
            var choice = new MenuItem { Header = option.Value, IsCheckable = true,
                IsChecked = expression == selectedExpression };
            choice.Click += delegate
            {
                SelectExpression(expression);
                foreach (MenuItem sibling in expressions.Items) sibling.IsChecked = sibling == choice;
            };
            expressions.Items.Add(choice);
        }
        menu.Items.Add(expressions);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("播放《盖亚奥特曼》 · 哔哩哔哩", OpenGaia));
        menu.Items.Add(Item("关于 EX-PAL", () => new PetAbout(window, OpenGaia).ShowDialog()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("恢复默认朝向", () => pet.Angle = 0));
        menu.Items.Add(Item("退出", window.Close));
        return menu;
    }

    private static MenuItem Item(string title, Action clicked)
    {
        var item = new MenuItem { Header = title };
        item.Click += delegate { clicked(); };
        return item;
    }

    private void OpenChat()
    {
        EnsureChat();
        chat.OpenInput();
    }

    private void EnsureChat()
    {
        if (chat == null)
        {
            chat = new PetChat(window, preferences, name => Start(name, false, true), pet.SetSpeechMouth);
            chat.ReplyReceived += bubble.Show;
            chat.AgentReplyReceived += bubble.ShowAgentReply;
            chat.AgentReadingCompleted += bubble.AgentReadingFinished;
            chat.ReplyReadingStarted += bubble.HoldForReading;
            chat.ReplyReadingCompleted += bubble.ReadingFinished;
            chat.WebReplyReceived += bubble.ShowWithSources;
            chat.ConfirmDesktopAction = ConfirmDesktop;
            chat.Closed += delegate { chat = null; };
        }
    }

    private IntPtr HandleWindowMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == HotkeyMessage && wParam.ToInt32() == ChatHotkeyId)
        {
            handled = true;
            if (chat != null && chat.IsVisible) chat.DismissInput();
            else OpenChat();
        }
        if (message == HotkeyMessage && wParam.ToInt32() == VoiceHotkeyId)
        {
            handled = true;
            OpenChat();
            chat.BeginVoiceInput();
        }
        return IntPtr.Zero;
    }

    private System.Threading.Tasks.Task<bool> ConfirmDesktop(string description)
    {
        if (!preferences.DesktopActions) return System.Threading.Tasks.Task.FromResult(false);
        if (preferences.DesktopWithoutConfirmation) return System.Threading.Tasks.Task.FromResult(true);
        return previous != null && previous.Phase == WorkPhase.Waiting
            ? System.Threading.Tasks.Task.FromResult(false) : bubble.ConfirmDesktop(description);
    }

    private async void ChooseDesktopFile()
    {
        if (!preferences.DesktopActions)
        {
            bubble.Show("请先在设置中开启「允许电脑操作」。");
            return;
        }
        if (chat != null) chat.DismissInput();
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要打开的文件", CheckFileExists = true, Filter = PetDesktop.FilePickerFilter
        };
        if (picker.ShowDialog(window) != true) return;
        string error;
        var selected = PetDesktop.LocalFile(picker.FileName, out error);
        if (selected == null)
        {
            bubble.Show(error);
            return;
        }
        if (await ConfirmDesktop(selected.Description) && preferences.DesktopActions)
            bubble.Show(selected.Execute());
    }

    private void PetMiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        if (chat != null && chat.IsVisible) chat.DismissInput();
        else OpenChat();
    }

    private void OpenGaia()
    {
        try
        {
            using (Process.Start(new ProcessStartInfo(GaiaEpisode) { UseShellExecute = true })) { }
        }
        catch (Win32Exception) { bubble.Show("无法打开哔哩哔哩，请检查 Windows 的默认浏览器设置。"); }
    }

    private void PetMouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            turning = surface.CaptureMouse();
            startAngle = pet.Angle;
            startX = e.GetPosition(surface).X;
            e.Handled = true;
            return;
        }
        var prior = new Point(window.Left, window.Top);
        window.DragMove();
        if (Math.Abs(window.Left - prior.X) + Math.Abs(window.Top - prior.Y) < 4) Next(true);
    }

    private void Resize(double value)
    {
        Rect work = SystemParameters.WorkArea;
        double right = window.Left + window.Width, bottom = window.Top + window.Height;
        window.Height = window.Width = Math.Max(140, Math.Min(520, value));
        if (work.Contains(right, bottom))
        {
            window.Left = Math.Max(work.Left, right - window.Width);
            window.Top = Math.Max(work.Top, bottom - window.Height);
        }
    }

    private void Start(string name, bool repeat = false, bool user = false)
    {
        current = name;
        loop = repeat;
        manual = user;
        notes.Visibility = name == "music" && repeat ? Visibility.Visible : Visibility.Collapsed;
        if (notes.Visibility == Visibility.Visible) DrawNotes(0);
        count = pet.FrameCount(name);
        index = 0;
        ShowFrame();
        clock.Restart();
        idleFrameOrigin = 0;
        nextIdlePulse = 8;
        Render(true);
    }

    private void SelectExpression(FaceExpression selected)
    {
        selectedExpression = selected;
        ShowFrame();
    }

    private void ShowFrame()
    {
        pet.SetFrame(current, index < 0 ? 0 : index, selectedExpression);
    }

    private void Next(bool user = false)
    {
        Start(sequence[next], false, user);
        next = (next + 1) % sequence.Length;
    }

    private void Render(bool active)
    {
        if (rendering == active) return;
        if (active) CompositionTarget.Rendering += Draw;
        else CompositionTarget.Rendering -= Draw;
        rendering = active;
    }

    private void Draw(object sender, EventArgs e)
    {
        AdvanceMotion(clock.Elapsed.TotalSeconds);
    }

    private void AdvanceMotion(double elapsed)
    {
        int frame = Math.Max(0, (int)((elapsed - (current == "idle" ? idleFrameOrigin : 0)) * 60));
        if (frame >= count)
        {
            if (loop) frame %= count;
            else if (current == "idle")
            {
                index = 0;
                ShowFrame();
                Render(false);
                if (manual)
                {
                    manual = false;
                    ApplyAmbient(previous, musicActive, 0, gameActive, videoActive);
                }
                return;
            }
            else
            {
                Start("idle");
                ApplyAmbient(previous, musicActive, 0, gameActive, videoActive);
                return;
            }
        }
        if (index == frame) return;
        index = frame;
        ShowFrame();
        if (notes.Visibility == Visibility.Visible) DrawNotes(elapsed);
    }

    private void DrawNotes(double elapsed)
    {
        double width = window.Width;
        for (int i = 0; i < noteGlyphs.Length; i++)
        {
            double phase = elapsed * 3 + i * 1.6;
            var note = noteGlyphs[i];
            note.FontSize = width * (i == 1 ? .10 : .076);
            note.Opacity = .72 + .22 * Math.Sin(phase);
            var shift = (TranslateTransform)note.RenderTransform;
            shift.X = width * (.64 + i * .092 + .012 * Math.Sin(phase));
            shift.Y = width * (.22 - i * .057 + .017 * Math.Cos(phase));
        }
    }

    private readonly PetSchedule schedule = new PetSchedule();
    private readonly Queue<string> scheduledQueue = new Queue<string>();

    private async void RunScheduledTask(string task)
    {
        EnsureChat();
        await chat.SendScheduledAsync(task);
    }

    private void Tick()
    {
        foreach (string task in schedule.Poll(preferences.ScheduledTasks, DateTime.Now))
            scheduledQueue.Enqueue(task);
        if (scheduledQueue.Count != 0 && !bubble.HasPendingApproval &&
            (chat == null || !chat.IsBusy))
            RunScheduledTask(scheduledQueue.Dequeue());
        if (preferences.FollowMusic && media.Playing()) lastMusic = DateTime.UtcNow;
        bool music = preferences.FollowMusic && (DateTime.UtcNow - lastMusic).TotalSeconds < 3;
        bool game = preferences.FollowGames && games.Active(preferences.ExtraGames);
        bool video = preferences.FollowVideo && media.VideoPlaying();
        WorkState work = preferences.FollowWork && agents != null ? agents.Current() : null;
        ApplyAmbient(work, music, clock.Elapsed.TotalSeconds, game, video);
        if (work == null && !music && !game && !video && current == "idle" && !manual && !bubble.IsOpen &&
            !surface.ContextMenu.IsOpen && (chat == null || !chat.IsEngaged) &&
            !window.OwnedWindows.Cast<Window>().Any(panel => panel.IsVisible && (panel is PetSettings || panel is PetAbout)))
        {
            string reminder = reminders.Take(DateTimeOffset.Now);
            if (reminder != null) bubble.Show(reminder);
        }
    }

    private void ApplyAmbient(WorkState work, bool music, double elapsed, bool game = false, bool video = false)
    {
        musicActive = music;
        gameActive = game;
        videoActive = video;
        bool changed = (work == null) != (previous == null) || (work != null && previous != null &&
            (work.Phase != previous.Phase || work.Path != previous.Path || work.Options != previous.Options));
        bool urgent = work != null && work.Phase == WorkPhase.Waiting;
        bool terminal = work != null && (work.Phase == WorkPhase.Done || work.Phase == WorkPhase.Failed);
        bool ordinaryCue = changed && work != null && !urgent && !terminal &&
            (DateTime.UtcNow - lastOrdinaryWorkCue).TotalSeconds >= 18;
        if (changed)
        {
            waitingMotionPending = urgent;
            if (previous != null && previous.Phase == WorkPhase.Waiting && !urgent) bubble.HideWorkApproval();
            if (work != null && (urgent || terminal || ordinaryCue))
            {
                string phaseText = PalPreferences.WorkLabels[Array.IndexOf(PalPreferences.WorkPhases, work.Phase.ToString())];
                string message = work.Source + " · " + phaseText;
                if (urgent)
                {
                    if (!String.IsNullOrEmpty(work.Options)) message += "\n" + work.Options;
                    bubble.ShowApproval(message, () => FocusAgent(work.Source));
                }
                else if (!bubble.IsOpen && (chat == null || !chat.IsEngaged)) bubble.Show(message);
            }
            if (ordinaryCue) lastOrdinaryWorkCue = DateTime.UtcNow;
            previous = work;
        }
        if (manual && rendering) return;
        if (urgent)
        {
            if (waitingMotionPending)
            {
                waitingMotionPending = false;
                Start(preferences.MotionFor("Waiting"));
            }
            else if (loop) Start("idle");
            else PulseIdle(elapsed, false);
            return;
        }
        if (game)
        {
            Ensure("gamepad", true);
            return;
        }
        if (video)
        {
            Ensure("popcorn", true);
            return;
        }
        if (music)
        {
            Ensure("music", true);
            return;
        }
        if (loop)
        {
            Start("idle");
            elapsed = 0;
        }
        if (work != null && changed && (terminal || ordinaryCue))
        {
            Start(preferences.MotionFor(work.Phase.ToString()));
            return;
        }
        PulseIdle(elapsed, work == null);
    }

    private void PulseIdle(double elapsed, bool free)
    {
        if (current != "idle") return;
        if (free && preferences.AutoActions && elapsed >= 30)
        {
            Next();
            return;
        }
        if (rendering || elapsed < nextIdlePulse) return;
        idleFrameOrigin = elapsed;
        nextIdlePulse = elapsed + 8;
        index = -1;
        Render(true);
    }

    private void Ensure(string motion, bool repeat)
    {
        if (current != motion || loop != repeat) Start(motion, repeat);
    }

    private static void FocusAgent(string source)
    {
        string[] names = source == "Codex" ? new[] { "ChatGPT", "Codex" } :
            new[] { source == "DSH" ? "DeepSeek Harness" : "WorkBuddy" };
        foreach (string name in names)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    IntPtr handle = process.MainWindowHandle;
                    if (handle == IntPtr.Zero) continue;
                    ShowWindowAsync(handle, 9);
                    SetForegroundWindow(handle);
                    return;
                }
            }
        }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);

    private void Test()
    {
        bubble.VerifyDesktopApproval();
        bubble.VerifyAgentReading();
        PetReminders.Verify();
        using (var observer = new AgentMonitor()) observer.VerifyFormats();
        foreach (string name in Labels.Keys)
        {
            int frames = pet.FrameCount(name);
            if (frames < 60) throw new InvalidDataException("Missing samples in " + name);
            pet.SetFrame(name, frames - 1);
        }
        if (!MediaMonitor.AllowedMediaSource("QQMusic.exe") ||
            !MediaMonitor.AllowedMediaSource("cloudmusic.exe") ||
            MediaMonitor.AllowedMediaSource("msedge.exe") || MediaMonitor.AllowedMediaSource("Chrome") ||
            MediaMonitor.AllowedMediaSource("wallpaper64.exe") || MediaMonitor.AllowedMediaSource("Spotify.exe") ||
            MediaMonitor.KnownMusicPlayer("browser-qqmusic.exe"))
            throw new InvalidOperationException("Music source allowlist failed.");
        media.Playing();
        preferences.AutoActions = true;
        Start("idle");
        foreach (var option in ExpressionLabels)
        {
            if (option.Key == FaceExpression.Motion) continue;
            SelectExpression(option.Key);
            if (pet.VisibleExpression != option.Key) throw new InvalidOperationException("Idle expression failed.");
        }
        SelectExpression(FaceExpression.Angry);
        Start("robotdance", false, true);
        AdvanceMotion(36 / 60.0 + .001);
        if (pet.VisibleExpression != FaceExpression.Angry)
            throw new InvalidOperationException("The selected expression must carry into a new motion.");
        SelectExpression(FaceExpression.Sunglasses);
        if (pet.VisibleExpression != FaceExpression.Sunglasses || index != 36)
            throw new InvalidOperationException("Changing expression must preserve the current motion frame.");
        SelectExpression(FaceExpression.Motion);
        if (pet.VisibleExpression != FaceExpression.Smile || index != 36)
            throw new InvalidOperationException("Auto expression must restore the current motion's face.");
        SelectExpression(FaceExpression.Sunglasses);
        AdvanceMotion(count / 60.0 + .001);
        if (current != "idle" || pet.VisibleExpression != FaceExpression.Sunglasses)
            throw new InvalidOperationException("The selected expression did not persist after motion.");
        SelectExpression(FaceExpression.Motion);
        Render(false);
        ApplyAmbient(null, false, 29.99);
        if (current != "idle") throw new InvalidOperationException("Auto motion started too early.");
        if (!rendering) throw new InvalidOperationException("Idle animation did not pulse.");
        ApplyAmbient(null, false, 30);
        if (current == "idle") throw new InvalidOperationException("Auto motion did not start.");
        ApplyAmbient(null, true, 0);
        if (current != "music" || !loop || notes.Visibility != Visibility.Visible || noteGlyphs.Length != 3)
            throw new InvalidOperationException("Music level did not loop with notes.");
        SelectExpression(FaceExpression.Sunglasses);
        AdvanceMotion(.25);
        if (pet.VisibleExpression != FaceExpression.Sunglasses || current != "music" || notes.Visibility != Visibility.Visible)
            throw new InvalidOperationException("The selected expression must also override the music clip's face.");
        SelectExpression(FaceExpression.Motion);
        var playback = surface.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "播放动作"));
        var robotDance = playback.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "机械律动"));
        robotDance.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (current != "robotdance" || count != 480)
            throw new InvalidOperationException("The robot dance menu must start the full eight-second clip.");
        ApplyAmbient(null, true, 1);
        AdvanceMotion((count - 1) / 60.0 + .001);
        if (current != "robotdance" || index != count - 1 || notes.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Music interrupted the selected motion.");
        AdvanceMotion(count / 60.0 + .001);
        if (current != "music" || !loop || notes.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Music did not resume after the selected motion.");
        Start("nod", false, true);
        ApplyAmbient(null, false, 0);
        AdvanceMotion(count / 60.0 + .001);
        if (current != "idle" || notes.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Stopped music resumed after a selected motion.");
        if (!GameMonitor.IsGame(@"D:\SteamLibrary\steamapps\common\Stardew Valley\Stardew Valley.exe", "") ||
            !GameMonitor.IsGame(@"D:\Games\My Game.exe", "另一个游戏，My Game") ||
            GameMonitor.IsGame("wallpaper64.exe", "") || GameMonitor.IsGame("obs64.exe", "") ||
            GameMonitor.IsGame("msedge.exe", "") || GameMonitor.IsGame("notes.exe", ""))
            throw new InvalidOperationException("Foreground game classification failed.");
        var previewGame = playback.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "预览游戏动作"));
        previewGame.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (current != "gamepad" || loop || count != 360 || pet.ControllerState != 1)
            throw new InvalidOperationException("The one-shot game preview failed.");
        AdvanceMotion(count / 60.0 + .001);
        if (current != "idle" || pet.ControllerState != 0)
            throw new InvalidOperationException("The game preview did not dismiss the controller.");
        ApplyAmbient(null, true, 0, true);
        if (current != "gamepad" || !loop || notes.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("The foreground game must take precedence over music.");
        AdvanceMotion(90 / 60.0 + .001);
        if (pet.ControllerState != 2) throw new InvalidOperationException("The D-pad flash did not start.");
        SelectExpression(FaceExpression.Sunglasses);
        AdvanceMotion(183 / 60.0 + .001);
        if (pet.ControllerState != 3 || pet.VisibleExpression != FaceExpression.Sunglasses)
            throw new InvalidOperationException("The face-key flash or selected expression was lost.");
        AdvanceMotion(193 / 60.0 + .001);
        if (pet.ControllerState != 1) throw new InvalidOperationException("The key flash did not turn off.");
        Start("nod", false, true);
        ApplyAmbient(null, true, 0, true);
        if (current != "nod" || pet.ControllerState != 0)
            throw new InvalidOperationException("The game interrupted a manual action.");
        AdvanceMotion(count / 60.0 + .001);
        if (current != "gamepad" || !loop || pet.ControllerState != 1)
            throw new InvalidOperationException("The game animation did not resume after the manual action.");
        ApplyAmbient(null, true, 0, false);
        if (current != "music" || pet.ControllerState != 0 || notes.Visibility != Visibility.Visible)
            throw new InvalidOperationException("The controller did not clear after leaving the game.");
        if (!MediaMonitor.IsVideo("msedge.exe", Windows.Media.MediaPlaybackType.Video) ||
            MediaMonitor.IsVideo("QQMusic.exe", Windows.Media.MediaPlaybackType.Video) ||
            MediaMonitor.IsVideo("chrome.exe", Windows.Media.MediaPlaybackType.Music) ||
            !MediaMonitor.HasVideoSiteTitle("片名_哔哩哔哩_bilibili - Microsoft Edge") ||
            MediaMonitor.HasVideoSiteTitle("播放列表 - YouTube Music - Google Chrome"))
            throw new InvalidOperationException("Video classification failed.");
        ApplyAmbient(null, true, 0, false, true);
        if (current != "popcorn" || !loop || pet.ControllerState != 4 || notes.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Playing video did not start the popcorn loop.");
        AdvanceMotion(100 / 60.0 + .001);
        if (pet.ControllerState != 5) throw new InvalidOperationException("Popcorn bite was not sampled.");
        ApplyAmbient(null, true, 0);
        if (current != "music" || pet.ControllerState != 0)
            throw new InvalidOperationException("Popcorn did not clear after video playback ended.");
        SelectExpression(FaceExpression.Motion);
        var busy = new WorkState { Source = "Codex", Phase = WorkPhase.Working, Path = "fixture",
            Time = DateTime.UtcNow };
        ApplyAmbient(busy, false, 0);
        if (current != preferences.MotionFor("Working") || loop)
            throw new InvalidOperationException("Ordinary work motion must play once.");
        Start("idle");
        Render(false);
        ApplyAmbient(busy, false, 8);
        if (current != "idle" || !rendering)
            throw new InvalidOperationException("Unchanged work state must allow idle pulses.");
        var middleClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle)
        { RoutedEvent = Mouse.PreviewMouseDownEvent };
        surface.RaiseEvent(middleClick);
        if (!middleClick.Handled || chat == null || !chat.IsVisible)
            throw new InvalidOperationException("Middle-click did not open chat.");
        chat.VerifyBubbleFlow();
        if (!bubble.IsOpen) throw new InvalidOperationException("Reply bubble failed.");
        var secondClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle)
        { RoutedEvent = Mouse.PreviewMouseDownEvent };
        surface.RaiseEvent(secondClick);
        if (!secondClick.Handled || chat.IsVisible)
            throw new InvalidOperationException("Second middle-click did not hide chat.");
        ApplyAmbient(new WorkState { Source = "Codex", Phase = WorkPhase.Waiting, Path = "fixture",
            Options = "允许 / 拒绝", Time = DateTime.UtcNow }, false, 0);
        if (!bubble.IsOpen || current != preferences.MotionFor("Waiting"))
            throw new InvalidOperationException("Approval bubble failed.");
        var settings = new PetSettings(window, new PalPreferences { PersonaPrompt = "帕尔收到。" },
            window.Width, pet.Angle, pet.SetSpeechMouth);
        settings.Show();
        var settingsLayout = (DockPanel)settings.Content;
        var navigation = settingsLayout.Children.OfType<ListBox>().Single();
        var page = settingsLayout.Children.OfType<ScrollViewer>().Single();
        if (navigation.Items.Count != 5 || navigation.SelectedIndex != 0)
            throw new InvalidOperationException("Settings navigation did not initialize.");
        navigation.SelectedIndex = 1;
        var settingsPanel = (Panel)page.Content;
        var persona = settingsPanel.Children.OfType<TextBox>()
            .SingleOrDefault(editor => System.Windows.Automation.AutomationProperties.GetName(editor) == "人设提示词");
        if (persona == null || !persona.AcceptsReturn || persona.Text != "帕尔收到。")
            throw new InvalidOperationException("Persona prompt editor did not load the saved value.");
        persona.Text = "切换页面后保留。";
        navigation.SelectedIndex = 3;
        if (!((Panel)page.Content).Children.OfType<PasswordBox>().Any())
            throw new InvalidOperationException("The search page has no API key field.");
        navigation.SelectedIndex = 1;
        if (!ReferenceEquals(page.Content, settingsPanel) || persona.Text != "切换页面后保留。")
            throw new InvalidOperationException("Page changes discarded unsaved settings.");
        settings.Close();
        var search = PetWebSearch.Parse("{\"web\":{\"results\":[{\"title\":\"NASA &amp; Space\",\"url\":\"https://www.nasa.gov/\"},{\"url\":\"file:///C:/private\"},{\"url\":\"https://www.nasa.gov/\"}]}}");
        if (search.Count != 1 || search[0].Title != "NASA & Space" || PetWebSearch.Query("/search NASA") != "NASA" ||
            PetWebSearch.Query("帮我搜索：卫星") != "卫星" || PetWebSearch.Query("今天聊聊") != null ||
            !PetWebSearch.Address("a&b", false).AbsoluteUri.EndsWith("q=a%26b", StringComparison.Ordinal))
            throw new InvalidOperationException("Standalone web search parsing or routing failed.");
        var about = new PetAbout(window, () => { });
        about.Show();
        if (!about.IsVisible || !surface.ContextMenu.Items.OfType<MenuItem>()
            .Any(item => Equals(item.Header, "播放《盖亚奥特曼》 · 哔哩哔哩")))
            throw new InvalidOperationException("About window or Gaia menu item missing.");
        about.Close();
        PetChat.VerifyLocalSpeechAndProtocol();
    }

    public void Dispose()
    {
        if (hotkeySource != null) hotkeySource.RemoveHook(HandleWindowMessage);
        if (voiceHotkeyRegistered) UnregisterHotKey(new WindowInteropHelper(window).Handle, VoiceHotkeyId);
        if (hotkeyRegistered) UnregisterHotKey(new WindowInteropHelper(window).Handle, ChatHotkeyId);
        if (agents != null) agents.Dispose();
        pet.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [STAThread]
    public static int Main(string[] args)
    {
        // Verification switch: run one real agent turn and dump the result.
        if (args.Length >= 3 && args[0] == "--agent-smoke")
        {
            string smokeError;
            string smokeReply = PetDeepSeekAgentChat.Reply(args[1], null, null, null, null, out smokeError, 180000);
            File.WriteAllText(args[2], (smokeReply == null ? "ERROR: " + smokeError : "OK: " + smokeReply) + "\n");
            return smokeReply == null ? 2 : 0;
        }
        // Verification switch: exercise the agent parser and the durable chat log without speech.
        if (args.Length >= 2 && args[0] == "--agent-verify")
        {
            try
            {
                PetDeepSeekAgentChat.Verify();
                PetChatLog.Recent(1);
                File.WriteAllText(args[1], "OK\n", new UTF8Encoding(false));
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(args[1], "ERROR: " + ex.Message + "\n", new UTF8Encoding(false));
                return 1;
            }
        }
        // Verification switch: exercise the spoken desktop-action parser (web pages resolve, not opened).
        if (args.Length >= 3 && args[0] == "--desktop-probe")
        {
            string probeError;
            PetDesktopAction probe = PetDesktop.Direct(args[1], out probeError);
            string text = probe == null
                ? "NONE " + (probeError ?? "")
                : probe.Description + (probe.Description.StartsWith("打开网页", StringComparison.Ordinal) ? "\nNOT LAUNCHED" : "\nEXEC: " + probe.Execute());
            File.WriteAllText(args[2], text + "\n", new UTF8Encoding(false));
            return probe == null ? 1 : 0;
        }
        // Verification switch: synthesize a voice sample and write the wave file.
        if (args.Length >= 4 && args[0] == "--speech-probe")
        {
            int speechRate = args.Length >= 5 ? Int32.Parse(args[4], CultureInfo.InvariantCulture) : 0;
            byte[] probeWave = PetSpeech.ProbeWave(args[1], args[2], speechRate);
            if (probeWave == null)
            {
                File.WriteAllText(args[3], "FAILED", new UTF8Encoding(false));
                return 1;
            }
            File.WriteAllBytes(args[3], probeWave);
            return 0;
        }
        // Verification switch: speak with the current preferences voice and log the path taken.
        if (args.Length >= 2 && args[0] == "--speech-speak")
        {
            var prefs = PalPreferences.Load();
            var speech = new PetSpeech(delegate { });
            string line = "voice=" + prefs.VoiceName + " rate=" + prefs.VoiceRate;
            File.WriteAllText(args[1], line + Environment.NewLine, new UTF8Encoding(false));
            var finished = new System.Threading.ManualResetEvent(false);
            speech.Speak("你好，我是帕尔。数字普惠金融正在让更多小微企业获得资金支持，我随时可以帮你查资料、开网页、整理文档。",
                prefs.VoiceName, prefs.VoiceRate, null, delegate { finished.Set(); });
            finished.WaitOne(60000);
            speech.Dispose();
            return 0;
        }        // Verification switch: synthesize a multi-sentence reply as one joined wave.
        if (args.Length >= 2 && args[0] == "--speech-join")
        {
            int joinStart = Environment.TickCount;
            byte[] joined = PetSpeech.JoinProbe("你好，我是帕尔。数字普惠金融正在让更多小微企业获得资金支持，我随时可以帮你查资料、开网页、整理文档。");
            int joinMs = Environment.TickCount - joinStart;
            if (joined == null) return 1;
            File.WriteAllBytes(args[1], joined);
            File.WriteAllText(args[1] + ".txt", "{\"ms\":" + joinMs + ",\"bytes\":" + joined.Length + "}\n", new UTF8Encoding(false));
            return 0;
        }        // Verification switch: measure local voice latency (cold start vs warm).
        if (args.Length >= 2 && args[0] == "--speech-bench")
        {
            int benchStart = Environment.TickCount;
            byte[] benchCold = PetSpeech.ProbeWave("帕尔测试语音，一二三。", PetSpeech.LocalBilingual, 0);
            int benchColdMs = Environment.TickCount - benchStart;
            benchStart = Environment.TickCount;
            byte[] benchWarm = PetSpeech.ProbeWave("帕尔测试语音，一二三。", PetSpeech.LocalBilingual, 0);
            int benchWarmMs = Environment.TickCount - benchStart;
            benchStart = Environment.TickCount;
            byte[] edgeCold = PetSpeech.ProbeWave("帕尔测试语音，一二三。", PetSpeech.EdgeBilingual, 0);
            int edgeColdMs = Environment.TickCount - benchStart;
            benchStart = Environment.TickCount;
            byte[] edgeWarm = PetSpeech.ProbeWave("帕尔测试语音，一二三。", PetSpeech.EdgeBilingual, 0);
            int edgeWarmMs = Environment.TickCount - benchStart;
            bool benchOk = benchCold != null && benchWarm != null && edgeCold != null && edgeWarm != null;
            File.WriteAllText(args[1], "{\"cold\":" + benchColdMs + ",\"warm\":" + benchWarmMs +
                ",\"edgeCold\":" + edgeColdMs + ",\"edgeWarm\":" + edgeWarmMs +
                ",\"ok\":" + (benchOk ? "true" : "false") + "}\n", new UTF8Encoding(false));
            return benchOk ? 0 : 1;
        }
        // Verification switch: open a web page through the same path the chat bubble uses.
        if (args.Length >= 2 && args[0] == "--open-probe")
        {
            string openProbeError;
            PetDesktopAction openProbe = PetDesktop.Direct(args[1], out openProbeError);
            string openAddress = args[1];
            if (openProbe != null)
            {
                string[] openLines = openProbe.Description.Split('\n');
                if (openLines.Length > 1 && openLines[1].Trim().Length != 0) openAddress = openLines[1].Trim();
            }
            Uri url = PetDesktop.WebUrl(openAddress);
            if (url == null)
            {
                if (args.Length >= 3) File.WriteAllText(args[2], "BAD URL", new UTF8Encoding(false));
                return 2;
            }
            try
            {
                PetDesktop.Launch(url.AbsoluteUri);
                if (args.Length >= 3) File.WriteAllText(args[2], "LAUNCHED " + url.AbsoluteUri, new UTF8Encoding(false));
                return 0;
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                      ex is System.ComponentModel.Win32Exception)) throw;
                if (args.Length >= 3) File.WriteAllText(args[2], "FAILED " + ex.Message, new UTF8Encoding(false));
                return 1;
            }
        }

        // Verification switch: prove this process can write the file the agent profile needs.
        if (args.Length >= 2 && args[0] == "--groups-probe")
        {
            var probeStart = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c whoami /groups",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var probeProcess = System.Diagnostics.Process.Start(probeStart))
            {
                string groups = probeProcess.StandardOutput.ReadToEnd();
                probeProcess.WaitForExit();
                File.WriteAllText(args[1], groups, new UTF8Encoding(false));
            }
            return 0;
        }
        if (args.Length >= 3 && args[0] == "--write-probe")
        {
            try
            {
                File.WriteAllText(args[1], "probe\n", new UTF8Encoding(false));
                File.WriteAllText(args[2], "OK\n", new UTF8Encoding(false));
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(args[2], "FAIL: " + ex.GetType().Name + " " + ex.Message + "\n", new UTF8Encoding(false));
                return 1;
            }
        }
        // One-time maintenance switch: hand chat to the local DeepSeek Harness agent.
        // An optional second argument sets the agent workspace directory.
        if (args.Length >= 1 && args[0] == "--use-agent-chat")
        {
            try
            {
                var prefs = PalPreferences.Load();
                prefs.UseAgentChat = true;
                prefs.UseWorkBuddyChat = false;
                prefs.UseCompatibleChat = false;
                if (args.Length >= 2 && args[1].Trim().Length != 0)
                    prefs.AgentWorkspace = args[1].Trim();
                prefs.Save();
                return 0;
            }
            catch (IOException) { return 1; }
            catch (System.Security.Cryptography.CryptographicException) { return 1; }
            catch (UnauthorizedAccessException) { return 1; }
        }
        // One-time maintenance switch: move chat to the WorkBuddy CLI backend.
        if (args.Length >= 1 && args[0] == "--use-workbuddy-chat")
        {
            try
            {
                var prefs = PalPreferences.Load();
                prefs.UseWorkBuddyChat = true;
                prefs.WorkBuddyModel = PetWorkBuddyChat.DefaultModel;
                prefs.UseCompatibleChat = false;
                prefs.Save();
                return 0;
            }
            catch (IOException) { return 1; }
            catch (System.Security.Cryptography.CryptographicException) { return 1; }
            catch (UnauthorizedAccessException) { return 1; }
        }
        bool test = args.Length >= 2 && args[0] == "--self-test";
        bool owner;
        using (var single = new Mutex(true, test ? "Local\\EX-PAL.Test" : "Local\\EX-PAL.Desktop", out owner))
        {
            if (!owner) return 0;
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                using (var host = new PetApp(test))
                {
                    host.Start("idle");
                    System.Threading.Tasks.Task.Run(() => PetSpeech.WarmupWorker());
                    if (test)
                    {
                        host.window.ContentRendered += delegate
                        {
                            try
                            {
                                host.Test();
                                File.WriteAllText(args[1], "Verified game classification, controller flashes, ambient priorities, speech, local tools and menus.");
                            }
                            catch (Exception ex) { File.WriteAllText(args[1], ex.ToString()); app.Shutdown(1); return; }
                            app.Shutdown();
                        };
                    }
                    else host.heartbeat.Start();
                    return app.Run(host.window);
                }
            }
            catch (Exception ex)
            {
                if (test) File.WriteAllText(args[1], ex.ToString());
                else MessageBox.Show("EX-PAL 启动失败。请确认程序和模型文件在同一文件夹。", "EX-PAL");
                return 1;
            }
        }
    }
}
