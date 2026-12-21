using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeadlockServerPicker.Localization;
using DeadlockServerPicker.Models;
using DeadlockServerPicker.Services;

namespace DeadlockServerPicker.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly FirewallService _firewallService = new();
    private readonly LivePingService _pingService = new();
    private readonly SettingsService _settingsService = new();
    private readonly bool _applyOnly;
    private AppSettings _settings;
    private CancellationTokenSource? _livePingCancellation;
    private CancellationTokenSource? _populationCancellation;
    private bool _initializing = true;
    private bool _suppressEnabledAllSync;
    private bool _icmpWarningShown;
    private bool _discoveringProbes;
    private int _dailyMatches;
    private double _averageMatchMinutes = 35;
    private DateTime _dailyMatchesFetchedAt = DateTime.MinValue;
    private PopulationSnapshot? _lastSnapshot;
    private Dictionary<string, RegionStat>? _lastMerged;
    private string _revision = string.Empty;
    private string _cacheSuffix = string.Empty;
    private readonly Dictionary<ServerInfo, PingTracker> _pingTrackers = new();
    private int _staleRuleCount;
    private bool _firewallStateKnown = true;
    private bool _syncingFirewallState;
    private string _noticeKind = "none";
    private List<string> _noticeNewPops = new();
    private bool _noticeNewPopsDefaultBlocked;
    private DateTime? _lastUpdatedAt;

    /// <summary>The 33 relay pops v1.2.0 knew about. Anything else on the first 1.3 run is a node Valve added since.</summary>
    private static readonly HashSet<string> PopsKnownInV120 = new(StringComparer.OrdinalIgnoreCase)
    {
        "ams", "atl", "bom2", "dfjr", "dfra", "dfw", "dlhr", "dvie", "dxb", "eze", "fra", "gru", "gum",
        "hkg", "iad", "jnb", "lax", "lhr", "lim", "maa2", "mad", "ord", "par", "scl", "sea", "seo", "sgp",
        "sto", "sto2", "syd", "tyo", "vie", "waw",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoServers))]
    private ObservableCollection<ServerInfo> servers = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteCommands))]
    private bool isBusy;

    public UiText T { get; } = new();

    [ObservableProperty] private string subtitleText = L10n.T("正在读取 Steam 中继节点…", "Loading Steam relay pops…");
    [ObservableProperty] private string playerCountText = "—";
    [ObservableProperty] private string recommendRegion = "—";
    [ObservableProperty] private string recommendHint = L10n.T("正在统计活跃区域", "Measuring active regions");
    [ObservableProperty] private string regionSummaryText = string.Empty;
    [ObservableProperty] private string statusText = L10n.T("启动中…", "Starting…");
    [ObservableProperty] private string lastUpdatedText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string errorText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string noticeText = string.Empty;
    [ObservableProperty] private bool livePingEnabled = true;
    [ObservableProperty] private bool? isEnabledAll;
    [ObservableProperty] private bool isAdmin;
    [ObservableProperty] private bool livePingRunning;

    [ObservableProperty] private string emptyTitle = L10n.T("正在读取节点列表…", "Loading the node list…");
    [ObservableProperty] private string emptyDetail = string.Empty;
    [ObservableProperty] private bool showAdminHint;
    [ObservableProperty] private string adminHintText = string.Empty;

    public bool CanExecuteCommands => !IsBusy;

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    public bool HasNotice => !string.IsNullOrEmpty(NoticeText);

    public bool HasNoServers => Servers.Count == 0;

    public MainWindowViewModel(bool applyOnly = false)
    {
        _applyOnly = applyOnly;
        Log.Init(AppPaths.DataDirectory);
        Log.Info(applyOnly ? "Deadlock Server Picker start (apply-only)" : "Deadlock Server Picker start");
        _settings = _settingsService.Load();
        _settings.DesiredBlockedPops ??= new List<string>();
        _settings.KnownPops ??= new List<string>();
        L10n.Set(L10n.ResolveDefault(AppStartup.Args, _settings.Language));
        L10n.Changed += OnLanguageChanged;
        LivePingEnabled = _settings.LivePingEnabled;

        if (!applyOnly)
        {
            _ = InitializeAsync();
        }
    }

    /// <summary>Runs in the elevated helper process: apply the saved block list, then quit.</summary>
    public async Task<int> RunApplyOnlyAsync()
    {
        try
        {
            // 先确认能拿到节点表，再动防火墙：网络有问题时不要先把旧规则删了。
            var result = await SdrService.FetchAsync(CancellationToken.None);
            Log.Info("ApplyOnly: nodes=" + result.Servers.Count + (result.FromCache ? " (from cache)" : string.Empty));
            if (result.Servers.Count == 0)
            {
                Log.Error("ApplyOnly: no nodes available, " + result.AttemptLog);
                return 2;
            }

            IsAdmin = ElevationService.IsAdministrator();
            Log.Info("ApplyOnly: IsAdministrator = " + IsAdmin);
            if (!IsAdmin)
            {
                Log.Error("ApplyOnly: not elevated, aborting");
                return 3;
            }

            var wanted = new HashSet<string>(_settings.DesiredBlockedPops, StringComparer.OrdinalIgnoreCase);
            var blockedServers = result.Servers.Where(server => wanted.Contains(server.PopKey)).ToList();
            var outcome = await _firewallService.ApplyAsync(blockedServers, CancellationToken.None);
            Log.Info("ApplyOnly done: blocked=" + blockedServers.Count + ", ok=" + outcome.Ok +
                     (outcome.Error is null ? string.Empty : ", error=" + outcome.Error));
            return outcome.Ok ? 0 : 3;
        }
        catch (Exception exception)
        {
            Log.Error("ApplyOnly", exception);
            return 4;
        }
    }

    private async Task InitializeAsync()
    {
        try
        {
            IsAdmin = ElevationService.IsAdministrator();
            Log.Info("IsAdministrator = " + IsAdmin);
            UpdateAdminHint();

            await LoadServersAsync();

            StartLivePing();
            StartPopulationLoop();
            _ = LoadGameWideStatsAsync();
            _ = DiscoverProbeIpsAsync();
            _initializing = false;
            UpdateStatus();
        }
        catch (Exception exception)
        {
            Log.Error("Initialize", exception);
            StatusText = L10n.T("初始化失败：", "Initialisation failed: ") + exception.Message;
        }
    }

    private async Task LoadServersAsync()
    {
        IsBusy = true;
        try
        {
            EmptyTitle = L10n.T("正在读取节点列表…", "Loading the node list…");
            EmptyDetail = string.Empty;
            var result = await SdrService.FetchAsync(CancellationToken.None);

            if (result.Servers.Count == 0)
            {
                Servers = new ObservableCollection<ServerInfo>();
                _cacheSuffix = string.Empty;
                SubtitleText = L10n.T("读取节点失败", "Could not load nodes");
                EmptyTitle = L10n.T("没能从 Steam 拿到节点列表", "Could not load the Steam node list");
                EmptyDetail = L10n.T(
                    "这个列表来自 api.steampowered.com。常见原因：加速器或系统代理把它拦掉了、公司/校园网封锁、杀毒软件拦截、DNS 被污染。换直连或换成手机热点再点一次「重新获取节点」，还是不行就点「打开日志」，日志里有每次尝试的具体报错。",
                    "The list comes from api.steampowered.com. Usual causes: an accelerator or system proxy blocking it, a corporate/campus firewall, antivirus interception, or poisoned DNS. Try a direct connection or a phone hotspot and press Reload nodes again; if it still fails, open the log — every attempt's error is recorded there.");
                StatusText = L10n.T("读取 Steam 节点失败", "Failed to load Steam nodes");
                ErrorText = L10n.T("失败详情：", "Details: ") + FlattenAttempts(result.AttemptLog);
                Log.Error("LoadServers empty. " + result.AttemptLog.Replace("\r", " ").Replace("\n", " | "));
                return;
            }

            ErrorText = string.Empty;
            EmptyTitle = L10n.T("正在读取节点列表…", "Loading the node list…");
            EmptyDetail = string.Empty;

            _pingTrackers.Clear();
            var fresh = new ObservableCollection<ServerInfo>();
            foreach (var server in result.Servers)
            {
                server.PropertyChanged += OnServerPropertyChanged;
                fresh.Add(server);
                _pingTrackers[server] = new PingTracker();
            }

            Servers = fresh;
            _revision = result.Revision;
            RefreshEnabledAllIndicator();

            _cacheSuffix = result.FromCache
                ? L10n.T("离线缓存 " + FormatCacheTime(result.CacheTime) + "，联网后自动换成最新的",
                         "offline cache " + FormatCacheTime(result.CacheTime) + ", refreshes when online")
                : string.Empty;

            if (result.FromCache)
            {
                StatusText = L10n.T("当前显示的是上次成功读取的离线缓存，网络恢复后点「重新获取节点」。",
                    "Showing the last successfully fetched list from disk. Press Reload nodes once the network works.");
            }

            SubtitleText = BuildSubtitle();

            await LoadFirewallStateAsync();

            if (!result.FromCache)
            {
                var firstEverRun = string.IsNullOrEmpty(_settings.LastServerRevision);
                var previousKnown = _settings.KnownPops.Count > 0
                    ? new HashSet<string>(_settings.KnownPops, StringComparer.OrdinalIgnoreCase)
                    : PopsKnownInV120;
                var newPops = firstEverRun
                    ? new List<ServerInfo>()
                    : result.Servers.Where(server => !previousKnown.Contains(server.PopKey)).ToList();
                var revisionChanged = !firstEverRun && _settings.LastServerRevision != result.Revision;

                var newPopsDefaultBlocked = false;
                if (newPops.Count > 0 && AllowListInUse())
                {
                    // Someone who already filters nodes should not silently start allowing a pop Valve just added.
                    newPopsDefaultBlocked = true;
                    foreach (var server in newPops) server.IsEnabled = false;
                    PersistDesiredBlocked();
                    RefreshEnabledAllIndicator();
                }

                if (revisionChanged || newPops.Count > 0)
                {
                    Log.Info("Node table changed: revision " + _settings.LastServerRevision + " -> " + result.Revision +
                             ", new pops=" + (newPops.Count == 0 ? "(none)" : string.Join(",", newPops.Select(server => server.PopKey))) +
                             ", default-blocked=" + newPopsDefaultBlocked);
                    if (IsAdmin && revisionChanged && _firewallStateKnown)
                    {
                        await ApplyFirewallAsync();
                        SetNotice("applied", newPopsDefaultBlocked ? newPops : null);
                        Log.Info("Server revision changed, re-applied");
                    }
                    else
                    {
                        SetNotice("pending", newPopsDefaultBlocked ? newPops : null);
                    }
                }
                else
                {
                    // A reload must not hide a change the user still has not applied (for example the new
                    // node that was left unchecked on this very launch).
                    if (_firewallStateKnown && HasPendingChanges()) SetNotice("unapplied", null);
                    else ClearNotice();
                }

                // Only remember the revision once the rules were actually read; otherwise the next launch
                // would think this table was already handled and skip the automatic re-apply.
                if (_firewallStateKnown)
                {
                    _settings.LastServerRevision = result.Revision;
                    _settings.KnownPops = result.Servers.Select(server => server.PopKey).ToList();
                    _settingsService.Save(_settings);
                }
            }
            else
            {
                RefreshEnabledAllIndicator();
            }

            await PingOnceAsync();
            SortServersByPing();
        }
        finally
        {
            IsBusy = false;
            UpdateStatus();
        }
    }

    private static string FlattenAttempts(string attemptLog)
        => attemptLog.Replace("\r", " ").Replace("\n", " | ").Trim();

    private static string FormatCacheTime(DateTimeOffset? time)
        => time is null ? string.Empty : "(" + time.Value.ToLocalTime().ToString("MM-dd HH:mm") + ")";

    private async Task LoadFirewallStateAsync()
    {
        if (Servers.Count == 0) return;
        try
        {
            var names = await _firewallService.GetBlockedNamesAsync(CancellationToken.None);
            if (names is null)
            {
                _firewallStateKnown = false;
                Log.Error("Firewall rules could not be read; state unknown");
                ErrorText = L10n.T(
                    "读取现有防火墙规则失败，下面显示的屏蔽状态可能不是实际生效的规则。",
                    "Could not read the existing firewall rules; the states shown below may not match what is actually enforced.");
                return;
            }

            var expected = new HashSet<string>(
                Servers.Select(server => FirewallService.RulePrefix + server.Name), StringComparer.OrdinalIgnoreCase);
            _staleRuleCount = names.Count(name => !expected.Contains(name));

            _syncingFirewallState = true;
            try
            {
                foreach (var server in Servers)
                {
                    var blocked = names.Contains(FirewallService.RulePrefix + server.Name);
                    server.IsEnabled = !blocked;
                    server.IsBlocked = blocked;
                }
            }
            finally
            {
                _syncingFirewallState = false;
            }

            _firewallStateKnown = true;
            Log.Info("Firewall rules loaded: " + names.Count + " blocked rules" +
                     (_staleRuleCount > 0 ? ", " + _staleRuleCount + " stale rule(s)" : string.Empty));
            PersistDesiredBlocked();
            RefreshEnabledAllIndicator();
        }
        catch (Exception exception)
        {
            _firewallStateKnown = false;
            Log.Error("LoadFirewallState", exception);
            ErrorText = L10n.T("读取现有防火墙规则失败：", "Failed to read firewall rules: ") + exception.Message;
        }
    }

    private async Task PingOnceAsync()
    {
        var servers = Servers.ToArray();
        if (servers.Length == 0) return;
        var results = await _pingService.PingAllAsync(servers, 0, CancellationToken.None);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var result in results) ApplyPingResult(result);
            _lastUpdatedAt = DateTime.Now;
            UpdateLastUpdatedText();
        });
    }

    private void ApplyPingResult(PingResult result)
    {
        var server = result.Server;
        if (result.Rtt == -2) return;
        if (!_pingTrackers.TryGetValue(server, out var tracker)) return;

        if (result.Rtt < 0)
        {
            tracker.Misses++;
            if (tracker.Misses >= 6)
            {
                tracker.Samples.Clear();
                server.Ping = int.MaxValue;
                server.PingAvg = int.MaxValue;
            }

            return;
        }

        tracker.Misses = 0;
        tracker.Samples.Add(result.Rtt);
        while (tracker.Samples.Count > 5) tracker.Samples.RemoveAt(0);
        server.IsEstimatedLatency = result.Estimated;
        server.Ping = tracker.Samples.Min();
        server.PingAvg = (int)Math.Round(tracker.Samples.Average());
    }

    private async Task DiscoverProbeIpsAsync()
    {
        if (_discoveringProbes) return;
        _discoveringProbes = true;
        try
        {
            var known = new HashSet<string>(Servers.SelectMany(server => server.Relays), StringComparer.OrdinalIgnoreCase);
            var pending = new List<ServerInfo>();

            foreach (var server in Servers)
            {
                if (!server.IsBlocked) continue;
                if (!string.IsNullOrEmpty(server.ProbeIp)) continue;
                if (_settings.ProbeIps.TryGetValue(server.PopKey, out var cached) && !string.IsNullOrEmpty(cached))
                {
                    server.ProbeIp = cached;
                    continue;
                }

                pending.Add(server);
            }

            if (pending.Count == 0) return;
            Log.Info("Discovering probe IPs for " + pending.Count + " blocked pops");

            var tasks = pending.Select(async server =>
            {
                var ip = await _pingService.DiscoverProbeIpAsync(server, known, CancellationToken.None);
                if (string.IsNullOrEmpty(ip)) return;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    server.ProbeIp = ip;
                    _settings.ProbeIps[server.PopKey] = ip;
                });
            });

            await Task.WhenAll(tasks);
            _settingsService.Save(_settings);
            Log.Info("Probe IP discovery finished");
        }
        catch (Exception exception)
        {
            Log.Error("DiscoverProbeIps", exception);
        }
        finally
        {
            _discoveringProbes = false;
        }
    }

    private void StartLivePing()
    {
        _livePingCancellation?.Cancel();
        _livePingCancellation?.Dispose();
        _livePingCancellation = null;

        if (!LivePingEnabled)
        {
            LivePingRunning = false;
            UpdateStatus();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _livePingCancellation = cancellation;
        LivePingRunning = true;

        _ = Task.Run(async () =>
        {
            var cycle = 0;
            while (!cancellation.IsCancellationRequested)
            {
                var stopwatch = Stopwatch.StartNew();
                try
                {
                    var servers = await Dispatcher.UIThread.InvokeAsync(() => Servers.ToArray());
                    if (servers.Length > 0)
                    {
                        var results = await _pingService.PingAllAsync(servers, cycle++, cancellation.Token);
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            var probed = 0;
                            var succeeded = 0;
                            foreach (var result in results)
                            {
                                if (result.Rtt != -2) probed++;
                                if (result.Rtt >= 0) succeeded++;
                                ApplyPingResult(result);
                            }

                            _lastUpdatedAt = DateTime.Now;
                            UpdateLastUpdatedText();

                            if (!_icmpWarningShown && cycle >= 3 && probed >= 8 && succeeded == 0)
                            {
                                _icmpWarningShown = true;
                                StatusText = L10n.T(
                                    "延迟探测全部失败：系统防火墙或安全软件可能拦截了 ICMP，延迟数字会一直显示超时。",
                                    "Every ping probe failed: the firewall or security software is probably blocking ICMP, so latency will always show as timeout.");
                                Log.Error("All ICMP probes failed after 3 cycles");
                            }
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception exception)
                {
                    Log.Error("Live ping loop", exception);
                }

                var delay = TimeSpan.FromSeconds(Math.Max(1.0, _settings.LivePingIntervalSeconds)) - stopwatch.Elapsed;
                if (delay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(delay, cancellation.Token);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }, cancellation.Token);
    }

    private void StartPopulationLoop()
    {
        _populationCancellation?.Cancel();
        _populationCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _populationCancellation = cancellation;

        _ = Task.Run(async () =>
        {
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    var snapshot = await PopulationService.FetchAsync(cancellation.Token);
                    if (snapshot is not null)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() => ApplyPopulation(snapshot));
                    }

                    if (Servers.Any(server => server.IsBlocked && string.IsNullOrEmpty(server.ProbeIp)))
                    {
                        _ = DiscoverProbeIpsAsync();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception exception)
                {
                    Log.Error("Population loop", exception);
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(15.0, _settings.PopulationIntervalSeconds)), cancellation.Token);
                }
                catch
                {
                    break;
                }
            }
        }, cancellation.Token);
    }

    private async Task LoadGameWideStatsAsync()
    {
        try
        {
            var minutesTask = PopulationService.FetchAverageMatchMinutesAsync(CancellationToken.None);
            var daily = await PopulationService.FetchDailyMatchesAsync(CancellationToken.None);
            var minutes = await minutesTask;

            if (daily > 0) _dailyMatches = daily;
            if (minutes > 5) _averageMatchMinutes = minutes;
            _dailyMatchesFetchedAt = DateTime.UtcNow;
            Log.Info("Game wide stats: dailyMatches=" + _dailyMatches + ", avgMatchMinutes=" + _averageMatchMinutes.ToString("0.0"));

            var snapshot = _lastSnapshot;
            if (snapshot is not null && daily > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() => ApplyPopulation(snapshot));
            }
        }
        catch (Exception exception)
        {
            Log.Error("LoadGameWideStats", exception);
        }
    }

    private void ApplyPopulation(PopulationSnapshot snapshot)
    {
        _lastSnapshot = snapshot;
        var merged = new Dictionary<string, RegionStat>(StringComparer.OrdinalIgnoreCase);
        _lastMerged = merged;
        foreach (var pair in snapshot.Regions)
        {
            var key = RegionMap.NormalizeApiRegion(pair.Key);
            if (!merged.TryGetValue(key, out var stat))
            {
                stat = new RegionStat();
                merged[key] = stat;
            }

            stat.Matches += pair.Value.Matches;
            stat.Players += pair.Value.Players;
        }

        var playersPerMatch = snapshot.TotalMatches > 0
            ? (double)snapshot.TotalPlayers / snapshot.TotalMatches
            : 11.5;
        if (_dailyMatches > 0 && _averageMatchMinutes > 1)
        {
            var concurrentMatches = _dailyMatches * _averageMatchMinutes / (24 * 60);
            var estimated = (int)Math.Round(concurrentMatches * playersPerMatch);
            if (estimated < snapshot.TotalPlayers) estimated = snapshot.TotalPlayers;
            PlayerCountText = estimated >= 10000
                ? (L10n.IsEnglish ? (estimated / 1000.0).ToString("0") + "K" : (estimated / 10000.0).ToString("0.0") + " 万")
                : estimated.ToString("N0");
        }
        else
        {
            PlayerCountText = snapshot.TotalPlayers.ToString("N0");
        }

        UpdateRecommendation(merged);
    }

    private void UpdateRecommendation(Dictionary<string, RegionStat> merged)
    {
        var leader = merged
            .Where(pair => pair.Value.Matches > 0)
            .OrderByDescending(pair => pair.Value.Matches)
            .Select(pair => pair.Key)
            .FirstOrDefault();

        if (string.IsNullOrEmpty(leader))
        {
            RecommendRegion = "—";
            RecommendHint = L10n.T("暂无活跃数据", "No activity data");
            return;
        }

        RecommendRegion = RegionMap.ApiDisplayName(leader);
        var hint = L10n.T("对局最多，通常排得更快", "Most matches — usually the fastest queue");
        var bucket = RegionMap.NodeBucketForApiRegion(leader);
        if (bucket is not null)
        {
            var popsInLeader = Servers.Where(server => server.RegionKey == bucket).ToList();
            if (popsInLeader.Count > 0 && popsInLeader.All(server => !server.IsEnabled))
            {
                hint = popsInLeader.All(server => server.IsBlocked)
                    ? L10n.T("对局最多，但已被你屏蔽", "Most matches, but blocked by you")
                    : L10n.T("对局最多，但你已取消勾选", "Most matches, but you unticked them");
            }
        }

        RecommendHint = hint;
    }

    private async Task ApplyFirewallAsync()
    {
        if (!IsAdmin)
        {
            ErrorText = L10n.T("需要管理员权限才能应用防火墙规则。", "Administrator rights are required to apply firewall rules.");
            return;
        }

        var blockedServers = Servers.Where(server => !server.IsEnabled).ToList();
        var result = await _firewallService.ApplyAsync(blockedServers, CancellationToken.None);

        // The script removes every rule of ours and then creates the wanted ones. Read back what actually
        // exists instead of assuming the selection took effect: a partial failure must stay visible as pending.
        var names = await _firewallService.GetBlockedNamesAsync(CancellationToken.None);
        if (names is not null)
        {
            var expected = new HashSet<string>(
                Servers.Select(server => FirewallService.RulePrefix + server.Name), StringComparer.OrdinalIgnoreCase);
            _staleRuleCount = names.Count(name => !expected.Contains(name));
            foreach (var server in Servers)
            {
                server.IsBlocked = names.Contains(FirewallService.RulePrefix + server.Name);
            }

            _firewallStateKnown = true;
        }
        else
        {
            // Could not read the rules back; fall back to the per-rule results.
            var appliedNames = new HashSet<string>(result.Applied, StringComparer.OrdinalIgnoreCase);
            foreach (var server in Servers) server.IsBlocked = appliedNames.Contains(server.Name);
            _firewallStateKnown = false;
        }

        RefreshEnabledAllIndicator();
        ClearNotice();
        _ = DiscoverProbeIpsAsync();

        if (!result.Ok)
        {
            ErrorText = L10n.T("部分规则创建失败：", "Some rules could not be created: ") + result.Error;
            Log.Error("Apply failed: " + result.Error);
        }
        else
        {
            ErrorText = string.Empty;
        }

        var appliedBlocked = Servers.Count(server => server.IsBlocked);
        StatusText = L10n.Format("已应用：{0} 个节点屏蔽，{1} 个节点放行", "Applied: {0} blocked, {1} allowed",
            appliedBlocked, Servers.Count - appliedBlocked);
        Log.Info("Apply done, wanted=" + blockedServers.Count + ", applied=" + appliedBlocked + ", failed=" + result.Failed.Count);
    }

    /// <summary>Unelevated run: hand the saved block list to a short-lived elevated copy of ourselves.</summary>
    private async Task ElevateAndApplyAsync()
    {
        PersistDesiredBlocked();
        StatusText = L10n.T("正在请求管理员权限…（会弹一次 UAC）", "Asking for administrator rights… (one UAC prompt)");

        var outcome = await ElevationService.RunApplyElevatedAsync(TimeSpan.FromSeconds(120));
        if (!outcome.Ok)
        {
            ErrorText = L10n.T("没能拿到管理员权限：", "Could not get administrator rights: ") + outcome.Error +
                        L10n.T("。也可以点「以管理员身份重启」手动提权。", ". You can also press Restart as administrator.");
            StatusText = L10n.T("应用已取消", "Apply cancelled");
            return;
        }

        ErrorText = string.Empty;
        await LoadFirewallStateAsync();
        if (!_firewallStateKnown) return;
        RefreshEnabledAllIndicator();
        ClearNotice();
        await PingOnceAsync();
        StatusText = L10n.T("已在管理员权限下应用防火墙规则", "Rules applied by the elevated helper");
        Log.Info("Elevated apply finished");
    }

    [RelayCommand]
    private async Task Apply()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (Servers.Count == 0)
            {
                ErrorText = L10n.T("节点列表是空的，先点「重新获取节点」。", "The node list is empty — press Reload nodes first.");
                return;
            }

            if (!_firewallStateKnown)
            {
                ErrorText = L10n.T(
                    "还没读到当前生效的防火墙规则，现在应用可能把已有规则清掉。请先点「重新获取节点」重试。",
                    "The active firewall rules could not be read, so applying now might wipe existing rules. Press Reload nodes to try again.");
                return;
            }

            if (!HasPendingChanges())
            {
                ErrorText = string.Empty;
                SetNotice("nochanges", null);
                return;
            }

            if (!IsAdmin)
            {
                await ElevateAndApplyAsync();
                return;
            }

            await ApplyFirewallAsync();
            await PingOnceAsync();
        }
        catch (Exception exception)
        {
            Log.Error("Apply command", exception);
            ErrorText = L10n.T("应用失败：", "Apply failed: ") + exception.Message;
        }
        finally
        {
            IsBusy = false;
            UpdateStatus();
        }
    }

    [RelayCommand]
    private async Task ResetAll()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (_firewallStateKnown && _staleRuleCount == 0 && Servers.All(server => !server.IsBlocked))
            {
                // Nothing is blocked on this machine: just tick everything back, no UAC needed.
                foreach (var server in Servers) server.IsEnabled = true;
                PersistDesiredBlocked();
                RefreshEnabledAllIndicator();
                ClearNotice();
                Log.Info("ResetAll: no block rules existed, selection reset only");
                return;
            }

            if (IsAdmin)
            {
                var ok = await _firewallService.ResetAsync(CancellationToken.None);
                if (!ok)
                {
                    ErrorText = L10n.T("删除防火墙规则失败，请检查权限。", "Could not remove firewall rules — check permissions.");
                    Log.Error("ResetAll: Remove-NetFirewallRule failed");
                    return;
                }

                ErrorText = string.Empty;
                _staleRuleCount = 0;
            }
            else
            {
                var previousDesired = _settings.DesiredBlockedPops.ToList();
                _settings.DesiredBlockedPops = new List<string>();
                _settingsService.Save(_settings);
                StatusText = L10n.T("正在请求管理员权限…（会弹一次 UAC）", "Asking for administrator rights… (one UAC prompt)");
                var outcome = await ElevationService.RunApplyElevatedAsync(TimeSpan.FromSeconds(120));
                if (!outcome.Ok)
                {
                    _settings.DesiredBlockedPops = previousDesired;
                    _settingsService.Save(_settings);
                    ErrorText = L10n.T("没能拿到管理员权限：", "Could not get administrator rights: ") + outcome.Error;
                    return;
                }

                ErrorText = string.Empty;
                await LoadFirewallStateAsync();
                if (!_firewallStateKnown) return;
                if (Servers.Any(server => server.IsBlocked))
                {
                    ErrorText = L10n.T("防火墙规则没有全部清掉，请稍后再试一次。", "Not all firewall rules were removed — try again.");
                    return;
                }
            }

            foreach (var server in Servers)
            {
                server.IsBlocked = false;
                server.IsEnabled = true;
            }

            PersistDesiredBlocked();
            RefreshEnabledAllIndicator();
            ClearNotice();
            StatusText = L10n.T("已清空所有屏蔽规则，全部节点放行", "All block rules removed; every node is allowed");
            Log.Info("ResetAll done");
            await PingOnceAsync();
        }
        catch (Exception exception)
        {
            Log.Error("ResetAll command", exception);
            ErrorText = L10n.T("重置失败：", "Reset failed: ") + exception.Message;
        }
        finally
        {
            IsBusy = false;
            UpdateStatus();
        }
    }

    [RelayCommand]
    private async Task Rescan()
    {
        if (IsBusy) return;
        ErrorText = string.Empty;
        await LoadServersAsync();
    }

    [RelayCommand]
    private void OpenLog()
    {
        try
        {
            AppPaths.EnsureDataDirectory();
            if (File.Exists(AppPaths.LogFile))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + AppPaths.LogFile + "\"") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.DataDirectory) { UseShellExecute = true });
            }
        }
        catch (Exception exception)
        {
            Log.Error("OpenLog", exception);
        }
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        PersistDesiredBlocked();
        var outcome = ElevationService.RestartElevated();
        if (!outcome.Ok)
        {
            ErrorText = L10n.T("提权重启失败：", "Could not restart elevated: ") + outcome.Error;
            return;
        }

        Log.Info("Relaunching elevated");
        App.RequestExit();
    }

    [RelayCommand]
    private void OpenInfo()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/mschessler/cs2-server-picker-plus") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            Log.Error("OpenInfo", exception);
        }
    }

    partial void OnLivePingEnabledChanged(bool value)
    {
        _settings.LivePingEnabled = value;
        _settingsService.Save(_settings);
        if (Servers.Count > 0) StartLivePing();
        UpdateStatus();
    }

    private void OnServerPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ServerInfo.IsEnabled)) return;
        if (_syncingFirewallState) return;
        if (_noticeKind == "nochanges") ClearNotice();
        SelectionChangeNotice();
        RefreshEnabledAllIndicator();
        PersistDesiredBlocked();
    }

    private void PersistDesiredBlocked()
    {
        try
        {
            var blocked = Servers.Where(server => !server.IsEnabled).Select(server => server.PopKey).ToList();
            if (_settings.DesiredBlockedPops.Count == blocked.Count &&
                _settings.DesiredBlockedPops.SequenceEqual(blocked, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            _settings.DesiredBlockedPops = blocked;
            _settingsService.Save(_settings);
        }
        catch (Exception exception)
        {
            Log.Error("PersistDesiredBlocked", exception);
        }
    }

    private void RefreshEnabledAllIndicator()
    {
        var previous = _suppressEnabledAllSync;
        _suppressEnabledAllSync = true;
        try
        {
            IsEnabledAll = Servers.Count == 0
                ? false
                : Servers.All(server => server.IsEnabled)
                    ? true
                    : Servers.Any(server => server.IsEnabled) ? null : false;
        }
        finally
        {
            _suppressEnabledAllSync = previous;
        }
    }

    partial void OnIsEnabledAllChanged(bool? value)
    {
        if (_suppressEnabledAllSync || Servers.Count == 0 || value is null) return;

        // Suppress during the whole loop: each server change refreshes the header checkbox, and without
        // this the intermediate "mixed" value would call us back and overwrite the user's "check all".
        var previous = _suppressEnabledAllSync;
        _suppressEnabledAllSync = true;
        try
        {
            foreach (var server in Servers) server.IsEnabled = value.Value;
        }
        finally
        {
            _suppressEnabledAllSync = previous;
        }

        PersistDesiredBlocked();
        RefreshEnabledAllIndicator();
        if (_noticeKind == "nochanges") ClearNotice();
        SelectionChangeNotice();
        if (!IsBusy && !_initializing) StatusText = L10n.T("勾选已改动，点「应用防火墙规则」后生效。", "Selection changed — press Apply rules to take effect.");
    }

    /// <summary>Once the user touches the selection, the "new nodes left unchecked" wording is no longer true.</summary>
    private void SelectionChangeNotice()
    {
        if (_firewallStateKnown && _noticeKind is "pending" or "unapplied" && !HasPendingChanges())
        {
            ClearNotice();
            return;
        }
        if (_noticeKind != "pending" || _noticeNewPops.Count == 0 || !_noticeNewPopsDefaultBlocked) return;
        _noticeNewPopsDefaultBlocked = false;
        RefreshNotice();
    }

    private void UpdateAdminHint()
    {
        ShowAdminHint = !IsAdmin;
        AdminHintText = ShowAdminHint
            ? L10n.T(
                "当前是普通权限运行：看延迟、勾选节点都正常，点「应用防火墙规则」时会单独弹一次管理员授权。",
                "Running without elevation: latency and selection work normally; pressing Apply rules asks for administrator rights once.")
            : L10n.T("已以管理员身份运行。", "Running as administrator.");
    }

    private string BuildSubtitle()
    {
        var revision = FormatRevision(_revision);
        var text = revision is null
            ? L10n.Format("Steam 中继节点 {0} 个 · 服务器版本 {1}", "Steam relay pops: {0} · server revision {1}", Servers.Count, _revision)
            : L10n.Format("Steam 中继节点 {0} 个 · 节点表更新于 {1}", "Steam relay pops: {0} · node table updated {1}", Servers.Count, revision);
        return string.IsNullOrEmpty(_cacheSuffix) ? text : text + " · " + _cacheSuffix;
    }

    /// <summary>Valve's revision is a Unix timestamp; show a local date, or null when it is something else.</summary>
    private static string? FormatRevision(string revision)
    {
        if (!long.TryParse(revision, out var seconds)) return null;
        if (seconds < 946684800 || seconds > 4102444800) return null;
        return DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("yyyy-MM-dd");
    }

    private void OnLanguageChanged()
    {
        T.Refresh();
        foreach (var server in Servers) server.RefreshLocalization();

        _settings.Language = L10n.IsEnglish ? "en" : "zh";
        _settingsService.Save(_settings);

        if (!string.IsNullOrEmpty(_revision)) SubtitleText = BuildSubtitle();
        if (_lastMerged is not null) UpdateRecommendation(_lastMerged);
        RefreshNotice();
        UpdateLastUpdatedText();
        UpdateEmptyTexts();
        UpdateAdminHint();
        UpdateStatus();
    }

    [RelayCommand]
    private void ToggleLanguage()
        => L10n.Set(L10n.IsEnglish ? AppLanguage.Chinese : AppLanguage.English);

    private void UpdateStatus()
    {
        var total = Servers.Count;
        var blocked = Servers.Count(server => !server.IsEnabled);
        var applied = Servers.Count(server => server.IsBlocked);
        var text = L10n.Format("节点 {0} 个 · 放行 {1} 个 · 屏蔽 {2} 个", "{0} nodes · {1} allowed · {2} blocked",
            total, total - blocked, applied);
        var pending = 0;
        if (_firewallStateKnown)
        {
            foreach (var server in Servers)
            {
                if (!server.IsEnabled != server.IsBlocked) pending++;
            }
            pending += _staleRuleCount;
        }
        if (pending > 0) text += L10n.Format("（{0} 个待应用）", " ({0} pending)", pending);
        if (!_firewallStateKnown) text += L10n.T(" · 规则状态未知", " · rule state unknown");
        text += IsAdmin ? L10n.T(" · 管理员权限", " · admin") : L10n.T(" · 非管理员运行", " · not elevated");
        if (!LivePingRunning) text += L10n.T(" · 实时延迟已暂停", " · live ping paused");
        StatusText = text;
    }

    private void UpdateLastUpdatedText()
    {
        if (_lastUpdatedAt is null)
        {
            LastUpdatedText = string.Empty;
            return;
        }

        var time = _lastUpdatedAt.Value.ToString("HH:mm:ss");
        LastUpdatedText = L10n.T("延迟 " + time + " 更新", "Ping updated at " + time);
    }

    private void ClearNotice()
    {
        _noticeKind = "none";
        _noticeNewPops = new List<string>();
        _noticeNewPopsDefaultBlocked = false;
        NoticeText = string.Empty;
    }

    /// <summary>
    /// kind: "nochanges" = nothing pending, "applied" = rules were re-applied automatically after a table
    /// update, "pending" = table changed but rules were not touched (needs a manual Apply).
    /// </summary>
    private void SetNotice(string kind, IEnumerable<ServerInfo>? newPops)
    {
        _noticeKind = kind;
        _noticeNewPops = newPops?.Select(server => server.Name).ToList() ?? new List<string>();
        _noticeNewPopsDefaultBlocked = _noticeNewPops.Count > 0;
        RefreshNotice();
    }

    private void RefreshNotice()
    {
        switch (_noticeKind)
        {
            case "nochanges":
                NoticeText = L10n.T(
                    "没有待应用的改动，防火墙规则已经和勾选一致。",
                    "Nothing to apply — the firewall already matches your selection.");
                return;
            case "unapplied":
                NoticeText = L10n.T(
                    "还有改动没有应用到防火墙，点「应用防火墙规则」让改动生效。",
                    "Some changes have not been applied to the firewall yet — press Apply rules to take effect.");
                return;
            case "applied":
            case "pending":
                break;
            default:
                NoticeText = string.Empty;
                return;
        }

        var names = string.Join(L10n.IsEnglish ? ", " : "、", _noticeNewPops);
        var newText = _noticeNewPops.Count == 0
            ? string.Empty
            : _noticeNewPopsDefaultBlocked
                ? L10n.Format("新增的节点 {0} 已默认不勾选。", "New node(s) {0} were left unchecked by default.", names)
                : L10n.Format("Steam 节点表新增了 {0}。", "Steam's node table added {0}.", names);

        if (_noticeKind == "applied")
        {
            var text = L10n.T(
                "Steam 节点表已更新，已按当前勾选重新应用防火墙规则。",
                "Steam's node table changed — rules were re-applied to match your current selection.");
            NoticeText = newText.Length == 0 ? text : text + (L10n.IsEnglish ? " " : string.Empty) + newText;
            return;
        }

        NoticeText = newText.Length == 0
            ? L10n.T("Steam 节点表有变化，点「应用防火墙规则」让改动生效。",
                "Steam's node table changed — press Apply rules to take effect.")
            : L10n.T("Steam 节点表有变化：", "Steam's node table changed: ") + newText +
              L10n.T("点「应用防火墙规则」让改动生效。", " Press Apply rules to take effect.");
    }

    /// <summary>Whether this machine already uses the allow-list (some nodes blocked or desired blocked).</summary>
    private bool AllowListInUse()
        => _staleRuleCount > 0
           || Servers.Any(server => server.IsBlocked)
           || _settings.DesiredBlockedPops.Count > 0;

    private bool HasPendingChanges()
    {
        if (!_firewallStateKnown || _staleRuleCount > 0) return true;
        foreach (var server in Servers)
        {
            if (!server.IsEnabled != server.IsBlocked) return true;
        }
        return false;
    }

    private void SortServersByPing()
    {
        if (Servers.Count < 2) return;
        // Insertion sort with Move keeps each move as a single CollectionChanged event, so the DataGrid's
        // sort arrows still point at the right column.
        for (var target = 1; target < Servers.Count; target++)
        {
            var item = Servers[target];
            var j = target - 1;
            while (j >= 0 && Servers[j].SortPing > item.SortPing)
            {
                Servers.Move(j, j + 1);
                j--;
            }
        }
    }

    private void UpdateEmptyTexts()
    {
        if (Servers.Count > 0) return;
        if (EmptyTitle == "还没有节点列表" || EmptyTitle == "No nodes yet")
        {
            EmptyTitle = L10n.T("还没有节点列表", "No nodes yet");
            EmptyDetail = L10n.T(
                "点右上角「重新获取节点」从 Steam 拉取最新的中继列表。",
                "Press Reload nodes at the top right to fetch the current relay list from Steam.");
        }
        else if (EmptyTitle == "正在读取节点列表…" || EmptyTitle == "Loading the node list…")
        {
            EmptyTitle = L10n.T("正在读取节点列表…", "Loading the node list…");
            EmptyDetail = string.Empty;
        }
    }

    public void Shutdown()
    {
        _livePingCancellation?.Cancel();
        _populationCancellation?.Cancel();
        Log.Info("Shutdown");
    }

    private sealed class PingTracker
    {
        public List<int> Samples { get; } = new();
        public int Misses { get; set; }
    }
}
