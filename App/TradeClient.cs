using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sidekick;

public sealed record Item(string ItemClass, string Rarity, string Name, string TypeLine);

public sealed class TradeClient : IDisposable
{
    private readonly HttpClient http;
    private string? league;
    private DateTimeOffset expires;

    public TradeClient(HttpMessageHandler? handler = null)
    {
        http = new HttpClient(handler ?? new HttpClientHandler())
        {
            BaseAddress = new Uri("https://www.pathofexile.com/api/trade2/"),
            Timeout = TimeSpan.FromSeconds(15)
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Waystone/{Updater.VersionText} (contact: github.com/kettarry)");
    }

    public void Dispose() => http.Dispose();

    public static Item Parse(string text)
    {
        var lines = text.Trim().Split('\n', StringSplitOptions.TrimEntries)
            .TakeWhile(s => !Regex.IsMatch(s, "^-{8,}$")).ToArray();
        var category = lines.FirstOrDefault(s => s.StartsWith("Item Class:", StringComparison.Ordinal))?[11..].Trim();
        int i = Array.FindIndex(lines, s => s.StartsWith("Rarity:", StringComparison.Ordinal));
        if (i < 0 || i + 1 >= lines.Length || lines[i][7..].Trim().Length == 0 || lines[i+1].Length == 0)
            throw new FormatException("Нужны Rarity: и название предмета.");
        return new(category ?? "", lines[i][7..].Trim(), lines[i+1],
            lines.ElementAtOrDefault(i+2) is { Length: > 0 } type ? type : lines[i+1]);
    }

    private async Task<JsonNode> Request(string path, CancellationToken token, object? body = null)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await http.SendAsync(request, token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                var delay = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow ?? TimeSpan.FromSeconds(2);
                if (delay.TotalSeconds < 1) delay = TimeSpan.FromSeconds(1);
                if (attempt > 0 || delay.TotalMilliseconds > int.MaxValue)
                    throw new HttpRequestException($"HTTP 429: повтори через {Math.Ceiling(delay.TotalSeconds)} с.");
                await Task.Delay(delay, token);
                continue;
            }
            response.EnsureSuccessStatusCode();
            var data = await response.Content.ReadFromJsonAsync<JsonNode>(token);
            return data?["result"] is JsonArray ? data : throw new FormatException("В ответе нет массива result.");
        }
    }

    public async Task<object> CheckAsync(string text, CancellationToken token)
    {
        var item = Parse(text);
        if (league == null || DateTimeOffset.UtcNow >= expires)
        {
            var data = await Request("data/leagues", token);
            league = data["result"]!.AsArray().Where(x => (string?)x?["realm"] == "poe2")
                .Select(x => (string?)x?["id"]).FirstOrDefault(id => !string.IsNullOrEmpty(id) &&
                    !Regex.IsMatch(id, "^(HC |Hardcore)", RegexOptions.IgnoreCase))
                ?? throw new InvalidDataException("Нет доступной softcore-лиги PoE2.");
            expires = DateTimeOffset.UtcNow.AddMinutes(10);
        }
        var query = new Dictionary<string, object> { ["status"] = new { option = "online" }, ["type"] = item.TypeLine };
        if (item.Rarity == "Unique") query["name"] = item.Name;
        var search = await Request("search/poe2/" + Uri.EscapeDataString(league), token,
            new { query, sort = new { price = "asc" } });
        var ids = search["result"]!.AsArray().Take(5).Select(x => Uri.EscapeDataString(x!.GetValue<string>()));
        var batch = string.Join(',', ids);
        if (batch.Length == 0) throw new InvalidDataException($"Нет предложений онлайн: {item.Name} ({league}).");
        if ((string?)search["id"] is not { Length: > 0 } id || (int?)search["total"] is not int total)
            throw new FormatException("Некорректный ответ поиска.");
        var fetched = await Request($"fetch/{batch}?query={Uri.EscapeDataString(id)}", token);
        var listings = new List<object>();
        foreach (var row in fetched["result"]!.AsArray())
        {
            var l = row?["listing"];
            if (l?["price"]?["amount"] is not JsonValue amount || !amount.TryGetValue<double>(out var price) ||
                !double.IsFinite(price) || (string?)l["price"]?["currency"] is not { Length: > 0 } currency) continue;
            listings.Add(new { price, currency, seller = l["account"]?["name"] ?? l["account"]?["lastCharacterName"],
                whisper = l["whisper"], stash = l["stash"] });
            if (listings.Count == 5) break;
        }
        if (listings.Count == 0) throw new InvalidDataException("Нет актуальных предложений с ценой.");
        return new { status = "ok", item = new { item.Name, type = item.TypeLine, item.Rarity }, listings, total, league, error = (string?)null };
    }
}
