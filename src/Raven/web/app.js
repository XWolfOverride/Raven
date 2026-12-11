/// <reference path="glue-services.d.ts" />
"use strict";

// ---------------------------------------------------------------- textos (es / en)
const T = {
  es: {
    placeholder: "Escribe un mensaje… (Intro envía, Mays+Intro salto de línea)", send: "Enviar", stop: "Parar",
    undo: "Deshacer el último cambio de contexto", newChat: "Conversación nueva", settings: "Ajustes",
    meterTip: "Tokens estimados del contexto activo", tokens: "tokens",
    connector: "Conector", baseUrl: "URL base (con /v1)", apiKey: "Clave de API", model: "Modelo", load: "Cargar lista",
    mode: "Gestión del contexto", minTokens: "Compactar a partir de (tokens)", cancel: "Cancelar", save: "Guardar",
    modePass: "Pasada aparte tras cada respuesta (modelos pequeños)", modeInline: "En la propia conversación (modelos grandes)",
    modeBoth: "Las dos", modeOff: "Sin compactación",
    keySaved: "(guardada; deja vacío para conservarla)", summary: "Resumen", replaces: "sustituye", original: "Ver original",
    hide: "Ocultar original", restore: "Restaurar", dropped: "Sección retirada", pin: "Fijar", unpin: "Soltar",
    thinking: "Pensando…", compacting: "Compactando el contexto…", confirmNew: "¿Empezar una conversación nueva? Se pierde la actual.",
    avatarTip: "Mostrar u ocultar el avatar en el escritorio", avatarPath: "Avatar (.vrm o .glb; vacío = cuervo de reserva)",
    you: "Tú", loaded: "Modelos cargados", noModels: "El conector no devolvió modelos.",
    behavior: "Personalidad y pensamientos del avatar", preset: "Personalidad", notes: "Notas sobre ella (opcional)",
    activity: "Qué estamos haciendo", actChat: "Charlando", actSerious: "Trabajando en serio", actJoke: "Bromeando",
    gaze: "Su mirada sigue al ratón", thoughts: "Piensa por su cuenta cuando no hacemos nada",
    minSec: "Espera mínima (s)", maxSec: "Espera máxima (s)", thinkNow: "Pensar ahora",
    paidWarn: "Este conector no es local: cada pensamiento gasta tokens.", script: "Guion (lo escribe ella o tú; vacío = ninguno)", startHidden: "Arrancar solo con el avatar (el chat queda en la bandeja)",
    custom: "Personalizada", playful: "Juguetona", serious: "Seria", temper: "Genio", talkative: "Habladora", mischief: "Traviesa", kindness: "Amable",
  },
  en: {
    placeholder: "Type a message… (Enter sends, Shift+Enter new line)", send: "Send", stop: "Stop",
    undo: "Undo the last context change", newChat: "New conversation", settings: "Settings",
    meterTip: "Estimated tokens of the active context", tokens: "tokens",
    connector: "Connector", baseUrl: "Base URL (with /v1)", apiKey: "API key", model: "Model", load: "Load list",
    mode: "Context management", minTokens: "Compact from (tokens)", cancel: "Cancel", save: "Save",
    modePass: "Separate pass after each answer (small models)", modeInline: "Inside the conversation (large models)",
    modeBoth: "Both", modeOff: "No compaction",
    keySaved: "(saved; leave empty to keep it)", summary: "Summary", replaces: "replaces", original: "Show original",
    hide: "Hide original", restore: "Restore", dropped: "Removed section", pin: "Pin", unpin: "Unpin",
    thinking: "Thinking…", compacting: "Compacting the context…", confirmNew: "Start a new conversation? The current one is lost.",
    avatarTip: "Show or hide the desktop avatar", avatarPath: "Avatar (.vrm or .glb; empty = fallback raven)",
    you: "You", loaded: "Models loaded", noModels: "The connector returned no models.",
    behavior: "Avatar personality and thoughts", preset: "Personality", notes: "Notes about her (optional)",
    activity: "What we are doing", actChat: "Chatting", actSerious: "Working seriously", actJoke: "Joking around",
    gaze: "Her gaze follows the mouse", thoughts: "Thinks on her own when we do nothing",
    minSec: "Minimum wait (s)", maxSec: "Maximum wait (s)", thinkNow: "Think now",
    paidWarn: "This connector is not local: every thought spends tokens.", script: "Script (written by her or by you; empty = none)", startHidden: "Start with the avatar only (the chat stays in the tray)",
    custom: "Custom", playful: "Playful", serious: "Serious", temper: "Temper", talkative: "Talkative", mischief: "Mischievous", kindness: "Kind",
  },
};
const L = T[(navigator.language || "en").toLowerCase().startsWith("es") ? "es" : "en"];
document.documentElement.lang = (navigator.language || "en").slice(0, 2);

