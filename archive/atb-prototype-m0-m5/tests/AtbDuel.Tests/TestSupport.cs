using System.Collections.Immutable;
using System.Text;
using AtbDuel.Core;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Engine;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.Rng;
using AtbDuel.Core.State;
using Xunit;

namespace AtbDuel.Tests;

internal static class TestSupport
{
    private static readonly Lazy<DuelContent> LazyBaseContent = new(() =>
    {
        var result = ContentLoader.LoadFromFile(ContentPackPath());
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => $"{e.Code}:{e.Message}")));
        return result.Content!;
    });

    public static DuelContent BaseContent => LazyBaseContent.Value;

    public static string ContentPackPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "content", "base", "pack.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("未能定位 content/base/pack.json。");
    }

    public static string MinimalPackJson()
    {
        var characters = Enumerable.Range(1, 6)
            .Select(i => new
            {
                id = $"c{i}",
                name = $"角色{i}",
                persona = "test",
                maxHp = 10,
                baseTick = 5,
                allowedCategories = new[] { "cat" },
            })
            .ToArray();
        var weapons = Enumerable.Range(1, 6)
            .Select(i => new
            {
                id = $"w{i}",
                name = $"武器{i}",
                category = "cat",
                hitCount = 1,
                damagePerHit = 1,
                range = 1,
                targetMode = "Single",
                tickModifier = 0,
                weight = "中",
                note = "test",
            })
            .ToArray();
        var pack = new
        {
            contentVersion = "1.0.0",
            ruleset = new { cellsPerSide = 3, unitsPerSide = 3, handSize = 3, weaponsPerUnit = 2 },
            categories = new[] { new { id = "cat", name = "类别", note = "test" } },
            characters,
            weapons,
            skills = new[]
            {
                new
                {
                    id = "s1",
                    category = "cat",
                    name = "技能",
                    effect = "Damage",
                    targetSide = "Enemy",
                    range = 1,
                    targetMode = "Single",
                    value = 2,
                    maxTargets = 1,
                    allowSelf = false,
                    note = "test",
                },
            },
        };
        return System.Text.Json.JsonSerializer.Serialize(pack);
    }

    public static SetupSubmission AutoSetup(
        DuelContent content,
        DuelMatch match,
        Side side,
        IReadOnlyList<CharacterId>? chosen = null)
    {
        var hand = match.State.Players[(int)side].Hand;
        var characters = chosen ?? hand.Take(content.Ruleset.UnitsPerSide).ToArray();
        Assert.Equal(content.Ruleset.UnitsPerSide, characters.Count);

        var candidateLists = characters
            .Select(cid =>
            {
                var character = content.Character(cid);
                return content.Weapons
                    .Where(w => character.AllowedCategories.Contains(w.Category))
                    .Select(w => w.Id)
                    .ToList();
            })
            .ToList();

        var chosenPairs = new List<(WeaponDefId Current, WeaponDefId Reserve)>();
        var used = new HashSet<WeaponDefId>();

        bool Assign(int index)
        {
            if (index == characters.Count)
                return true;

            var candidates = candidateLists[index];
            for (var i = 0; i < candidates.Count; i++)
            {
                for (var j = 0; j < candidates.Count; j++)
                {
                    if (i == j)
                        continue;

                    var current = candidates[i];
                    var reserve = candidates[j];
                    if (!used.Add(current))
                        continue;
                    if (!used.Add(reserve))
                    {
                        used.Remove(current);
                        continue;
                    }

                    chosenPairs.Add((current, reserve));
                    if (Assign(index + 1))
                        return true;

                    chosenPairs.RemoveAt(chosenPairs.Count - 1);
                    used.Remove(reserve);
                    used.Remove(current);
                }
            }

            return false;
        }

        Assert.True(Assign(0), "自动配装失败。");
        var units = ImmutableArray.CreateBuilder<SetupUnit>();
        for (var i = 0; i < characters.Count; i++)
        {
            var cell = side == Side.Player0
                ? i
                : content.Ruleset.CellsPerSide + i;
            units.Add(new SetupUnit(characters[i], chosenPairs[i].Current, chosenPairs[i].Reserve, cell));
        }

        return new SetupSubmission(units.ToImmutable());
    }

    public static DuelMatch StartBattle(DuelContent content, ulong seed = 42)
    {
        var match = DuelMatch.Create(content, seed);
        AssertSuccess(match.SubmitSetup(Side.Player0, AutoSetup(content, match, Side.Player0)));
        AssertSuccess(match.SubmitSetup(Side.Player1, AutoSetup(content, match, Side.Player1)));
        AssertSuccess(match.BeginBattle());
        return match;
    }

    public static void AssertSuccess(CoreResult result)
    {
        Assert.True(result.Success, result.Error?.ToString() ?? "expected success");
    }

    public static void AssertFailure(CoreResult result, DuelErrorCode code)
    {
        Assert.False(result.Success, "expected failure");
        Assert.NotNull(result.Error);
        Assert.Equal(code, result.Error!.Code);
        Assert.Empty(result.Events);
    }

    public static ActionPreview AssertPreviewSuccess(PreviewResult result)
    {
        Assert.True(result.Success, result.Error?.ToString() ?? "expected preview success");
        Assert.NotNull(result.Preview);
        return result.Preview!;
    }

    public static void AssertPreviewFailure(PreviewResult result, DuelErrorCode code)
    {
        Assert.False(result.Success, "expected preview failure");
        Assert.NotNull(result.Error);
        Assert.Equal(code, result.Error!.Code);
    }

    public static string StateFingerprint(DuelState state)
    {
        var sb = new StringBuilder();
        sb.Append($"phase={state.Phase};round={state.Round};tick={state.TickCount};rev={state.Revision};winner={state.Winner};pending={state.PendingAction};rng={state.Rng.State};");
        foreach (var player in state.Players)
        {
            sb.Append("hand=").Append(string.Join(",", player.Hand.Select(x => x.Value))).Append(';');
            sb.Append("setup=").Append(player.Setup is null ? "-" : string.Join(",", player.Setup.Units.Select(u => $"{u.CharacterId.Value}:{u.CurrentWeaponDefId.Value}/{u.ReserveWeaponDefId.Value}@{u.Cell}"))).Append(';');
        }

        foreach (var unit in state.Units.OrderBy(u => u.Id.Value, StringComparer.Ordinal))
        {
            sb.Append("unit=")
                .Append(unit.Id.Value).Append(',')
                .Append(unit.Owner).Append(',')
                .Append(unit.CharacterId.Value).Append(',')
                .Append("cell=").Append(unit.Cell).Append(',')
                .Append("hp=").Append(unit.Hp).Append('/').Append(unit.MaxHp).Append(',')
                .Append("dead=").Append(unit.Dead).Append(',')
                .Append("prog=").Append(unit.Progress).Append('/').Append(unit.TickCap).Append(',')
                .Append("acted=").Append(unit.Acted).Append(',')
                .Append("cur=").Append(unit.CurrentWeapon is null ? "-" : $"{unit.CurrentWeapon.DefId.Value}:{unit.CurrentWeapon.Revealed}")
                .Append(",res=").Append(unit.ReserveWeapon is null ? "-" : $"{unit.ReserveWeapon.DefId.Value}:{unit.ReserveWeapon.Revealed}")
                .Append(';');
        }

        return sb.ToString();
    }

    public static string DescribeEvent(DuelEvent evt) => evt switch
    {
        SetupLockedEvent e => $"SetupLocked rev={e.Revision} side={e.Side}",
        MatchRevealedEvent e => $"MatchRevealed rev={e.Revision}",
        BattleStartedEvent e => $"BattleStarted rev={e.Revision}",
        RoundStartedEvent e => $"RoundStarted rev={e.Revision} round={e.Round} caps=[{string.Join(",", e.TickCaps.Select(c => $"{c.UnitId}={c.TickCap}"))}]",
        TickAdvancedEvent e => $"TickAdvanced rev={e.Revision} round={e.Round} tick={e.TickNumber} progress=[{string.Join(",", e.Progress.Select(p => $"{p.UnitId}:{p.Progress}"))}]",
        RandomResolvedEvent e => $"Random rev={e.Revision} purpose={e.Purpose} count={e.CandidateCount} index={e.PickedIndex} picked={e.PickedUnit}",
        ReadySelectedEvent e => $"ReadySelected rev={e.Revision} unit={e.Unit} ready=[{string.Join(",", e.ReadyUnits)}] tie={e.RandomTieBreak}",
        ActionCommittedEvent e => $"ActionCommitted rev={e.Revision} unit={e.Unit} order={e.Plan.Order} prep={DescribePrep(e.Plan.Prep)} combat={DescribeCombat(e.Plan.Combat)}",
        OperationSkippedEvent e => $"OperationSkipped rev={e.Revision} unit={e.Unit} op={e.Operation} reason={e.Reason}",
        WeaponSwitchedEvent e => $"WeaponSwitched rev={e.Revision} unit={e.Unit} current={e.NewCurrentDef} reserve={e.NewReserveWeapon} revealed={e.RevealedWeapon}",
        PositionSwappedEvent e => $"PositionSwapped rev={e.Revision} unit={e.Unit} other={e.Other} cells={e.UnitNewCell}/{e.OtherNewCell}",
        DamageAppliedEvent e => $"Damage rev={e.Revision} source={e.Source} target={e.Target} op={e.SourceOperation} req={e.RequestedAmount} hp={e.HpBefore}->{e.HpAfter} weapon={e.WeaponDefId} died={e.CausedDeath}",
        HealAppliedEvent e => $"Heal rev={e.Revision} source={e.Source} target={e.Target} skill={e.SkillId} req={e.RequestedAmount} hp={e.HpBefore}->{e.HpAfter}",
        UnitDiedEvent e => $"UnitDied rev={e.Revision} unit={e.Unit}",
        SkillCastEvent e => $"SkillCast rev={e.Revision} actor={e.Actor} weapon={e.WeaponDef} skill={e.Skill}",
        WeaponConsumedEvent e => $"WeaponConsumed rev={e.Revision} unit={e.Unit} consumed={e.ConsumedDef} promoted={e.PromotedDef}",
        ActionEndedEvent e => $"ActionEnded rev={e.Revision} unit={e.Unit}",
        RoundEndedEvent e => $"RoundEnded rev={e.Revision} round={e.Round}",
        UnitRemovedEvent e => $"UnitRemoved rev={e.Revision} unit={e.Unit} cell={e.Cell}",
        UnitAdvancedEvent e => $"UnitAdvanced rev={e.Revision} unit={e.Unit} {e.FromCell}->{e.ToCell}",
        GameEndedEvent e => $"GameEnded rev={e.Revision} winner={e.Winner}",
        _ => throw new InvalidOperationException($"未覆盖事件类型：{evt.GetType().Name}"),
    };

    private static string DescribePrep(PrepAction prep) =>
        prep.Kind == PrepKind.Swap ? $"Swap({prep.TargetUnitId})" : prep.Kind.ToString();

    private static string DescribeCombat(CombatAction combat) =>
        combat.TargetUnitId is null ? combat.Kind.ToString() : $"{combat.Kind}({combat.TargetUnitId})";
}

