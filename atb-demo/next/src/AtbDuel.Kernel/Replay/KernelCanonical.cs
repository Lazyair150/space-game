using System.Security.Cryptography;
using System.Text;

namespace AtbDuel.Kernel;

/// <summary>
/// Canonical binary encoding for replay digests. Never uses system time, thread ids,
/// hash codes, reflection ordering or culture-sensitive formatting.
/// </summary>
internal static class KernelCanonical
{
    public static string ComputeConfigurationDigest(
        int formatVersion,
        string rulesetId,
        ulong seed,
        IEnumerable<UnitSeed> units,
        IReadOnlyDictionary<string, SkillProfile> skills,
        BattlefieldLayout? battlefield = null,
        PhaseGraphLayout? phaseGraph = null,
        VisibilityLayout? visibility = null,
        RuleSetLayout? rules = null)
    {
        var w = new CanonicalWriter();
        w.WriteString("atb-duel.config.v6");
        w.WriteInt(formatVersion);
        w.WriteString(rulesetId);
        w.WriteUInt64(seed);
        // The battlefield environment concept is part of the initial configuration: two matches
        // with different layouts or distance operators are different configurations.
        w.WriteString("battlefield");
        w.WriteString((battlefield ?? BattlefieldLayout.Default).Signature);
        // The phase graph environment concept is likewise part of the configuration.
        w.WriteString("phaseGraph");
        w.WriteString((phaseGraph ?? PhaseGraphLayout.Default).Signature);
        // The visibility concept changes initial reveal state and disclosure triggers.
        w.WriteString("visibility");
        w.WriteString((visibility ?? VisibilityLayout.Default).Signature);
        // Injected rule strategies change outcome, damage settlement and round-end movement.
        w.WriteString("rules");
        w.WriteString((rules ?? RuleSetLayout.Default).Signature);

        var orderedUnits = units.OrderBy(u => u.Id).ToArray();
        w.WriteInt(orderedUnits.Length);
        foreach (var unit in orderedUnits)
        {
            WriteUnitSeed(w, unit);
        }

        var keys = skills.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        w.WriteInt(keys.Length);
        foreach (var key in keys)
        {
            w.WriteString(key);
            WriteSkillProfile(w, skills[key]);
        }

        return w.ToDigest();
    }

    public static string ComputeFinalDigest(
        string configurationDigest,
        string rulesetId,
        IEnumerable<KernelCommandRecord> commands,
        MatchState state,
        IReadOnlyList<LoggedKernelEvent> events)
    {
        var w = new CanonicalWriter();
        w.WriteString("atb-duel.final.v1");
        w.WriteString(configurationDigest);
        w.WriteString(rulesetId);

        var commandArray = commands.ToArray();
        w.WriteInt(commandArray.Length);
        foreach (var command in commandArray)
        {
            WriteCommand(w, command);
        }

        WriteState(w, state);
        w.WriteInt(events.Count);
        foreach (var logged in events)
        {
            w.WriteLong(logged.Revision);
            w.WriteInt(logged.Sequence);
            w.WriteBool(logged.CauseEventId is not null);
            if (logged.CauseEventId is int causeEventId) w.WriteInt(causeEventId);
            WriteEvent(w, logged.Event);
            // Omit absent metadata to preserve byte-for-byte format-v1 digests for legacy logs.
            if (logged.RootOperationId is OperationId eventOperationId)
            {
                w.WriteBool(true);
                w.WriteString(eventOperationId.Value);
            }
        }

        return w.ToDigest();
    }

