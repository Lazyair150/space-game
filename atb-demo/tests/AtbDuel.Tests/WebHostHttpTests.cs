using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Tests;

/// <summary>
/// 宿主 HTTP 契约测试：启动构建出的 AtbDuel.Web 进程，只通过 HTTP + JSON 驱动完整热座流程，
/// 验证静态资源、meta、会话创建、准备/翻开/战斗、预览/结算、事件流与回放导入导出。
/// </summary>
public sealed class WebHostHttpTests
{
    private sealed record SetupRequestDto(DuelSide Side, DuelSetupSubmission Submission);
    private sealed record PlanRequestDto(DuelSide Side, DuelActionPlan Plan);
    private sealed record NewSessionRequestDto(ulong? Seed = null);
    private sealed record NewSessionResponseDto(ulong Seed);
    private sealed record MetaDto(
        string ApiVersion,
        string ContentVersion,
        string ContentHash,
        DuelRuleset Ruleset,
        DuelContentPack Content,
        ulong Seed);
    private sealed record ReplayImportDto(bool Success, IReadOnlyList<DuelError> Errors);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HostServesConsoleAndFullHotSeatFlowOverHttp()
    {
        var root = RepoRoot();
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            ? "Release"
            : "Debug";
        var webDll = Path.Combine(root, "src", "AtbDuel.Web", "bin", configuration, "net10.0", "AtbDuel.Web.dll");
        Assert.True(File.Exists(webDll), $"缺少 Web 构建产物：{webDll}");

        var port = FreePort();
        var baseUri = new Uri($"http://127.0.0.1:{port}");

