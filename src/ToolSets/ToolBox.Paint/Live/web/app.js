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

function showStatus(text) { statusEl.textContent = text; }
function summary() { return `${strokes.length} strokes · revision ${revision}`; }

function connect() {
  const ws = new WebSocket(`ws://${location.host}/ws`);
  ws.onopen = () => { retry = 500; showStatus("connected"); };
  ws.onmessage = ev => {
    const m = JSON.parse(ev.data);
    if (m.type === "reset") {
      canvas = { width: m.width, height: m.height, background: m.background };
      strokes = []; revision = m.revision;
      clearCanvas();
    } else if (m.type === "strokes") {
      if (m.fromIndex !== strokes.length) { ws.close(); return; } // missed something: reconnect for a fresh snapshot
      for (const s of m.strokes) { strokes.push(s); drawStroke(s); }
      revision = m.revision;
    }
    showStatus(summary());
  };
  ws.onclose = () => {
    showStatus("disconnected, retrying…");
    setTimeout(connect, retry);
    retry = Math.min(retry * 2, 8000);
  };
}

clearCanvas();
connect();
