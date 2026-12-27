import test from "node:test";
import assert from "node:assert/strict";
import { createPreparationFeature } from "../../src/AtbDuel.Host/wwwroot/js/features/preparation.js";

test("preparation feature projects concept choices from the injected view", () => {
  const node = (tag, className = "", text = "") => ({
    tag, className, textContent: String(text), children: [],
    appendChild(child) { this.children.push(child); },
  });
  const feature = createPreparationFeature({
    $: () => null, el: node, button: () => node("button"),
    getState: () => ({ concepts: { ids: { battlefield: "field-a" }, signatures: { battlefield: "sig-a" } } }),
    isBusy: () => false, showPrepSurface: () => {}, battlefieldSeatPositions: () => [],
    seatDisplayName: value => value, getPrepNotice: () => "", setPrepNotice: () => {},
    getPrepEditing: () => ({}), getPrepActiveTab: () => "concepts", setPrepActiveTab: () => {},
    getPrepCompositionSubTab: () => "identity", setPrepCompositionSubTab: () => {},
    render: () => {}, submitPreparation: () => {}, buildCharacterCollectionPanel: () => node("div"),
    buildFormationMap: () => node("div"), buildFormationSlot: () => node("div"),
    buildDraftSlot: () => node("div"), absentBox: () => node("div"),
    conceptOptions: () => [], conceptDescriptor: () => ({ description: "测试场地", capabilities: [] }),
    submitConceptSelection: () => {}, conceptSlots: [{ id: "battlefield", label: "场地" }],
    prepChannelName: String, prepSkillLevelsText: () => "", prepShapeName: () => "",
    prepLiquidName: String, producerOutputLabel: String, getPrototypeCatalogFilters: () => ({ query: "", category: "all" }),
  });
  const panel = feature.renderConceptPanel({}, false);
  assert.equal(panel.tag, "section");
  assert.equal(panel.children[0].textContent, "环境与规则概念");
  assert.equal(panel.children[2].children[0].children[0].children[1].textContent, "field-a");
});
