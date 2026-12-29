// Replay position rules (replay.mjs). Run with: node --test tests/ToolBox.Paint.Tests/Golden/replay.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import * as r from "../../../src/ToolSets/ToolBox.Paint/Live/web/replay.mjs";

const at = (shown, length, live = false, wantPos = null) => ({ shown, live, wantPos, length });

test("replaying at 80, undo, scrub back to 10, a new live stroke arrives: the view does not jump", () => {
  let s = at(80, 80);
  s = r.reset(s).state;
  assert.equal(s.wantPos, 80);
  s = r.strokesArrived(s, 79).state;            // the snapshot after undo: 79 strokes, restore clamps to 79
  assert.equal(s.shown, 79);
  s = r.seek(s, 10).state;                      // user scrubs back
  assert.equal(s.wantPos, null);
  const res = r.strokesArrived(s, 80);          // a new live stroke
  assert.equal(res.state.shown, 10);
  assert.equal(res.draw, null);
  assert.equal(res.state.length, 80);
});

test("live follows new strokes", () => {
  const res = r.strokesArrived(at(5, 5, true), 8);
  assert.equal(res.state.shown, 8);
  assert.deepEqual(res.draw, { clear: false, from: 5, to: 8 });
});

test("a reset while live goes back to live", () => {
  let s = r.reset(at(5, 5, true)).state;
  assert.equal(s.live, true);
  assert.equal(s.wantPos, null);
  s = r.strokesArrived(s, 4).state;
  assert.equal(s.shown, 4);
  assert.equal(s.live, true);
});

test("a reset while replaying restores the position, clamped to the new length", () => {
  let s = r.reset(at(30, 50)).state;
  s = r.strokesArrived(s, 20).state;            // new_canvas then 20 strokes: clamped
  assert.equal(s.shown, 20);
  s = r.reset(at(30, 50)).state;
  s = r.strokesArrived(s, 40).state;            // restore to exactly 30, not the end
  assert.equal(s.shown, 30);
  assert.equal(s.live, false);
  assert.equal(s.wantPos, null);                // reached, so no longer used
});

test("restore works across chunks", () => {
  let s = r.reset(at(30, 50)).state;
  s = r.strokesArrived(s, 20).state;
  assert.equal(s.shown, 20);
  s = r.strokesArrived(s, 40).state;
  assert.equal(s.shown, 30);
});

test("play reaching the end becomes live", () => {
  let s = r.play(at(0, 5, true)).state;
  assert.equal(s.live, false);
  let res = r.tick(s, 3);
  assert.equal(res.ended, false);
  assert.equal(res.state.live, false);
  res = r.tick(res.state, 3);
  assert.equal(res.ended, true);
  assert.equal(res.state.shown, 5);
  assert.equal(res.state.live, true);
});

test("play replaces a pending restore target; Live too", () => {
  const pending = r.reset(at(30, 50)).state;
  assert.equal(r.play(pending).state.wantPos, null);
  assert.equal(r.goLive(pending).state.wantPos, null);
});

test("seeking backward re-renders from scratch, forward draws the difference", () => {
  assert.deepEqual(r.seek(at(10, 20), 4).draw, { clear: true, from: 0, to: 4 });
  assert.deepEqual(r.seek(at(10, 20), 12).draw, { clear: false, from: 10, to: 12 });
  assert.equal(r.seek(at(10, 20), 99).state.live, true);
});
