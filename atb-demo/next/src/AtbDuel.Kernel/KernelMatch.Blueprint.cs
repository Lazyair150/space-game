namespace AtbDuel.Kernel;

internal sealed partial class KernelMatch
{
    private void RegisterBattleBlueprint(TimingContext ctx)
    {
        var facts = ctx.State.Facts;
        var registry = ctx.State.Registry;
        var tick = ctx.Battle.WorldTick;
        foreach (var unit in ctx.Battle.Units.OrderBy(item => item.Id))
        {
            var unitSubject = StateSubjects.Unit(unit.Id);
            registry.Register(new RegistryRecord(
                unitSubject, RegistryRecordKind.Entity, unitSubject, "kernel.match", tick, StateFactVisibility.Public), facts);

            if (unit.Dead || unit.Hp == 0)
            {
                facts.SetTruth(StateFactKind.Dead, unitSubject, true, "kernel.seed", "seeded-dead", tick, StateFactVisibility.Public);
            }

            registry.Register(new RegistryRecord(
                StateSubjects.ActionSlot(unit.Id, ActionLockSlot.Prep),
                RegistryRecordKind.ActionSlot, unitSubject, "baseline.prep", tick, StateFactVisibility.OwnerPrivate,
                LockSlot: ActionLockSlot.Prep), facts);
            registry.Register(new RegistryRecord(
                StateSubjects.ActionSlot(unit.Id, ActionLockSlot.Combat),
                RegistryRecordKind.ActionSlot, unitSubject, "baseline.combat", tick, StateFactVisibility.OwnerPrivate,
                LockSlot: ActionLockSlot.Combat), facts);

            foreach (var skillInstanceId in unit.CharacterSkillIds ?? [])
            {
                if (!_skills.TryGetValue(skillInstanceId, out var characterSkill))
                {
                    throw new InvalidOperationException(
                        $"Character {unit.Id} references unknown skill instance '{skillInstanceId}'.");
                }

                registry.Register(new RegistryRecord(
                    StateSubjects.CharacterSkillSource(unit.Id, skillInstanceId),
                    RegistryRecordKind.AbilitySource,
                    unitSubject,
                    "character.skill:" + skillInstanceId,
                    tick,
                    StateFactVisibility.OwnerPrivate,
                    AbilityKind: AbilitySourceKind.CharacterSkill,
                    Skill: characterSkill), facts);
            }

            foreach (var weapon in new[] { unit.Current, unit.Reserve })
            {
                if (weapon is null)
                {
                    continue;
                }

                registry.Register(new RegistryRecord(
                    StateSubjects.Weapon(unit.Id, weapon.InstanceId),
                    RegistryRecordKind.Weapon,
                    unitSubject,
                    "weapon.instance",
                    tick,
                    StateFactVisibility.OwnerPrivate,
                    WeaponInstance: weapon.InstanceId,
                    Revealed: weapon.Revealed), facts);
            }

            // 技能个体会分别注册到两个具体武器个体上，使得
            // prep.switch 能切换当前武器，而无需临时合成身份。
            // ActionSourceDeriver 根据 UnitState.Current 过滤，因此备用武器技能
            // 在武器仍处于备用状态时不会被提供为行动候选。
            foreach (var weapon in new[] { unit.Current, unit.Reserve })
            {
                if (weapon is null) continue;
                foreach (var skillId in weapon.Profile.SkillIds ?? [])
                {
                    if (!_skills.TryGetValue(skillId, out var skill))
                    {
                        throw new InvalidOperationException(
                            $"Weapon '{weapon.Profile.Id}' references unknown skill '{skillId}'.");
                    }

                    registry.Register(new RegistryRecord(
                        StateSubjects.WeaponSkillSource(unit.Id, weapon.InstanceId, skillId),
                        RegistryRecordKind.AbilitySource,
                        unitSubject,
                        "weapon.skill:" + skillId,
                        tick,
                        StateFactVisibility.OwnerPrivate,
                        AbilityKind: AbilitySourceKind.WeaponSkill,
                        WeaponInstance: weapon.InstanceId,
                        Skill: skill), facts);
                }
            }
        }

        foreach (var pending in _pendingOrderAbilities.OrderBy(item => item.Owner).ThenBy(item => item.OrderId))
        {
            var unitSubject = StateSubjects.Unit(pending.Owner);
            registry.Register(new RegistryRecord(
                StateSubjects.OrderSource(pending.Owner, pending.OrderId),
                RegistryRecordKind.AbilitySource,
                unitSubject,
                "order.module",
                tick,
                StateFactVisibility.OwnerPrivate,
                AbilityKind: AbilitySourceKind.OrderSkill,
                OrderId: pending.OrderId), facts);
            // 已安装订单个体拥有独立的拥有者私有观察主体，使其观测到的
            // 执行阶段记录在已注册主体上，而不是运行时临时创建主体。
            registry.Register(new RegistryRecord(
                StateSubjects.OrderRun(pending.Owner, pending.OrderId),
                RegistryRecordKind.OrderExecution,
                unitSubject,
                "order.instance",
                tick,
                StateFactVisibility.OwnerPrivate,
                OrderId: pending.OrderId), facts);
        }
    }

    private static int ValidateTickTarget(int baseTick, int modifier, UnitId unitId, string weaponSlot)
    {
        int target;
        try
        {
            target = checked(baseTick + modifier);
        }
        catch (OverflowException exception)
        {
            throw new ArgumentException(
                $"The {weaponSlot} weapon tick target for unit {unitId} is outside the supported integer range.",
                "units",
                exception);
        }

        if (target <= 0)
        {
            throw new ArgumentException(
                $"The {weaponSlot} weapon tick target for unit {unitId} must be positive.",
                "units");
        }

        return target;
    }
}
