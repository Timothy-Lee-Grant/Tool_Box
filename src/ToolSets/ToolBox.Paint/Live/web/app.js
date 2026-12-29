// The Paint live viewer page (ADR-041). This is the thin Canvas2D layer: it only replays the draw commands that
// draw.mjs (the pure, tested drawing rules) produces. A preview for humans: view_canvas is the agent's source of truth.
import { strokeToCommands } from "./draw.mjs";

const canvasEl = document.getElementById("canvas");
const statusEl = document.getElementById("status");
const ctx = canvasEl.getContext("2d");

let canvas = { width: 1000, height: 1000, background: "#FFFFFF" };
let strokes = [];
let revision = 0;
let retry = 500;

function rgba(c) { return `rgba(${c[0]},${c[1]},${c[2]},${c[3] / 255})`; }

function fillStyle(p) {
  if (p.type === "solid") return rgba(p.color);
  let g;
  if (p.type === "linear") g = ctx.createLinearGradient(p.p1[0], p.p1[1], p.p2[0], p.p2[1]);
  else g = ctx.createRadialGradient(p.center[0], p.center[1], 0, p.center[0], p.center[1], p.radius);
  g.addColorStop(0, rgba(p.c1));
  g.addColorStop(1, rgba(p.c2));
  return g;
}

function drawCommand(cmd) {
  const { geometry: g, paint, clip } = cmd;
  ctx.save();
  ctx.beginPath();
  ctx.rect(clip.x0, clip.y0, clip.x1 - clip.x0, clip.y1 - clip.y0);
  ctx.clip();
  const style = fillStyle(paint);
  ctx.beginPath();
  if (g.type === "polyline") {
    ctx.lineCap = "round"; ctx.lineJoin = "round"; ctx.lineWidth = g.width; ctx.strokeStyle = style;
    ctx.moveTo(g.points[0][0], g.points[0][1]);
    for (const p of g.points.slice(1)) ctx.lineTo(p[0], p[1]);
    ctx.stroke();
  } else {
    if (g.type === "circle") ctx.arc(g.cx, g.cy, g.r, 0, Math.PI * 2);
    else if (g.type === "rect") ctx.rect(g.x0, g.y0, g.x1 - g.x0, g.y1 - g.y0);
    else if (g.type === "ellipse") ctx.ellipse((g.x0 + g.x1) / 2, (g.y0 + g.y1) / 2, (g.x1 - g.x0) / 2, (g.y1 - g.y0) / 2, 0, 0, Math.PI * 2);
    ctx.fillStyle = style;
    ctx.fill();
  }
  ctx.restore();
}

function drawStroke(s) { for (const cmd of strokeToCommands(s, canvas)) drawCommand(cmd); }

function clearCanvas() {
  canvasEl.width = canvas.width;
  canvasEl.height = canvas.height;
  ctx.fillStyle = canvas.background.length === 9
    ? `rgba(${parseInt(canvas.background.slice(1, 3), 16)},${parseInt(canvas.background.slice(3, 5), 16)},${parseInt(canvas.background.slice(5, 7), 16)},${parseInt(canvas.background.slice(7, 9), 16) / 255})`
    : canvas.background;
  ctx.fillRect(0, 0, canvas.width, canvas.height);
}

// ---- replay ----
// shown = how many strokes are on the bitmap. live = follow the end of the list as strokes arrive.
// Replay runs entirely here, from the stroke list; the server does nothing extra. Undone strokes are gone from the
// source of truth, so replay shows the painting as it survives.
const playBtn = document.getElementById("play");
const liveBtn = document.getElementById("live");
const scrubEl = document.getElementById("scrub");
const speedEl = document.getElementById("speed");
const speedLabel = document.getElementById("speedLabel");
let shown = 0;
let live = true;
let wantPos = 0;      // replay position to restore after a reset (undo, new_canvas) while not live
let timer = null;

function renderTo(k) {            // re-render strokes 0..k from scratch (scrubbing backward, resync)
  clearCanvas();
  for (let i = 0; i < k; i++) drawStroke(strokes[i]);
  shown = k;
}
function seek(k) {
  k = Math.max(0, Math.min(k, strokes.length));
  if (k === shown) { /* nothing to draw */ }
  else if (k > shown) { for (; shown < k; shown++) drawStroke(strokes[shown]); }
  else renderTo(k);
  live = k === strokes.length && !timer;
  refresh();
}
function stopPlaying() { if (timer) { clearInterval(timer); timer = null; } playBtn.textContent = "Play"; }
function play() {
  if (timer) { stopPlaying(); refresh(); return; }
  live = false;
  if (shown >= strokes.length) renderTo(0);
  playBtn.textContent = "Pause";
  const perSecond = Math.max(1, Math.min(200, Number(speedEl.value) || 10));
  const perTick = Math.max(1, Math.round(perSecond / 20));
  timer = setInterval(() => {
    seek(shown + perTick);
    if (shown >= strokes.length) { stopPlaying(); live = true; refresh(); }
  }, 1000 * perTick / perSecond);
  refresh();
}
function refresh() {
  scrubEl.max = String(strokes.length);
  scrubEl.value = String(shown);
  speedLabel.textContent = `${speedEl.value}/s`;
  liveBtn.disabled = live;
  showStatus(summary());
}
playBtn.onclick = play;
liveBtn.onclick = () => { stopPlaying(); live = true; seek(strokes.length); live = true; refresh(); };
document.getElementById("back").onclick = () => { stopPlaying(); live = false; seek(shown - 1); };
document.getElementById("fwd").onclick = () => { stopPlaying(); seek(shown + 1); };
scrubEl.oninput = () => { stopPlaying(); live = false; seek(Number(scrubEl.value)); };
speedEl.oninput = () => { if (timer) { stopPlaying(); play(); } else refresh(); };

function showStatus(text) { statusEl.textContent = text; }
function summary() {
  const pos = live ? "live" : `replay ${shown}/${strokes.length}`;
  return `${pos} · ${strokes.length} strokes · revision ${revision}`;
}

function connect() {
  const ws = new WebSocket(`ws://${location.host}/ws`);
  ws.onopen = () => { retry = 500; showStatus("connected"); };
  ws.onmessage = ev => {
    const m = JSON.parse(ev.data);
    if (m.type === "reset") {
      canvas = { width: m.width, height: m.height, background: m.background };
      wantPos = live ? 0 : shown;      // keep the replay position; it is clamped as the new strokes arrive
      strokes = []; revision = m.revision;
      stopPlaying();
      clearCanvas(); shown = 0;
    } else if (m.type === "strokes") {
      if (m.fromIndex !== strokes.length) { ws.close(); return; } // missed something: reconnect for a fresh snapshot
      for (const s of m.strokes) strokes.push(s);
      revision = m.revision;
      // Live follows the end; a replay view does not jump (it only restores its position after a reset).
      const target = live ? strokes.length : Math.min(wantPos, strokes.length);
      for (; shown < target; shown++) drawStroke(strokes[shown]);
    }
    refresh();
  };
  ws.onclose = () => {
    showStatus("disconnected, retrying…");
    setTimeout(connect, retry);
    retry = Math.min(retry * 2, 8000);
  };
}

clearCanvas();
refresh();
connect();
