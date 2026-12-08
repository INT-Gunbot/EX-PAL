using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

/// <summary>
/// Durable chat record shared by every backend: one JSON-encoded line per message, one file per
/// day under %LOCALAPPDATA%\EX-PAL\chat. Model-side memory can be rotated, reset or lost, so this
/// file is the authoritative record of what the pet actually said in its bubble.
/// </summary>
internal static class PetChatLog
{
    private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();

    internal static string Directory()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EX-PAL", "chat");
    }

    internal static void Append(string mode, string role, string text, string sessionId)
    {
        try
        {
            string folder = Directory();
            System.IO.Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "transcript-" +
                DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl");
            var record = new Dictionary<string, object>
            {
                { "ts", (long)(DateTime.UtcNow - Epoch).TotalMilliseconds },
                { "mode", mode ?? "" },
                { "role", role ?? "" },
                { "text", text ?? "" },
                { "sessionId", sessionId ?? "" }
            };
            File.AppendAllText(file, Serializer.Serialize(record) + "\n", new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
        }
    }

    /// <summary>Returns the newest user/assistant messages from today and yesterday, oldest first.</summary>
    internal static List<Dictionary<string, string>> Recent(int maxMessages)
    {
        var all = new List<KeyValuePair<long, Dictionary<string, string>>>();
        if (maxMessages <= 0) return new List<Dictionary<string, string>>();
        try
        {
            string folder = Directory();
            for (int day = 0; day < 2; day++)
            {
                string file = Path.Combine(folder, "transcript-" +
                    DateTime.Now.AddDays(-day).ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl");
                if (!File.Exists(file)) continue;
                foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] != '{') continue;
                    Dictionary<string, object> record;
                    try
                    {
                        record = Serializer.DeserializeObject(line) as Dictionary<string, object>;
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                    if (record == null) continue;
                    string role = record.ContainsKey("role") ? record["role"] as string : null;
                    string text = record.ContainsKey("text") ? record["text"] as string : null;
                    if ((role != "user" && role != "assistant") || String.IsNullOrWhiteSpace(text)) continue;
                    long ts = 0;
                    object rawTs;
                    if (record.TryGetValue("ts", out rawTs))
                    {
                        if (rawTs is int) ts = (int)rawTs;
                        else if (rawTs is long) ts = (long)rawTs;
                        else if (rawTs is double) ts = (long)(double)rawTs;
                        else if (rawTs is decimal) ts = (long)(decimal)rawTs;
                    }
                    all.Add(new KeyValuePair<long, Dictionary<string, string>>(ts,
                        new Dictionary<string, string> { { "role", role }, { "content", text } }));
                }
            }
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
        }
        all.Sort((left, right) => left.Key.CompareTo(right.Key));
        var result = new List<Dictionary<string, string>>();
        for (int i = Math.Max(0, all.Count - maxMessages); i < all.Count; i++) result.Add(all[i].Value);
        return result;
    }
}
