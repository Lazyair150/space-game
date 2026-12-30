import { el, button } from "../core/dom.js";
import { absentBox, prepCheck, prepNumber, prepSelect, prepLibraryAdd, prepShapeChecks, prepNextKey } from "./preparation.js";

// Producer/workbench resource-module editor plus skill/order composition panel.
export function createPreparationModulesEditor(dependencies) {
  const { getState, render, getPrepNotice, setPrepNotice, prepShapeId, prepShapeValue, prepShapeName, prepLiquidName, producerOutputLabel, prepSkillEquipmentEditor } = dependencies;
  const prepNoticeSlot = { get value() { return getPrepNotice(); }, set value(next) { setPrepNotice(next); } };

  function prepEditorManagers(slot, editor, role, activeTab = "resources") {
    const state = getState();
    const prep = state.preparation;
    const wrap = el("div", "loadout-stack");
    if (!role) {
      wrap.appendChild(absentBox("请先选择角色个体；组成默认全部为空（徒手、空甲、无模块），可按需从库装配。"));
      return wrap;
    }
    const world = role.world ?? null;
    const roleShape = world?.shape ? prepShapeId(world.shape) : ((prep.shapes ?? [])[0]?.id ?? null);
    if (!world) {
      wrap.appendChild(el("div", "loadout-sub", "当前角色没有资源域。生产器和工作台配置仍可独立保存；本场运行没有资源域承载这些模块，因此不会装入本场运行时，配置会保留供后续使用。"));
    }
    const skillEquipment = prepSkillEquipmentEditor(prep, editor, role);
    skillEquipment.hidden = activeTab !== "skills";
    wrap.appendChild(skillEquipment);

    // ── 生产器 ────────────────────────────────────────────────
    const prod = el("section", "loadout-section");
    prod.hidden = activeTab !== "resources";
    const prodHead = el("div", "loadout-head");
    prodHead.appendChild(el("b", "", `生产器 · ${editor.producers.length}`));
    prodHead.appendChild(button("清空", () => { editor.producers = []; render(); }, "ghost small"));
    prod.appendChild(prodHead);
    prod.appendChild(el("div", "loadout-sub", "每个生产器实例独立保存产物液性与参数；空罐不装液。新实例从生产器库选取，可覆盖参数、暂停或删除。"));
    if (!editor.producers.length) prod.appendChild(absentBox("无生产器模块：当前角色尚未安装生产器实例。"));
    for (const item of editor.producers) {
      const row = el("div", "loadout-item");
      const rowHead = el("div", "loadout-item-head");
      rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
      rowHead.appendChild(el("span", "mono muted", item.definitionId));
      row.appendChild(rowHead);
      row.appendChild(editor.producers.length && prepCheck("启用（取消即暂停）", item.enabled !== false, (checked) => { item.enabled = checked; render(); }));
      const grid = el("div", "loadout-fields");
      grid.appendChild(prepNumber("周期 tick", item.intervalTicks, (value) => { item.intervalTicks = value; }, 1));
      grid.appendChild(prepNumber("每周期产量", item.amountPerCycle, (value) => { item.amountPerCycle = value; }, 0));
      grid.appendChild(prepNumber("缓冲容量", item.bufferCapacity, (value) => { item.bufferCapacity = value; }, 0));
      grid.appendChild(prepSelect("产物", item.outputKind, [{ value: "EmptyJar", label: "空罐" }, { value: "Liquid", label: "散装液" }, { value: "Jar", label: "预装罐" }], (value) => {
        item.outputKind = value;
        item.shape = value === "Jar" || value === "EmptyJar" ? prepShapeValue(item.shape ?? roleShape) : null;
        item.liquid = value === "EmptyJar" ? "Empty" : (item.liquid === "Empty" ? "Yin" : (item.liquid ?? "Yin"));
        render();
      }));
      if (item.outputKind === "Jar" || item.outputKind === "EmptyJar") {
        grid.appendChild(prepSelect("罐形状", prepShapeId(item.shape) || roleShape, (prep.shapes ?? []).map((shape) => ({ value: shape.id, label: shape.name })), (value) => { item.shape = prepShapeValue(value); render(); }));
      }
      if (item.outputKind !== "EmptyJar") {
        grid.appendChild(prepSelect("产出液性", item.liquid ?? "Yin", [{ value: "Yin", label: "阴液" }, { value: "Yang", label: "阳液" }], (value) => { item.liquid = value; render(); }));
      }
      row.appendChild(grid);
      row.appendChild(el("div", "loadout-sub", item.outputKind === "EmptyJar" ? "空罐：产出时不带液体；只按形状与工作台／改形规则配合。" : `该生产器实例产出：${prepLiquidName(item.liquid ?? "Yin")}`));
      row.appendChild(button("删除此生产器", () => { editor.producers.splice(editor.producers.indexOf(item), 1); render(); }, "ghost small"));
      prod.appendChild(row);
    }
    const producerOptions = (prep.producers ?? []).map((item) => ({
      value: item.definitionId,
      label: `${item.definitionId} · ${producerOutputLabel(item.outputKind)}${item.shape ? " " + prepShapeName(prep, item.shape) : ""} · 周期${item.intervalTicks}/产${item.amountPerCycle}/缓冲${item.bufferCapacity}`,
      disabled: false,
    }));
    prod.appendChild(prepLibraryAdd(
      prep, "生产器库", producerOptions,
      "＋ 从生产器库添加", (definitionId) => {
        const source = (prep.producers ?? []).find((item) => item.definitionId === definitionId);
        if (!source) return;
        const item = JSON.parse(JSON.stringify(source));
        item.liquid = item.outputKind === "EmptyJar" ? "Empty" : (item.liquid ?? "Yin");
        item.enabled = true;
        item.shape = item.outputKind === "Jar" || item.outputKind === "EmptyJar" ? prepShapeValue(prepShapeId(item.shape) || roleShape) : null;
        item.key = prepNextKey("p", editor.producers);
        editor.producers.push(item);
        prepNoticeSlot.value = "";
        render();
      }, false
    ));
    wrap.appendChild(prod);

    // ── 工作台 ────────────────────────────────────────────────
    const bench = el("section", "loadout-section");
    bench.hidden = activeTab !== "resources";
    const benchHead = el("div", "loadout-head");
    benchHead.appendChild(el("b", "", `工作台 · ${editor.workbenches.length}`));
    benchHead.appendChild(button("清空", () => { editor.workbenches = []; render(); }, "ghost small"));
    bench.appendChild(benchHead);
    bench.appendChild(el("div", "loadout-sub", "每单位至多一主一副；每个实例独立设置容量、接受液性、存液液性与形状集合。与资源域不匹配时由运行阶段判断。"));
    if (!editor.workbenches.length) bench.appendChild(absentBox("无工作台模块：当前角色尚未安装工作台实例。"));
    for (const item of editor.workbenches) {
      const row = el("div", "loadout-item");
      const rowHead = el("div", "loadout-item-head");
      rowHead.appendChild(el("strong", "", `实例 ${item.key}`));
      rowHead.appendChild(el("span", "mono muted", item.definitionId));
      row.appendChild(rowHead);
      row.appendChild(prepCheck("启用", item.enabled !== false, (checked) => { item.enabled = checked; render(); }));
      const grid = el("div", "loadout-fields");
      grid.appendChild(prepSelect("占据槽", item.slot, [{ value: "Main", label: "主工作台" }, { value: "Secondary", label: "副工作台" }], (value) => { item.slot = value; render(); }));
      grid.appendChild(prepNumber("罐容量", item.jarCapacity, (value) => { item.jarCapacity = value; }, 0));
      grid.appendChild(prepNumber("液容量", item.liquidCapacity, (value) => { item.liquidCapacity = value; }, 0));
      grid.appendChild(prepNumber("已存液量", item.storedLiquidCount, (value) => { item.storedLiquidCount = value; }, 0));
      row.appendChild(grid);
      grid.appendChild(prepSelect("存液液性", item.storedLiquidType ?? "Yin", [{ value: "Yin", label: "阴液" }, { value: "Yang", label: "阳液" }, { value: "Empty", label: "空" }], (value) => { item.storedLiquidType = value; render(); }));
      row.appendChild(el("div", "loadout-sub", "接受液性（可多选，也可不接受任何液性）"));
      for (const accepted of ["Yin", "Yang"]) {
        row.appendChild(prepCheck(accepted === "Yin" ? "接受阴液" : "接受阳液", (item.acceptedLiquids ?? []).includes(accepted), (checked) => {
          const current = new Set(item.acceptedLiquids ?? []);
          if (checked) current.add(accepted); else current.delete(accepted);
          item.acceptedLiquids = [...current];
          render();
        }));
      }
      row.appendChild(el("div", "loadout-sub", "主形状（可留空；留空时不处理任何形状）"));
      row.appendChild(prepShapeChecks(prep, item.mainShapes ?? [], (shapeId, checked) => {
        const current = (item.mainShapes ?? []).map(prepShapeId);
        if (checked) {
          item.mainShapes = current.includes(shapeId) ? current : current.concat(shapeId);
          item.extraShapes = (item.extraShapes ?? []).map(prepShapeId).filter((id) => id !== shapeId);
        } else {
          item.mainShapes = current.filter((id) => id !== shapeId);
        }
        render();
      }));
      row.appendChild(el("div", "loadout-sub", "额外形状（不能与主形状重复）"));
      row.appendChild(prepShapeChecks(prep, item.extraShapes ?? [], (shapeId, checked) => {
        const current = (item.extraShapes ?? []).map(prepShapeId);
        if (checked) {
          if ((item.mainShapes ?? []).map(prepShapeId).includes(shapeId)) {
            prepNoticeSlot.value = "额外形状不能与主形状重复，请先把该形状从主形状移除。"; render(); return;
          }
          item.extraShapes = current.concat(shapeId);
        } else {
          item.extraShapes = current.filter((id) => id !== shapeId);
        }
        render();
      }));
      row.appendChild(button("删除此工作台", () => { editor.workbenches.splice(editor.workbenches.indexOf(item), 1); render(); }, "ghost small"));
      bench.appendChild(row);
    }
    const workbenchOptions = (prep.workbenches ?? []).map((item) => ({
      value: item.definitionId,
      label: `${item.definitionId} · 主[${(item.mainShapes ?? []).map((s) => prepShapeName(prep, s)).join("/")}] `,
      disabled: false,
    }));
    if (editor.workbenches.length < 2) {
      bench.appendChild(prepLibraryAdd(
        prep, "工作台库", workbenchOptions,
        "＋ 从工作台库添加", (definitionId) => {
          const source = (prep.workbenches ?? []).find((item) => item.definitionId === definitionId);
          if (!source) return;
          if (editor.workbenches.length >= 2) { prepNoticeSlot.value = "每单位至多一主一副两个工作台。"; render(); return; }
          const item = JSON.parse(JSON.stringify(source));
          const used = editor.workbenches.map((entry) => entry.slot);
          item.slot = !used.includes("Main") ? "Main" : (item.slot === "Secondary" ? "Secondary" : (!used.includes("Secondary") ? "Secondary" : item.slot));
          item.acceptedLiquids = [...(item.acceptedLiquids ?? [])];
          item.storedLiquidType = item.storedLiquidType ?? "Yin";
          item.enabled = true;
          item.key = prepNextKey("w", editor.workbenches);
          editor.workbenches.push(item);
          prepNoticeSlot.value = "";
          render();
        }, false
      ));
    }
    if (editor.workbenches.length === 0) bench.appendChild(absentBox("空工作台组成：无罐成形／处理能力，合法态。"));
    wrap.appendChild(bench);

    return wrap;
  }

  return { prepEditorManagers };
}