    private static void WriteUnitSeed(CanonicalWriter w, UnitSeed seed)
    {
        WriteUnitId(w, seed.Id);
        w.WriteInt((int)seed.Side);
        w.WriteInt(seed.Cell);
        w.WriteInt(seed.BaseTick);
        w.WriteInt(seed.MaxHp);
        w.WriteInt(seed.Hp);
        w.WriteInt(seed.WeaponTickModifier);
        w.WriteBool(seed.Dead);
        WriteNullableWeaponProfile(w, seed.CurrentWeapon);
        WriteNullableWeaponProfile(w, seed.ReserveWeapon);
        var characterSkillIds = seed.CharacterSkillIds ?? [];
        w.WriteInt(characterSkillIds.Count);
        foreach (var skillInstanceId in characterSkillIds.OrderBy(id => id, StringComparer.Ordinal))
            w.WriteString(skillInstanceId);
        w.WriteInt(seed.PhysicalAttack);
        w.WriteInt(seed.MagicAttack);
        w.WriteInt(seed.PhysicalArmor);
        w.WriteInt(seed.MagicArmor);
        var resistances = seed.ChannelResistanceBasisPoints;
        w.WriteBool(resistances is not null);
        if (resistances is not null)
        {
            w.WriteInt(resistances.Count);
            foreach (var value in resistances)
                w.WriteInt(value);
        }
    }

    private static void WriteNullableWeaponProfile(CanonicalWriter w, WeaponProfile? profile)
    {
        w.WriteBool(profile is not null);
        if (profile is not null)
        {
            WriteWeaponProfile(w, profile);
        }
    }

    private static void WriteWeaponProfile(CanonicalWriter w, WeaponProfile profile)
    {
        w.WriteString(profile.Id);
        w.WriteString(profile.CategoryId);
        w.WriteInt(profile.TickModifier);
        w.WriteInt((int)profile.AttackMode);
        w.WriteInt(profile.HitCount);
        w.WriteInt(profile.DamagePerHit);
        w.WriteInt(profile.Range);
        var skillIds = profile.SkillIds ?? [];
        w.WriteInt(skillIds.Count);
        foreach (var skillInstanceId in skillIds.OrderBy(id => id, StringComparer.Ordinal))
            w.WriteString(skillInstanceId);
        var panel = profile.DamagePanel;
        w.WriteBool(panel is not null);
        if (panel is not null)
        {
            w.WriteInt(panel.Count);
            foreach (var component in panel)
            {
                w.WriteInt((int)component.Channel);
                w.WriteInt(component.Amount);
            }
        }
        w.WriteBool(profile.AttackKind is not null);
        w.WriteInt(profile.AttackKind is CombatWeaponKind kind ? (int)kind : -1);
        w.WriteInt(profile.PhysicalCoefficientBasisPoints);
        w.WriteInt(profile.MagicCoefficientBasisPoints);
        var multipliers = profile.SegmentMultipliersBasisPoints;
        w.WriteBool(multipliers is not null);
        if (multipliers is not null)
        {
            w.WriteInt(multipliers.Count);
            foreach (var multiplier in multipliers)
                w.WriteInt(multiplier);
        }
        WriteNonLegacyPattern(w, profile.HasNonLegacyPattern, profile.Pattern);
    }

    /// <summary>追加写入非旧式目标选取原型；旧内容不写任何字节，保持 v1 摘要稳定。</summary>
    private static void WriteNonLegacyPattern(CanonicalWriter w, bool present, TargetingPattern? pattern)
    {
        w.WriteBool(present);
        if (present && pattern is not null)
        {
            w.WriteInt(pattern.Width);
            w.WriteInt((int)pattern.Affected);
            w.WriteInt((int)pattern.Blocker);
            w.WriteBool(pattern.RequiresOccupant);
            w.WriteInt((int)pattern.Anchor);
        }
    }

