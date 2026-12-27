import test from "node:test";
import assert from "node:assert/strict";
import { createReplayFeature } from "../../src/AtbDuel.Host/wwwroot/js/features/replay.js";

test("replay feature enforces the read-only replay entry condition", async () => {
  const notices = [];
  let fetchCount = 0;
  const feature = createReplayFeature({
    $: () => null,
    el: () => ({}),
    getState: () => ({ preparation: { stage: "Drafting" }, view: null }),
    setNotice: message => notices.push(message),
    fetchReadOnlyReplay: async () => { fetchCount++; return {}; },
    statusLabels: {}, eventLabels: {}, conceptSlots: [], sideName: () => "",
    appendDomain: () => {}, formatEvent: () => "",
  });
  await feature.openReplayDialog();
  assert.equal(fetchCount, 0);
  assert.equal(notices[0], "完成双方编成并进入战斗后，才能查看只读回放。");
  feature.reset();
});
