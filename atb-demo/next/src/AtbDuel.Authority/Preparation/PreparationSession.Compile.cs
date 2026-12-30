using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

public sealed partial class PreparationSession
{
    public PreparationCommandResult Lock(PlayerSide seat, long expectedRevision)
    {
        if (IsConsumed)
        {
            return Reject(PreparationRejectCode.AlreadyConsumed);
        }

        if (IsRevealed)
        {
            return Reject(PreparationRejectCode.RosterLocked);
        }

        if (seat != ActingSeat)
        {
            return Reject(PreparationRejectCode.NotCurrentSeat);
        }

        if (expectedRevision != _revision)
        {
            return Reject(PreparationRejectCode.StaleRevision);
        }

        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex].All(id => id is null))
        {
            return Reject(PreparationRejectCode.IncompleteRoster);
        }

        if (Enumerable.Range(0, _seatCapacity[seatIndex])
            .Any(index => _deployments[seatIndex][index] is not null && _positions[seatIndex][index] is null))
        {
            return Reject(PreparationRejectCode.PositionUnassigned);
        }

        _locked[seatIndex] = true;
        _revision++;
        _node = _protocol.Next(_node, seat == PlayerSide.Player0
            ? PreparationTrigger.LockPlayer0
            : PreparationTrigger.LockPlayer1);
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// 把当前准备状态导出为编译边界的只读快照：聚合复制内部集合后交给
    /// <see cref="PreparationCompilePlanBuilder"/>，协作者无法读取或改写仍在变化的
    /// 聚合内部集合，也不能借快照推进 Revision。
    /// </summary>
    internal PreparationCompileSnapshot CaptureCompileSnapshot()
    {
        var seats = new PreparationCompileSeatSnapshot[2];
        for (var seatIndex = 0; seatIndex < 2; seatIndex++)
        {
            seats[seatIndex] = new PreparationCompileSeatSnapshot(
                // 数组与字典都是脱离聚合的副本：外部改写它们不会影响聚合本体。
                (string?[])_deployments[seatIndex].Clone(),
                (int?[])_positions[seatIndex].Clone(),
                new Dictionary<string, Composition>(_compositions[seatIndex], StringComparer.Ordinal),
                new Dictionary<string, CharacterInstanceProfile>(_characterProfiles[seatIndex], StringComparer.Ordinal),
                new Dictionary<string, ArmorProfileRegistration>(_armorProfiles[seatIndex], StringComparer.Ordinal),
                new Dictionary<string, WeaponInstanceProfile>(_weaponProfiles[seatIndex], StringComparer.Ordinal),
                new SkillLibrary(_skillInventories[seatIndex].Instances));
        }

        return new PreparationCompileSnapshot(
            Seed: Seed,
            Content: _content,
            Battlefield: _battlefield,
            PhaseGraph: _phaseGraph,
            Tempo: _tempo,
            Visibility: _visibility,
            RuleSet: _ruleSet,
            Roles: new Dictionary<string, RoleCoreDefinition>(_roles, StringComparer.Ordinal),
            Weapons: new Dictionary<string, WeaponDefinition>(_weapons, StringComparer.Ordinal),
            Armors: new Dictionary<string, ArmorDefinition>(_armors, StringComparer.Ordinal),
            Skills: new Dictionary<string, SkillDefinition>(_skills, StringComparer.Ordinal),
            SeatCapacity: (int[])_seatCapacity.Clone(),
            SeatUnitOffset: (int[])_seatUnitOffset.Clone(),
            Seats: seats,
            SkillInventories: new List<SkillLibrary>(_skillInventories.Select(inventory => new SkillLibrary(inventory.Instances))),
            BackendFactory: _backendFactory);
    }

    public PreparationCompileResult Compile()
    {
        if (IsConsumed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.AlreadyConsumed, null);
        }

        if (!IsRevealed)
        {
            return new PreparationCompileResult(false, PreparationRejectCode.NotReady, null);
        }

        AuthoritySession? session = null;
        try
        {
            // 编译统一走「快照 -> 计划构建器」这条路径：预览、测试与正式编译
            // 共用同一份装配语义，不存在第二套内联实现。
            var plan = PreparationCompilePlanBuilder.Build(CaptureCompileSnapshot());
            session = PreparationCompiler.Compile(plan.Setup, plan.ModulePlans);
            _node = _protocol.Next(_node, PreparationTrigger.Compile);
            _revision++;
            return new PreparationCompileResult(true, PreparationRejectCode.None, session);
        }
        catch
        {
            session?.Dispose();
            throw;
        }
    }

}