    private static void WriteSkillProfile(CanonicalWriter w, SkillProfile skill)
    {
        w.WriteString(skill.CategoryId);
        w.WriteInt((int)skill.TargetSide);
        w.WriteInt(skill.Range);
        w.WriteInt((int)skill.TargetMode);
        w.WriteInt((int)skill.EffectKind);
        w.WriteInt(skill.Value);
        w.WriteInt(skill.MaxTargets);
        w.WriteBool(skill.AllowSelf);
        w.WriteString(skill.SourceSkillId);
        w.WriteString(skill.DisplayName);
        w.WriteString(skill.SkillInstanceId);
        var effects = skill.Effects;
        w.WriteBool(effects is not null);
        if (effects is not null)
        {
            w.WriteInt(effects.Count);
            foreach (var effect in effects)
            {
                w.WriteInt(effect.Channel is CombatChannel channel ? (int)channel : -1);
                w.WriteInt(effect.Amount);
            }
        }
        WriteNonLegacyPattern(w, skill.HasNonLegacyPattern, skill.Pattern);
    }

    private static void WriteCommand(CanonicalWriter w, KernelCommandRecord command)
    {
        w.WriteString(command.CommandId);
        w.WriteBool(command.Plan is not null);
        if (command.Plan is not null)
        {
            w.WriteInt(command.Plan.Steps.Count);
            foreach (var step in command.Plan.Steps)
            {
                w.WriteString(step.ActionId);
                WriteNullableUnitId(w, step.TargetUnitId);
                WriteNullableInt(w, step.OptionId);
                w.WriteString(step.OptionVersion);
                w.WriteString(step.SkillInstanceId);
                w.WriteString(step.SkillOrderInstanceId);
                if (step.TargetPositionId is not null)
                {
                    w.WriteBool(true);
                    w.WriteString(step.TargetPositionId);
                }
            }
        }

        WriteNullableUnitId(w, command.UnitId);
        w.WriteBool(command.NewTarget is not null);
        if (command.NewTarget is int newTarget)
        {
            w.WriteInt(newTarget);
        }

        w.WriteBool(command.AssemblyTrigger is not null);
        if (command.AssemblyTrigger is AssemblyChangeTrigger trigger)
        {
            w.WriteInt((int)trigger);
        }

        w.WriteBool(command.OrderId is not null);
        if (command.OrderId is int orderId)
        {
            w.WriteInt(orderId);
        }

        w.WriteBool(command.Frozen is not null);
        if (command.Frozen is bool frozen)
        {
            w.WriteBool(frozen);
        }

        // Optional operation metadata is appended only when present so legacy v1 command
        // streams retain their existing canonical byte sequence.
        if (command.RootOperationId is OperationId operationId)
        {
            w.WriteBool(true);
            w.WriteString(operationId.Value);
        }
    }

