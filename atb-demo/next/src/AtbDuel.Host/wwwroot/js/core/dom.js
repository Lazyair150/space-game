// Shared DOM construction and host-notice primitives.
export const $ = (id) => document.getElementById(id);

export function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = String(text);
  return node;
}

export function button(label, onClick, className) {
  const node = el("button", className || "", label);
  node.type = "button";
  node.addEventListener("click", onClick);
  return node;
}

export function setNotice(message, ok = false) {
  const box = $("notice");
  if (!box) return;
  if (!message) {
    box.className = "toast hidden";
    box.textContent = "";
    return;
  }
  box.textContent = message;
  box.className = "toast" + (ok ? " ok" : "");
  box.classList.remove("hidden");
  clearTimeout(setNotice._timer);
  setNotice._timer = setTimeout(() => {
    if (box.textContent === message) box.className = "toast hidden";
  }, ok ? 3200 : 5600);
}