        var output = new StringBuilder();
        var error = new StringBuilder();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet", $"\"{webDll}\"")
            {
                WorkingDirectory = Path.Combine(root, "src", "AtbDuel.Web"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            },
        };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (error) error.AppendLine(e.Data); };
        process.StartInfo.Environment["ATBDUEL_URL"] = baseUri.ToString().TrimEnd('/');
        process.StartInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        Assert.True(process.Start(), "无法启动 AtbDuel.Web 进程。");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            using var client = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(20) };
            await WaitReady(client, process, output, error);

            using (var page = await client.GetAsync("/", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                var html = await page.Content.ReadAsStringAsync(Ct);
                Assert.Contains("武侠对决", html);
                Assert.Contains("src=\"app.js\"", html);
            }

            using (var script = await client.GetAsync("/app.js", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, script.StatusCode);
                Assert.Contains("/api/plan/preview", await script.Content.ReadAsStringAsync(Ct));
            }

            using (var css = await client.GetAsync("/styles.css", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, css.StatusCode);
                Assert.Contains(".corridor", await css.Content.ReadAsStringAsync(Ct));
            }

            var (metaStatus, meta, metaRaw) = await SendAsync<MetaDto>(client, HttpMethod.Get, "/api/meta");
            Assert.Equal(HttpStatusCode.OK, metaStatus);
            Assert.NotNull(meta);
            Assert.Equal("1.0.0-preview.1", meta!.ApiVersion);
            Assert.Equal("1.0.0", meta.ContentVersion);
            Assert.Equal(64, meta.ContentHash.Length);
            Assert.Equal(30, meta.Content.Characters.Count);
            Assert.Equal(18, meta.Content.Weapons.Count);
            Assert.Equal(6, meta.Content.Skills.Count);
            Assert.True(metaRaw.Contains("capabilities", StringComparison.Ordinal));

            var newSession = await PostAsync<NewSessionResponseDto>(
                client, "/api/session/new", new NewSessionRequestDto(424242));
            Assert.Equal(HttpStatusCode.OK, newSession.Status);
            Assert.Equal(424242UL, newSession.Body!.Seed);

            var initial = await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0");
            Assert.Equal(HttpStatusCode.OK, initial.Status);
            Assert.Equal(DuelPhase.Setup, initial.Body!.Phase);
            Assert.Equal(0, initial.Body.Revision);
            Assert.Equal(2, initial.Body.Players.Count);

            var badViewer = await client.GetAsync("/api/snapshot?viewer=9", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, badViewer.StatusCode);

            var pack = meta.Content;
            var setup0 = SessionTestSupport.AutoSetup(pack, initial.Body, DuelSide.Player0);
            var lock0 = await PostAsync<DuelCommandResult>(
                client, "/api/setup", new SetupRequestDto(DuelSide.Player0, setup0));
            Assert.Equal(HttpStatusCode.OK, lock0.Status);
            Assert.True(lock0.Body!.Success, lock0.Body.Error?.ToString());
            Assert.Equal(1, lock0.Body.Revision);
            var lockedEvent = Assert.IsType<DuelSetupLockedEvent>(Assert.Single(lock0.Body.Events));
            Assert.Equal(1, lockedEvent.Sequence);
            Assert.Equal(DuelSide.Player0, lockedEvent.Side);

            var p0View = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0")).Body!;
            var p1View = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=1")).Body!;
            Assert.NotNull(p0View.Players.Single(player => player.Side == DuelSide.Player0).Setup);
            Assert.Null(p1View.Players.Single(player => player.Side == DuelSide.Player0).Setup);
            Assert.True(p1View.Players.Single(player => player.Side == DuelSide.Player0).SetupLocked);

            var setup1 = SessionTestSupport.AutoSetup(pack, p1View, DuelSide.Player1);
            var lock1 = await PostAsync<DuelCommandResult>(
                client, "/api/setup", new SetupRequestDto(DuelSide.Player1, setup1));
            Assert.Equal(HttpStatusCode.OK, lock1.Status);
            Assert.True(lock1.Body!.Success, lock1.Body.Error?.ToString());
            Assert.Equal(2, lock1.Body.Events.Count);
            Assert.IsType<DuelMatchRevealedEvent>(lock1.Body.Events[1]);

            var revealView = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0")).Body!;
            Assert.Equal(DuelPhase.Reveal, revealView.Phase);
            Assert.Equal(6, revealView.Units.Count);
            Assert.All(
                revealView.Units.Where(unit => unit.Owner == DuelSide.Player1),
                unit =>
                {
                    Assert.Null(unit.ReserveWeapon);
                    Assert.True(unit.HasHiddenReserve);
                });

            var begin = await PostAsync<DuelCommandResult>(client, "/api/battle/start", null);
            Assert.Equal(HttpStatusCode.OK, begin.Status);
            Assert.True(begin.Body!.Success, begin.Body.Error?.ToString());
            Assert.Equal(3, begin.Body.Revision);

            DuelSnapshot battleView = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0")).Body!;
            Assert.Equal(DuelPhase.Battle, battleView.Phase);
            var tickCount = 0;
            while (battleView.PendingUnitId is null && tickCount < 100)
            {
                var tick = await PostAsync<DuelCommandResult>(client, "/api/tick", null);
                Assert.Equal(HttpStatusCode.OK, tick.Status);
                Assert.True(tick.Body!.Success, tick.Body.Error?.ToString());
                battleView = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0")).Body!;
                tickCount++;
            }

            Assert.NotNull(battleView.PendingUnitId);
            var pendingId = battleView.PendingUnitId!;
            var pendingUnit = battleView.Units.Single(unit => unit.Id == pendingId);
            var owner = pendingUnit.Owner;
            var ownerSnapshot = (await GetAsync<DuelSnapshot>(client, $"/api/snapshot?viewer={(owner == DuelSide.Player1 ? 1 : 0)}")).Body!;
            Assert.Equal(owner, ownerSnapshot.Viewer);

            var emptyPlan = new DuelActionPlan(
                DuelActionOrder.PrepFirst,
                new DuelPrepAction(DuelPrepKind.None),
                new DuelCombatAction(DuelCombatKind.None));
            var basePreview = await PostAsync<DuelPreviewResult>(
                client, "/api/plan/preview", new PlanRequestDto(owner, emptyPlan));
            Assert.True(basePreview.Body!.Success, basePreview.Body.Error?.ToString());
            Assert.Equal(pendingId, basePreview.Body.Preview!.UnitId);
            Assert.All(basePreview.Body.Preview.DeterministicEvents, evt => Assert.Null(evt.Sequence));

            var planToSubmit = emptyPlan;
            var weapon = basePreview.Body.Preview.EffectiveWeaponDefId is { } defId
                ? pack.Weapons.Single(item => item.Id == defId)
                : null;
            var mode = weapon?.TargetMode ?? DuelTargetMode.Single;
            var attackPlan = mode == DuelTargetMode.Single
                ? basePreview.Body.Preview.AttackCandidates.Count > 0
                    ? new DuelActionPlan(
                        DuelActionOrder.PrepFirst,
                        new DuelPrepAction(DuelPrepKind.None),
                        new DuelCombatAction(DuelCombatKind.Attack, basePreview.Body.Preview.AttackCandidates[0]))
                    : null
                : new DuelActionPlan(
                    DuelActionOrder.PrepFirst,
                    new DuelPrepAction(DuelPrepKind.None),
                    new DuelCombatAction(DuelCombatKind.Attack));
            if (attackPlan is not null)
            {
                var attackPreview = await PostAsync<DuelPreviewResult>(
                    client, "/api/plan/preview", new PlanRequestDto(owner, attackPlan));
                if (attackPreview.Body?.Success == true)
                    planToSubmit = attackPlan;
            }

            var revisionBeforePreview = ownerSnapshot.Revision;
            var eventsBeforePreview = (await GetAsync<DuelEvent[]>(client, "/api/events?viewer=0&after=0")).Body!.Length;
            var wrongSidePreview = await PostAsync<DuelPreviewResult>(
                client,
                "/api/plan/preview",
                new PlanRequestDto(owner == DuelSide.Player0 ? DuelSide.Player1 : DuelSide.Player0, planToSubmit));
            Assert.False(wrongSidePreview.Body!.Success);
            Assert.Equal(DuelErrorCode.WrongSide, wrongSidePreview.Body.Error!.Code);
            var afterPreview = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0")).Body!;
            Assert.Equal(revisionBeforePreview, afterPreview.Revision);

            var submitPlan = await PostAsync<DuelCommandResult>(
                client, "/api/plan", new PlanRequestDto(owner, planToSubmit));
            Assert.Equal(HttpStatusCode.OK, submitPlan.Status);
            Assert.True(submitPlan.Body!.Success, submitPlan.Body.Error?.ToString());
            Assert.Equal(revisionBeforePreview + 1, submitPlan.Body.Revision);
            Assert.NotEmpty(submitPlan.Body.Events);
            Assert.All(submitPlan.Body.Events, evt => Assert.NotNull(evt.Sequence));

            var eventsAfter = (await GetAsync<DuelEvent[]>(client, "/api/events?viewer=0&after=0")).Body!;
            Assert.True(eventsAfter.Length > eventsBeforePreview);
            var lastSequence = eventsAfter[^1].Sequence!.Value;
            var incremental = (await GetAsync<DuelEvent[]>(client, $"/api/events?viewer=0&after={lastSequence}")).Body!;
            Assert.Empty(incremental);
            for (var i = 1; i < eventsAfter.Length; i++)
                Assert.True(eventsAfter[i].Sequence > eventsAfter[i - 1].Sequence);

            var snapshotBeforeImportRaw = await (await client.GetAsync("/api/snapshot?viewer=0", Ct)).Content.ReadAsStringAsync(Ct);
            var replayResponse = await client.GetAsync("/api/replay", Ct);
            Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
            var replayRaw = await replayResponse.Content.ReadAsStringAsync(Ct);
            var replay = JsonSerializer.Deserialize<DuelReplay>(replayRaw, SessionTestSupport.JsonOptions)!;
            Assert.Equal(424242UL, replay.Seed);
            Assert.Equal(meta.ContentHash, replay.ContentHash);
            Assert.Equal(2, replay.Commands.OfType<DuelReplaySetupCommand>().Count());
            Assert.Single(replay.Commands.OfType<DuelReplayBeginBattleCommand>());
            Assert.NotEmpty(replay.Commands.OfType<DuelReplayAdvanceTickCommand>());
            Assert.Single(replay.Commands.OfType<DuelReplaySubmitPlanCommand>());

            var import = await PostRawAsync<ReplayImportDto>(client, "/api/replay", replayRaw);
            Assert.Equal(HttpStatusCode.OK, import.Status);
            Assert.True(import.Body!.Success);
            Assert.Empty(import.Body.Errors);
            var snapshotAfterImportRaw = await (await client.GetAsync("/api/snapshot?viewer=0", Ct)).Content.ReadAsStringAsync(Ct);
            Assert.Equal(snapshotBeforeImportRaw, snapshotAfterImportRaw);

            var tampered = replay with { ContentHash = new string('0', 64) };
            var tamperedImport = await PostRawAsync<ReplayImportDto>(
                client,
                "/api/replay",
                JsonSerializer.Serialize(tampered, SessionTestSupport.JsonOptions));
            Assert.Equal(HttpStatusCode.BadRequest, tamperedImport.Status);
            Assert.False(tamperedImport.Body!.Success);
            Assert.Contains(tamperedImport.Body.Errors, err => err.Code == DuelErrorCode.ReplayContentMismatch);

            var generated = await PostAsync<NewSessionResponseDto>(
                client, "/api/session/new", new NewSessionRequestDto(null));
            Assert.Equal(HttpStatusCode.OK, generated.Status);
            var fresh = (await GetAsync<DuelSnapshot>(client, "/api/snapshot?viewer=0")).Body!;
            Assert.Equal(DuelPhase.Setup, fresh.Phase);
            Assert.Equal(0, fresh.Revision);
            Assert.Empty(fresh.Units);
            Assert.True(generated.Body!.Seed <= int.MaxValue);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
                process.WaitForExit(5000);
            }
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("未能定位 AtbDuel.slnx 所在仓库根目录。");
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task WaitReady(HttpClient client, Process process, StringBuilder output, StringBuilder error)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        Exception? last = null;
        while (DateTime.UtcNow < deadline)
        {
            if (process.HasExited)
                Assert.Fail($"Web 宿主提前退出（exit={process.ExitCode}）。\nstdout:\n{output}\nstderr:\n{error}");
            try
            {
                using var response = await client.GetAsync("/api/meta", Ct);
                if (response.StatusCode == HttpStatusCode.OK)
                    return;
            }
            catch (Exception ex)
            {
                last = ex;
            }

            await Task.Delay(120, Ct);
        }

        Assert.Fail($"Web 宿主未在超时内就绪：{last?.Message}\nstdout:\n{output}\nstderr:\n{error}");
    }

    private static async Task<(HttpStatusCode Status, T? Body, string Raw)> SendAsync<T>(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            var json = JsonSerializer.Serialize(body, SessionTestSupport.JsonOptions);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, Ct);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        T? parsed = default;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                parsed = JsonSerializer.Deserialize<T>(raw, SessionTestSupport.JsonOptions);
            }
            catch (JsonException)
            {
                // 错误响应可能不是目标类型；调用方用 Raw/Status 断言。
            }
        }

        return (response.StatusCode, parsed, raw);
    }

    private static Task<(HttpStatusCode Status, T? Body, string Raw)> GetAsync<T>(HttpClient client, string path) =>
        SendAsync<T>(client, HttpMethod.Get, path);

    private static Task<(HttpStatusCode Status, T? Body, string Raw)> PostAsync<T>(
        HttpClient client,
        string path,
        object? body) =>
        SendAsync<T>(client, HttpMethod.Post, path, body);

    private static async Task<(HttpStatusCode Status, T? Body, string Raw)> PostRawAsync<T>(
        HttpClient client,
        string path,
        string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await client.PostAsync(path, content, Ct);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        T? parsed = default;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                parsed = JsonSerializer.Deserialize<T>(raw, SessionTestSupport.JsonOptions);
            }
            catch (JsonException)
            {
                // 调用方用 Status/Raw 判断。
            }
        }

        return (response.StatusCode, parsed, raw);
    }
}