    private static void WriteState(CanonicalWriter w, MatchState state)
    {
        var meta = state.Meta;
        var battle = state.Battle;
        w.WriteLong(meta.Revision);
        w.WriteUInt64(meta.Seed);
        w.WriteString(battle.PhaseId);
        w.WriteInt(battle.Round);
        w.WriteInt(battle.WorldTick);
        WriteNullableInt(w, battle.StopTick);
        WriteNullableUnitId(w, battle.PendingUnitId);
        w.WriteInt((int)battle.Outcome);

        var units = battle.Units.OrderBy(u => u.Id).ToArray();
        w.WriteInt(units.Length);
        foreach (var unit in units)
        {
            WriteUnitId(w, unit.Id);
            w.WriteInt((int)unit.Side);
            w.WriteInt(unit.Cell);
            w.WriteInt(unit.MaxHp);
            w.WriteInt(unit.Hp);
            w.WriteInt(unit.MaxPhysicalArmor);
            w.WriteInt(unit.PhysicalArmor);
            w.WriteInt(unit.MaxMagicArmor);
            w.WriteInt(unit.MagicArmor);
            w.WriteInt(unit.PhysicalAttack);
            w.WriteInt(unit.MagicAttack);
            w.WriteInt(unit.ChannelResistanceBasisPoints.Length);
            foreach (var resistance in unit.ChannelResistanceBasisPoints)
                w.WriteInt(resistance);
            w.WriteInt(unit.BaseTick);
            w.WriteInt(unit.WeaponTickModifier);
            w.WriteBool(unit.Dead);
            w.WriteBool(unit.Acted);
            w.WriteInt(unit.Progress);
            w.WriteInt(unit.TickTarget);
            WriteNullableWeaponState(w, unit.Current);
            WriteNullableWeaponState(w, unit.Reserve);
        }

        var links = state.Assembly.Links.OrderBy(l => l.Unit).ToArray();
        w.WriteInt(links.Length);
        foreach (var link in links)
        {
            WriteUnitId(w, link.Unit);
            w.WriteInt(link.DomainId);
            w.WriteInt(link.Version);
        }

        var facts = state.Facts.Export();
        w.WriteInt(facts.Count);
        foreach (var fact in facts)
        {
            w.WriteString(fact.Subject);
            w.WriteInt((int)fact.Kind);
            w.WriteBool(fact.Value);
            w.WriteString(fact.Source);
            w.WriteString(fact.Reason);
            w.WriteLong(fact.Revision);
            w.WriteInt(fact.RegisteredTick);
            w.WriteInt((int)fact.Visibility);
            w.WriteBool(fact.CauseEventId is not null);
            if (fact.CauseEventId is int causeEventId) w.WriteInt(causeEventId);
            w.WriteBool(fact.OrderStage is not null);
            if (fact.OrderStage is OrderStageTransition orderStage)
            {
                WriteOrderStage(w, orderStage);
            }
        }

        var records = state.Registry.Records.ToArray();
        w.WriteInt(records.Length);
        w.WriteLong(state.Registry.Revision);
        foreach (var record in records)
        {
            w.WriteString(record.Subject);
            w.WriteInt((int)record.Kind);
            w.WriteString(record.OwnerSubject);
            w.WriteString(record.SourceId);
            w.WriteInt(record.RegisteredTick);
            w.WriteInt((int)record.Visibility);
            w.WriteBool(record.LockSlot is not null);
            if (record.LockSlot is ActionLockSlot lockSlot) w.WriteInt((int)lockSlot);
            w.WriteBool(record.AbilityKind is not null);
            if (record.AbilityKind is AbilitySourceKind abilityKind) w.WriteInt((int)abilityKind);
            w.WriteBool(record.WeaponInstance is not null);
            if (record.WeaponInstance is WeaponInstanceId weaponInstance) WriteWeaponInstanceId(w, weaponInstance);
            w.WriteBool(record.OrderId is not null);
            if (record.OrderId is int orderId) w.WriteInt(orderId);
            // Keep the legacy weapon-skill canonical slot as a deterministic mirror of
            // the unified Skill field. This preserves format-v1 replay digests while the
            // in-memory registry now stores only one skill profile for both owner kinds.
            var legacyWeaponSkill = record.AbilityKind == AbilitySourceKind.WeaponSkill
                ? record.Skill
                : null;
            w.WriteBool(legacyWeaponSkill is not null);
            if (legacyWeaponSkill is SkillProfile weaponSkill) WriteSkillProfile(w, weaponSkill);
            w.WriteBool(record.Skill is not null);
            if (record.Skill is SkillProfile skill) WriteSkillProfile(w, skill);
        }
    }

    private static void WriteOrderStage(CanonicalWriter w, OrderStageTransition stage)
    {
        w.WriteInt(stage.SchedulerTick);
        w.WriteInt((int)stage.State);
        w.WriteInt(stage.StageIndex);
        w.WriteString(stage.StageName);
        w.WriteBool(stage.StageOk);
        w.WriteInt(stage.StepCount);
        w.WriteInt(stage.EventCount);
        w.WriteInt(stage.DeliveredJars);
        w.WriteInt(stage.TotalJars);
        w.WriteInt(stage.ActualCost);
    }

    private static void WriteNullableWeaponState(CanonicalWriter w, WeaponState? weapon)
    {
        w.WriteBool(weapon is not null);
        if (weapon is null)
        {
            return;
        }

        WriteWeaponInstanceId(w, weapon.InstanceId);
        WriteWeaponProfile(w, weapon.Profile);
        w.WriteBool(weapon.Revealed);
    }

