import test from "node:test";
import assert from "node:assert/strict";
import { createSessionMeta, CONCEPT_SLOTS } from "../../src/AtbDuel.Host/wwwroot/js/features/session-meta.js";

test("session meta reads live projection instead of caching a stale state snapshot", () => {
  let state = { view: { viewer: "Owner" } };
  let publicViewMode = false;
  const meta = createSessionMeta({
    $: () => null,
    getState: () => state,
    getMetaInfo: () => ({ hotSeat: true }),
    getApiVersion: () => "v6",
    getConceptCatalog: () => [],
    getBusy: () => false,
    getPublicViewMode: () => publicViewMode,
    battleUi: { timer: null },
  });
  assert.equal(meta.isPublicView(), false);
  publicViewMode = true;
  assert.equal(meta.isPublicView(), true);
  assert.equal(meta.metaModeText(), "双人热座战斗");
  state = { view: { viewer: "Spectator" } };
  publicViewMode = false;
  assert.equal(meta.isPublicView(), true);
});

test("session meta resolves catalog names and cancels pending auto tick", () => {
  const battleUi = { timer: 42, battlefield: null };
  const meta = createSessionMeta({
    $: () => null,
    getState: () => ({ view: { battle: { units: [{ unitId: 7, roleId: "c01", roleName: "侠客" }] } } }),
    getMetaInfo: () => null,
    getApiVersion: () => "-",
    getConceptCatalog: () => [{ slot: "battlefield", id: "duel", name: "对决" }],
    getBusy: () => false,
    getPublicViewMode: () => false,
    battleUi,
  });
  meta.rememberCatalog({ weapons: [{ id: "w01", name: "长剑" }], roles: [{ id: "c01", name: "侠客" }], skills: [], view: { battlefield: { id: "field-a" } } });
  assert.equal(meta.weaponName("w01"), "长剑");
  assert.equal(meta.weaponName(null), "徒手");
  assert.equal(meta.unitLabelFor(7), "侠客（#7）");
  assert.equal(battleUi.battlefield.id, "field-a");
  assert.equal(meta.conceptDescriptor("battlefield", "duel").name, "对决");
  assert.equal(CONCEPT_SLOTS.length, 6);
  meta.cancelAutoTick();
  assert.equal(battleUi.timer, null);
});
