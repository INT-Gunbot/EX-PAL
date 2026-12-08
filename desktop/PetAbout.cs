using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed class PetAbout : Window
{
    internal PetAbout(Window owner, Action openGaia)
    {
        Owner = owner;
        Title = "关于 EX-PAL";
        Width = 438;
        MaxHeight = SystemParameters.WorkArea.Height - 36;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = PalColors.Background;
        var content = new StackPanel { Margin = new Thickness(22) };
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var hero = new StackPanel();
        hero.Children.Add(new TextBlock { Text = "EX-PAL", Foreground = PalColors.Cyan, FontSize = 34,
            FontWeight = FontWeights.SemiBold });
        hero.Children.Add(new TextBlock { Text = "来自《盖亚奥特曼》的 Windows 桌面伙伴",
            Foreground = PalColors.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        content.Children.Add(PalColors.Card(hero, PalColors.Panel, PalColors.Line, 8, new Thickness(15, 12, 15, 14)));
        AddSection(content, "项目缘起", "参考剧集画面重建了帕尔的三联脸屏、装甲和履带。作品为爱好者制作的非官方桌宠。");
        AddSection(content, "桌面互动", "模型用 Blender 建模和绑定，动作以 60 帧采样。左键轮播动作，Shift + 拖动转向，Ctrl + 滚轮缩放。右键可选动作、表情和聊天。");
        AddSection(content, "陪你工作", "帕尔能跟随 Codex、WorkBuddy 和 DSH 的本机工作状态，也会随 QQ 音乐和网易云音乐播放摆动。空闲时会用气泡弹出生活小提醒。");
        var watch = new Button { Content = "在哔哩哔哩观看《盖亚奥特曼》", Foreground = PalColors.Background,
            Background = PalColors.Cyan, BorderBrush = PalColors.Cyan, HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 17, 0, 0) };
        watch.Click += delegate { openGaia(); };
        content.Children.Add(watch);
    }

    private static void AddSection(Panel content, string title, string description)
    {
        content.Children.Add(new TextBlock { Text = title, Foreground = PalColors.Cyan, FontSize = 14,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 15, 0, 4) });
        content.Children.Add(new TextBlock { Text = description, Foreground = PalColors.Text,
            TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 });
    }
}
