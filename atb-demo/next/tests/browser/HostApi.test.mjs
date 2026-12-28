import assert from "node:assert/strict";
import { test } from "node:test";
import { requestJson } from "../../src/AtbDuel.Host/wwwroot/js/core/host-api.js";

test("requestJson surfaces the Host error body instead of only the HTTP status", async () => {
  const originalFetch = globalThis.fetch;
  globalThis.fetch = async () => new Response(
    JSON.stringify({ error: "The collection archive is preserved for recovery; inventory edits are disabled." }),
    { status: 409, headers: { "Content-Type": "application/json" } }
  );
  try {
    await assert.rejects(
      () => requestJson("/api/preparation", { operation: "SetSlot" }),
      error => error.message.includes("HTTP 409")
        && error.message.includes("archive is preserved for recovery")
    );
  } finally {
    globalThis.fetch = originalFetch;
  }
});

test("requestJson keeps status-only detail when the error body is not JSON", async () => {
  const originalFetch = globalThis.fetch;
  globalThis.fetch = async () => new Response("<html>bad gateway</html>", { status: 502 });
  try {
    await assert.rejects(
      () => requestJson("/api/preparation", {}),
      error => error.message === "HTTP 502"
    );
  } finally {
    globalThis.fetch = originalFetch;
  }
});
