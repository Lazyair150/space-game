using AtbDuel.Characters;
using AtbDuel.Contracts;

namespace AtbDuel.Authority;

public sealed partial class PreparationSession
{
    /// <summary>
    /// 替换一个已拥有技能个体的完整订单槽列表。每个订单个体
    /// 都保存玩家独立配置的资源需求和启用状态；其他技能个体
    /// 的订单配置保持不变。
    /// </summary>
    public PreparationCommandResult ConfigureSkillOrders(
        PlayerSide seat,
        long expectedRevision,
        string skillInstanceId,
        IReadOnlyList<SkillOrderInstance>? orders)
    {
        if (!CanMutate(seat, expectedRevision, 0, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (string.IsNullOrWhiteSpace(skillInstanceId)
            || !_skillInventories[seatIndex].TryGet(new SkillInstanceId(skillInstanceId), out var instance))
        {
            return Reject(PreparationRejectCode.SkillNotFound);
        }

        if (orders is null)
        {
            return Reject(PreparationRejectCode.InvalidLoadout);
        }

        var normalized = new List<SkillOrderInstance>(orders.Count);
        var orderIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in orders)
        {
            if (order is null)
            {
                return Reject(PreparationRejectCode.InvalidLoadout);
            }
            var orderReject = PreparationSkillOrderValidator.Normalize(_content.Shapes, order, out var clean);
            if (orderReject != PreparationRejectCode.None)
            {
                return Reject(orderReject);
            }
            if (!orderIds.Add(clean.Id))
            {
                return Reject(PreparationRejectCode.InvalidLoadout);
            }
            normalized.Add(clean);
        }

        _skillInventories[seatIndex] = _skillInventories[seatIndex].Replace(instance.WithOrders(normalized));
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>
    /// 从所属角色技能库中移除一个具体技能个体。若该个体已安装，
    /// 只拆除该实例的槽位引用；同模板的其他技能个体及其订单不受影响。
    /// </summary>
    public PreparationCommandResult RemoveSkillInstance(PlayerSide seat, long expectedRevision, string skillInstanceId)
        => RemoveSkillInstance(seat, expectedRevision, "seat-inventory", skillInstanceId);

    public PreparationCommandResult RemoveSkillInstance(
        PlayerSide seat,
        long expectedRevision,
        string characterInstanceId,
        string skillInstanceId)
    {
        if (!CanMutate(seat, expectedRevision, 0, out var reject))
            return Reject(reject);

        var seatIndex = SeatIndex(seat);
        if (string.IsNullOrWhiteSpace(characterInstanceId)
            || string.IsNullOrWhiteSpace(skillInstanceId)
            || !_skillInventories[seatIndex].Contains(new SkillInstanceId(skillInstanceId)))
        {
            return Reject(PreparationRejectCode.SkillNotFound);
        }

        foreach (var pair in _compositions[seatIndex].ToArray())
        {
            _compositions[seatIndex][pair.Key] = pair.Value with
            {
                CharacterSkillInstanceIds = pair.Value.CharacterSkillInstanceIds.Where(id => id.Value != skillInstanceId).ToArray(),
                CurrentWeaponSkillInstanceIds = pair.Value.CurrentWeaponSkillInstanceIds.Where(id => id.Value != skillInstanceId).ToArray(),
                ReserveWeaponSkillInstanceIds = pair.Value.ReserveWeaponSkillInstanceIds.Where(id => id.Value != skillInstanceId).ToArray(),
            };
        }

        _skillInventories[seatIndex] = _skillInventories[seatIndex].Remove(new SkillInstanceId(skillInstanceId));
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    /// <summary>将已保存的阵容角色分配到独立的战场位置。</summary>
    public PreparationCommandResult SetPosition(
        PlayerSide seat,
        long expectedRevision,
        int slotIndex,
        int cell)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex][slotIndex] is null)
        {
            return Reject(PreparationRejectCode.InvalidSlot);
        }

        if (!_battlefield.IsHomeCell(BattlefieldCompiler.ToFieldSide(seat), cell))
        {
            return Reject(PreparationRejectCode.CellOutOfRange);
        }

        if (_positions[seatIndex][slotIndex] == cell)
        {
            return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
        }

        var otherSlot = Array.FindIndex(_positions[seatIndex], position => position == cell);
        var previousCell = _positions[seatIndex][slotIndex];
        if (otherSlot >= 0)
        {
            if (previousCell is null)
            {
                return Reject(PreparationRejectCode.CellOccupied);
            }

            _positions[seatIndex][otherSlot] = previousCell;
        }

        _positions[seatIndex][slotIndex] = cell;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }

    public PreparationCommandResult ClearSlot(PlayerSide seat, long expectedRevision, int slotIndex)
    {
        if (!CanMutate(seat, expectedRevision, slotIndex, out var reject))
        {
            return Reject(reject);
        }

        var seatIndex = SeatIndex(seat);
        if (_deployments[seatIndex][slotIndex] is { } characterInstanceId)
        {
            _compositions[seatIndex].Remove(characterInstanceId);
        }

        _deployments[seatIndex][slotIndex] = null;
        _positions[seatIndex][slotIndex] = null;
        _revision++;
        return new PreparationCommandResult(true, PreparationRejectCode.None, _revision);
    }
}
