using System;
using System.Collections.Generic;
using System.Globalization;

internal sealed class PetSchedule
{
    private DateTime day;
    private DateTime lastPoll;
    private readonly HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
    private string source;
    private List<KeyValuePair<TimeSpan, string>> tasks;

    internal static List<KeyValuePair<TimeSpan, string>> Parse(string input)
    {
        var result = new List<KeyValuePair<TimeSpan, string>>();
        foreach (string raw in (input ?? "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            int separator = line.IndexOf('|');
            TimeSpan time;
            if (separator < 0 || !TimeSpan.TryParseExact(line.Substring(0, separator).Trim(),
                @"hh\:mm", CultureInfo.InvariantCulture, out time)) return null;
            string text = line.Substring(separator + 1).Trim();
            if (text.Length == 0) return null;
            result.Add(new KeyValuePair<TimeSpan, string>(time, text));
        }
        return result;
    }

    internal IEnumerable<string> Poll(string input, DateTime now)
    {
        var minute = now.Date.AddHours(now.Hour).AddMinutes(now.Minute);
        bool changed = tasks == null || source != input;
        if (changed) { source = input; tasks = Parse(input); }
        if (day != now.Date) { day = now.Date; shown.Clear(); }
        DateTime previous = changed || lastPoll.Date != now.Date || lastPoll > minute
            ? minute.AddMinutes(-1) : lastPoll;
        lastPoll = minute;
        if (tasks == null) yield break;
        foreach (var task in tasks)
        {
            DateTime due = day.Add(task.Key);
            if (due <= minute && (due > previous || due == minute) &&
                shown.Add(task.Key + "|" + task.Value)) yield return task.Value;
        }
    }
}
