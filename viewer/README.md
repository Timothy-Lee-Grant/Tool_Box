# viewer/

The **Voxel world viewer**: one self-contained `index.html` using Three.js. It shows the voxel world live while an agent builds in it.

- The Voxel toolset broadcasts every world change over a WebSocket at `ws://127.0.0.1:8090/voxel/` (ADR-010, ADR-016). The viewer listens; it never sends tool calls.
- Open `index.html` in a browser while the host runs with Voxel on.
- The feed is for human eyes only. The agent can't see the build.
- In a container, the viewer port is exposed separately from MCP, and only when deliberately configured (ADR-012).

The S3 phase will add a "View world" button to the desktop GUI that opens this page.
