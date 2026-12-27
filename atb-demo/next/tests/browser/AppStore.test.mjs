import test from "node:test";
import assert from "node:assert/strict";
import { getState, setState, state, subscribe } from "../../src/AtbDuel.Host/wwwroot/js/core/app-store.js";

test("app store exposes one live server-projection owner", () => {
  const initial = getState();
  const first = { revision: 1 };
  assert.equal(setState(first), first);
  assert.equal(getState(), first);
  assert.equal(state, first);

  const second = { revision: 2 };
  setState(second);
  assert.equal(getState(), second);
  assert.equal(state, second);

  setState(initial);
});

test("app store notifies subscribers with current and previous projections", () => {
  const initial = getState();
  const calls = [];
  const unsubscribe = subscribe((current, previous) => calls.push([current, previous]));
  const next = { revision: "subscriber-test" };

  setState(next);
  assert.deepEqual(calls, [[next, initial]]);

  unsubscribe();
  setState(initial);
  assert.equal(calls.length, 1);
});

test("app store ignores identity-preserving updates", () => {
  const initial = getState();
  let calls = 0;
  const unsubscribe = subscribe(() => calls++);

  setState(initial);
  assert.equal(calls, 0);

  unsubscribe();
});
