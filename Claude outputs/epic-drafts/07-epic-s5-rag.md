### Outcome

**S5 of epic #23 (milestone M7).** Agents can search your own documents locally. A new **ToolBox.Rag** toolset indexes documents into named **collections** (e.g. "firmware docs", "recipes") and exposes read-only MCP tools to search them. Everything runs on your machine: embeddings run in-process with ONNX Runtime, vectors live in SQLite with sqlite-vec. You manage collections from the GUI's RAG page (add files by picker or drag-and-drop), which replaces the "coming soon" stub from S2-G.

Design source: `Documentation/Brainstorms/004-GuiControlCenterAndRag.md` §5 (vector store comparison, embeddings, chunking, document types, tool surface) and epic #23 decisions 5, 6, 7 and 12.

### Tasks

Task issues are written when this epic starts (epic #23's rule). Planned slices, risk first:

- [ ] R-A: Spike + ADR: load sqlite-vec and run ONNX Runtime with a small sentence-embedding model (all-MiniLM class) in the Host on Linux, macOS, Windows and in the Docker image. Decide how the model file is shipped (in the repo, downloaded on first use, or in the image) and record sizes.
- [ ] R-B: `ToolBox.Rag` skeleton: project, catalog entry with id `rag` (the id the GUI stub already uses), settings with host-side validation, storage location under the per-user `ToolBox` folder.
- [ ] R-C: `IEmbeddingProvider` (ONNX) and the chunker: ~500-token windows, ~50 overlap, Markdown headings as boundaries; each chunk keeps source path, chunk index and heading.
- [ ] R-D: `IVectorStore` (SQLite + sqlite-vec) with collections; brute-force fallback if the extension fails to load.
- [ ] R-E: Ingestion through the **admin API only** (create collection, add/remove document, re-index), P0 types `.txt`, `.md` and source code; progress reported through `/status` or its own endpoint.
- [ ] R-F: Read-only MCP tools: `list_collections`, `search(collection, query, top_k)`, `get_document_chunk(collection, document, chunk)`; results cite source path and score.
- [ ] R-G: GUI RAG page registered under `rag` (replaces the stub): collections list, file picker, drag-and-drop, indexing progress.
- [ ] R-H: End-to-end check (index a small fixture set, search over MCP, assert the right source comes back) + README + release prep.

### Constraints / decisions that apply to every task in this epic

- **Fully local** (Brainstorm 004 D9): no cloud embedding APIs.
- **Vector store:** SQLite + sqlite-vec by default, behind `IVectorStore` (epic #23 decision 5). pgvector is a possible second implementation, **not in this epic**.
- **Embeddings:** ONNX Runtime in-process, behind `IEmbeddingProvider` (decision 6). Ollama is a possible alternative implementation, not in this epic.
- **Agents can only read.** Adding files, creating collections and re-indexing are control-plane actions (admin API and GUI), never MCP tools, because an agent that can index arbitrary local files is a safety problem (decision 7, Brainstorm 004 §6.3).
- **P0 document types:** `.txt`, `.md`, source code. PDF and HTML (P1) and `.docx` (P2) are later; OCR is out of scope.
- **Indexing runs in-process first.** A child process for heavy indexing is a later option if it hurts responsiveness (Brainstorm 004 §3).
- **Native dependencies** (sqlite-vec, ONNX Runtime) must work on all three OSes and in the Docker image before any feature work: R-A comes first. Paint's rendering spike (P-A) faces the same question; reuse what it learns.
- **Depends on:** S2 (done; the `rag` page id and the page registry exist). Independent of S3 and S4.
- New toolset `.csproj` and package references are High tier (CODEOWNERS): Timothy reviews.
- One lecture for the whole epic when it closes, not per task.