internal sealed class BattleBuilder
{
    private readonly DuelContent _content;
    private readonly DuelState _state;

    public BattleBuilder(DuelContent content, ulong seed = 7)
    {
        _content = content;
        _state = new DuelState
        {
            Phase = Phase.Battle,
            Round = 1,
            Revision = 0,
            Winner = Winner.None,
            Rng = new DeterministicRng(seed),
            Players = [new PlayerState(), new PlayerState()],
        };
    }

    public DuelState State => _state;

    public BattleBuilder Unit(
        string id,
        Side owner,
        string characterId,
        int cell,
        string? currentWeapon,
        string? reserveWeapon = null,
        int? hp = null,
        int? maxHp = null,
        int progress = 0,
        bool dead = false,
        bool acted = false,
        bool reserveRevealed = false)
    {
        var character = _content.Character(new CharacterId(characterId));
        var unitId = new UnitId(id);
        var currentDef = currentWeapon is null ? null : _content.Weapon(new WeaponDefId(currentWeapon));
        var reserveDef = reserveWeapon is null ? null : _content.Weapon(new WeaponDefId(reserveWeapon));
        var unit = new UnitState
        {
            Id = unitId,
            Owner = owner,
            CharacterId = character.Id,
            Cell = cell,
            Hp = hp ?? character.MaxHp,
            MaxHp = maxHp ?? character.MaxHp,
            Dead = dead,
            Progress = progress,
            Acted = acted,
            TickCap = character.BaseTick + (currentDef?.TickModifier ?? 0),
            CurrentWeapon = currentDef is null
                ? null
                : new WeaponInstanceState
                {
                    Id = new WeaponInstanceId($"{id}:current:{currentDef.Id.Value}"),
                    DefId = currentDef.Id,
                    Revealed = true,
                },
            ReserveWeapon = reserveDef is null
                ? null
                : new WeaponInstanceState
                {
                    Id = new WeaponInstanceId($"{id}:reserve:{reserveDef.Id.Value}"),
                    DefId = reserveDef.Id,
                    Revealed = reserveRevealed,
                },
        };
        _state.Units.Add(unit);
        return this;
    }

    public BattleBuilder Pending(string? unitId)
    {
        _state.PendingAction = unitId is null ? null : new UnitId(unitId);
        return this;
    }

    public BattleBuilder Round(int round)
    {
        _state.Round = round;
        return this;
    }

    public BattleBuilder Revision(int revision)
    {
        _state.Revision = revision;
        return this;
    }

    public BattleBuilder Configure(Action<DuelState> configure)
    {
        configure(_state);
        return this;
    }

    public DuelMatch Build(TimingPolicySet? policies = null) => DuelMatch.Restore(_content, _state, policies);
}
