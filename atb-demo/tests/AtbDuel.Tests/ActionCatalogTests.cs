using AtbDuel.Core.Actions;
using Xunit;

namespace AtbDuel.Tests;

/// <summary>
/// 动作注册表契约：Core 内部每个已定义动作种类都必须在 ActionCatalog 中恰好登记一次，
/// 元数据（锁槽、目标策略、对应操作）稳定，并与 docs/04 的接入检查清单保持一致。
/// </summary>
public sealed class ActionCatalogTests
{
    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException($"未能定位 {string.Join('/', parts)}。");
    }

    [Fact]
    public void RegistryCoversEveryCoreActionKindExactlyOnce()
    {
        var prepKinds = Enum.GetValues<PrepKind>();
        Assert.Equal(prepKinds.Length, ActionCatalog.PrepActions.Length);
        Assert.Equal(
            prepKinds.Select(kind => ActionCatalog.Prep(kind).Id).OrderBy(id => id, StringComparer.Ordinal),
            ActionCatalog.PrepActions.Select(definition => definition.Id).OrderBy(id => id, StringComparer.Ordinal));

        var combatKinds = Enum.GetValues<CombatKind>();
        Assert.Equal(combatKinds.Length, ActionCatalog.CombatActions.Length);
        Assert.Equal(
            combatKinds.Select(kind => ActionCatalog.Combat(kind).Id).OrderBy(id => id, StringComparer.Ordinal),
            ActionCatalog.CombatActions.Select(definition => definition.Id).OrderBy(id => id, StringComparer.Ordinal));

        var operationKinds = Enum.GetValues<OperationKind>();
        Assert.Equal(operationKinds.Length, ActionCatalog.All.Count(definition => definition.Operation is not null));
        foreach (var kind in operationKinds)
            Assert.Equal(kind, ActionCatalog.Operation(kind).Operation);

        Assert.Equal(
            ActionCatalog.All.Length,
            ActionCatalog.All.Select(definition => definition.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void RegistryMetadataIsPinned()
    {
        Assert.Equal(
            new[] { "prep.none", "prep.swap", "prep.switch" },
            ActionCatalog.PrepActions.Select(definition => definition.Id));
        Assert.Equal(
            new[] { "combat.none", "combat.attack", "combat.skill" },
            ActionCatalog.CombatActions.Select(definition => definition.Id));

        var prepNone = ActionCatalog.Prep(PrepKind.None);
        Assert.True(prepNone.IsNoOp);
        Assert.Equal(ActionLockSlot.Prep, prepNone.LockSlot);
        Assert.Equal(ActionTargetPolicy.Forbidden, prepNone.TargetPolicy);
        Assert.Null(prepNone.Operation);

        var swap = ActionCatalog.Prep(PrepKind.Swap);
        Assert.False(swap.IsNoOp);
        Assert.Equal(ActionLockSlot.Prep, swap.LockSlot);
        Assert.Equal(ActionTargetPolicy.Required, swap.TargetPolicy);
        Assert.Equal(OperationKind.Swap, swap.Operation);

        var switchWeapon = ActionCatalog.Prep(PrepKind.Switch);
        Assert.False(switchWeapon.IsNoOp);
        Assert.Equal(ActionLockSlot.Prep, switchWeapon.LockSlot);
        Assert.Equal(ActionTargetPolicy.Forbidden, switchWeapon.TargetPolicy);
        Assert.Equal(OperationKind.Switch, switchWeapon.Operation);

        var combatNone = ActionCatalog.Combat(CombatKind.None);
        Assert.True(combatNone.IsNoOp);
        Assert.Equal(ActionLockSlot.Combat, combatNone.LockSlot);
        Assert.Equal(ActionTargetPolicy.Forbidden, combatNone.TargetPolicy);
        Assert.Null(combatNone.Operation);

        var attack = ActionCatalog.Combat(CombatKind.Attack);
        Assert.False(attack.IsNoOp);
        Assert.Equal(ActionLockSlot.Combat, attack.LockSlot);
        Assert.Equal(ActionTargetPolicy.ViewDependent, attack.TargetPolicy);
        Assert.Equal(OperationKind.Attack, attack.Operation);

        var skill = ActionCatalog.Combat(CombatKind.Skill);
        Assert.False(skill.IsNoOp);
        Assert.Equal(ActionLockSlot.Combat, skill.LockSlot);
        Assert.Equal(ActionTargetPolicy.ViewDependent, skill.TargetPolicy);
        Assert.Equal(OperationKind.Skill, skill.Operation);

        Assert.All(ActionCatalog.All, definition => Assert.False(string.IsNullOrWhiteSpace(definition.Summary)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ActionCatalog.Prep((PrepKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => ActionCatalog.Combat((CombatKind)99));
    }

    [Fact]
    public void ExtensionChecklistCoversRegistryAndRequiredSteps()
    {
        var doc = File.ReadAllText(RepoFile("docs", "04-内容调优与动作接入检查清单.md"));
        foreach (var definition in ActionCatalog.All)
            Assert.Contains($"`{definition.Id}`", doc);
        foreach (var step in new[]
                 {
                     "契约枚举", "Core 注册表", "Runtime 映射", "预览与结算同源",
                     "事件与快照", "宿主与控制台", "版本与文档", "回归测试",
                 })
        {
            Assert.Contains(step, doc);
        }
    }
}
