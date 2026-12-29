// Replay position rules for the Paint live viewer (ADR-041). Pure: no DOM, no timers, so node --test can run it.
// app.js only applies the result: if draw.clear, clear the canvas first; then draw strokes [draw.from, draw.to).
//
// State: { shown, live, wantPos, length }
//   shown   how many strokes are on the bitmap
//   live    follow the end of the list as strokes arrive
//   wantPos replay position to restore after a reset (undo, new_canvas), or null. It is used only until it is
//           reached; any user seek, play or Live replaces it. A replay view never moves on its own except for it.
//   length  how many strokes the page holds
// Every function returns { state, draw }.

export const initial = () => ({ shown: 0, live: true, wantPos: null, length: 0 });

const clamp = (k, length) => Math.max(0, Math.min(k, length));

// Move the bitmap to show k strokes: forward draws the difference, backward re-renders from scratch.
function moveTo(state, k, extra) {
  const next = { ...state, ...extra, shown: k };
  if (k > state.shown) return { state: next, draw: { clear: false, from: state.shown, to: k } };
  if (k < state.shown) return { state: next, draw: { clear: true, from: 0, to: k } };
  return { state: next, draw: null };
}

// The user scrubbed, stepped or pressed a step button. Landing on the end means live.
export function seek(state, k) {
  const target = clamp(k, state.length);
  return moveTo(state, target, { live: target === state.length, wantPos: null });
}

// The user pressed Play. At the end, replay starts again from 0.
export function play(state) {
  const start = state.shown >= state.length ? 0 : state.shown;
  return moveTo(state, start, { live: false, wantPos: null });
}

// One timer tick of playback, perTick strokes. Reaching the end becomes live (and playback should stop: ended).
export function tick(state, perTick) {
  const r = seek({ ...state, wantPos: null }, state.shown + perTick);
  return { ...r, ended: r.state.shown >= r.state.length };
}

// The Live button.
export function goLive(state) {
  return moveTo(state, state.length, { live: true, wantPos: null });
}

// The server sent a reset (undo, new_canvas, Restore, a fresh connection): the list is now empty and refills.
export function reset(state) {
  return {
    state: { shown: 0, live: state.live, wantPos: state.live ? null : state.shown, length: 0 },
    draw: { clear: true, from: 0, to: 0 },
  };
}

// The server appended strokes, so the list now has newLength entries.
export function strokesArrived(state, newLength) {
  const length = newLength;
  let target;
  if (state.live) target = length;
  else if (state.wantPos !== null) target = Math.min(state.wantPos, length);
  else target = state.shown;
  const wantPos = state.wantPos !== null && target < state.wantPos ? state.wantPos : null;
  const next = { ...state, length, wantPos, shown: Math.max(state.shown, target) };
  return { state: next, draw: next.shown > state.shown ? { clear: false, from: state.shown, to: next.shown } : null };
}
