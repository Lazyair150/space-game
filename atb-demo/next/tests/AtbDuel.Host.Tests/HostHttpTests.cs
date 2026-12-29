using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using AtbDuel.Transport;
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
            Assert.Contains("<script type=\"module\"", html, StringComparison.Ordinal);
            Assert.Contains("/app.js", html, StringComparison.Ordinal);
            Assert.Contains("telemetryPanel", html, StringComparison.Ordinal);
        }

        using (var apiModule = await client.GetAsync("/js/core/host-api.js", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, apiModule.StatusCode);
            var apiSource = await apiModule.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("/api/intent", apiSource, StringComparison.Ordinal);
            Assert.Contains("/api/draft", apiSource, StringComparison.Ordinal);
            Assert.Contains("/api/collection/create", apiSource, StringComparison.Ordinal);
            Assert.Contains("/api/concepts", apiSource, StringComparison.Ordinal);
            Assert.Contains("requestJson", apiSource, StringComparison.Ordinal);
        }

        using (var script = await client.GetAsync("/app.js", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
            var js = await script.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            // 前端已拆分为原生 ES 模块：装配与交互断言必须覆盖入口脚本和所有模块。
            foreach (var modulePath in new[]
            {
                "/js/core/app-store.js", "/js/core/combat-semantics.js", "/js/core/dom.js",
                "/js/core/format.js", "/js/core/host-api.js",
                "/js/features/application-shell.js", "/js/features/battle-commands.js",
                "/js/features/battle-composer.js", "/js/features/battle.js",
                "/js/features/character-collection.js", "/js/features/domain.js",
                "/js/features/preparation-commands.js", "/js/features/preparation-editor.js",
                "/js/features/preparation.js", "/js/features/replay.js",
                "/js/features/session-commands.js", "/js/features/session-meta.js",
            })
            {
                using var module = await client.GetAsync(modulePath, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, module.StatusCode);
                js += "\n" + await module.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            }
            Assert.Contains("SubmitPlan", js, StringComparison.Ordinal);
            Assert.Contains("AppendStep", js, StringComparison.Ordinal);
            Assert.Contains("availableActions", js, StringComparison.Ordinal);
            Assert.Contains("combat.use_skill", js, StringComparison.Ordinal);
            Assert.DoesNotContain("actionId: \"combat.skill\"", js, StringComparison.Ordinal);
            Assert.DoesNotContain("actionId === \"combat.skill\"", js, StringComparison.Ordinal);
            Assert.Contains("prep.swap", js, StringComparison.Ordinal);
            Assert.Contains("data-board-position", js, StringComparison.Ordinal);
            Assert.Contains("onBoardClick", js, StringComparison.Ordinal);
            Assert.Contains("buildFormationSlot", js, StringComparison.Ordinal);
            Assert.Contains("我的角色个体库", js, StringComparison.Ordinal);
            Assert.Contains("个体与组成", js, StringComparison.Ordinal);
            Assert.Contains("characterInstanceId", js, StringComparison.Ordinal);
            Assert.Contains("部署与阵位", js, StringComparison.Ordinal);
            Assert.Contains("renderConceptPanel", js, StringComparison.Ordinal);
            Assert.Contains("buildFormationMap", js, StringComparison.Ordinal);
            Assert.Contains("SetPosition", js, StringComparison.Ordinal);
            // Newer presentation surfaces must stay wired into the page served by the Host.
            Assert.Contains("renderBattleHandoff", js, StringComparison.Ordinal);
            Assert.Contains("planPreview", js, StringComparison.Ordinal);
            Assert.Contains("OrderStage", js, StringComparison.Ordinal);
            Assert.Contains("domainEvents", js, StringComparison.Ordinal);
            Assert.Contains("cause-link", js, StringComparison.Ordinal);
            Assert.Contains("appendOrderStageSummary", js, StringComparison.Ordinal);
            Assert.Contains("metaMode", js, StringComparison.Ordinal);
            Assert.Contains("appendSkillInstanceCatalog", js, StringComparison.Ordinal);
            Assert.Contains("minimumTotalJars", js, StringComparison.Ordinal);
            Assert.Contains("renderTelemetry", js, StringComparison.Ordinal);
            Assert.Contains("prepExclusiveSkillRoles", js, StringComparison.Ordinal);
            Assert.Contains("prepExclusiveSkillsForRole", js, StringComparison.Ordinal);

        }

        using (var combatSemantics = await client.GetAsync("/js/core/combat-semantics.js", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, combatSemantics.StatusCode);
            var source = await combatSemantics.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("formatDamageOutcomes", source, StringComparison.Ordinal);
            Assert.Contains("describeWeaponSemantics", source, StringComparison.Ordinal);
            Assert.Contains("describeSkillTier", source, StringComparison.Ordinal);
        }

        using (var combatCss = await client.GetAsync("/combat-semantics.css", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, combatCss.StatusCode);
            Assert.Contains(".combat-model-guide", await combatCss.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        using (var css = await client.GetAsync("/styles.css", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, css.StatusCode);
            Assert.Contains(".units", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Contains(".telemetry-grid", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Contains(".position-action", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Contains(".absent-state", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Contains(".concept-card", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        var meta = await GetAsync<HostMetaDto>(client, "/api/meta");
        Assert.Equal(AtbDuelApi.Version, meta.ApiVersion);
        Assert.False(meta.HotSeat);
        Assert.Equal("2.12.0", meta.Content.ContentVersion);
        Assert.Contains(meta.Content.ContentVersion, meta.Note, StringComparison.Ordinal);
        Assert.Equal("base", meta.Content.PackId);
        Assert.Equal("2.13.0", meta.Content.Version);
        Assert.Equal(11, meta.Content.RoleCount);
        Assert.Equal(20, meta.Content.ProducerCount);
        Assert.Equal(3, meta.Content.WorkbenchCount);
        Assert.Equal(12, meta.Content.OrderCount);
        Assert.Equal(22, meta.Content.SkillCount);
        Assert.Equal(64, meta.Content.ContentHash.Length);
        Assert.Matches("^[0-9a-f]{64}$", meta.Content.ContentHash);
        Assert.NotNull(meta.Catalog);
        Assert.Equal(22, meta.Catalog!.Weapons.Count);
        Assert.All(meta.Catalog.Weapons, weapon =>
        {
            Assert.False(string.IsNullOrWhiteSpace(weapon.AttributeGrade));
            Assert.Equal(weapon.HitCount, weapon.SegmentMultipliersBasisPoints!.Count);
            Assert.True(weapon.AttributeCoefficientBasisPoints >= 0);
        });
        var damageSkillLevels = meta.Catalog.Skills.SelectMany(skill => skill.PowerTiers)
            .Where(tier => tier.Effect == "Damage").ToArray();
        Assert.Equal(54, damageSkillLevels.Length);
        Assert.All(damageSkillLevels, tier =>
        {
            Assert.Equal("Physical", tier.AttackKind);
            Assert.False(string.IsNullOrWhiteSpace(tier.AttributeGrade));
            Assert.Equal(tier.HitCount, tier.SegmentMultipliersBasisPoints!.Count);
        });
        var healingSkillLevels = meta.Catalog.Skills.SelectMany(skill => skill.PowerTiers)
            .Where(tier => tier.Effect == "Heal").ToArray();
        Assert.Equal(12, healingSkillLevels.Length);
        Assert.All(healingSkillLevels, tier => Assert.Null(tier.AttackKind));

        // Initial state: Player0 is pending, sees own private domain, and the serialized
        // projection never contains the opponent's hidden module definitions.
        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(AuthoritySessionStatus.Active, initial.View!.Status);
        Assert.Equal(ViewerScope.Player0, initial.View!.Viewer);
        Assert.True(initial.AwaitingHuman);
        Assert.NotNull(initial.Telemetry);
        Assert.Equal(ViewerScope.Player0, initial.Telemetry!.Viewer);
        Assert.Equal(initial.Events.Count, initial.Telemetry.EventCount);
        Assert.Equal(initial.View!.Battle.Revision, initial.Telemetry.PublicRevision);
        Assert.Equal(1, initial.View!.Battle.PendingUnitId);
        Assert.NotNull(initial.AvailableActions);
        Assert.Contains(
            initial.AvailableActions,
            c => c.ActionId == "combat.attack" && c.TargetUnitId is > 0);
        Assert.Equal(6, initial.View!.Battle.Units.Count);
        Assert.Equal(3, initial.View!.Battle.Units.Count(u => u.Side == PlayerSide.Player0));
        Assert.Equal(3, initial.View!.Battle.Units.Count(u => u.Side == PlayerSide.Player1));
        Assert.Equal(3, initial.View!.OwnUnits!.Count);
        var own = initial.View!.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(1, own.UnitId);
        Assert.Equal(5, own.Domain!.Modules.Count);
        var producers = own.Domain!.Modules.Where(m => m.Kind == ProjectedModuleKind.Producer).ToArray();
        Assert.Equal(2, producers.Length);
        Assert.Contains(producers, p => p.Producer is { OutputKind: 2, Shape: "wood", Liquid: 0 });
        Assert.Contains(producers, p => p.Producer is { OutputKind: 0, Shape: null, Liquid: (int)LiquidKind.Yin });
        Assert.NotEmpty(own.Domain!.Readouts);
        Assert.Contains(own.CharacterSkills, skill => skill.DefinitionId == "sk_role_axe");
        Assert.Contains(own.CurrentWeaponSkills, skill => skill.DefinitionId == "sk_axe");
        Assert.All(initial.View!.OwnUnits, u => Assert.Equal(5, u.Domain!.Modules.Count));
        Assert.All(initial.View!.OwnUnits, u => Assert.NotEmpty(u.Domain!.Readouts));
        var initialStateJson = await client.GetStringAsync("/api/state", TestContext.Current.CancellationToken);
        foreach (var opponentUnitId in new[] { 4, 5, 6 })
        {
            Assert.DoesNotContain($"producer-{opponentUnitId}", initialStateJson, StringComparison.Ordinal);
            Assert.DoesNotContain($"workbench-{opponentUnitId}", initialStateJson, StringComparison.Ordinal);
            Assert.DoesNotContain($"order-{opponentUnitId}", initialStateJson, StringComparison.Ordinal);
        }

        var firstRun = await PlayToCompletionAsync(client, seed: 424242);
        Assert.Equal(AuthoritySessionStatus.Completed, firstRun.View!.Status);
        Assert.NotEqual(MatchOutcome.Ongoing, firstRun.View!.Battle.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(firstRun.ReplayDigest));
        Assert.Contains(firstRun.Events, e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1);
        Assert.Contains(firstRun.Events, e => e.Kind == ProjectedEventKind.GameEnded);
        Assert.Equal(
            new[] { 1, 2, 3 },
            firstRun.Events
                .Where(e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId is >= 1 and <= 3)
                .Select(e => e.UnitId!.Value)
                .Distinct()
                .Order()
                .ToArray());

        var secondRun = await PlayToCompletionAsync(client, seed: 424242);
        Assert.Equal(firstRun.View!.Battle.Outcome, secondRun.View!.Battle.Outcome);
        Assert.Equal(firstRun.ReplayDigest, secondRun.ReplayDigest);
        Assert.Equal(firstRun.Events.Count, secondRun.Events.Count);
    }

    [Fact]
    public async Task Battle_only_endpoints_return_conflict_during_preparation()
    {
        using var host = await HostProcess.StartAsync(fixtureMode: false);
        using var client = host.Client;

        using var draft = await client.PostAsJsonAsync(
            "/api/draft",
            new { operation = "Open" },
            JsonOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, draft.StatusCode);

        using var intent = await client.PostAsJsonAsync(
            "/api/intent",
            new { kind = IntentKind.AdvanceTick },
            JsonOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, intent.StatusCode);
    }

    [Fact]
    public async Task Intent_command_id_replays_the_original_ack_and_rejects_payload_reuse()
    {
        using var host = await HostProcess.StartAsync(fixtureMode: true, hotSeat: true);
        using var client = host.Client;
        const string commandId = "http-idempotency-advance-001";
        var payload = new { kind = IntentKind.AdvanceTick, commandId };

        var first = await PostAsync<HostIntentResponse>(client, "/api/intent", payload);
        Assert.True(first.Ack.Accepted);
        Assert.False(first.Ack.Replayed);

        var repeated = await PostAsync<HostIntentResponse>(client, "/api/intent", payload);
        Assert.True(repeated.Ack.Accepted);
        Assert.True(repeated.Ack.Replayed);
        Assert.Equal(first.Ack.IntentId, repeated.Ack.IntentId);
        Assert.Equal(first.Ack.Revision, repeated.Ack.Revision);
        Assert.Equal(first.State.View!.Battle.Revision, repeated.State.View!.Battle.Revision);

        var conflicting = await PostAsync<HostIntentResponse>(
            client,
            "/api/intent",
            new { kind = IntentKind.AdvanceTick, unitId = 999, commandId });
        Assert.False(conflicting.Ack.Accepted);
        Assert.Equal(AuthorityRejectCode.DuplicateConflict, conflicting.Ack.Reject);
        Assert.Equal(repeated.State.View!.Battle.Revision, conflicting.State.View!.Battle.Revision);
    }

    [Fact]
    public async Task Draft_append_without_step_returns_structured_malformed_request()
    {
        using var host = await HostProcess.StartAsync(fixtureMode: true);
        using var client = host.Client;

        using var opened = await client.PostAsJsonAsync(
            "/api/draft",
            new { operation = "Open" },
            JsonOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        using var openedDocument = JsonDocument.Parse(
            await opened.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(openedDocument.RootElement.GetProperty("accepted").GetBoolean());
        var draftId = openedDocument.RootElement.GetProperty("state")
            .GetProperty("draft").GetProperty("draftId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(draftId));

        using var append = await client.PostAsJsonAsync(
            "/api/draft",
            new { operation = "AppendStep", draftId },
            JsonOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, append.StatusCode);
        using var appendDocument = JsonDocument.Parse(
            await append.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(appendDocument.RootElement.GetProperty("accepted").GetBoolean());
        Assert.Equal("MalformedStep", appendDocument.RootElement.GetProperty("reject").GetString());
    }

    [Fact]
    public async Task Host_draft_http_uses_the_pending_second_human_unit()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        HostStateDto? secondHumanTurn = null;
        for (var step = 0; step < 60 && state.View!.Status == AuthoritySessionStatus.Active; step++)
        {
            Assert.True(state.AwaitingHuman, $"step {step}: active state did not return to the human seat.");
            var pending = state.View!.Battle.PendingUnitId!.Value;
            if (pending != 1)
            {
                secondHumanTurn = state;
                break;
            }

            var target = state.View!.Battle.Units
                .Where(u => u.Side == PlayerSide.Player1 && !u.Dead)
                .OrderBy(u => u.UnitId)
                .Select(u => (int?)u.UnitId)
                .First();
            var acted = await PostAsync<HostIntentResponse>(client, "/api/intent", new
            {
                kind = IntentKind.SubmitPlan,
                plan = new { steps = new[] { new { actionId = "combat.attack", targetUnitId = target } } },
            });
            Assert.True(acted.Ack.Accepted, $"step {step}: {acted.Ack.Reject}/{acted.Ack.ActionReject?.Code}");
            state = acted.State;
        }

        Assert.NotNull(secondHumanTurn);
        var pendingUnitId = secondHumanTurn!.View!.Battle.PendingUnitId!.Value;
        Assert.InRange(pendingUnitId, 2, 3);
        var targetId = secondHumanTurn.View!.Battle.Units
            .Where(u => u.Side == PlayerSide.Player1 && !u.Dead)
            .OrderBy(u => u.UnitId)
            .Select(u => (int?)u.UnitId)
            .First();
        Assert.NotNull(targetId);
        var beforeRevision = secondHumanTurn.View!.Battle.Revision;
        var beforeEvents = secondHumanTurn.Events.Count;
        var targetHp = secondHumanTurn.View!.Battle.Units.Single(u => u.UnitId == targetId).Hp;

        var opened = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        Assert.True(opened.Accepted);
        var draftId = opened.State.Draft!.DraftId;
        Assert.Equal(pendingUnitId, opened.State.Draft.ActorUnitId);
        Assert.Equal(pendingUnitId, opened.State.Draft.View!.Battle.PendingUnitId);
        var appended = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "combat.attack", targetUnitId = targetId },
        });
        Assert.True(appended.Accepted);
        var draft = appended.State.Draft!;
        Assert.Equal(pendingUnitId, draft.ActorUnitId);
        Assert.Null(draft.View!.Battle.PendingUnitId);
        var acting = draft.View!.OwnUnits!.Single(u => u.UnitId == pendingUnitId);
        Assert.Equal($"w-{pendingUnitId}-current", acting.CurrentWeaponId);
        Assert.True(draft.View!.Battle.Units.Single(u => u.UnitId == targetId).Hp < targetHp);
        Assert.Equal(targetHp, appended.State.View!.Battle.Units.Single(u => u.UnitId == targetId).Hp);
        Assert.Equal(beforeRevision, appended.State.View!.Battle.Revision);
        Assert.Equal(beforeEvents, appended.State.Events.Count);
        var preview = appended.State.PlanPreview;
        Assert.NotNull(preview);
        Assert.True(preview!.Accepted, preview.Reject?.Code.ToString());
        var previewStep = Assert.Single(preview.Steps);
        Assert.Equal(ActionLockSlot.Combat, previewStep.LockSlot);
        Assert.Null(previewStep.Reject);
        var damage = Assert.Single(previewStep.Effects, e => e.Kind == PreviewEffectKind.Damage);
        Assert.Equal(targetId, damage.UnitId);
        Assert.Equal(
            targetHp - draft.View!.Battle.Units.Single(u => u.UnitId == targetId).Hp,
            damage.Value);

        var confirmed = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "Confirm",
            draftId,
        });
        Assert.True(confirmed.Accepted);
        Assert.Null(confirmed.State.Draft);
        Assert.Contains(
            confirmed.State.Events,
            e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == pendingUnitId);
    }

    [Fact]
    public async Task Host_owner_view_exposes_bound_skill_and_confirmed_draft_resolves_its_targeted_effect()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;
        var state = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 777001 });
        HostStateDto? turn = null;
        AuthorityActionCandidate? skillCandidate = null;
        UnitSnapshot? actor = null;
        UnitSnapshot? target = null;
        for (var step = 0; step < 500 && state.View!.Status == AuthoritySessionStatus.Active; step++)
        {
            if (state.AwaitingHuman)
            {
                var pendingId = state.View.Battle.PendingUnitId!.Value;
                actor = state.View.Battle.Units.Single(u => u.UnitId == pendingId);
                var own = state.View.OwnUnits!.Single(u => u.UnitId == pendingId);
                skillCandidate = (state.AvailableActions ?? [])
                    .FirstOrDefault(candidate => candidate.ActionId == "combat.use_skill"
                        && candidate.Skill is { TargetMode: ProjectedSkillTargetMode.Single }
                        && candidate.TargetUnitId is not null);
                if (skillCandidate?.TargetUnitId is int targetId)
                {
                    target = state.View.Battle.Units.FirstOrDefault(u => u.UnitId == targetId && !u.Dead);
                    if (target is not null)
                    {
                        turn = state;
                        break;
                    }
                }

                var passed = await PostAsync<HostIntentResponse>(client, "/api/intent", new
                {
                    kind = IntentKind.SubmitPlan,
                    plan = new { steps = Array.Empty<object>() },
                });
                Assert.True(passed.Ack.Accepted, $"{passed.Ack.Reject}/{passed.Ack.ActionReject?.Code}");
                state = passed.State;
            }
            else
            {
                var advanced = await PostAsync<HostIntentResponse>(client, "/api/intent", new { kind = IntentKind.AdvanceTick });
                Assert.True(advanced.Ack.Accepted, advanced.Ack.Reject?.ToString());
                state = advanced.State;
            }
        }

        Assert.True(turn is not null && skillCandidate?.Skill is not null && actor is not null && target is not null,
            "The fixed Host fixture never reached a pending human unit with a feasible, targetable Single order.");
        var skill = skillCandidate!.Skill!;
        Assert.Equal("sk_role_axe", skill.SkillId);
        Assert.Equal(ProjectedSkillEffect.Damage, skill.Effect);
        Assert.Equal(ProjectedSkillTargetSide.Enemy, skill.TargetSide);
        Assert.Equal(ProjectedSkillTargetMode.Single, skill.TargetMode);
        var hpBefore = target!.Hp;
        var weaponBefore = turn!.View!.OwnUnits!.Single(u => u.UnitId == actor!.UnitId).CurrentWeaponId;
        var revisionBefore = turn.View.Battle.Revision;
        var eventCountBefore = turn.Events.Count;

        var opened = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        Assert.True(opened.Accepted, opened.ActionReject?.Code.ToString());
        var appended = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId = opened.State.Draft!.DraftId,
            step = new
            {
                actionId = "combat.use_skill",
                targetUnitId = skillCandidate.TargetUnitId,
                skillInstanceId = skillCandidate.SkillInstanceId,
                skillOrderInstanceId = skillCandidate.SkillOrderInstanceId,
                optionId = skillCandidate.OptionId,
                optionVersion = skillCandidate.OptionVersion,
            },
        });
        Assert.True(appended.Accepted, $"{appended.Reject}/{appended.ActionReject?.Code}");
        var branch = appended.State.Draft!;
        Assert.Equal(hpBefore - skill.Value, branch.View!.Battle.Units.Single(u => u.UnitId == target.UnitId).Hp);
        Assert.Equal(hpBefore, appended.State.View!.Battle.Units.Single(u => u.UnitId == target.UnitId).Hp);
        Assert.Equal(weaponBefore, branch.View.OwnUnits!.Single(u => u.UnitId == actor!.UnitId).CurrentWeaponId);
        Assert.Equal(revisionBefore, appended.State.View.Battle.Revision);
        Assert.Equal(eventCountBefore, appended.State.Events.Count);

        var confirmed = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "Confirm",
            draftId = branch.DraftId,
        });
        Assert.True(confirmed.Accepted, confirmed.ActionReject?.Code.ToString());
        Assert.Null(confirmed.State.Draft);
        Assert.Equal(hpBefore - skill.Value, confirmed.State.View!.Battle.Units.Single(u => u.UnitId == target.UnitId).Hp);
        Assert.Equal(weaponBefore, confirmed.State.View.OwnUnits!.Single(u => u.UnitId == actor!.UnitId).CurrentWeaponId);
        Assert.Contains(confirmed.State.Events, e => e.Kind == ProjectedEventKind.OrderActionResolved
                                                    && e.UnitId == actor!.UnitId
                                                    && e.Outcome == "Delivered");
        Assert.Contains(confirmed.State.Events, e => e.Kind == ProjectedEventKind.DamageDealt
                                                    && e.UnitId == actor!.UnitId
                                                    && e.TargetUnitId == target.UnitId
                                                    && e.Amount == skill.Value);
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
        Assert.Equal(before.View!.Battle.Revision, bad.State.View!.Battle.Revision);
        Assert.Equal(before.Events.Count, bad.State.Events.Count);
        Assert.Equal(before.View!.Battle.Units.Select(u => (u.UnitId, u.Hp)), bad.State.View!.Battle.Units.Select(u => (u.UnitId, u.Hp)));

        // A legal attack changes state and is accepted by the same path.
        var hit = await PostAsync<HostIntentResponse>(client, "/api/intent", new
        {
            kind = IntentKind.SubmitPlan,
            plan = new
            {
                steps = new[] { new { actionId = "combat.attack", targetUnitId = 4 } },
            },
        });
        Assert.True(hit.Ack.Accepted);
        Assert.True(hit.State.View!.Battle.Revision > before.View!.Battle.Revision);
        Assert.Contains(hit.State.Events, e => e.Kind == ProjectedEventKind.DamageDealt);

        // New game resets the session (default seed) and clears the event log/history.
        var reset = await PostAsync<HostStateDto>(client, "/api/new", new { seed = (ulong?)null });
        Assert.Equal(AuthoritySessionStatus.Active, reset.View!.Status);
        Assert.Equal(20261218UL, reset.Seed);
        Assert.Equal(1, reset.View!.Battle.PendingUnitId);
        Assert.True(reset.AwaitingHuman);
        Assert.True(reset.Events.Count < hit.State.Events.Count);
    }

    [Fact]
    public async Task Host_draft_http_opens_edits_rolls_back_and_only_confirm_publishes()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;

        var before = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Null(before.Draft);
        var beforeRevision = before.View!.Battle.Revision;
        var beforeEvents = before.Events.Count;
        var beforeTargetHp = before.View!.Battle.Units.Single(u => u.UnitId == 4).Hp;

        var open = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        Assert.True(open.Accepted);
        Assert.Null(open.Reject);
        Assert.Null(open.Ack);
        var draft = Assert.IsType<ActionDraftProjection>(open.State.Draft);
        var draftId = draft.DraftId;
        Assert.False(string.IsNullOrWhiteSpace(draftId));
        Assert.Equal(PlayerSide.Player0, draft.Owner);
        Assert.Equal(0, draft.Depth);
        Assert.Empty(draft.Steps);
        Assert.Equal(beforeRevision, open.State.View!.Battle.Revision);
        Assert.Equal(beforeEvents, open.State.Events.Count);

        var appended = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.True(appended.Accepted);
        Assert.Null(appended.Reject);
        Assert.Null(appended.ActionReject);
        var attackDraft = Assert.IsType<ActionDraftProjection>(appended.State.Draft);
        Assert.Equal(draftId, attackDraft.DraftId);
        Assert.Equal(1, attackDraft.Depth);
        var step = Assert.Single(attackDraft.Steps);
        Assert.Equal("combat.attack", step.ActionId);
        Assert.Equal(4, step.TargetUnitId);
        Assert.True(attackDraft.View!.Battle.Units.Single(u => u.UnitId == 4).Hp < beforeTargetHp);
        Assert.Equal(beforeTargetHp, appended.State.View!.Battle.Units.Single(u => u.UnitId == 4).Hp);
        Assert.Equal(beforeRevision, appended.State.View!.Battle.Revision);
        Assert.Equal(beforeEvents, appended.State.Events.Count);
        var draftOwn = attackDraft.View!.OwnUnits!.Single(u => u.UnitId == 1);
        Assert.Equal(1, draftOwn.UnitId);
        Assert.Equal(3, attackDraft.View!.OwnUnits!.Count);

        var lockRejected = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.False(lockRejected.Accepted);
        Assert.Null(lockRejected.Reject);
        Assert.NotNull(lockRejected.ActionReject);
        Assert.Equal(ActionRejectCode.LockAlreadyUsed, lockRejected.ActionReject!.Code);
        Assert.Equal(1, lockRejected.State.Draft!.Depth);
        Assert.Equal(beforeTargetHp, lockRejected.State.View!.Battle.Units.Single(u => u.UnitId == 4).Hp);

        var rolledBack = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "Rollback",
            draftId,
            depth = 0,
        });
        Assert.True(rolledBack.Accepted);
        Assert.Equal(0, rolledBack.State.Draft!.Depth);
        Assert.Empty(rolledBack.State.Draft.Steps);
        Assert.Equal(beforeTargetHp, rolledBack.State.Draft.View!.Battle.Units.Single(u => u.UnitId == 4).Hp);
        Assert.Equal(beforeRevision, rolledBack.State.View!.Battle.Revision);
        Assert.Equal(beforeEvents, rolledBack.State.Events.Count);

        var switched = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "prep.switch" },
        });
        Assert.True(switched.Accepted);
        Assert.Equal(1, switched.State.Draft!.Depth);
        Assert.False(string.IsNullOrWhiteSpace(switched.State.Draft.View!.OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId));

        var attackAgain = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.True(attackAgain.Accepted);
        Assert.Equal(2, attackAgain.State.Draft!.Depth);
        Assert.Collection(
            attackAgain.State.Draft.Steps,
            first => Assert.Equal("prep.switch", first.ActionId),
            second => Assert.Equal("combat.attack", second.ActionId));
        Assert.True(attackAgain.State.Draft.View!.Battle.Units.Single(u => u.UnitId == 4).Hp < beforeTargetHp);
        Assert.Equal(beforeRevision, attackAgain.State.View!.Battle.Revision);
        Assert.Equal(beforeEvents, attackAgain.State.Events.Count);

        var rolledBackOne = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "Rollback",
            draftId,
            depth = 1,
        });
        Assert.True(rolledBackOne.Accepted);
        Assert.Equal(1, rolledBackOne.State.Draft!.Depth);
        Assert.Equal("prep.switch", Assert.Single(rolledBackOne.State.Draft.Steps).ActionId);
        Assert.Equal(beforeTargetHp, rolledBackOne.State.Draft.View!.Battle.Units.Single(u => u.UnitId == 4).Hp);
        Assert.Equal(beforeRevision, rolledBackOne.State.View!.Battle.Revision);

        var reattacked = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.True(reattacked.Accepted);
        Assert.Equal(2, reattacked.State.Draft!.Depth);

        var confirmed = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "Confirm",
            draftId,
        });
        Assert.True(confirmed.Accepted);
        Assert.Null(confirmed.Reject);
        Assert.Null(confirmed.ActionReject);
        Assert.NotNull(confirmed.Ack);
        Assert.True(confirmed.Ack!.Accepted);
        Assert.Null(confirmed.State.Draft);
        Assert.True(confirmed.State.View!.Battle.Revision > beforeRevision);
        Assert.True(confirmed.State.Events.Count > beforeEvents);
        Assert.Contains(confirmed.State.View!.Battle.Units, u => u.UnitId == 4 && u.Hp < beforeTargetHp);
        Assert.Contains(confirmed.State.Events, e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1);
    }

    [Fact]
    public async Task Host_draft_http_cancel_direct_intent_reset_and_bad_body_leave_no_private_ghost()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;

        var before = await GetAsync<HostStateDto>(client, "/api/state");
        var beforeRevision = before.View!.Battle.Revision;
        var beforeEvents = before.Events.Count;
        var beforeTargetHp = before.View!.Battle.Units.Single(u => u.UnitId == 4).Hp;

        var opened = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        var draftId = opened.State.Draft!.DraftId;
        var appended = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.True(appended.Accepted);
        Assert.Equal(1, appended.State.Draft!.Depth);

        var cancelled = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Cancel", draftId });
        Assert.True(cancelled.Accepted);
        Assert.Null(cancelled.State.Draft);
        Assert.Equal(beforeRevision, cancelled.State.View!.Battle.Revision);
        Assert.Equal(beforeEvents, cancelled.State.Events.Count);
        Assert.Equal(beforeTargetHp, cancelled.State.View!.Battle.Units.Single(u => u.UnitId == 4).Hp);

        var closed = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "Rollback",
            draftId,
            depth = 0,
        });
        Assert.False(closed.Accepted);
        Assert.Equal(HostDraftRejectCode.DraftNotOpen, closed.Reject);
        Assert.Null(closed.State.Draft);

        var reopened = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        var directDraftId = reopened.State.Draft!.DraftId;
        var directAppended = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId = directDraftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.True(directAppended.Accepted);

        var direct = await PostAsync<HostIntentResponse>(client, "/api/intent", new
        {
            kind = IntentKind.SubmitPlan,
            plan = new { steps = new[] { new { actionId = "combat.attack", targetUnitId = 4 } } },
        });
        Assert.True(direct.Ack.Accepted);
        Assert.Null(direct.State.Draft);
        Assert.True(direct.State.View!.Battle.Revision > beforeRevision);
        Assert.True(direct.State.Events.Count > beforeEvents);
        Assert.Contains(direct.State.Events, e => e.Kind == ProjectedEventKind.DamageDealt && e.UnitId == 1);

        var invalidated = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "View",
            draftId = directDraftId,
        });
        Assert.False(invalidated.Accepted);
        Assert.Equal(HostDraftRejectCode.DraftNotOpen, invalidated.Reject);
        Assert.Null(invalidated.State.Draft);

        var reset = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 777UL });
        Assert.Null(reset.Draft);
        var resetOpened = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        var resetDraftId = resetOpened.State.Draft!.DraftId;
        var resetAppended = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "AppendStep",
            draftId = resetDraftId,
            step = new { actionId = "combat.attack", targetUnitId = 4 },
        });
        Assert.True(resetAppended.Accepted);

        var resetAgain = await PostAsync<HostStateDto>(client, "/api/new", new { seed = 777UL });
        Assert.Null(resetAgain.Draft);
        Assert.Equal(777UL, resetAgain.Seed);
        var goneWithReset = await PostAsync<HostDraftResponse>(client, "/api/draft", new
        {
            operation = "View",
            draftId = resetDraftId,
        });
        Assert.False(goneWithReset.Accepted);
        Assert.Equal(HostDraftRejectCode.DraftNotOpen, goneWithReset.Reject);
        Assert.Null(goneWithReset.State.Draft);

        using (var missingOperation = await client.PostAsJsonAsync(
                   "/api/draft", new { }, JsonOptions, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingOperation.StatusCode);
        }

        using (var badOperation = await client.PostAsJsonAsync(
                   "/api/draft", new { operation = "NotAnOperation" }, JsonOptions, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badOperation.StatusCode);
        }
    }

    [Fact]
    public async Task Host_exports_read_only_replay_without_a_pause_resume_control_surface()
    {
        using var host = await HostProcess.StartAsync();
        using var client = host.Client;
        var initial = await GetAsync<HostStateDto>(client, "/api/state");
        var beforeTick = initial.View!.Battle.WorldTick;
        var beforeRevision = initial.View.Battle.Revision;

        var replay = await GetAsync<HostReplayExportDto>(client, "/api/replay");
        Assert.Equal("atb-duel.readonly-replay.v1", replay.Format);
        Assert.True(replay.ReadOnly);
        Assert.Equal(AtbDuelApi.Version, replay.ApiVersion);
        Assert.Equal("2.12.0", replay.ContentVersion);
        Assert.Equal(ViewerScope.Player0, replay.Replay.Viewer);
        var owner = replay.Replay.FinalView.OwnUnits!.First();
        Assert.NotNull(owner.Domain!.World);
        Assert.NotEmpty(owner.Domain!.World!.Zones);
        Assert.NotNull(owner.CurrentWeapon);
        Assert.Equal(initial.View.Battle.WorldTick, replay.Replay.FinalView.Battle.WorldTick);
        Assert.Contains("\"world\":{\"zones\":", await client.GetStringAsync("/api/replay", TestContext.Current.CancellationToken), StringComparison.OrdinalIgnoreCase);

        var firstReplayJson = await client.GetStringAsync("/api/replay", TestContext.Current.CancellationToken);
        var secondReplayJson = await client.GetStringAsync("/api/replay", TestContext.Current.CancellationToken);
        Assert.Equal(firstReplayJson, secondReplayJson);
        var unchanged = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.Equal(beforeRevision, unchanged.View!.Battle.Revision);
        Assert.Equal(beforeTick, unchanged.View.Battle.WorldTick);

        // G7 (m15043) is deliberately presentation-only: the local Host exposes no
        // pause/resume control and no automatic clock. Only explicit AdvanceTick intents move time.
        using var removedControl = await client.PostAsJsonAsync(
            "/api/control", new { operation = "Pause" }, JsonOptions, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, removedControl.StatusCode);

    }

    private static async Task<HostStateDto> PlayToCompletionAsync(HttpClient client, ulong seed)
    {
        var state = await PostAsync<HostStateDto>(client, "/api/new", new { seed });
        for (var step = 0; step < 400; step++)
        {
            if (state.View!.Status != AuthoritySessionStatus.Active)
            {
                return state;
            }

            HostIntentResponse response;
            var battle = state.View!.Battle;
            if (state.AwaitingHuman)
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

        Assert.Fail($"Host match did not complete within the step budget (status={state.View!.Status}, round={state.View!.Battle.Round}).");
        return state;
    }

    [Fact]
    public async Task Host_hot_seat_hands_battle_turns_between_two_human_seats()
    {
        using var host = await HostProcess.StartAsync(fixtureMode: true, hotSeat: true);
        using var client = host.Client;

        var meta = await GetAsync<HostMetaDto>(client, "/api/meta");
        Assert.True(meta.HotSeat);

        var state = await GetAsync<HostStateDto>(client, "/api/state");
        Assert.True(state.HotSeat);
        Assert.Equal(PlayerSide.Player0, state.ActiveSeat);
        Assert.Equal(ViewerScope.Player0, state.View!.Viewer);

        HostStateDto? player1Pending = null;
        for (var step = 0; step < 120 && state.View!.Status == AuthoritySessionStatus.Active; step++)
        {
            if (state.PendingSeat == PlayerSide.Player1)
            {
                player1Pending = state;
                break;
            }

            HostIntentResponse response;
            if (state.AwaitingHuman)
            {
                Assert.Equal(PlayerSide.Player0, state.ActiveSeat);
                response = await PostAsync<HostIntentResponse>(client, "/api/intent", new
                {
                    kind = IntentKind.SubmitPlan,
                    plan = new { steps = Array.Empty<object>() },
                });
            }
            else
            {
                response = await PostAsync<HostIntentResponse>(client, "/api/intent", new
                {
                    kind = IntentKind.AdvanceTick,
                });
            }

            Assert.True(response.Ack.Accepted, $"step {step}: {response.Ack.Reject}/{response.Ack.ActionReject?.Code}");
            state = response.State;
        }

        Assert.NotNull(player1Pending);
        Assert.Equal(PlayerSide.Player0, player1Pending!.ActiveSeat);
        Assert.Equal(PlayerSide.Player1, player1Pending.PendingSeat);
        Assert.False(player1Pending.AwaitingHuman);
        Assert.Empty(player1Pending.AvailableActions ?? []);
        // Handoff privacy boundary: the previous seat's private state must not be serialized
        // while the other seat is pending.
        Assert.Equal(ViewerScope.Spectator, player1Pending.View!.Viewer);
        Assert.NotNull(player1Pending.Telemetry);
        Assert.Equal(ViewerScope.Spectator, player1Pending.Telemetry!.Viewer);
        Assert.Equal(player1Pending.Events.Count, player1Pending.Telemetry.EventCount);
        Assert.Null(player1Pending.View!.OwnUnits);
        Assert.Null(player1Pending.Draft);
        Assert.Null(player1Pending.PlanPreview);
        Assert.DoesNotContain(player1Pending.Events, e => e.Kind == ProjectedEventKind.OrderStageReached);
        var handoffReplay = await GetAsync<HostReplayExportDto>(client, "/api/replay");
        Assert.Equal(ViewerScope.Spectator, handoffReplay.Replay.Viewer);
        Assert.Null(handoffReplay.Replay.FinalView.OwnUnits);

        var handed = await PostAsync<HostStateDto>(client, "/api/handoff", new { });
        Assert.True(handed.HotSeat);
        Assert.Equal(PlayerSide.Player1, handed.ActiveSeat);
        Assert.Equal(PlayerSide.Player1, handed.PendingSeat);
        Assert.True(handed.AwaitingHuman);
        Assert.Equal(ViewerScope.Player1, handed.View!.Viewer);
        Assert.NotNull(handed.Telemetry);
        Assert.Equal(ViewerScope.Player1, handed.Telemetry!.Viewer);
        Assert.NotNull(handed.View!.OwnUnits);
        Assert.NotEmpty(handed.AvailableActions ?? []);

        var opened = await PostAsync<HostDraftResponse>(client, "/api/draft", new { operation = "Open" });
        Assert.True(opened.Accepted);
        Assert.NotNull(opened.State.Draft);
        Assert.Equal(PlayerSide.Player1, opened.State.Draft!.Owner);
        Assert.True(opened.State.AwaitingHuman);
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

    internal sealed class HostProcess : IDisposable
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

        public static async Task<HostProcess> StartAsync(bool fixtureMode = true, bool hotSeat = false, string? characterCollectionPath = null)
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
            if (!fixtureMode)
            {
                process.StartInfo.Environment["ATBDUEL_CHARACTER_COLLECTION_PATH"] = characterCollectionPath
                    ?? Path.Combine(Path.GetTempPath(), "atb-host-test-" + Guid.NewGuid().ToString("N") + ".json");
            }
            if (fixtureMode)
            {
                process.StartInfo.Environment[LocalDuelService.FixtureModeEnvironmentVariable] = "1";
            }

            if (hotSeat)
            {
                process.StartInfo.Environment[LocalDuelService.HotSeatModeEnvironmentVariable] = "1";
            }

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
