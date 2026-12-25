2026_12_05_13_40-(Paint-Toolset)

# Brainstorm 005: The Paint toolset

**Status:** idea, captured 2026-12-05. v1 is planned as its own epic (see "How this is tracked"). Everything past v1 here is speculative and will be revised once v1 teaches us what works.

## 1. The idea

An agent paints. A toolset holds a canvas, and its tools let an agent place **brush strokes** with a color, a width, an opacity and a path. A later stroke can cover or tint an earlier one, so paintings are built up in **layers**, like real paint. It starts as a **2D canvas**. A 3D version (painting in space) is a possible later step.

It's the sibling of the Voxel toolset: Voxel builds with blocks, and Paint builds with strokes.

## 2. Why it fits Tool_Box now

The platform work (S0–S2) gives a new toolset a lot for free:

```
What Paint writes                      What it gets without writing anything
─────────────────────────────────      ─────────────────────────────────────
src/ToolSets/ToolBox.Paint             a row and a generic page in the GUI (G's fallback)
one line in ToolBoxCatalog.Create      live on/off with no restart (S1)
tool classes                           a settings editor (G), Docker, MCP over stdio and HTTP
```

Voxel already has the same three parts Paint needs: state (a world), tools (shape placement) and a human viewer (a WebSocket to a browser page, ADR-010). Paint copies that shape.

It also proves a claim the project makes but has never tested: **adding a toolset is now easy.** Basics, Voxel and Embedded were all built before the GUI and runtime toggles existed.

## 3. The key design ideas

### 3.1 The agent must be able to see its painting

Voxel's documented weakness (`docs/TOOL_CATALOG.md`) is that **the agent cannot see the build.** Its tools return text, and the viewer is for humans only. For painting, that's a dealbreaker: painting is a loop of stroke, look, adjust.

MCP tool results can contain **images**, not just text. So a `view_canvas` tool renders the canvas to a PNG and returns it. A model that accepts images then looks at its own work and decides the next stroke:

```
agent: stroke(...)  stroke(...)  view_canvas()  → [PNG]  "the sky is too dark"  stroke(...)
```

This is the feature that makes Paint more than a novelty. It's new for the project (**multimodal tool results**), and S3 could reuse it to give Voxel a "look at the world" tool.

Open points: the exact C# SDK API for returning image content in the SDK version in use; which MCP clients show images to the model; and keeping returned images small, because images cost the model tokens.

### 3.2 Store the strokes, not the pixels

```
Canvas (source of truth)
├── Width, Height        logical units (e.g. 1000 × 1000), independent of output pixels
├── Background           color
└── Strokes: List<Stroke>    in drawing order
      Stroke
      ├── Points     [(x, y), ...]       a path (straight, curved, squiggly)
      ├── Color      "#RRGGBB"
      ├── Opacity    0..1
      ├── Width      logical units
      └── Brush      "round" (v1); "flat", textures later

Pixels = Render(Strokes, outputSize)   ← computed whenever someone looks
```

What this buys:

| Benefit | How |
|---|---|
| Layering | strokes are drawn in order with alpha compositing, so later strokes cover or tint earlier ones |
| Undo | remove the last stroke |
| Replay and timelapse | render strokes 1..n one frame at a time; a strong video asset |
| Any resolution | a small thumbnail for the agent, a large image for export |
| Small persistence | save a JSON list of strokes, not a bitmap |
| A path to 3D | points become (x, y, z); the model stays the same |

This is the same idea as **event sourcing**: store what happened, and derive the current picture from it.

### 3.3 The agent interface

The first idea was start point, length and angle. A **list of points** is more general: it covers lines, curves and squiggles, and models are good at describing paths as point lists. Voxel's lesson applies too ("tools describe form, not single cells"), so helpers for large areas save the agent from painting a sky one stroke at a time.

Sketch of the v1 tool surface (names final in the implementing issue):

| Tool | Class | Purpose |
|---|---|---|
| `new_canvas(width, height, background)` | write | start over with a blank canvas |
| `stroke(points, color, width, opacity, brush)` | write | one brush stroke along a path |
| `fill_rect` / `fill_ellipse` | write | flat shapes, for backgrounds and blocks of color |
| `gradient(from, to, colors)` | write | skies, lighting |
| `undo(count)` | write | remove the last strokes |
| `view_canvas(max_size)` | read | **returns a PNG image** of the current canvas |
| `canvas_info()` | read | size, stroke count, limits left |

## 4. Versions

```
v1  solid strokes: round brush, color, width, opacity, alpha layering,
    view_canvas image results, undo, browser viewer with live updates.
v2  textured brushes: "stamp" a brush-tip image along the path with spacing,
    jitter and pressure-like width changes. This is how Krita and Photoshop brushes work.
    Timelapse export (frames to GIF or MP4).
v3  wet paint: colors mix where strokes overlap, using pigment-mixing models
    (Kubelka–Munk style). Research territory; optional.
3D  strokes in space: points become (x, y, z), viewed in a Three.js scene like Voxel's.
    VR painting apps work this way. Shares the stroke model; needs a 3D renderer and
    a way for the agent to see (rendered views from a few camera angles).
```

v1 is a normal-sized epic. Each later version becomes its own epic **after** v1 ships, so it's planned with what v1 taught us.

## 5. Decisions to make (v1 discussion stage)

1. **Rendering library in the Host.**
   - **SkiaSharp:** MIT license, fast, the same engine Avalonia uses. It ships native binaries, so the Linux Docker image needs the right native package.
   - **ImageSharp:** pure .NET with no native parts. Check its license terms for this project.

   This is ADR-sized, and a spike on all three OSes plus Docker should decide it.
2. **Limits.** Maximum canvas size, strokes per canvas, points per stroke and returned image size. Same spirit as `OutputLimiter`: an agent in a loop must not grow an unbounded canvas.
3. **Persistence across off/on.** Does the painting survive the toolset being turned off? Epic #23 decision 3 says Voxel saves its world to disk before stopping. Paint should follow the same rule, and S3 can share the mechanism.
4. **One canvas or several?** v1 can be a single canvas (like Voxel's single world). Named canvases are a later question.
5. **Coordinates.** Logical units (e.g. 0–1000) rather than pixels, so the output resolution can change without changing the agent's numbers.
6. **The human viewer.** v1: a browser page fed over WebSocket, like Voxel's viewer (ADR-010, loopback by default, ADR-012/016). Later: a GUI page registered in G's page registry.
7. **Settings.** What goes in the toolset's settings (canvas defaults, limits, viewer port), and how the host **validates** them. Settings validation was deferred in ADR-017, and Paint is the first toolset whose settings make that decision necessary.

## 6. Risks

- **Native dependencies.** A rendering library may bring native code to the Host and the Docker image for the first time. RAG (S5) will face the same question with sqlite-vec and ONNX Runtime, so whatever Paint learns here helps S5.
- **Image token cost.** Every `view_canvas` call spends model context. Default to a small image and let the agent ask for a larger one.
- **Clients that can't show images.** Some MCP clients may drop image content. `view_canvas` should also return a short text summary (stroke count, dominant colors) so it degrades gracefully.

## 7. How this is tracked

- **Epic: Paint toolset v1** (milestone *M9 — Paint toolset v1*). Its task issues are written when the epic starts, as with every phase (epic #23's rule).
- **This document** holds everything past v1. When v1 ships, v2 is promoted to its own epic, written from section 4 plus what v1 taught.
