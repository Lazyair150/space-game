using System.Collections.Immutable;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.Rng;
using AtbDuel.Core.State;

namespace AtbDuel.Core.Engine;

internal sealed partial class DuelMatch
{
    private DuelMatch(DuelContent content, DuelState state, TimingPolicySet? policies)
    {
        Content = content;
        State = state;
        Policies = policies ?? TimingPolicySet.Default;
        Timing = new TimingReconciler(content, Policies);
    }

    public DuelContent Content { get; }

    public DuelState State { get; private set; }

    public TimingPolicySet Policies { get; }

    public TimingReconciler Timing { get; }

    public int? CurrentHorizon => Timing.ComputeHorizon(Timing.CreateContext(State, State.Revision, []));

    public static DuelMatch Create(DuelContent content, ulong seed, TimingPolicySet? policies = null)
    {
        var rng = new DeterministicRng(seed);
        var pool = content.Characters.Select(c => c.Id).ToList();
        for (var i = pool.Count - 1; i > 0; i--)
        {
            var j = rng.NextInt(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }

        var handSize = content.Ruleset.HandSize;
        var state = new DuelState
        {
            Phase = Phase.Setup,
            Round = 0,
            TickCount = 0,
            Revision = 0,
            Winner = Winner.None,
            Rng = rng,
            Players =
            [
                new PlayerState { Hand = pool.Take(handSize).ToImmutableArray() },
                new PlayerState { Hand = pool.Skip(handSize).Take(handSize).ToImmutableArray() },
            ],
        };

        return new DuelMatch(content, state, policies);
    }

    /// <summary>从已有状态恢复（测试构造场景与后续回放使用）。调用方负责状态合法性。</summary>
    public static DuelMatch Restore(DuelContent content, DuelState state, TimingPolicySet? policies = null) =>
        new(content, state, policies);

    public CoreResult SubmitSetup(Side side, SetupSubmission submission)
    {
        if (State.Phase != Phase.Setup)
            return CoreResult.Fail(DuelErrorCode.InvalidPhase, "当前阶段不能提交准备配置。");

        if (State.Players[(int)side].Setup is not null)
            return CoreResult.Fail(DuelErrorCode.SetupAlreadySubmitted, "该方已锁定准备配置。");

        if (!ValidateSetup(side, submission, out var error))
            return new CoreResult(false, error, ImmutableArray<DuelEvent>.Empty);

        var working = State.Clone();
        working.Revision++;
        var revision = working.Revision;
        var events = new List<DuelEvent>();

        working.Players[(int)side].Setup = submission;
        events.Add(new SetupLockedEvent(revision, side));

        if (working.Players[0].Setup is not null && working.Players[1].Setup is not null)
            Reveal(working, revision, events);

        State = working;
        return CoreResult.Ok(events.ToImmutableArray());
    }

    public CoreResult BeginBattle()
    {
        if (State.Phase != Phase.Reveal)
            return CoreResult.Fail(DuelErrorCode.InvalidPhase, "只有翻开阶段之后才能开始战斗。");

        var working = State.Clone();
        working.Revision++;
        var revision = working.Revision;
        var events = new List<DuelEvent>();

        working.Phase = Phase.Battle;
        working.Round = 1;
        working.Winner = Winner.None;
        events.Add(new BattleStartedEvent(revision));
        var timingContext = Timing.CreateContext(working, revision, events);
        Timing.StartRound(timingContext);
        Timing.ReconcileTiming(timingContext, TimingChangeReason.RoundStarted);

        State = working;
        return CoreResult.Ok(events.ToImmutableArray());
    }

    public CoreResult AdvanceTick()
    {
        if (State.Phase != Phase.Battle)
            return CoreResult.Fail(DuelErrorCode.InvalidPhase, "只有战斗阶段才能推进 tick。");

        if (State.PendingAction is not null)
            return CoreResult.Fail(DuelErrorCode.InvalidPhase, "存在待指派行动时世界暂停，不能推进 tick。");

        var probe = Timing.CreateContext(State, State.Revision, []);
        if (!Timing.Policies.Participant.HasEligible(probe))
            return CoreResult.Fail(DuelErrorCode.InvalidPhase, "当前没有可推进 tick 的单位。");

        var working = State.Clone();
        working.Revision++;
        var revision = working.Revision;
        var events = new List<DuelEvent>();
        var timingContext = Timing.CreateContext(working, revision, events);

        working.TickCount++;
        Timing.Policies.Progress.Advance(timingContext);

        var progress = working.Units
            .Where(u => Timing.Policies.Participant.IsEligible(timingContext, u))
            .Select(u => new UnitProgress(u.Id, u.Progress))
            .ToImmutableArray();
        events.Add(new TickAdvancedEvent(revision, working.Round, working.TickCount, progress));

        Timing.ReconcileTiming(timingContext, TimingChangeReason.TickAdvanced);

        State = working;
        return CoreResult.Ok(events.ToImmutableArray());
    }

    private bool ValidateSetup(Side side, SetupSubmission submission, out DuelError error)
    {
        error = new DuelError(DuelErrorCode.InvalidSetup);
        var ruleset = Content.Ruleset;
        if (submission is null || submission.Units.IsDefault || submission.Units.Length != ruleset.UnitsPerSide)
        {
            error = new DuelError(
                DuelErrorCode.InvalidSetup,
                $"必须恰好提交 {ruleset.UnitsPerSide} 名上场单位的配置。");
            return false;
        }

        var hand = State.Players[(int)side].Hand;
        var usedCharacters = new HashSet<CharacterId>();
        var usedCells = new HashSet<int>();
        var usedWeapons = new HashSet<WeaponDefId>();

        foreach (var setupUnit in submission.Units)
        {
            if (!hand.Contains(setupUnit.CharacterId))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, $"角色 {setupUnit.CharacterId} 不在该方手牌中。");
                return false;
            }

            if (!usedCharacters.Add(setupUnit.CharacterId))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, $"角色 {setupUnit.CharacterId} 重复上场。");
                return false;
            }

            if (!Content.TryCharacter(setupUnit.CharacterId, out var character))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, $"未知角色 {setupUnit.CharacterId}。");
                return false;
            }

            if (!Content.TryWeapon(setupUnit.CurrentWeaponDefId, out var currentWeapon) ||
                !Content.TryWeapon(setupUnit.ReserveWeaponDefId, out var reserveWeapon))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, "配置了未知武器。");
                return false;
            }

            if (setupUnit.CurrentWeaponDefId == setupUnit.ReserveWeaponDefId)
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, "当前武器与后备武器必须为不同卡牌。");
                return false;
            }

            if (!character.AllowedCategories.Contains(currentWeapon.Category) ||
                !character.AllowedCategories.Contains(reserveWeapon.Category))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, $"角色 {setupUnit.CharacterId} 不能使用所配置的武器类别。");
                return false;
            }

            if (!ruleset.OwnsCell(side, setupUnit.Cell))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, $"格位 {setupUnit.Cell} 不属于该方。");
                return false;
            }

            if (!usedCells.Add(setupUnit.Cell))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, $"格位 {setupUnit.Cell} 重复占用。");
                return false;
            }

            if (!usedWeapons.Add(setupUnit.CurrentWeaponDefId) || !usedWeapons.Add(setupUnit.ReserveWeaponDefId))
            {
                error = new DuelError(DuelErrorCode.InvalidSetup, "同一方配置的武器卡牌不得重复。");
                return false;
            }
        }

        return true;
    }

    private void Reveal(DuelState working, int revision, List<DuelEvent> events)
    {
        working.Units.Clear();
        foreach (var side in new[] { Side.Player0, Side.Player1 })
        {
            var setup = working.Players[(int)side].Setup!;
            foreach (var setupUnit in setup.Units)
            {
                var character = Content.Character(setupUnit.CharacterId);
                var unitId = new UnitId($"p{(int)side}-{setupUnit.CharacterId.Value}");
                working.Units.Add(new UnitState
                {
                    Id = unitId,
                    Owner = side,
                    CharacterId = setupUnit.CharacterId,
                    Cell = setupUnit.Cell,
                    Hp = character.MaxHp,
                    MaxHp = character.MaxHp,
                    Dead = false,
                    Progress = 0,
                    TickCap = 0,
                    Acted = false,
                    CurrentWeapon = new WeaponInstanceState
                    {
                        Id = new WeaponInstanceId($"{unitId.Value}:{setupUnit.CurrentWeaponDefId.Value}"),
                        DefId = setupUnit.CurrentWeaponDefId,
                        Revealed = true,
                    },
                    ReserveWeapon = new WeaponInstanceState
                    {
                        Id = new WeaponInstanceId($"{unitId.Value}:{setupUnit.ReserveWeaponDefId.Value}"),
                        DefId = setupUnit.ReserveWeaponDefId,
                        Revealed = false,
                    },
                });
            }
        }

        working.Phase = Phase.Reveal;
        events.Add(new MatchRevealedEvent(revision));
    }

    private static int Distance(int firstCell, int secondCell) => Math.Abs(firstCell - secondCell);

    private List<UnitState> GetTargetCandidates(
        DuelState state,
        UnitState actor,
        TargetSide targetSide,
        int range,
        bool allowSelf)
    {
        return state.Units
            .Where(u => !u.Dead &&
                        (targetSide == TargetSide.Enemy
                            ? u.Owner != actor.Owner
                            : u.Owner == actor.Owner && (allowSelf || u.Id != actor.Id)) &&
                        Distance(actor.Cell, u.Cell) <= range)
            .OrderBy(u => u.Id.Value, StringComparer.Ordinal)
            .ToList();
    }

    private List<UnitState> GetAttackCandidates(DuelState state, UnitState actor, WeaponDef? weapon)
    {
        var range = weapon?.Range ?? 1;
        return GetTargetCandidates(state, actor, TargetSide.Enemy, range, allowSelf: false);
    }
}