const $ = (id) => document.getElementById(id);
const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

for (const e of document.querySelectorAll("[data-i18n]")) e.textContent = L[e.dataset.i18n];
for (const e of document.querySelectorAll("[data-i18n-title]")) e.title = L[e.dataset.i18nTitle];
for (const e of document.querySelectorAll("[data-i18n-placeholder]")) e.placeholder = L[e.dataset.i18nPlaceholder];

// ---------------------------------------------------------------- Markdown mínimo (solo nodos DOM, nada de innerHTML)
function inline(parent, text) {
  const re = /(`[^`]+`|\*\*[^*]+\*\*)/g;
  let last = 0, m;
  while ((m = re.exec(text))) {
    if (m.index > last) parent.append(text.slice(last, m.index));
    const tok = m[0];
    parent.append(tok[0] === "`" ? el("code", null, tok.slice(1, -1)) : el("strong", null, tok.slice(2, -2)));
    last = m.index + tok.length;
  }
  if (last < text.length) parent.append(text.slice(last));
}

function markdown(text) {
  const root = el("div");
  const parts = text.split(/```/);
  parts.forEach((part, i) => {
    if (i % 2 === 1) {                       // bloque de código
      const nl = part.indexOf("\n");
      const code = nl >= 0 && /^[\w+#.-]*$/.test(part.slice(0, nl).trim()) ? part.slice(nl + 1) : part;
      const pre = el("pre"); pre.append(el("code", null, code.replace(/\n$/, "")));
      root.append(pre);
      return;
    }
    for (const block of part.split(/\n{2,}/)) {
      const lines = block.split("\n").filter((l) => l.length);
      if (!lines.length) continue;
      if (lines.every((l) => /^\s*[-*]\s+/.test(l))) {
        const ul = el("ul");
        for (const l of lines) { const li = el("li"); inline(li, l.replace(/^\s*[-*]\s+/, "")); ul.append(li); }
        root.append(ul);
      } else {
        const p = el("p");
        lines.forEach((l, k) => { if (k) p.append(el("br")); inline(p, l); });
        root.append(p);
      }
    }
  });
  return root;
}

// ---------------------------------------------------------------- estado y pintado
let state = null;
let streaming = null;                 // { bubble, body, text }
const openOriginals = new Set();      // ids de resúmenes con el original desplegado

function bubble(s, { tools = true } = {}) {
  const m = el("div", `msg ${s.role}` + (s.pinned ? " pinned" : ""));
  const meta = el("div", "meta");
  meta.append(el("span", null, s.role === "user" ? L.you : "Raven"), el("span", null, `#${s.id}`));
  if (s.topic) meta.append(el("span", null, `· ${s.topic}`));
  if (tools && s.state === "active") {
    const t = el("span", "tools");
    const b = el("button", null, s.pinned ? "\u{1F4CC}✕" : "\u{1F4CC}");
    b.title = s.pinned ? L.unpin : L.pin;
    b.onclick = () => run(() => glue.services.raven.pin(s.id, !s.pinned));
    t.append(b); meta.append(t);
  }
  m.append(meta, markdown(s.text));
  return m;
}

function summaryCard(s, byId) {
  const card = el("div", "summary");
  const head = el("div", "head");
  const ids = (s.replaces || []).map((i) => `#${i}`);
  head.append(el("span", null, `Σ ${L.summary} #${s.id}`), el("span", "grow", ids.length ? `${L.replaces} ${ids.join(", ")}` : ""));
  const open = openOriginals.has(s.id);
  const show = el("button", null, open ? L.hide : L.original);
  show.onclick = () => { open ? openOriginals.delete(s.id) : openOriginals.add(s.id); render(); };
  const restore = el("button", null, L.restore);
  restore.onclick = () => run(() => glue.services.raven.restore((s.replaces || [])[0] ?? s.id));
  head.append(show, restore);
  card.append(head, markdown(s.text));
  if (open) {
    const box = el("div", "originals");
    for (const id of s.replaces || []) { const o = byId.get(id); if (o) box.append(bubble(o, { tools: false })); }
    card.append(box);
  }
  return card;
}

function render() {
  if (!state) return;
  const chat = $("chat");
  const atBottom = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 80;
  chat.replaceChildren();
  const byId = new Map(state.sections.map((s) => [s.id, s]));
  for (const s of state.sections) {
    if (s.state === "active") chat.append(s.role === "summary" ? summaryCard(s, byId) : bubble(s));
    else if (s.state === "dropped" && s.role !== "summary") {
      const d = el("div", "dropped", `${L.dropped} #${s.id} `);
      const b = el("button", null, L.restore); b.onclick = () => run(() => glue.services.raven.restore(s.id));
      d.append(b); chat.append(d);
    }
  }
  if (streaming) chat.append(streaming.bubble);
  if (atBottom || streaming) chat.scrollTop = chat.scrollHeight;

  $("meter").textContent = `~${state.activeTokens} ${L.tokens}`;
  $("model").textContent = state.model ? `${state.connector} · ${state.model}` : state.connector;
  $("undo").disabled = !state.canUndo || state.busy;
  $("send").hidden = state.busy; $("stop").hidden = !state.busy;
  const status = $("status");
  const text = state.phase === "compacting" ? L.compacting : state.busy && !streaming?.text ? L.thinking : "";
  status.hidden = !text; status.textContent = text;
}

function setState(s) {
  state = s;
  if (s.notice) toast(s.notice);
  render();
}

let toastTimer;
function toast(msg) {
  const t = $("toast"); t.textContent = msg; t.hidden = false;
  clearTimeout(toastTimer); toastTimer = setTimeout(() => { t.hidden = true; }, 5000);
}

async function run(fn) {
  try { setState(await fn()); }
  catch (e) { toast(e?.message || String(e)); }
}

// ---------------------------------------------------------------- envío
async function send() {
  const input = $("input");
  const text = input.value.trim();
  if (!text || state?.busy) return;
  input.value = ""; autosize();

  // Burbujas provisionales hasta que llegue el estado real
  const body = el("div");
  const b = el("div", "msg assistant streaming");
  const meta = el("div", "meta"); meta.append(el("span", null, "Raven"));
  b.append(meta, body);
  streaming = { bubble: b, body, text: "" };
  state = { ...state, busy: true, phase: "thinking", sections: [...state.sections, { id: 0, role: "user", text, state: "active", pinned: false, topic: null }] };
  render();
  try {
    const final = await glue.services.raven.send(text);
    streaming = null;
    setState(final);
  } catch (e) {
    streaming = null;
    toast(e?.message || String(e));
    if (!$("input").value) { $("input").value = text; autosize(); }   // el mensaje se puede reenviar
    setState(await glue.services.raven.getState());
  }
}

glue.on("raven.delta", (d) => {
  if (!streaming) return;
  streaming.text += d;
  streaming.body.replaceChildren(markdown(streaming.text));
  $("status").hidden = true;
  const chat = $("chat"); chat.scrollTop = chat.scrollHeight;
});

glue.on("raven.state", (s) => {
  // La respuesta ya está en el contexto: se quita la burbuja provisional; sigue ocupado si se está compactando
  if (streaming && s.phase !== "thinking") streaming = null;
  setState(s);
});

// ---------------------------------------------------------------- entrada
function autosize() {
  const t = $("input"); t.style.height = "auto"; t.style.height = Math.min(t.scrollHeight, window.innerHeight * 0.4) + "px";
  t.style.overflowY = t.scrollHeight > t.clientHeight + 1 ? "auto" : "hidden";
}
$("input").addEventListener("input", autosize);
$("input").addEventListener("keydown", (e) => {
  if (e.key === "Enter" && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); }
});
$("send").onclick = send;
$("stop").onclick = () => glue.services.raven.stop();
$("undo").onclick = () => run(() => glue.services.raven.undo());
$("reset").onclick = async () => {
  if ((await glue.dialog.message(L.confirmNew, { kind: "question", buttons: "yesNo" })) === "yes") run(() => glue.services.raven.reset());
};

