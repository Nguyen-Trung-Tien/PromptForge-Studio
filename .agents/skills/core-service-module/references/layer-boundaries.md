# Layer Boundaries Reference (5-Project Solution)

- `PromptForge.Domain`: Chỉ chứa Entities, Value Objects, `Result<T, AppError>`, `ErrorCodes`, JSON AST & DAG models. **Cấm:** `Microsoft.UI.*`, `CommunityToolkit.Mvvm`, `Microsoft.Data.Sqlite`, `System.Net.Http`.
- `PromptForge.Application`: Chỉ tham chiếu `PromptForge.Domain`. Chứa Ports, Rule Engine, Compiler, Linter, Upcaster, Dry-Run Simulator.
- `PromptForge.Infrastructure`: Tham chiếu `Domain` & `Application`. Triển khai SQLite WAL/FTS5 + Single-Writer Queue, DPAPI Vault, `FileSystemGuard`, HTTP Sync/Radar, LLM Adapters, `Microsoft.ML.Tokenizers`.
- `PromptForge.App`: WinUI 3 Shell + ViewModels; chỉ gọi `Application` Ports qua DI.
