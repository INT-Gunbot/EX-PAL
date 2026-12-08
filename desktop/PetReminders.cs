using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class PetReminders
{
    private sealed class TimeWindow
    {
        internal readonly int Start, End;
        internal readonly string[] Messages;

        internal TimeWindow(int start, int end, string[] messages)
        {
            Start = start;
            End = end;
            Messages = messages;
        }

        internal bool Contains(int minute) { return Start <= minute && minute < End; }
    }

    private static readonly TimeWindow[] Windows =
    {
        new TimeWindow(7 * 60, 9 * 60, new[]
        {
            "早饭时间到了，给自己准备点吃的吧。",
            "早上吃点喜欢的，慢慢开启新的一天。",
            "要是还没吃早饭，可以先来点简单的。",
            "给早餐留几分钟，坐下来好好吃。",
            "早餐时间，顺手给自己倒杯水吧。",
        }),
        new TimeWindow(11 * 60 + 30, 13 * 60 + 30, new[]
        {
            "午饭时间到了，先把手头的事放一放吧。",
            "午饭吃点喜欢的，回来再接着忙。",
            "如果还没吃午饭，挑个好收尾的地方停一下吧。",
            "帕尔来提醒你，别让午饭一直等着。",
            "给自己留点吃午饭的时间，慢慢吃就好。",
        }),
        new TimeWindow(17 * 60 + 30, 20 * 60, new[]
        {
            "晚饭时间到了，记得给自己留个吃饭的空档。",
            "如果还没吃晚饭，先去找点喜欢吃的吧。",
            "手头的事可以存个进度，留点时间吃晚饭。",
            "去吃顿晚饭吧，帕尔在桌面上等你。",
            "想好晚饭吃什么了吗？可以先挑个简单的。",
        }),
        new TimeWindow(21 * 60 + 30, 23 * 60, new[]
        {
            "有些晚了，手头的事可以留到明天继续。",
            "准备收尾吧，早点休息。",
            "要是准备睡了，先把明天要做的事简单记一下。",
            "可以把屏幕调暗一点，慢慢准备睡觉了。",
            "帕尔提醒你早点睡，剩下的事明天再想。",
        }),
    };

    private static readonly string[] General =
    {
        "要多喝水哦，杯子在手边的话就喝两口。",
        "眼睛休息一下，看看窗外的远处吧。",
        "眨眨眼，放松一下盯着屏幕的眼睛。",
        "肩膀抬起来了吗？轻轻放下来吧。",
        "把手从鼠标上挪开，活动一下手指。",
        "松松下巴，别一直咬着牙。",
        "坐累了的话，起身走几步吧。",
        "换个坐姿，让背靠一会儿椅背。",
        "双脚踩稳地面，腿可以放松一点。",
        "把屏幕上的小字放大一点，眼睛能轻松些。",
        "渴了就喝水，帕尔帮你记着。",
        "窗外有风的话，可以开会儿窗透透气。",
        "屏幕太亮的话，调到眼睛舒服的程度吧。",
        "手腕有点紧？把手摊开，轻轻转一转。",
        "屋里光线暗的话，可以开一盏灯。",
        "看看桌上有没有空杯子，顺手收一下吧。",
        "有点累就先歇一小会儿。",
        "停一下，做两次舒服的深呼吸。",
        "工作卡住时，可以先把卡点写成一句话。",
        "先完成眼前这一小步就好。",
        "灵感冒出来了？写几个关键词就够了。",
        "记得存一下手头的进度。",
        "重要的文件可以顺手备一份。",
        "先看看有没有还没保存的文档。",
        "下载的文件改个好认的名字，下次更好找。",
        "浏览器标签太挤？收起几个暂时用不上的。",
        "把常用的文件夹留在手边，下次少找一会儿。",
        "临时关掉几条通知，给手头的事留点安静。",
        "回到任务列表，挑一件最想先做的吧。",
        "脑子里装的事太多，就写在纸上腾点地方。",
        "要切换任务的话，给下一次的自己留个进度。",
        "做完一件小事也可以划掉它，看看已经走了多远。",
        "给复杂的任务挑一个能立刻开始的小步骤。",
        "太多选项时，可以先试一个容易撤回的。",
        "如果一段文字读不下去，试试念出第一句。",
        "给正在写的东西先起个临时名字吧。",
        "先想想这件事做到什么程度就够了。",
        "犹豫很久的细节，可以标一下再继续。",
        "手里有点忙乱的话，留一个窗口在最前面。",
        "暂时用不到的网页，可以收进书签。",
        "记得检查耳机的音量，听着舒服就好。",
        "戴耳机有点闷的话，可以摘下来歇一会儿。",
        "手边有纸巾或水杯挡着鼠标吗？给手留点空间。",
        "伸伸腿，给膝盖腾一点地方。",
        "打字太用力了吗？用轻一点的力度试试。",
        "把常用的东西挪近一点，少伸几次胳膊。",
        "抬头看看远处的颜色，给眼睛换个焦点。",
        "眼睛干的时候，先停一下，多眨几次眼。",
        "换个角度看看屏幕，避开恼人的反光。",
        "屏幕太靠前的话，可以稍微往后推一点。",
        "椅子坐着有点高的话，调到脚能踩实的位置。",
        "不用一直维持同一个坐姿，舒服一点更重要。",
        "喝口水再继续，帕尔帮你看着桌面。",
        "把拳头张开，轻轻伸展一下手掌。",
        "起来接杯水，顺便走两步吧。",
        "垫在手腕下的东西太硬的话，可以挪开一点。",
        "如果一直低着头，抬起头看一眼周围吧。",
        "桌面有点挤？先腾出放水杯的一小块。",
        "随手把散开的充电线理到边上吧。",
        "手冷的话，搓搓手再继续打字。",
        "空调吹得不舒服的话，换个风向试试。",
        "久坐之后，可以伸展一下背和肩。",
        "把肩膀往后轻轻绕一圈吧。",
        "试试放松眉毛，帕尔帮你把屏幕盯一会儿。",
        "把视线从屏幕移开，看看屋里最远的地方。",
        "电脑合盖前记得保存，有进度就给自己留张便签。",
        "发文件前可以看一眼附件是不是选对了。",
        "改完文档，记得看一眼文件名和保存位置。",
        "遇到反复出现的小问题，可以记下它什么时候发生。",
        "如果想不起来刚做了什么，翻一下自己留下的笔记。",
        "试着把烦人的待办改写成一个具体动作。",
        "如果某个细节想不通，画两笔看看。",
        "做完一段工作，给自己一个停顿再接下一段。",
        "水杯空了吗？去添一点吧。",
        "如果觉得闷，可以离开屏幕走一小圈。",
        "深呼吸一口，慢一点也可以。",
        "看一看手边有没有什么能顺手收好的。",
        "头往两边轻轻转一下，动作轻一点就好。",
        "别靠太近看屏幕，把字调大一点也行。",
        "手头的事情做完一段了？给自己几分钟放松一下。",
    };

    private readonly Random random;
    private readonly List<string> remaining = new List<string>();
    private readonly DateTime[] lastShown = new DateTime[Windows.Length];
    private DateTimeOffset next;
    private string lastGeneral;

    internal PetReminders(DateTimeOffset now, Random random)
    {
        this.random = random;
        next = NextTime(now);
    }

    private DateTimeOffset NextTime(DateTimeOffset now)
    {
        return now.AddMinutes(random.Next(20, 36));
    }

    internal string Take(DateTimeOffset now)
    {
        if (now < next || now.Hour < 7 || now.Hour >= 23) return null;
        next = NextTime(now);
        int minute = now.Hour * 60 + now.Minute;
        for (int i = 0; i < Windows.Length; i++)
        {
            var window = Windows[i];
            if (!window.Contains(minute) || lastShown[i] == now.Date) continue;
            lastShown[i] = now.Date;
            return window.Messages[random.Next(window.Messages.Length)];
        }

        if (remaining.Count == 0) remaining.AddRange(General);
        int index = random.Next(remaining.Count);
        if (remaining[index] == lastGeneral) index = (index + 1) % remaining.Count;
        lastGeneral = remaining[index];
        remaining.RemoveAt(index);
        return lastGeneral;
    }

    internal static void Verify()
    {
        if (General.Concat(Windows.SelectMany(window => window.Messages)).Distinct().Count() != 100)
            throw new InvalidOperationException("Reminder catalog must contain 100 different messages.");
        var day = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(8));
        foreach (var window in Windows)
        {
            var start = day.AddMinutes(window.Start);
            var end = day.AddMinutes(window.End);
            var scheduler = new PetReminders(start.AddHours(-1), new Random(42));
            if (window.Messages.Contains(scheduler.Take(start.AddTicks(-1))) ||
                !window.Contains(window.Start) || window.Contains(window.End))
                throw new InvalidOperationException("Reminder time boundaries failed.");
            scheduler.next = start;
            if (!window.Messages.Contains(scheduler.Take(start)) ||
                scheduler.Take(start.AddMinutes(19)) != null ||
                window.Messages.Contains(scheduler.Take(start.AddMinutes(35))))
                throw new InvalidOperationException("Timed reminder schedule failed.");
            scheduler = new PetReminders(start.AddHours(-1), new Random(42));
            if (window.Messages.Contains(scheduler.Take(end)))
                throw new InvalidOperationException("An expired reminder appeared.");
            if (!window.Messages.Contains(scheduler.Take(start.AddDays(1))))
                throw new InvalidOperationException("Timed reminder did not reset on the next day.");
        }

        var morning = day.AddHours(10);
        var reminders = new PetReminders(day, new Random(42));
        if (reminders.Take(day.AddHours(6)) != null || reminders.Take(day.AddHours(23)) != null)
            throw new InvalidOperationException("Quiet hours failed.");
        var seen = new HashSet<string>();
        for (int i = 0; i < General.Length; i++)
        {
            if (!seen.Add(reminders.Take(morning.AddDays(i))))
                throw new InvalidOperationException("General reminder repeated before the pool was exhausted.");
        }
        if (!seen.SetEquals(General))
            throw new InvalidOperationException("General reminder pool was incomplete.");
    }
}
