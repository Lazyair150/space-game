using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// Black-box acceptance for the minimal single-player host: launches the built host process,
/// serves the static page, drives Player0 only through ordinary intent payloads over HTTP,
/// lets the baseline AI run Player1, and verifies completion, rejection, projection isolation
/// and same-seed determinism. The host itself never touches v3 off its session thread.
/// </summary>
public sealed class HostHttpTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Host_serves_page_and_plays_single_player_duel_to_completion_over_http()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;

        using (var page = await client.GetAsync("/", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("ATB 双人对决", html, StringComparison.Ordinal);
            Assert.Contains("/app.js", html, StringComparison.Ordinal);
        }

        using (var script = await client.GetAsync("/app.js", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
            var js = await script.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("/api/intent", js, StringComparison.Ordinal);
            Assert.Contains("SubmitPlan", js, StringComparison.Ordinal);
        }

        using (var css = await client.GetAsync("/styles.css", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, css.StatusCode);
            Assert.Contains(".units", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        var meta = await GetAsync<HostMetaDto>(client, "/api/meta");
        Assert.Equal(AtbDuelApi.Version, meta.ApiVersion);

        // Initial state: Player0 is pending, sees own private domain, and the serialized
        // projection never contains the opponent's hidden module definitions.
        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(AuthoritySessionStatus.Active, initial.View.Status);
        Assert.Equal(ViewerScope.Player0, initial.View.Viewer);
        Assert.True(initial.AwaitingHuman);
        Assert.Equal(1, initial.View.Battle.PendingUnitId);
        var own = Assert.Single(initial.View.OwnUnits!);
        Assert.Equal(1, own.UnitId);
        Assert.Equal(3, own.Domain.Modules.Count);
        Assert.NotEmpty(own.Domain.Readouts);
        var initialStateJson = await client.GetStringAsync("/api/state", TestContext.Current.CancellationToken);
        Assert.DoesNotContain("producer-2", initialStateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("workbench-2", initialStateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("order-2", initialStateJson, StringComparison.Ordinal);

        var firstRun = await PlayToCompletionAsync(client, seed: 424242);
        Assert.Equal(AuthoritySessionStatus.Completed, firstRun.View.Status);
        Assert.NotEqual(MatchOutcome.Ongoing, firstRun.View.Battle.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(firstRun.ReplayDigest));
        Assert.Contains(firstRun.Events, e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1);
        Assert.Contains(firstRun.Events, e => e.Kind == ProjectedEventKind.GameEnded);

        var secondRun = await PlayToCompletionAsync(client, seed: 424242);
        Assert.Equal(firstRun.View.Battle.Outcome, secondRun.View.Battle.Outcome);
        Assert.Equal(firstRun.ReplayDigest, secondRun.ReplayDigest);
        Assert.Equal(firstRun.Events.Count, secondRun.Events.Count);
    }

    [Fact]
    public async Task Host_rejects_illegal_intents_structurally_and_new_game_resets_state()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;

        var before = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.True(before.AwaitingHuman);

        // Target that does not exist: authority rejects with a structured action rejection;
        // state, revision and event stream stay untouched.
        var bad = await PostAsync<HostIntentResponse>(client, "/api/intent", new
        {
            kind = IntentKind.SubmitPlan,
            plan = new
            {
                steps = new[] { new { actionId = "combat.attack", targetUnitId = 999 } },
            },
        });
        Assert.False(bad.Ack.Accepted);
        Assert.Equal(AuthorityRejectCode.KernelRejected, bad.Ack.Reject);
        Assert.Equal(ActionRejectCode.TargetNotFound, bad.Ack.ActionReject!.Code);
        Assert.Equal(before.View.Battle.Revision, bad.State.View.Battle.Revision);
        Assert.Equal(before.Events.Count, bad.State.Events.Count);
        Assert.Equal(before.View.Battle.Units.Select(u => (u.UnitId, u.Hp)), bad.State.View.Battle.Units.Select(u => (u.UnitId, u.Hp)));

        // A legal attack changes state and is accepted by the same path.
        var hit = await PostAsync<HostIntentResponse>(client, "/api/intent", new
        {
            kind = IntentKind.SubmitPlan,
            plan = new
            {
                steps = new[] { new { actionId = "combat.attack", targetUnitId = 2 } },
            },
        });
        Assert.True(hit.Ack.Accepted);
        Assert.True(hit.State.View.Battle.Revision > before.View.Battle.Revision);
        Assert.Contains(hit.State.Events, e => e.Kind == ProjectedEventKind.DamageDealt);

        // New game resets the session (default seed) and clears the event log/history.
        var reset = await PostAsync<HostStateDto>(client, "/api/new", new { seed = (ulong?)null });
        Assert.Equal(AuthoritySessionStatus.Active, reset.View.Status);
        Assert.Equal(20261218UL, reset.Seed);
        Assert.Equal(1, reset.View.Battle.PendingUnitId);
        Assert.True(reset.AwaitingHuman);
        Assert.True(reset.Events.Count < hit.State.Events.Count);
    }

    private static async Task<HostStateDto> PlayToCompletionAsync(HttpClient client, ulong seed)
    {
        var state = await PostAsync<HostStateDto>(client, "/api/new", new { seed });
        for (var step = 0; step < 80; step++)
        {
            if (state.View.Status != AuthoritySessionStatus.Active)
            {
                return state;
            }

            HostIntentResponse response;
            var battle = state.View.Battle;
            if (battle.PendingUnitId == 1)
            {
                var target = battle.Units
                    .Where(u => u.Side == PlayerSide.Player1 && !u.Dead)
                    .OrderBy(u => u.UnitId)
                    .Select(u => (int?)u.UnitId)
                    .FirstOrDefault();
                if (target is null)
                {
                    return state;
                }

                response = await PostAsync<HostIntentResponse>(client, "/api/intent", new
                {
                    kind = IntentKind.SubmitPlan,
                    plan = new
                    {
                        steps = new[] { new { actionId = "combat.attack", targetUnitId = target } },
                    },
                });
            }
            else
            {
                response = await PostAsync<HostIntentResponse>(client, "/api/intent", new { kind = IntentKind.AdvanceTick });
            }

            Assert.True(response.Ack.Accepted, $"step {step}: {response.Ack.Reject}/{response.Ack.ActionReject?.Code}");
            state = response.State;
        }

        Assert.Fail($"Host match did not complete within the step budget (status={state.View.Status}, round={state.View.Battle.Round}).");
        return state;
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"GET {path} -> {(int)response.StatusCode}: {raw}");
        var value = JsonSerializer.Deserialize<T>(raw, JsonOptions);
        Assert.NotNull(value);
        return value!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object payload)
    {
        using var response = await client.PostAsJsonAsync(path, payload, JsonOptions, TestContext.Current.CancellationToken);
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"POST {path} -> {(int)response.StatusCode}: {raw}");
        var value = JsonSerializer.Deserialize<T>(raw, JsonOptions);
        Assert.NotNull(value);
        return value!;
    }

    private sealed class HostProcess : IDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _output = new();
        private readonly StringBuilder _error = new();

        private HostProcess(Process process, HttpClient client)
        {
            _process = process;
            Client = client;
        }

        public HttpClient Client { get; }

        public static async Task<HostProcess> StartAsync()
        {
            var root = RepoRoot();
            var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                ? "Release"
                : "Debug";
            var hostDll = Path.Combine(root, "src", "AtbDuel.Host", "bin", configuration, "net10.0", "AtbDuel.Host.dll");
            Assert.True(File.Exists(hostDll), $"Missing host build output: {hostDll}");

            var port = FreePort();
            var baseUri = new Uri($"http://127.0.0.1:{port}");
            var process = new Process
            {
                StartInfo = new ProcessStartInfo("dotnet", $"\"{hostDll}\"")
                {
                    WorkingDirectory = Path.Combine(root, "src", "AtbDuel.Host"),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                },
            };
            process.StartInfo.Environment["ATBDUEL_HOST_URL"] = baseUri.ToString().TrimEnd('/');
            process.StartInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";

            var host = new HostProcess(process, new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(20) });
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) host.Append(host._output, e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) host.Append(host._error, e.Data); };
            Assert.True(process.Start(), "Could not start AtbDuel.Host.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline)
            {
                if (process.HasExited)
                {
                    throw new Xunit.Sdk.XunitException(
                        $"Host exited early ({process.ExitCode}).\nstdout:\n{host._output}\nstderr:\n{host._error}");
                }

                try
                {
                    using var response = await host.Client.GetAsync("/api/meta", TestContext.Current.CancellationToken);
                    if (response.IsSuccessStatusCode)
                    {
                        return host;
                    }
                }
                catch (HttpRequestException)
                {
                    // Not listening yet.
                }

                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            host.Dispose();
            throw new Xunit.Sdk.XunitException(
                $"Host did not become ready.\nstdout:\n{host._output}\nstderr:\n{host._error}");
        }

        private void Append(StringBuilder sink, string line)
        {
            lock (sink)
            {
                sink.AppendLine(line);
            }
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "AtbDuel.Next.slnx")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate next/AtbDuel.Next.slnx from " + AppContext.BaseDirectory);
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        public void Dispose()
        {
            Client.Dispose();
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException)
            {
                // Process already exited/disposed.
            }

            _process.Dispose();
        }
    }
}
