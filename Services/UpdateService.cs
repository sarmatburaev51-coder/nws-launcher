using System.IO;
using System.Net.Http;
using System.Text.Json;
using NWSLauncher.Models;

namespace NWSLauncher.Services;

public static class UpdateService
{
    public const string DefaultFeedUrl = "https://raw.githubusercontent.com/sarmatburaev51-coder/nws-launcher/main/Data/updates.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string DefaultFeedPath => Path.Combine(AppContext.BaseDirectory, "Data", "updates.json");

    public static async Task<UpdateFeed> LoadAsync(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            throw new InvalidOperationException("Источник обновлений не задан.");
        }

        string json;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NWSLauncher/1.0");
            json = await client.GetStringAsync(uri).ConfigureAwait(false);
        }
        else
        {
            var path = Path.IsPathRooted(source)
                ? source
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, source));
            json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        }

        var feed = JsonSerializer.Deserialize<UpdateFeed>(json, JsonOptions)
            ?? throw new InvalidOperationException("Лента обновлений пуста.");
        if (feed.Releases == null)
        {
            feed.Releases = new List<ReleaseInfo>();
        }
        if (string.IsNullOrWhiteSpace(feed.Latest) && feed.Releases.Count > 0)
        {
            feed.Latest = feed.Releases[0].Version;
        }
        if (string.IsNullOrWhiteSpace(feed.Latest))
        {
            throw new InvalidOperationException("В ленте не указана последняя версия.");
        }
        return feed;
    }

    public static string ResolveSource(string source)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.ToString();
        }
        return Path.IsPathRooted(source)
            ? source
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, source));
    }

    /// <summary>Numeric comparison of game versions such as 5.5.0-alpha.</summary>
    public static int CompareVersions(string a, string b)
    {
        static (int[] numbers, string tag) Parse(string value)
        {
            var clean = (value ?? "").Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            var core = dash >= 0 ? clean[..dash] : clean;
            var tag = dash >= 0 ? clean[(dash + 1)..].ToLowerInvariant() : "";
            var parts = core.Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out var n) ? n : 0)
                .ToArray();
            var nums = new int[4];
            Array.Copy(parts, nums, Math.Min(parts.Length, nums.Length));
            return (nums, tag);
        }

        var left = Parse(a);
        var right = Parse(b);
        for (int i = 0; i < left.numbers.Length; i++)
        {
            int cmp = left.numbers[i].CompareTo(right.numbers[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }
        if (left.tag == right.tag)
        {
            return 0;
        }
        if (left.tag.Length == 0)
        {
            return 1;
        }
        if (right.tag.Length == 0)
        {
            return -1;
        }
        return string.CompareOrdinal(left.tag, right.tag);
    }
}