// ---------------------------------------------------------------- ajustes
let connectors = [];
function updateBaseRow() {
  const c = connectors.find((x) => x.id === $("sConnector").value);
  $("rowBase").hidden = !c?.hasBaseUrl;
}
$("sConnector").onchange = updateBaseRow;

$("gear").onclick = async () => {
  try {
    connectors = await glue.services.raven.connectors();
    const s = await glue.services.raven.getSettings();
    $("sConnector").replaceChildren(...connectors.map((c) => new Option(c.id, c.id)));
    $("sConnector").value = s.connector;
    $("sBase").value = s.baseUrl; $("sModel").value = s.model; $("sMode").value = s.mode; $("sMin").value = s.minTokens;
    $("sAvatar").value = (await glue.services.raven.avatarState()).path;
    fillBehavior(await glue.services.raven.getBehavior());
    $("sKey").value = ""; $("sKey").placeholder = s.hasApiKey ? L.keySaved : "";
    $("sMsg").textContent = ""; $("models").replaceChildren();
    updateBaseRow();
    $("settings").showModal();
  } catch (e) { toast(e?.message || String(e)); }
};
$("sCancel").onclick = () => $("settings").close();
$("loadModels").onclick = async () => {
  try {
    // Se guarda lo escrito antes de preguntar, porque la lista depende del conector y la URL
    await glue.services.raven.saveSettings(readSettings());
    const list = await glue.services.raven.listModels();
    $("models").replaceChildren(...list.map((m) => new Option(m, m)));
    $("sMsg").textContent = list.length ? `${L.loaded}: ${list.length}` : L.noModels;
  } catch (e) { $("sMsg").textContent = e?.message || String(e); }
};
function readSettings() {
  return {
    connector: $("sConnector").value, model: $("sModel").value, baseUrl: $("sBase").value, apiKey: $("sKey").value,
    hasApiKey: false, mode: $("sMode").value, minTokens: parseInt($("sMin").value, 10) || 0,
  };
}
$("settingsForm").addEventListener("submit", async () => {
  try {
    await glue.services.raven.saveSettings(readSettings());
    await glue.services.raven.saveBehavior(readBehavior());
    const av = await glue.services.raven.avatarState();
    if (av.path !== $("sAvatar").value.trim()) showAvatar(await glue.services.raven.avatarSetPath($("sAvatar").value));
    setState(await glue.services.raven.getState());
  }
  catch (e) { toast(e?.message || String(e)); }
});

