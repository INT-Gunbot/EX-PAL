using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class PetWebSearch
{
    internal static string Query(string text)
    {
        var match = Regex.Match(text, @"^(?:/(?:搜索|search)|(?:请)?(?:帮我)?(?:联网搜索|搜索一下|搜索|搜一下))(?=\s|[:：]|\p{IsCJKUnifiedIdeographs}|$)[\s:：]*(.*)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    internal static Uri Address(string query, bool api)
    {
        return new Uri((api ? "https://api.search.brave.com/res/v1/web/search?count=3&q=" :
            "https://www.bing.com/search?q=") + Uri.EscapeDataString(query));
    }

    internal static List<PetChatProtocol.WebSource> Parse(string body)
    {
        var result = new List<PetChatProtocol.WebSource>();
        var json = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
        object value;
        if (json == null || !json.TryGetValue("web", out value)) return result;
        var web = value as Dictionary<string, object>;
        if (web == null || !web.TryGetValue("results", out value)) return result;
        var items = value as object[];
        if (items == null) return result;
        foreach (var entry in items)
        {
            var item = entry as Dictionary<string, object>;
            if (item == null || !item.TryGetValue("url", out value)) continue;
            var address = PetDesktop.WebUrl(value as string);
            if (address == null || result.Exists(source => source.Address.Equals(address))) continue;
            string title = item.TryGetValue("title", out value) ? value as string : null;
            title = WebUtility.HtmlDecode(Regex.Replace(title ?? "", "<[^>]*>", "")).Trim();
            if (title.Length > 70) title = title.Substring(0, 69) + "…";
            result.Add(new PetChatProtocol.WebSource { Address = address, Title = title.Length == 0 ? address.Host : title });
            if (result.Count == 3) break;
        }
        return result;
    }
}
