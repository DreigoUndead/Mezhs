const MOUSE_TYPES = new Set([
  "mouseDown",
  "mouseUp",
  "mouseEnter",
  "mouseLeave",
  "contextMenu",
  "mouseMove"
]);

const WHEEL_TYPES = new Set(["mouseWheel"]);
const KEY_TYPES = new Set(["keyDown", "keyUp", "char"]);
const BUTTONS = new Set(["left", "middle", "right"]);

function intField(obj, key, required = false) {
  if (obj[key] == null) {
    if (required) throw new Error(`Missing required integer field '${key}'.`);
    return undefined;
  }
  const n = Number(obj[key]);
  if (!Number.isFinite(n)) {
    throw new Error(`Invalid numeric field '${key}'.`);
  }
  return Math.round(n);
}

function normalizeModifiers(raw) {
  if (raw == null) return undefined;
  if (!Array.isArray(raw)) throw new Error("modifiers must be an array.");
  return raw.map(String);
}

async function dispatchInputEvent(webContents, payload) {
  if (!payload || typeof payload !== "object") {
    throw new Error("Input event payload must be an object.");
  }

  const type = String(payload.type || "");
  const data = payload.data && typeof payload.data === "object" ? payload.data : {};

  if (type === "insertText") {
    const text = data.text;
    if (typeof text !== "string") {
      throw new Error("insertText requires string data.text.");
    }
    await webContents.insertText(text);
    return { dispatched: true, type };
  }

  if (MOUSE_TYPES.has(type)) {
    const event = {
      type,
      x: intField(data, "x", true),
      y: intField(data, "y", true)
    };
    if (data.button != null) {
      const btn = String(data.button);
      if (!BUTTONS.has(btn)) throw new Error(`Invalid mouse button '${btn}'.`);
      event.button = btn;
    }
    const clickCount = intField(data, "clickCount");
    if (clickCount != null) event.clickCount = clickCount;
    const movementX = intField(data, "movementX");
    if (movementX != null) event.movementX = movementX;
    const movementY = intField(data, "movementY");
    if (movementY != null) event.movementY = movementY;
    const modifiers = normalizeModifiers(data.modifiers);
    if (modifiers) event.modifiers = modifiers;

    webContents.sendInputEvent(event);
    return { dispatched: true, type };
  }

  if (WHEEL_TYPES.has(type)) {
    const event = {
      type,
      x: intField(data, "x", true),
      y: intField(data, "y", true),
      deltaX: intField(data, "deltaX") ?? 0,
      deltaY: intField(data, "deltaY") ?? 0
    };
    const wheelTicksX = intField(data, "wheelTicksX");
    if (wheelTicksX != null) event.wheelTicksX = wheelTicksX;
    const wheelTicksY = intField(data, "wheelTicksY");
    if (wheelTicksY != null) event.wheelTicksY = wheelTicksY;
    if (typeof data.canScroll === "boolean") event.canScroll = data.canScroll;
    if (typeof data.hasPreciseScrollingDeltas === "boolean") {
      event.hasPreciseScrollingDeltas = data.hasPreciseScrollingDeltas;
    }
    const modifiers = normalizeModifiers(data.modifiers);
    if (modifiers) event.modifiers = modifiers;

    webContents.sendInputEvent(event);
    return { dispatched: true, type };
  }

  if (KEY_TYPES.has(type)) {
    if (typeof data.keyCode !== "string" || data.keyCode.length === 0) {
      throw new Error(`Input type '${type}' requires string data.keyCode.`);
    }
    const event = {
      type,
      keyCode: data.keyCode
    };
    const modifiers = normalizeModifiers(data.modifiers);
    if (modifiers) event.modifiers = modifiers;

    webContents.sendInputEvent(event);
    return { dispatched: true, type };
  }

  throw new Error(`Unsupported input event type '${type}'.`);
}

module.exports = { dispatchInputEvent };