// ---------------------------------------------------------------- comportamiento
const TRAITS = ["playful", "serious", "temper", "talkative", "mischief", "kindness"];
let presets = [];
for (const t of TRAITS) {
  const row = el("label", "slider"); row.append(el("span", null, L[t]));
  const r = el("input"); r.type = "range"; r.min = 0; r.max = 1; r.step = 0.05; r.id = "b_" + t;
  r.oninput = () => { $("bPreset").value = "__custom"; };
  row.append(r); $("bSliders").append(row);
}
function fillBehavior(b) {
  presets = b.presets;
  $("bPreset").replaceChildren(...presets.map((p) => new Option(p.name, p.name)), new Option(L.custom, "__custom"));
  $("bPreset").value = presets.some((p) => p.name === b.preset) ? b.preset : "__custom";
  for (const t of TRAITS) $("b_" + t).value = b[t];
  $("bNotes").value = b.notes; $("bActivity").value = b.activity; $("bGaze").checked = b.followCursor;
  $("bThoughts").checked = b.thoughts; $("bMin").value = b.minSeconds; $("bMax").value = b.maxSeconds;
  $("bScript").value = b.script; $("bStart").checked = b.startHidden; $("bPaid").hidden = !b.paid; $("bLog").textContent = b.recent.join("\n");
}
$("bPreset").onchange = () => {
  const p = presets.find((x) => x.name === $("bPreset").value);
  if (p) for (const t of TRAITS) $("b_" + t).value = p[t];
};
function readBehavior() {
  const o = {
    thoughts: $("bThoughts").checked, minSeconds: parseInt($("bMin").value, 10) || 60, maxSeconds: parseInt($("bMax").value, 10) || 180,
    preset: $("bPreset").value === "__custom" ? L.custom : $("bPreset").value,
    notes: $("bNotes").value, activity: $("bActivity").value, followCursor: $("bGaze").checked, paid: false, recent: [], presets: [], script: $("bScript").value, startHidden: $("bStart").checked,
  };
  for (const t of TRAITS) o[t] = parseFloat($("b_" + t).value);
  return o;
}
$("bNow").onclick = async () => {
  try {
    await glue.services.raven.saveBehavior(readBehavior());
    await glue.services.raven.thinkNow();
    $("sMsg").textContent = L.thinking;
  } catch (e) { toast(e?.message || String(e)); }
};
glue.on("raven.behavior", (b) => { $("bLog").textContent = b.recent.join("\n"); });

// ---------------------------------------------------------------- avatar
function showAvatar(a) {
  $("avatar").hidden = !a.supported;
  $("avatar").classList.toggle("on", a.open);
  $("avatar").title = L.avatarTip + (a.open && a.renderer ? " · " + a.renderer : "");
  if (a.error) toast(a.error);
}
$("avatar").onclick = async () => {
  try { showAvatar(await glue.services.raven.avatarSetOpen(!$("avatar").classList.contains("on"))); }
  catch (e) { toast(e?.message || String(e)); }
};
glue.on("raven.avatar", showAvatar);

// ---------------------------------------------------------------- arranque
(async () => { setState(await glue.services.raven.getState()); showAvatar(await glue.services.raven.avatarState()); $("input").focus(); })();
