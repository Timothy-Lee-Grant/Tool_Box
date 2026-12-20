# src/

All product code. Four kinds of project:

| Folder | What it is | May reference |
|---|---|---|
| [`ToolBox.Core/`](ToolBox.Core/) | Shared plumbing every other project uses | nothing in this repo |
| [`ToolSets/`](ToolSets/) | One class library per toolset (Basics, Voxel, Embedded, Paint) | Core only |
| [`ToolBox.Host/`](ToolBox.Host/) | The one executable: composes Core and every toolset, serves MCP and the admin API | Core and every toolset |
| [`ToolBox.Desktop/`](ToolBox.Desktop/) | The Avalonia GUI | Core only; it talks to the Host over HTTP |
| [`ToolBox.Chat/`](ToolBox.Chat/) | `toolbox-chat`, the terminal client for AI Friends | Core only, no packages; it talks to the Host over HTTP |

```
            ToolBox.Core
           ▲     ▲      ▲
  ToolSets/*     │      ToolBox.Desktop ──HTTP──▶ ToolBox.Host
           ▲     │
       ToolBox.Host
```

The reference rules are decisions (ADR-003, ADR-026) and are enforced by architecture tests, not by convention. The full picture is in [`docs/ARCHITECTURE.md`](../docs/ARCHITECTURE.md). Each project has a matching test project in [`tests/`](../tests/).
