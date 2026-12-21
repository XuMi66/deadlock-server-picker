using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DeadlockServerPicker.Localization;
using DeadlockServerPicker.Models;

namespace DeadlockServerPicker.Services;

public sealed class SdrResult
{
    public List<ServerInfo> Servers { get; init; } = new();
    public string Revision { get; init; } = string.Empty;
    public string? Error { get; init; }
    public bool FromCache { get; init; }
    public DateTimeOffset? CacheTime { get; init; }
    public string AttemptLog { get; init; } = string.Empty;
}

public static class SdrService
{
    public const int DeadlockAppId = 1422450;

    private static readonly string ApiUrl = "https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=" + DeadlockAppId;
    private static readonly string ApiUrlPlain = "http://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=" + DeadlockAppId;
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(12);

    private sealed record Attempt(string Label, string Url, bool UseSystemProxy, TimeSpan DelayBefore);

    // 顺序有讲究：先直连。玩家开加速器时系统代理常常只放行游戏流量，走代理反而拿不到节点。
    private static readonly Attempt[] Attempts =
    {
        new("direct", ApiUrl, false, TimeSpan.Zero),
        new("system-proxy", ApiUrl, true, TimeSpan.Zero),
        new("direct-retry", ApiUrl, false, TimeSpan.FromSeconds(1.5)),
        new("plain-http", ApiUrlPlain, false, TimeSpan.FromSeconds(1.0)),
    };

    public static async Task<SdrResult> FetchAsync(CancellationToken cancellationToken)
    {
        var log = new StringBuilder();

        foreach (var attempt in Attempts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (attempt.DelayBefore > TimeSpan.Zero)
            {
                await Task.Delay(attempt.DelayBefore, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                var url = attempt.Url + "&_=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                using var client = CreateClient(attempt.UseSystemProxy);
                var json = await client.GetStringAsync(url, cancellationToken).ConfigureAwait(false);

                var parsed = Parse(json);
                if (parsed.Servers.Count < 5)
                {
                    throw new InvalidOperationException(L10n.Format("返回里只有 {0} 个节点", "Only {0} nodes came back", parsed.Servers.Count));
                }

                SaveCache(json);
                Log.Info("SDR ok (" + attempt.Label + "): " + parsed.Servers.Count + " pops, revision " + parsed.Revision);
                return new SdrResult
                {
                    Servers = parsed.Servers,
                    Revision = parsed.Revision,
                    AttemptLog = log.ToString(),
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                log.AppendLine(attempt.Label + ": " + exception.Message);
                Log.Error("SDR " + attempt.Label + " failed", exception);
            }
        }

        var cached = TryLoadCache();
        if (cached is not null && cached.Servers.Count > 0)
        {
            Log.Info("SDR falling back to cache, revision " + cached.Revision);
            return new SdrResult
            {
                Servers = cached.Servers,
                Revision = cached.Revision,
                FromCache = true,
                CacheTime = cached.CacheTime,
                Error = Summarize(log),
                AttemptLog = log.ToString(),
            };
        }

        return new SdrResult { Error = Summarize(log), AttemptLog = log.ToString() };
    }

    private static string Summarize(StringBuilder log)
    {
        var text = log.ToString().Trim();
        return string.IsNullOrEmpty(text) ? L10n.T("没有任何一次请求返回可用数据", "None of the requests returned usable data") : text;
    }

    private static HttpClient CreateClient(bool useSystemProxy)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = useSystemProxy,
        };

        var client = new HttpClient(handler) { Timeout = HttpTimeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeadlockServerPicker/1.3");
        client.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        return client;
    }

    private static SdrResult Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var revision = root.TryGetProperty("revision", out var revisionElement) ? revisionElement.ToString() : string.Empty;

        var servers = new List<ServerInfo>();
        if (root.TryGetProperty("pops", out var pops) && pops.ValueKind == JsonValueKind.Object)
        {
            foreach (var pop in pops.EnumerateObject())
            {
                if (!pop.Value.TryGetProperty("relays", out var relays) || relays.ValueKind != JsonValueKind.Array) continue;

                var ips = new List<string>();
                foreach (var relay in relays.EnumerateArray())
                {
                    if (relay.TryGetProperty("ipv4", out var ip) && ip.ValueKind == JsonValueKind.String)
                    {
                        var value = ip.GetString();
                        if (!string.IsNullOrWhiteSpace(value)) ips.Add(value);
                    }
                }

                if (ips.Count == 0) continue;

                var description = pop.Value.TryGetProperty("desc", out var desc) && desc.ValueKind == JsonValueKind.String
                    ? desc.GetString()!
                    : pop.Name;

                var area = RegionMap.AreaFor(pop.Name);
                servers.Add(new ServerInfo
                {
                    PopKey = pop.Name,
                    Name = description,
                    RegionKey = RegionMap.BucketFor(pop.Name),
                    AreaZh = area.Zh,
                    AreaEn = area.En,
                    Relays = ips,
                    Flag = FlagService.GetFlag(description),
                });
            }
        }

        servers.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new SdrResult { Servers = servers, Revision = revision };
    }

    private static void SaveCache(string json)
    {
        try
        {
            if (!AppPaths.EnsureDataDirectory()) return;
            File.WriteAllText(AppPaths.CacheFile, json, Encoding.UTF8);
        }
        catch (Exception exception)
        {
            Log.Error("SDR cache write failed", exception);
        }
    }

    private sealed class CachedTable
    {
        public List<ServerInfo> Servers { get; init; } = new();
        public string Revision { get; init; } = string.Empty;
        public DateTimeOffset? CacheTime { get; init; }
    }

    private static CachedTable? TryLoadCache()
    {
        try
        {
            if (!File.Exists(AppPaths.CacheFile)) return null;
            var json = File.ReadAllText(AppPaths.CacheFile, Encoding.UTF8);
            var parsed = Parse(json);
            return new CachedTable
            {
                Servers = parsed.Servers,
                Revision = parsed.Revision,
                CacheTime = new DateTimeOffset(File.GetLastWriteTimeUtc(AppPaths.CacheFile), TimeSpan.Zero),
            };
        }
        catch (Exception exception)
        {
            Log.Error("SDR cache read failed", exception);
            return null;
        }
    }
}
