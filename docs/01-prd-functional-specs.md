# 01 — Product Requirements & Functional Specifications (PRD)

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Phạm vi:** 10 Module MVP + NFRs + Schemas

---

## 1. Đặc tả chi tiết 10 Module MVP

### Module 1: Project Intake, Config Upcaster & Local Repo Scanner
- **Mục tiêu:** Khởi tạo dự án mới (`GREENFIELD`) hoặc quét dự án có sẵn (`BROWNFIELD_UPGRADE`) để tự động điền ngữ cảnh kỹ thuật vào Wizard.
- **User Flow:**
  1. Người dùng tạo dự án mới (Tên dự án, Mô tả, chọn chế độ Greenfield/Brownfield) hoặc chọn thư mục repo local.
  2. Nếu có thư mục repo local, `ILocalRepoScanner` chạy ở chế độ **Read-only** qua `FileSystemGuard` (bỏ qua `.git`, `node_modules`, `bin`, `obj`, `target`), đọc tối đa 2 cấp sâu các file nhận diện stack (`package.json`, `*.csproj`, `Directory.Packages.props`, `Cargo.toml`, `pyproject.toml`, `go.mod`).
  3. Hệ thống điền gợi ý vào `ProjectConfig` (có `schemaVersion`). Khi mở dự án cũ từ DB, `IConfigUpcaster` tự động nâng cấp tuần tự `v1 -> v2 -> ... -> vCurrent` trước khi nạp vào UI.
- **Acceptance Criteria:**
  - AC-1.1: Quét repo local 10.000 file hoàn tất trong `< 1.0s`, không khóa file và tuyệt đối không ghi/sửa bất kỳ file nào trong repo.
  - AC-1.2: Mở `ProjectConfig` phiên bản cũ tự nâng cấp không mất dữ liệu; nếu hỏng cấu trúc không thể upcast, trả lỗi `CONFIG_UPCAST_FAILED` và đề nghị khôi phục bản backup gần nhất.
- **Edge Cases:** Repo có symlink trỏ ra ngoài thư mục gốc (bị `FileSystemGuard` chặn, trả `IO_PATH_DENIED`); repo đa ngôn ngữ (hiển thị danh sách stack phát hiện được để người dùng xác nhận).

---

### Module 2: Data-Driven Smart Wizard & DAG Constraint Solver
- **Mục tiêu:** Render toàn bộ bước cấu hình động từ Knowledge Pack Manifest và giải ràng buộc logic tất định.
- **User Flow:**
  1. Studio đọc `wizardSteps` từ Knowledge Pack đang kích hoạt (mặc định hỗ trợ `web-fullstack` và `desktop-native`, sẵn sàng `mobile`/`microservices` mà không sửa code UI).
  2. Mỗi khi người dùng đổi lựa chọn, `IRuleEngineService` đánh giá tập `logic_rules` dạng JSON AST trên đồ thị **DAG + Topological Sort** trong `< 20ms`.
  3. Các cảnh báo (`WARN`), block bắt buộc (`REQUIRE`) hoặc bị loại bỏ (`EXCLUDE`) cập nhật tức thì trên Wizard kèm giải thích luật nào kích hoạt.
- **Acceptance Criteria:**
  - AC-2.1: Thêm nền tảng/bước Wizard mới trong Manifest JSON -> UI tự render đúng loại control (`select`, `multi-select`, `toggle`, `text`, `theme-picker`) mà không build lại `.exe`.
  - AC-2.2: `GraphValidator` phát hiện bất kỳ chu trình phụ thuộc nào -> dừng và trả `RULE_CYCLE_DETECTED` kèm danh sách node tạo vòng lặp.
  - AC-2.3: Hai luật cùng `priority` đồng thời kích hoạt `REQUIRE` và `EXCLUDE` cho cùng `target_block_id` -> **Fail-fast** trả `RULE_CONFLICT_AMBIGUOUS`, cấm tự suy diễn hoặc chọn ngẫu nhiên.
