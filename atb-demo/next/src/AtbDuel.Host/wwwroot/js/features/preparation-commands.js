// Preparation commands: revision-checked writes and individual skill inventory operations.
export function createPreparationCommands(dependencies) {
  const { getState, isBusy, setBusy, setState, setPrepEditing, setPrepNotice, render, submitPreparation, requestJson, API, prepProducerWire, prepWorkbenchWire } = dependencies;
  async function savePrepSlot(slot, editor, view) {
    if (isBusy()) return;
    if (!editor.characterInstanceId || !editor.roleId) {
      setPrepNotice("保存前请补齐角色；武器槽可以留空（空手）。战场位置请在「战场布阵」中单独安排。");
      render();
      return;
    }
    if (editor.currentWeaponInstanceId && editor.reserveWeaponInstanceId
        && editor.currentWeaponInstanceId === editor.reserveWeaponInstanceId) {
      setPrepNotice("当前武器与备用武器必须引用两个不同的武器个体；可以使用相同武器模板的两个独立个体。");
      render();
      return;
    }
    const producers = editor.producers.map((item) => ({
      key: item.key,
      enabled: item.enabled !== false,
      definition: prepProducerWire(item),
    }));
    const workbenches = editor.workbenches.map((item) => ({
      key: item.key,
      enabled: item.enabled !== false,
      definition: prepWorkbenchWire(item),
    }));
    const selection = {
      characterInstanceId: editor.characterInstanceId,
      roleId: editor.roleId,
      cell: 0,
      currentWeaponId: editor.currentWeaponId,
      reserveWeaponId: editor.reserveWeaponId,
      producers,
      workbenches,
      characterSkillInstanceIds: editor.characterSkillInstanceIds ?? [],
      currentWeaponSkillInstanceIds: editor.currentWeaponSkillInstanceIds ?? [],
      reserveWeaponSkillInstanceIds: editor.reserveWeaponSkillInstanceIds ?? [],
      armorInstanceIds: editor.armorInstanceIds ?? [],
    };
    if (editor.currentWeaponInstanceId) selection.currentWeaponInstanceId = editor.currentWeaponInstanceId;
    if (editor.reserveWeaponInstanceId) selection.reserveWeaponInstanceId = editor.reserveWeaponInstanceId;
    await submitPreparation({
      operation: "SetSlot",
      revision: view.revision,
      slotIndex: slot.slotIndex,
      selection,
    });
  }

  async function configureSkillOrders(skillInstanceId, orders) {
    const view = getState()?.preparation?.view;
    if (!view) return;
    await submitPreparation({
      operation: "ConfigureSkillOrders",
      revision: view.revision,
      skillInstanceId,
      skillOrders: orders,
    });
  }

  async function createSkillInstance(definitionId) {
    const view = getState()?.preparation?.view;
    if (!view || isBusy()) return;
    setBusy(true);
    try {
      const response = await requestJson(API.createSkillInstance, {
        revision: view.revision,
        definitionId,
      });
      if (response?.state) setState(response.state);
      if (response?.accepted === false) {
        setPrepNotice("创建技能卷轴未接受：" + (response.reject ?? "未知原因"));
        return;
      }
      setPrepEditing({});
      setPrepNotice("已向当前玩家席位的独立技能库存添加卷轴；原有实例及订单配置未改变。");
    } catch (error) {
      setPrepNotice("创建技能卷轴失败：" + error.message);
    } finally {
      setBusy(false);
      render();
    }
  }

  async function deleteSkillInstance(skillInstanceId) {
    const view = getState()?.preparation?.view;
    if (!view || isBusy()) return;
    if (!window.confirm("从当前玩家席位的技能库存中删除这份卷轴？该实例会从所有角色/武器安装槽位卸下；同定义的其他卷轴不受影响。")) return;
    setBusy(true);
    try {
      const response = await requestJson(API.deleteSkillInstance, {
        revision: view.revision,
        skillInstanceId,
      });
      if (response?.state) setState(response.state);
      if (response?.accepted === false) {
        setPrepNotice("删除技能卷轴未接受：" + (response.reject ?? "未知原因"));
        return;
      }
      setPrepEditing({});
      setPrepNotice("已从玩家席位库存删除该技能实例，并从所有安装槽位卸下；其他同定义实例及其订单保持不变。");
    } catch (error) {
      setPrepNotice("删除技能卷轴失败：" + error.message);
    } finally {
      setBusy(false);
      render();
    }
  }

  async function transferSkillInstance(sourceCharacterInstanceId, targetCharacterInstanceId, skillInstanceId) {
    const view = getState()?.preparation?.view;
    if (!view || isBusy() || !targetCharacterInstanceId) return;
    setBusy(true);
    try {
      setState( await requestJson(API.transferSkillInstance, {
        revision: view.revision,
        sourceCharacterInstanceId,
        targetCharacterInstanceId,
        skillInstanceId,
      }));
      setPrepEditing({});
      setPrepNotice("卷轴已转移；实例 ID 与订单配置保持不变，持有关系已更新。");
    } catch (error) {
      setPrepNotice("转移技能卷轴失败：" + error.message);
    } finally {
      setBusy(false);
      render();
    }
  }
  return { savePrepSlot, configureSkillOrders, createSkillInstance, deleteSkillInstance, transferSkillInstance };
}