    private static void WriteEvent(CanonicalWriter w, KernelEvent kernelEvent)
    {
        switch (kernelEvent)
        {
            case RoundStarted e:
                w.WriteString("RoundStarted");
                w.WriteInt(e.Round);
                w.WriteInt(e.Targets.Count);
                foreach (var target in e.Targets)
                {
                    WriteUnitId(w, target.Unit);
                    w.WriteInt(target.TickTarget);
                }

                break;
            case TickAdvanced e:
                w.WriteString("TickAdvanced");
                w.WriteInt(e.WorldTick);
                w.WriteInt(e.Progress.Count);
                foreach (var progress in e.Progress)
                {
                    WriteUnitId(w, progress.Unit);
                    w.WriteInt(progress.Progress);
                }

                break;
            case RandomResolved e:
                w.WriteString("RandomResolved");
                w.WriteString(e.Purpose);
                w.WriteInt(e.CandidateCount);
                w.WriteInt(e.Index);
                WriteUnitId(w, e.Picked);
                break;
            case ReadySelected e:
                w.WriteString("ReadySelected");
                WriteUnitId(w, e.Unit);
                w.WriteInt(e.Ready.Count);
                foreach (var ready in e.Ready)
                {
                    WriteUnitId(w, ready);
                }

                w.WriteBool(e.RandomTie);
                break;
            case PendingCancelled e:
                w.WriteString("PendingCancelled");
                WriteUnitId(w, e.Unit);
                w.WriteInt((int)e.Reason);
                break;
            case ActionConsumed e:
                w.WriteString("ActionConsumed");
                WriteUnitId(w, e.Unit);
                break;
            case RoundEnded e:
                w.WriteString("RoundEnded");
                w.WriteInt(e.Round);
                w.WriteInt(e.StopTick);
                break;
            case UnitRemoved e:
                w.WriteString("UnitRemoved");
                WriteUnitId(w, e.Unit);
                break;
            case UnitAdvanced e:
                w.WriteString("UnitAdvanced");
                WriteUnitId(w, e.Unit);
                w.WriteInt(e.FromCell);
                w.WriteInt(e.ToCell);
                break;
            case ActionStepExecuted e:
                w.WriteString("ActionStepExecuted");
                w.WriteString(e.ActionId);
                w.WriteInt((int)e.LockSlot);
                WriteNullableUnitId(w, e.Target);
                break;
            case ActionSkipped e:
                w.WriteString("ActionSkipped");
                w.WriteString(e.ActionId);
                w.WriteInt((int)e.Reason);
                break;
            case DamageDealt e:
                w.WriteString("DamageDealt");
                WriteUnitId(w, e.Source);
                WriteUnitId(w, e.Target);
                w.WriteInt(e.Amount);
                w.WriteInt(e.BeforeHp);
                w.WriteInt(e.AfterHp);
                w.WriteString(e.Detail);
                // Outcomes are deterministic settlement details regenerated by command replay.
                // Keep them out of canonical v1 so adding structured event data does not change
                // existing replay digests; include them only in a future explicit format version.
                break;
            case Healed e:
                w.WriteString("Healed");
                WriteUnitId(w, e.Source);
                WriteUnitId(w, e.Target);
                w.WriteInt(e.Amount);
                w.WriteInt(e.BeforeHp);
                w.WriteInt(e.AfterHp);
                break;
            case UnitDied e:
                w.WriteString("UnitDied");
                WriteUnitId(w, e.Unit);
                break;
            case UnitMoved e:
                w.WriteString("UnitMoved");
                WriteUnitId(w, e.Unit);
                w.WriteInt(e.FromCell);
                w.WriteInt(e.ToCell);
                w.WriteString(e.PositionId);
                break;
            case UnitsSwapped e:
                w.WriteString("UnitsSwapped");
                WriteUnitId(w, e.Actor);
                WriteUnitId(w, e.Target);
                w.WriteInt(e.ActorCell);
                w.WriteInt(e.TargetCell);
                break;
            case WeaponSwitched e:
                w.WriteString("WeaponSwitched");
                WriteUnitId(w, e.Unit);
                WriteWeaponInstanceId(w, e.NewCurrent);
                WriteNullableWeaponInstanceId(w, e.NewReserve);
                break;
            case WeaponConsumed e:
                w.WriteString("WeaponConsumed");
                WriteUnitId(w, e.Unit);
                WriteWeaponInstanceId(w, e.Consumed);
                WriteNullableWeaponInstanceId(w, e.Promoted);
                break;
            case GameEnded e:
                w.WriteString("GameEnded");
                w.WriteInt((int)e.Outcome);
                break;
            case AssemblyChanged e:
                w.WriteString("AssemblyChanged");
                WriteUnitId(w, e.Unit);
                w.WriteInt(e.DomainId);
                w.WriteInt(e.FromVersion);
                w.WriteInt(e.ToVersion);
                w.WriteInt((int)e.Trigger);
                break;
            case OrderStageReached e:
                w.WriteString("OrderStageReached");
                WriteUnitId(w, e.Actor);
                w.WriteInt(e.OrderId);
                WriteOrderStage(w, e.Stage);
                break;
            case OrderActionResolved e:
                w.WriteString("OrderActionResolved");
                WriteUnitId(w, e.Actor);
                w.WriteInt(e.OrderId);
                w.WriteInt((int)e.Outcome);
                w.WriteInt(e.DeliveredJars);
                w.WriteInt(e.TotalJars);
                w.WriteInt(e.EventCount);
                w.WriteInt(e.ActualCost);
                w.WriteString(e.SkillInstanceId);
                w.WriteString(e.SkillOrderInstanceId);
                break;
            default:
                throw new InvalidOperationException("Unsupported kernel event in digest: " + kernelEvent.GetType().Name);
        }
    }