- **Edge Cases:** Luật tham chiếu tới `target_block_id` không tồn tại hoặc đang bị vô hiệu hóa (`is_active = 0`) -> báo lỗi toàn vẹn ngay lúc kiểm định Pack.

---

### Module 3: Theme Advisor Studio (Bước 0.5)
- **Mục tiêu:** Cho phép chọn và xem trước trực quan 2 phương án Theme (`1 Backbone + 1 Accent`), kiểm tra tương phản WCAG 2.1 AA trước khi khóa vào Phase 0.
- **User Flow:**
  1. Từ Wizard (Bước 0.5), người dùng mở `ThemeAdvisorDialog`.
  2. Chọn Backbone (ví dụ `Dark Mode Elevation UI`) và Accent (`Glassmorphism 2.0 / Mica Alt`), tùy chỉnh cặp màu Dark/Light.
  3. Hệ thống tính tự động tỷ lệ tương phản (Contrast Ratio) cho cặp Text/Surface và Primary/OnPrimary, đánh dấu đạt/chưa đạt chuẩn **WCAG AA (`>= 4.5:1` chữ thường, `>= 3:1` UI/chữ lớn)**.
  4. Nhấn **Khóa Theme** -> ghi trực tiếp Semantic Tokens vào `ProjectConfig` để compiler nhúng vào `Phase 0`.
- **Acceptance Criteria:**
  - AC-3.1: Hiển thị đồng thời bản xem trước Dark Mode và Light Mode; cảnh báo rõ nếu bất kỳ cặp token nào dưới `4.5:1`.
  - AC-3.2: Theme đã khóa tự động điền đầy đủ biến token vào block `theme-spec` của Phase 0.
- **Edge Cases:** Người dùng nhập màu tùy chỉnh không đạt chuẩn WCAG AA (`< 4.5:1`) -> khóa nút "Khóa Theme" hoặc yêu cầu bật tùy chọn xác nhận thủ công kèm cảnh báo đỏ; bật OS High Contrast -> tự động chuyển chế độ xem trước sang System High Contrast tokens.

---

### Module 4: Strict Prompt Compiler & Dynamic Phase Studio
- **Mục tiêu:** Biên dịch real-time chuỗi Phase động (`Phase 0` -> `Phase 4`, sẵn sàng `Phase 5+`) từ Atomic Blocks.
- **User Flow:**
  1. `IPromptCompilerService` lấy danh sách block đã qua DAG Rule Engine, nhóm theo `phase_key` khai báo trong Manifest.
  2. Với mỗi block, ưu tiên lấy nội dung từ `user_block_overrides` (nếu có) thay cho `prompt_blocks.content_md` (Base Layer).
  3. Kiểm tra cú pháp nghiêm ngặt: chỉ cho phép placeholder `{{snake_case_var}}`, từ chối mọi cú pháp rẽ nhánh/vòng lặp.
  4. Thay thế biến từ `ProjectConfig` và xuất Markdown + **Contract Snapshot** cho từng Phase; hiển thị trên Dynamic Phase Tabs.
- **Acceptance Criteria:**
  - AC-4.1: Biên dịch 5 Phase đầy đủ hoàn tất `< 50ms` (offline 100%).
  - AC-4.2: Nếu block chứa cú pháp cấm (`{%`, `{{#if`, `{{/if`, `@if`, `{{#each`, v.v.) -> chặn biên dịch và trả `TEMPLATE_LOGIC_FORBIDDEN` kèm mã block và số dòng.
  - AC-4.3: Thêm `phase_5` trong Manifest -> Tab `Phase 5` tự xuất hiện trên Studio mà không sửa code XAML.
- **Edge Cases:** Block ở `user_block_overrides` bị xóa sạch nội dung (chuỗi rỗng) -> cảnh báo và đề xuất dùng hành động "Reset to Base" hoặc tắt block qua Rule; giá trị biến đầu vào chứa chuỗi dạng `{{other_var}}` -> chỉ thay thế 1 lượt (single-pass substitution), không đệ quy để tránh vòng lặp vô hạn.

