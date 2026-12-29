using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Host;
using Xunit;

namespace AtbDuel.Host.Tests;

/// <summary>
/// INS-01 / INS-02：同模板不同武器个体的技能槽与安装关系必须独立，
/// 且准备阶段写入的装配关系不会把另一件同模板武器误注册到战斗可用注册表。
/// </summary>
public sealed class WeaponIndividualIsolationTests
{
    [Fact]
    public void Two_weapon_instances_sharing_one_definition_have_independent_skill_installations()
    {
        var content = HostContentRuntime.Load(AppContext.BaseDirectory).Document;
        var path = Path.Combine(Path.GetTempPath(), "atb-weapon-isolation-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using var collection = new PlayerCharacterCollectionStore(content, persistent: true, archivePath: path);
            var owner = PlayerSide.Player0;
            var definition = content.Weapons.First(weapon => weapon.SkillSlotCapacity > 0);
            var first = collection.CreateWeaponInstance(owner, definition.Id);
            var second = collection.CreateWeaponInstance(owner, definition.Id);
            Assert.Equal(first.Definition.Id, second.Definition.Id);
            Assert.NotEqual(first.Id, second.Id);

            var characters = collection.GetFor(owner);
            Assert.True(characters.Count >= 2);
            var left = characters[0];
            var right = characters[1];
            var skillId = collection.GetSkillInventory(owner).Instances
                .First(instance => instance.Kind == SkillKind.Weapon).Id.Value;

            collection.SaveLoadout(
                owner,
                new PreparationSlotSelection(
                    left.RoleId, 1, definition.Id, null,
                    CurrentWeaponInstanceId: first.Id.Value,
                    CurrentWeaponSkillInstanceIds: [skillId],
                    CharacterInstanceId: left.CharacterInstanceId));

            collection.SaveLoadout(
                owner,
                new PreparationSlotSelection(
                    right.RoleId, 2, definition.Id, null,
                    CurrentWeaponInstanceId: second.Id.Value,
                    CharacterInstanceId: right.CharacterInstanceId));

            var firstInventory = collection.GetWeaponInventory(owner);
            Assert.Contains(firstInventory.Instances, instance =>
                instance.Id == first.Id
                && instance.Skills.Slots.Any(slot => slot.InstalledSkillId?.Value == skillId));
            Assert.Contains(firstInventory.Instances, instance =>
                instance.Id == second.Id
                && instance.Skills.Slots.All(slot => slot.InstalledSkillId is null));

            // 先卸下第二件武器，再删除该个体；不得影响第一件个体的安装关系。
            collection.SaveLoadout(
                owner,
                new PreparationSlotSelection(
                    right.RoleId, 2, null, null,
                    CharacterInstanceId: right.CharacterInstanceId));
            collection.RemoveWeaponInstance(owner, second.Id);
            var remaining = Assert.Single(collection.GetWeaponInventory(owner).Instances);
            Assert.Equal(first.Id, remaining.Id);
            Assert.Contains(remaining.Skills.Slots, slot => slot.InstalledSkillId?.Value == skillId);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
