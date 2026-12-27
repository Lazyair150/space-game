// The browser keeps only the latest server-owned projection here.
// Feature modules may subscribe to projection changes without owning a
// second writable copy of domain state.
let currentState = null;
const listeners = new Set();

export function getState() {
  return currentState;
}

export function setState(nextState) {
  if (Object.is(currentState, nextState)) return currentState;
  const previousState = currentState;
  currentState = nextState;
  for (const listener of [...listeners]) {
    listener(currentState, previousState);
  }
  return currentState;
}

export function subscribe(listener) {
  if (typeof listener !== "function") {
    throw new TypeError("App store subscribers must be functions.");
  }
  listeners.add(listener);
  return () => listeners.delete(listener);
}

// A live read-only binding for existing rendering code. All writes must go
// through setState so future feature modules observe the same projection.
export { currentState as state };