---

### Module 5: Cross-Phase Contract Linter & Offline Token Budget
- **Mục tiêu:** Bảo đảm chuỗi prompt không còn biến trống, không mâu thuẫn chéo giữa các Phase và kiểm soát chính xác ngân sách Token.
- **User Flow:**
  1. Ngay sau mỗi lần biên dịch, `ICrossPhaseContractLinter` quét song song:
     - **Scan cú pháp:** Phát hiện `{{...}}` chưa thay thế hoặc placeholder kiểu `[Điền...]` -> báo `LINT_UNRESOLVED_VAR`.
     - **Đối chiếu Contract Snapshot chéo giữa các Phase:** Kiểm tra tính nhất quán của `stack`, `error_codes`, `entities`, `auth_mode`, `storage_engine` giữa Phase 0 (Architecture) và các Phase 1–4 -> báo `LINT_CROSS_PHASE_MISMATCH`.
  2. `ITokenCounterService` dùng `Microsoft.ML.Tokenizers` (`o200k_base` / `cl100k_base`) đếm chính xác token từng Phase và tổng chuỗi; hiển thị thanh Token Budget với `tabular-nums`.
- **Acceptance Criteria:**
  - AC-5.1: 0 sử dụng công thức `chars / 4`; kết quả khớp chuẩn `o200k_base`/`cl100k_base` trên văn bản tiếng Việt có dấu.
  - AC-5.2: Mọi lỗi Linter cho phép click để nhảy thẳng tới Phase và vị trí block gây lỗi.
