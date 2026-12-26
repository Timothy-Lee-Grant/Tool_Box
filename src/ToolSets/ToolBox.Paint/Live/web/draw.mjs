// The drawing RULES of the Paint viewer (ADR-040), as pure functions: no DOM, no canvas, no network.
// A stroke goes in, plain "draw commands" come out; the thin Canvas2D layer in app.js only replays them.
// Because this file has no DOM it can be tested with `node --test` against the same golden fixture
// that the C# PaintRenderer tests use (tests/ToolBox.Paint.Tests/Golden/paint-rules.json).
// Named .mjs so Node treats it as an ES module without a package.json.
//
// Stroke shape (the wire format): { kind: "path"|"rect"|"ellipse"|"gradient", color, opacity, width,
//   points: [[x, y], ...], color2?, shape?: "linear"|"radial" }. Colours are #RRGGBB or #RRGGBBAA (alpha LAST).

/** Parses #RRGGBB or #RRGGBBAA into [r, g, b, a] (0..255). Alpha is the LAST pair. */
export function parseColor(hex) {
  const v = parseInt(hex.slice(1), 16);
  return hex.length === 9
    ? [(v >>> 24) & 255, (v >>> 16) & 255, (v >>> 8) & 255, v & 255]
    : [(v >>> 16) & 255, (v >>> 8) & 255, v & 255, 255];
}

/** Opacity multiplies the colour's own alpha (and, for gradients, BOTH stops). */
function withOpacity(c, opacity) {
  const o = Math.min(1, Math.max(0, opacity));
  return [c[0], c[1], c[2], Math.round(c[3] * o)];
}

/** Two opposite corners in any order -> a normalised box. */
function box(a, b) {
  return { x0: Math.min(a[0], b[0]), y0: Math.min(a[1], b[1]), x1: Math.max(a[0], b[0]), y1: Math.max(a[1], b[1]) };
}

/**
 * One stroke -> a list of draw commands. A command is { geometry, paint, clip }:
 *  geometry: {type:"circle",cx,cy,r} | {type:"polyline",points,width} (round caps and joins)
 *            | {type:"rect",x0,y0,x1,y1} | {type:"ellipse",x0,y0,x1,y1}
 *  paint:    {type:"solid",color} | {type:"linear",p1,p2,c1,c2} | {type:"radial",center,radius,c1,c2}
 *            (colours are [r,g,b,a] with opacity already applied; gradients clamp beyond both ends)
 *  clip:     the canvas rectangle; nothing is drawn outside it.
 */
export function strokeToCommands(stroke, canvas) {
  const clip = { x0: 0, y0: 0, x1: canvas.width, y1: canvas.height };
  const opacity = stroke.opacity ?? 1;
  const c1 = withOpacity(parseColor(stroke.color), opacity);
  const solid = { type: "solid", color: c1 };
  const pts = stroke.points;

  switch (stroke.kind) {
    case "path": {
      if (pts.every(p => p[0] === pts[0][0] && p[1] === pts[0][1])) {
        // A dab: a dot of the brush width (also covers a path whose points are all the same).
        return [{ geometry: { type: "circle", cx: pts[0][0], cy: pts[0][1], r: stroke.width / 2 }, paint: solid, clip }];
      }
      return [{ geometry: { type: "polyline", points: pts, width: stroke.width }, paint: solid, clip }];
    }
    case "rect":
      return [{ geometry: { type: "rect", ...box(pts[0], pts[1]) }, paint: solid, clip }];
    case "ellipse":
      return [{ geometry: { type: "ellipse", ...box(pts[0], pts[1]) }, paint: solid, clip }];
    case "gradient": {
      const c2 = withOpacity(parseColor(stroke.color2 ?? stroke.color), opacity);
      const fill = pts.length >= 4 ? box(pts[2], pts[3]) : { ...clip };
      const dist = Math.hypot(pts[1][0] - pts[0][0], pts[1][1] - pts[0][1]);
      let paint;
      if (!(dist > 0)) paint = { type: "solid", color: c2 }; // zero-length axis or radius: solid color2
      else if (stroke.shape === "radial") paint = { type: "radial", center: pts[0], radius: dist, c1, c2 };
      else paint = { type: "linear", p1: pts[0], p2: pts[1], c1, c2 };
      return [{ geometry: { type: "rect", ...fill }, paint, clip }];
    }
    default:
      return [];
  }
}

function distToSegment(px, py, a, b) {
  const dx = b[0] - a[0], dy = b[1] - a[1];
  const len2 = dx * dx + dy * dy;
  const t = len2 === 0 ? 0 : Math.min(1, Math.max(0, ((px - a[0]) * dx + (py - a[1]) * dy) / len2));
  return Math.hypot(px - (a[0] + t * dx), py - (a[1] + t * dy));
}

/** Does the geometry (ignoring the clip) cover the point? */
function geometryCovers(g, x, y) {
  switch (g.type) {
    case "circle": return Math.hypot(x - g.cx, y - g.cy) <= g.r;
    case "rect": return x >= g.x0 && x <= g.x1 && y >= g.y0 && y <= g.y1;
    case "ellipse": {
      const rx = (g.x1 - g.x0) / 2, ry = (g.y1 - g.y0) / 2;
      if (rx <= 0 || ry <= 0) return false;
      const nx = (x - (g.x0 + rx)) / rx, ny = (y - (g.y0 + ry)) / ry;
      return nx * nx + ny * ny <= 1;
    }
    case "polyline": {
      for (let i = 1; i < g.points.length; i++) {
        if (distToSegment(x, y, g.points[i - 1], g.points[i]) <= g.width / 2) return true;
      }
      return false;
    }
    default: return false;
  }
}

const lerp = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);

/** The colour a paint gives at a point, as [r,g,b,a]. Gradients clamp at both ends. */
export function paintAt(paint, x, y) {
  switch (paint.type) {
    case "solid": return paint.color;
    case "linear": {
      const dx = paint.p2[0] - paint.p1[0], dy = paint.p2[1] - paint.p1[1];
      const t = ((x - paint.p1[0]) * dx + (y - paint.p1[1]) * dy) / (dx * dx + dy * dy);
      return lerp(paint.c1, paint.c2, Math.min(1, Math.max(0, t)));
    }
    case "radial": {
      const t = Math.hypot(x - paint.center[0], y - paint.center[1]) / paint.radius;
      return lerp(paint.c1, paint.c2, Math.min(1, Math.max(0, t)));
    }
    default: return [0, 0, 0, 0];
  }
}

/** The colour one command puts on a point, or null if it does not cover it (outside the geometry or the clip). */
export function shade(command, x, y) {
  const c = command.clip;
  if (x < c.x0 || x > c.x1 || y < c.y0 || y > c.y1) return null;
  if (!geometryCovers(command.geometry, x, y)) return null;
  return paintAt(command.paint, x, y);
}

/** Does any command of the stroke cover the point? */
export function covers(commands, x, y) {
  return commands.some(cmd => shade(cmd, x, y) !== null);
}

/**
 * The final colour [r,g,b] at a point: the background, then every stroke in order (source-over).
 * Used by the drift test; the browser itself lets Canvas2D composite.
 */
export function pixelAt(canvas, strokes, x, y) {
  let out = parseColor(canvas.background).slice(0, 3);
  for (const s of strokes) {
    for (const cmd of strokeToCommands(s, canvas)) {
      const src = shade(cmd, x, y);
      if (!src) continue;
      const a = src[3] / 255;
      out = out.map((d, i) => src[i] * a + d * (1 - a));
    }
  }
  return out.map(Math.round);
}
