### Outcome

An agent can paint. A new **Paint** toolset (`src/ToolSets/ToolBox.Paint`) holds a 2D canvas built from brush strokes (path, color, width, opacity), layered in drawing order. The agent can **see its own painting**: `view_canvas` returns a PNG image as the tool result, so a model that accepts images can look, judge and adjust. A browser viewer shows the painting live to a human. The toolset is a normal catalog entry: it appears in the GUI with a working page and a live on/off switch, and ships in the Docker image.

Full design notes, later versions (textured brushes, wet paint, 3D) and open decisions: `Documentation/Brainstorms/005-Paint-Toolset.md`.

### Tasks

Task issues are written when this epic starts (same rule as epic #23). Planned slices, risk first:

- [ ] P-A: Spike + ADR: choose the rendering library (SkiaSharp vs ImageSharp). Prove it renders a PNG in the Host on Linux, macOS, Windows and in the Docker image; record native dependencies and licence.
- [ ] P-B: Spike: return an image from an MCP tool with the C# SDK in use; confirm what Claude Code / Claude Desktop receive; decide the text fallback.
- [ ] P-C: `ToolBox.Paint` skeleton: project, catalog entry, settings (canvas defaults, limits, viewer port) with host-side validation (first real use; ADR-017 deferred it), persistence across off/on.
- [ ] P-D: Canvas model + write tools: `new_canvas`, `stroke`, `fill_rect`, `fill_ellipse`, `gradient`, `undo`; limits; `TOOL_CATALOG.md`.
- [ ] P-E: Rendering + read tools: `view_canvas` (PNG image result, size-capped, with a short text summary) and `canvas_info`.
- [ ] P-F: Browser viewer with live updates (Voxel's ADR-010 pattern, loopback by default) and stroke-by-stroke replay.
- [ ] P-G: End-to-end check over MCP (a test that paints and gets an image back) + README section + release prep.

### Constraints / decisions that apply to every task in this epic

- **Store strokes, not pixels.** The stroke list is the source of truth; pixels are always rendered from it (undo, replay, any resolution, 3D later).
- **Coordinates are logical units** (e.g. 0–1000), not pixels.
- **Every write tool is classified `write`, every tool has `[Description]`, all output is bounded** (existing conventions and tests).
- **Hard limits** on canvas size, strokes, points per stroke and returned image size, so a looping agent cannot grow an unbounded canvas.
- **Images are small by default** (they cost model tokens); the agent may ask for a larger one up to a cap.
- **No GUI paint page in v1:** the GUI's generic page and the browser viewer are enough. A registered page is later.
- **v1 is solid round strokes only.** Textured brushes (v2), wet mixing (v3) and 3D are separate future epics, captured in Brainstorm 005.
- **Depends on:** S2 (done). **Shares decisions with:** S3 (persistence across off/on, image results for Voxel) and S5 (native dependencies in a toolset).
- New toolset `.csproj` and package references are High tier (CODEOWNERS): Timothy reviews.
- One lecture for the whole epic when it closes, not per task.