- **Edge Cases:** Ví dụ code trong fenced code block (` ``` `) có chứa cú pháp mẫu `{{example}}` được đánh dấu escape -> Linter chỉ bỏ qua khi nằm trong khối đánh dấu literal hợp lệ; văn bản cực dài (`> 100k` ký tự) -> chạy `ITokenCounterService` trên background thread có `CancellationToken`, không gây giật UI.

---

### Module 6: Knowledge Pack Sync, Compatibility Guard, 3-Way Diff & Rollback (Tầng 1)
- **Mục tiêu:** Cập nhật bộ tri thức nền tảng từ xa an toàn mà không làm mất bản tùy chỉnh cá nhân.
- **User Flow:**
  1. Người dùng bấm **Check for Updates** (hoặc tải Pack `.zip`/HTTPS URL từ GitHub Releases).
  2. `IKnowledgeSyncService` tải `manifest.json`, kiểm tra `manifestVersion` và `minAppVersion`. Nếu `currentAppVersion < minAppVersion` -> chặn nạp và trả `SYNC_APP_VERSION_OUTDATED`.
  3. Xác thực SHA-256 toàn manifest và `content_hash` từng block; nếu lệch dù 1 byte -> hủy và trả `SYNC_HASH_MISMATCH`.
  4. Tự động tạo snapshot bản hiện tại vào `pack_history` và kích hoạt `IBackupRetentionManager` sao lưu `.db`.
  5. Với các block không bị user override -> cập nhật thẳng Base Layer. Với các block **có** bản ghi trong `user_block_overrides` mà Base thay đổi -> đẩy vào hàng chờ `knowledge_staging` (`PACK_SYNC`) để mở **3-Way Diff** (Base cũ vs Pack mới vs User Override).
  6. Hỗ trợ **Rollback 1 chạm** về bất kỳ phiên bản nào trong `pack_history`.
- **Acceptance Criteria:**
  - AC-6.1: Sync không bao giờ ghi đè âm thầm `user_block_overrides`.
  - AC-6.2: Rollback khôi phục toàn bộ `prompt_blocks` và `logic_rules` của bản Pack trước trong 1 transaction nguyên tử, ghi vết vào `audit_logs`.
- **Edge Cases:** Mất mạng giữa chừng khi tải `.zip` -> hủy file tạm, không chạm DB chính, trả `SYNC_NETWORK_ERROR`; file `.zip` chứa đường dẫn thoát thư mục (`../../`) hoặc tỷ lệ nén bất thường (Zip Bomb > `50MB`) -> `FileSystemGuard` chặn cứng và trả `IO_PATH_DENIED`; Rollback khi `pack_history` rỗng hoặc snapshot hỏng -> trả `PACK_ROLLBACK_FAILED`.

---

### Module 7: Live Tech Radar (Tầng 2)
- **Mục tiêu:** Phát hiện sớm stack sắp EOL hoặc có lỗ hổng CVE nghiêm trọng để cảnh báo ngay khi cấu hình dự án.
- **User Flow:**
  1. Background worker (có `CancellationToken`, tôn trọng trạng thái offline) gọi định kỳ tới `endoflife.date`, NuGet, npm và GitHub Advisory API.
  2. Cập nhật bảng `tech_radar_items` qua Single-Writer Queue và đồng bộ danh sách LLM Models mới nhất (context window, tokenizer encoding).
  3. Trên Smart Wizard, các lựa chọn stack đang `EOL` hoặc có CVE `HIGH/CRITICAL` hiển thị badge cảnh báo kèm phiên bản khuyến nghị.
- **Acceptance Criteria:**
  - AC-7.1: Khi mất mạng hoặc API quá thời gian, không crash và giữ nguyên dữ liệu cache gần nhất, báo trạng thái nhẹ qua `RADAR_FETCH_FAILED`.
  - AC-7.2: Người dùng có thể bấm **Hủy (Cancel)** khi đang quét thủ công.
- **Edge Cases:** Một trong 4 nguồn (ví dụ GitHub Advisory) trả HTTP 429 rate-limit trong khi 3 nguồn còn lại thành công -> vẫn cập nhật 3 nguồn thành công, đánh dấu nguồn lỗi là partial failure với `RADAR_FETCH_FAILED`; ứng dụng đóng đột ngột lúc đang quét -> `CancellationToken` hủy HTTP request sạch sẽ trước khi thoát.

---

### Module 8: AI Knowledge Ingestion & Staging Diff Queue (Tầng 3)
- **Mục tiêu:** Chuyển hóa tài liệu kỹ thuật mới (`.md`, `.txt`) thành đề xuất Atomic Block / Logic Rule bằng LLM (BYOK hoặc Local Ollama) với cơ chế chống Prompt Injection và duyệt tay bắt buộc.
- **User Flow:**
  1. Người dùng kéo-thả tài liệu (giới hạn `< 2MB`, chỉ UTF-8 text/Markdown) vào Knowledge Hub.
  2. **Lớp 1 (Pre-flight):** Kiểm tra dung lượng (`AI_FILE_TOO_LARGE`), mã hóa UTF-8, loại bỏ ký tự điều khiển vô hình (zero-width/bidi override) và kiểm tra dấu hiệu chỉ thị tấn công (`AI_INJECTION_BLOCKED`).
  3. **Lớp 2 (LLM Port):** Gửi qua `ILlmProviderPort` (OpenAI / Gemini / Claude BYOK lấy key từ OS Vault, hoặc Local Ollama/LM Studio) bọc trong thẻ `<untrusted_document>...</untrusted_document>` + ép **JSON Schema Structured Output** (`StagingProposalDto`).
  4. **Lớp 3 (Post-parse Gate):** Chạy `TemplateSyntaxValidator` (cấm `if/else`) và `GraphValidator` (cấm cycle) trước khi lưu vào `knowledge_staging` ở trạng thái `PENDING`.
  5. Người dùng mở Diff Viewer trong Staging Queue để chọn **Approve** (chuyển `APPROVED` -> `MERGED` vào DB) hoặc **Reject** (`REJECTED`).
- **Acceptance Criteria:**
  - AC-8.1: Không bao giờ ghi thẳng kết quả từ LLM vào `prompt_blocks` hoặc `logic_rules` mà chưa qua bước duyệt tay của người dùng.
  - AC-8.2: Hoạt động 100% offline cục bộ khi cấu hình Local Ollama/LM Studio endpoint.
- **Edge Cases:** Chưa nhập API Key cho Cloud provider -> trả `AI_KEY_MISSING` và hiện liên kết mở nhanh Settings; file đầu vào là binary đổi đuôi `.md` hoặc vượt `2MB` -> chặn ở Lớp 1 (`AI_FILE_TOO_LARGE` / `VALIDATION_SCHEMA_FAILED`); LLM trả JSON sai schema hoặc sinh rule tạo chu trình -> chặn ở Lớp 3 (`VALIDATION_SCHEMA_FAILED` / `RULE_CYCLE_DETECTED`), không đưa vào `knowledge_staging`.

---

### Module 9: Atomic Block, Logic Rule CMS & Dry-Run Simulator
- **Mục tiêu:** Quản trị trực tiếp kho tri thức nội bộ và kiểm thử giả lập quy tắc logic.
- **User Flow:**
  1. Tìm kiếm toàn văn tức thì qua bảng ảo `prompt_blocks_fts` (SQLite FTS5), lọc theo Platform/Phase/Trạng thái (`Base` vs `User Override`).
  2. Chỉnh sửa nội dung Block tạo/cập nhật bản ghi ở `user_block_overrides` (giữ nguyên Base Layer) và cho phép **Reset to Base**.
  3. Trong **Dry-Run Simulator**, chọn nhanh tổ hợp cấu hình giả lập -> `IDryRunSimulator` chạy DAG Rule Engine và xuất **Execution Trace** (luật nào Match/Skip, thứ tự Topological Sort, block nào được thêm/loại, có xung đột hay không).
- **Acceptance Criteria:**
  - AC-9.1: Tìm kiếm FTS5 trên 1.000+ blocks trả kết quả `< 30ms`.
  - AC-9.2: Dry-Run không ghi thay đổi vào dữ liệu dự án thật.
- **Edge Cases:** Người dùng gõ ký tự toán tử FTS5 lỗi cú pháp (`"`, `AND`, `*`, `NEAR(`) vào ô tìm kiếm -> tự động escape an toàn, không văng lỗi SQLite; sửa Block rồi bấm chuyển sang Block khác khi chưa lưu -> kích hoạt **Dirty State Guard**.

---

### Module 10: Dynamic Phase Tracker, Export Bridge, OS Secret Vault & Diagnostic Bundle
- **Mục tiêu:** Quản lý tiến độ thực thi từng Phase, xuất file an toàn ra repo local, bảo vệ bí mật và hỗ trợ chẩn đoán sự cố.
- **User Flow:**
  1. **Dynamic Phase Tracker:** Lưu snapshot biên dịch vào `compiled_runs`, quản lý checklist Definition of Done (DoD) từng Phase (khóa/mở Phase kế tiếp).
  2. **Export Bridge:** Xuất gói `.zip` hoặc ghi trực tiếp khung `.agents/rules/` + `prompts/` vào `local_repo_path`. Trước khi ghi đè bất kỳ file nào đang tồn tại, **bắt buộc** hiển thị `ExportDiffConfirmDialog` cho từng file thay đổi và xác nhận từ người dùng; ghi vết vào `audit_logs`.
  3. **OS Secret Vault:** Mọi API Key (OpenAI, Gemini, Claude, GitHub Token) được lưu/đọc/xóa qua `ISecretStorePort` (Windows DPAPI / Credential Manager).
  4. **Diagnostic Bundle (`.zip`):** Đóng gói log ứng dụng gần nhất (đã scrub 100% secret, API key, token, đường dẫn chứa username) + metadata (App version, OS build, DPI scale, DB schema version, active pack version).
- **Acceptance Criteria:**
  - AC-10.1: Không có bất kỳ file nào trong repo local bị ghi đè mà không qua `ExportDiffConfirmDialog` + `FileSystemGuard`.
  - AC-10.2: File `.zip` của Diagnostic Bundle vượt qua kiểm tra regex phát hiện secret (0 rò rỉ key/token/username).
- **Edge Cases:** File đích trong repo local đang bị tiến trình khác khóa (`IO_FILE_LOCKED`) -> rollback danh sách file đang ghi dở hoặc báo rõ file bị khóa kèm nút Retry; người dùng lưu dự án khi `projects.version` đã thay đổi -> trả `DB_CONCURRENCY_CONFLICT`; thư mục repo local bị xóa sau khi tạo dự án -> thông báo rõ và cho phép chọn lại đường dẫn.

---

## 2. Đặc tả Knowledge Pack Manifest Schema

```json
{
  "manifestVersion": "1.0.0",
  "minAppVersion": "1.0.0",
  "packId": "promptforge-official-core",
  "packVersion": "2.1.0",
  "publishedAt": "2026-12-28T00:00:00Z",
  "sha256": "<hex-sha256-of-canonical-bundle>",
  "signature": {
    "algorithm": "Ed25519",
    "keyId": null,
    "value": null
  },
  "platforms": [
    { "key": "web-fullstack", "labelKey": "Platform_WebFullstack" },
    { "key": "desktop-native", "labelKey": "Platform_DesktopNative" }
  ],
  "phases": [
    { "key": "phase_0", "order": 0, "labelKey": "Phase_0_Architecture" },
    { "key": "phase_1", "order": 1, "labelKey": "Phase_1_Foundation" },
    { "key": "phase_2", "order": 2, "labelKey": "Phase_2_CoreEngine" },
    { "key": "phase_3", "order": 3, "labelKey": "Phase_3_Integrations" },
    { "key": "phase_4", "order": 4, "labelKey": "Phase_4_UIAndRelease" }
  ],
  "wizardSteps": [
    {
      "id": "step_topology",
      "order": 1,
      "titleKey": "Wizard_Step_Topology",
      "fields": [
        {
          "key": "desktop_topology",
          "type": "select",
          "required": true,
          "options": ["LOCAL_EMBEDDED", "CLIENT_SERVER"],
          "default": "LOCAL_EMBEDDED"
        }
      ]
    }
  ],
  "blocksIndex": "blocks/index.json",
  "rulesIndex": "rules/index.json"
}
```

---

## 3. Quy chuẩn Template Syntax & DAG Rule Engine AST

### 3.1. Template Syntax (Khóa cứng)
- **Cú pháp duy nhất hợp lệ:** `{{snake_case_var}}` (Regex: `^\{\{[a-z][a-z0-9_]*\}\}$`).
- **Cấm tuyệt đối trong `content_md`:** Mọi cú pháp điều khiển luồng (`{% ... %}`, `{{#if`, `{{/if}}`, `{{#each`, `@if`, `@foreach`, `<%`). Vi phạm trả `TEMPLATE_LOGIC_FORBIDDEN`.
- Mọi logic điều kiện phải chuyển ra bảng `logic_rules` để DAG Rule Engine quyết định việc bật/tắt block.

### 3.2. Ngữ pháp JSON AST cho `logic_rules.if_expr_json`
```json
{
  "all": [
    { "field": "platform_key", "op": "eq", "value": "desktop-native" },
    {
      "any": [
        { "field": "desktop_stack", "op": "contains", "value": "winui3" },
        { "field": "dotnet_version", "op": "semver_lt", "value": "10.0.0" }
      ]
    },
    { "not": { "field": "offline_only", "op": "eq", "value": true } }
  ]
}
```
- **Toán tử logic:** `all` (AND), `any` (OR), `not` (NOT).
- **Toán tử lá:** `eq`, `neq`, `in`, `contains`, `exists`, `semver_lt`.
- **Chính sách giải xung đột DAG:**
  1. `GraphValidator` kiểm tra đồ thị phụ thuộc `depends_on_block_id` -> nếu có chu trình -> `RULE_CYCLE_DETECTED`.
  2. Sắp xếp Topological Sort và nhóm các luật theo `target_block_id` và `priority` (số cao hơn ưu tiên cao hơn).
  3. Nếu tại cùng mức `priority` cao nhất có đồng thời luật `REQUIRE` và `EXCLUDE` đều thỏa mãn -> **Fail-fast** trả `RULE_CONFLICT_AMBIGUOUS`.

---

## 4. State Machines

### 4.1. Vòng đời `knowledge_staging`
```mermaid
stateDiagram-v2
    [*] --> PENDING : Pack Sync Conflict / AI Ingest / Tech Radar Proposal
    PENDING --> APPROVED : User clicks Approve (after 3-Way / Staging Diff Review)
    PENDING --> REJECTED : User clicks Reject (reason logged)
    APPROVED --> MERGED : Atomic SQLite Transaction + audit_logs
    MERGED --> [*]
    REJECTED --> [*]
```

### 4.2. Vòng đời `compiled_runs`
```mermaid
stateDiagram-v2
    [*] --> DRAFT : Live Compile on Studio
    DRAFT --> LINT_FAILED : Cross-Phase Linter finds Errors
    LINT_FAILED --> DRAFT : User resolves conflict / variable
    DRAFT --> VERIFIED : 0 Lint Errors + Token Budget computed
    VERIFIED --> SNAPSHOTTED : Saved to compiled_runs + Phase Checklist initialized
    SNAPSHOTTED --> EXPORTED : Exported to .zip or Local Repo (via Diff ConfirmDialog)
    EXPORTED --> [*]
```

---

## 5. Config Upcaster Pipeline & Diagnostic Bundle

- **Config Upcaster Pipeline:** Chuỗi bộ nâng cấp đăng ký theo thứ tự phiên bản (`IConfigUpcasterStep`: `v1->v2`, `v2->v3`, ...). Trước khi upcast, lưu bản JSON gốc vào bộ nhớ tạm; chạy thuần (pure function, không side-effect); sau khi upcast thành công mới ghi lại `config_schema_version` mới vào `projects` qua Optimistic Locking.
- **Diagnostic Bundle (`.zip`):** Gồm `metadata.json` (App version, .NET runtime, Windows Build, DPI Scale, Active Pack Version, DB Schema Version, danh sách extension/provider đang bật — không kèm key) và `logs/*.log` (đã qua `DiagnosticLogScrubber` ẩn toàn bộ Bearer tokens, API keys, Windows username và đường dẫn cá nhân).

---

## 6. Non-Functional Requirements (NFRs)

| Nhóm | Yêu cầu đo lường được |
| :--- | :--- |
| **Hiệu năng** | Cold Start `< 1.5s`; Compile + Lint + Tokenize `< 50ms`; FTS5 Search `< 30ms`; 60fps cuộn mượt danh sách Virtualized. |
| **Bộ nhớ** | Working Set `< 250MB` ở chế độ làm việc tiêu chuẩn (bao gồm 1 Pooled `WebView2`); 0 memory/handle leak sau 50 chu kỳ chuyển trang & mở/đóng dialog. |
| **Offline-First** | 100% tính năng lõi (Wizard, DAG Engine, Compiler, Cross-Phase Linter, Offline Tokenizer, CMS, Dry-Run, Phase Tracker, Export) hoạt động không cần Internet. |
| **Multi-DPI** | Hiển thị sắc nét tiếng Việt có dấu trên Windows DPI `100%`, `125%`, `150%`, `200%`; không vỡ layout, không double scroll, không tràn ngang ở `MinWidth=1024`, `MinHeight=680`. |
| **Bảo mật** | Chuẩn `STANDARD_USER`; DPAPI Secret Vault; `FileSystemGuard`; SHA-256 + `minAppVersion`; 3-Layer Prompt-Injection Defense; WebView2 Sandbox; `NuGetAudit` zero moderate/high/critical CVEs. |
| **Accessibility** | WCAG 2.1 AA (`>= 4.5:1` contrast); điều hướng bàn phím đầy đủ (Tab order logic, focus ring rõ, `AutomationProperties.Name` cho mọi nút chỉ có icon); tôn trọng OS High Contrast & `AnimationsEnabled`. |