    private static void WriteUnitId(CanonicalWriter w, UnitId id) => w.WriteInt(id.Value);

    private static void WriteNullableUnitId(CanonicalWriter w, UnitId? id)
    {
        w.WriteBool(id is not null);
        if (id is UnitId value)
        {
            WriteUnitId(w, value);
        }
    }

    private static void WriteWeaponInstanceId(CanonicalWriter w, WeaponInstanceId id)
    {
        WriteUnitId(w, id.Owner);
        w.WriteInt(id.Ordinal);
    }

    private static void WriteNullableWeaponInstanceId(CanonicalWriter w, WeaponInstanceId? id)
    {
        w.WriteBool(id is not null);
        if (id is WeaponInstanceId value)
        {
            WriteWeaponInstanceId(w, value);
        }
    }

    private static void WriteNullableInt(CanonicalWriter w, int? value)
    {
        w.WriteBool(value is not null);
        if (value is int number)
        {
            w.WriteInt(number);
        }
    }

    private sealed class CanonicalWriter
    {
        private readonly MemoryStream _stream = new();
        private readonly BinaryWriter _writer;

        public CanonicalWriter()
        {
            _writer = new BinaryWriter(_stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        }

        public void WriteInt(int value) => _writer.Write(value);

        public void WriteLong(long value) => _writer.Write(value);

        public void WriteUInt64(ulong value) => _writer.Write(value);

        public void WriteBool(bool value) => _writer.Write(value);

        public void WriteString(string? value)
        {
            if (value is null)
            {
                _writer.Write((byte)0);
                return;
            }

            _writer.Write((byte)1);
            var bytes = Encoding.UTF8.GetBytes(value);
            _writer.Write(bytes.Length);
            _writer.Write(bytes);
        }

        public string ToDigest()
        {
            _writer.Flush();
            return Convert.ToHexString(SHA256.HashData(_stream.ToArray())).ToLowerInvariant();
        }
    }
}
