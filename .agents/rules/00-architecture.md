# Rule 00 — Clean / Hexagonal Architecture & MVVM Boundaries

## 1. Cấu trúc 6-Project Solution (`build/PromptForgeStudio.slnx`)
1. `PromptForge.Domain` — Entities, Value Objects, `Result<T, AppError>`, `ErrorCodes`, JSON AST & DAG models.
2. `PromptForge.Application` — Use Cases, Ports (`IRuleEngineService`, `IPromptCompilerService`, `ILlmProviderPort`, `ISecretStorePort`, `IAppPaths`, v.v.), Config Upcaster, Cross-Phase Linter, Dry-Run Simulator.
3. `PromptForge.Infrastructure` — SQLite WAL/FTS5 + Single-Writer Queue, Windows DPAPI Vault, `FileSystemGuard`, HTTP Pack Sync/Tech Radar, OpenAI/Gemini/Claude/Ollama Adapters, `Microsoft.ML.Tokenizers`, Diagnostic Bundle.
4. `PromptForge.App` — WinUI 3 Shell, Pages/UserControls, ViewModels (`CommunityToolkit.Mvvm`), ResourceDictionaries, Pooled `WebView2` Host, `.resw` i18n.
5. `PromptForge.Domain.Tests` — Unit & `NetArchTest` Architecture Fitness Tests.
6. `PromptForge.Infrastructure.Tests` — SQLite/Sync/AI/End-to-End Integration Tests.

## 2. Quy tắc Ranh giới Khóa cứng (Compile-Time & NetArchTest)
- **`PromptForge.Domain` CẤM TUYỆT ĐỐI** import hoặc tham chiếu tới:
  - `Microsoft.UI.Xaml` / Windows App SDK / WinUI 3
  - `CommunityToolkit.Mvvm`
  - `Microsoft.Data.Sqlite` / `SQLitePCLRaw`
  - `System.Net.Http` hoặc bất kỳ SDK nhà cung cấp LLM nào.
- **Hexagonal Ports:** Mọi tích hợp ngoài (FileSystem, SQLite, Windows DPAPI Vault, HTTP Pack Sync, Tech Radar, LLM BYOK/Ollama, Tokenizer, AppPaths) **bắt buộc đi qua Interface Port** khai báo tại `PromptForge.Application.Ports`.
- **ViewModel Isolation:** `PromptForge.App.ViewModels` **CẤM** import trực tiếp `PromptForge.Infrastructure.*` (kiểm chứng bằng `NetArchTest`).
- **MVVM Strict Separation:**
  - File code-behind (`*.xaml.cs`) **KHÔNG chứa business logic**, chỉ giữ khởi tạo View, quản lý focus/keyboard/WebView2 slot lifecycle và chuyển tiếp sự kiện sang `ViewModel` (`ICommand`).
  - Core Services **CẤM trả chuỗi thông báo lỗi văn bản cứng cho user** — bắt buộc trả `Result<T, AppError>` với mã thuộc `ErrorCodes` ánh xạ 1-1 sang `.resw`.
- **Template & Rule Engine Purity:**
  - Cấm tuyệt đối `if/else`, vòng lặp trong `content_md` (`TEMPLATE_LOGIC_FORBIDDEN`); chỉ dùng `{{snake_case_var}}`.
  - Mọi xung đột `REQUIRE` vs `EXCLUDE` cùng `priority` trong DAG phải **Fail-fast** (`RULE_CONFLICT_AMBIGUOUS`), cấm tự suy diễn.
