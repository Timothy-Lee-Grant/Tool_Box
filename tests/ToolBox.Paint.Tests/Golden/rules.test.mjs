// Runs the shared golden fixture through the viewer's pure drawing rules.
// Run with: node --test tests/ToolBox.Paint.Tests/Golden/rules.test.mjs
// The C# PaintRenderer tests (GoldenRulesTests.cs) run the SAME fixture, so a rule can't change on one side only.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";
import { pixelAt, strokeToCommands, covers } from "../../../src/ToolSets/ToolBox.Paint/Live/web/draw.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const fixture = JSON.parse(readFileSync(join(here, "paint-rules.json"), "utf8"));

for (const c of fixture.cases) {
  test(c.name, () => {
    for (const probe of c.probes) {
      const [x, y] = probe.at;
      const got = pixelAt(fixture.canvas, c.strokes, x, y);
      probe.rgb.forEach((want, i) => {
        assert.ok(Math.abs(got[i] - want) <= fixture.tolerance,
          `${c.name} at (${x},${y}): channel ${i} is ${got[i]}, want ${want} ±${fixture.tolerance}`);
      });
    }
  });
}

test("covers() agrees with pixelAt() on a plain rect", () => {
  const cmds = strokeToCommands({ kind: "rect", color: "#FF0000", opacity: 1, width: 0, points: [[10, 10], [20, 20]] }, fixture.canvas);
  assert.equal(covers(cmds, 15, 15), true);
  assert.equal(covers(cmds, 25, 15), false);
});
