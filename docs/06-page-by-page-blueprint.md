# 06 — Page-by-Page UI Blueprint & Dialog Specifications

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Bắt buộc đủ 5 Trạng thái UI** (Loading Skeleton, Empty + CTA, Filtered Empty + Reset, Error + `error.code` + Copy `correlationId` + Retry, Populated + Background Progress kèm nút Hủy) và **Dirty State Guard**.

---

## 1. Cấu trúc Điều hướng Tổng thể (App Shell)

- **Custom TitleBar (`40px`, Mica Alt):** App Logo + Active Project Pill + Command Palette Trigger (`Ctrl+K`) + Sync/Radar Status Indicator + Window Controls.
- **NavigationView Left Sidebar (`220px` expanded / `48px` compact, Mica Alt):**
  1. **Prompt Studio** (`Code` icon)
  2. **Knowledge Hub** (`Library` icon + badge số mục `PENDING` trong Staging Queue)
  3. **Block & Rule CMS** (`DocumentData` icon)
  4. **Projects & Tracker** (`FolderList` icon)
  5. *(Footer)* **Settings & Diagnostics** (`Settings` icon)
- **Dirty State Guard:** Khi người dùng có thay đổi chưa lưu (`HasUnsavedChanges == true`) tại Prompt Studio hoặc Block Editor mà chuyển trang hoặc đóng cửa sổ, bắt buộc bật `ConfirmDialog` với 3 lựa chọn: **Lưu & Tiếp tục**, **Bỏ thay đổi**, **Ở lại**.

---

## 2. Đặc tả 5 Màn hình Chính

### Màn hình 1: Prompt Studio (`Split-Pane 35% / 65%`)
- **Mục đích:** Màn hình làm việc trung tâm — cấu hình Wizard động bên trái và xem/kiểm lỗi/biên dịch chuỗi Phase động bên phải theo thời gian thực.
- **Trái (`35%`, Solid Surface 1):**
  - Header dự án + nút **Scan Local Repo** (Read-only) + nút **Theme Advisor (Bước 0.5)**.
  - **Data-Driven Wizard Form:** Render động theo `wizardSteps` của Manifest (chỉ cuộn dọc nội bộ).
  - **Constraint & Tech Radar Alerts Panel:** Hiển thị cảnh báo `WARN` từ DAG Rule Engine và cảnh báo EOL/CVE từ `tech_radar_items` gắn trực tiếp vào trường liên quan.
- **Phải (`65%`, Solid Canvas / Surface 1):**
  - **Dynamic Phase TabBar:** Tự sinh tab theo `manifest.phases` (`Phase 0`, `Phase 1`, ..., `Phase N` — không hardcode số lượng tab).
  - **Cross-Phase Linter & Offline Token Budget Bar:** Hiển thị số lỗi/cảnh báo Linter (click để nhảy tới vị trí lỗi), số token từng Phase & tổng chuỗi bằng `Cascadia Code` + `tabular-nums` (`o200k_base`/`cl100k_base`).
  - **Toolbar:** Copy Phase (`Ctrl+Shift+C`), Save Snapshot (`Ctrl+S`), Export Bridge (`Ctrl+E`).
  - **Live Compiled Preview:** Sử dụng Pooled `WebView2` (Markdown Syntax Highlight) hoặc chế độ Raw Monospace nhẹ.
- **5 Trạng thái UI:**
  1. *Loading:* Skeleton cho Wizard fields + khung preview.
  2. *Empty:* Chưa có dự án nào được chọn -> CTA **Tạo dự án mới** / **Quét Repo Local**.
  3. *Filtered Empty:* Không áp dụng (hoặc khi lọc Linter issues không có kết quả -> nút **Hiện tất cả**).
  4. *Error:* Hiển thị `InfoBar` lỗi (`RULE_CYCLE_DETECTED`, `RULE_CONFLICT_AMBIGUOUS`, `TEMPLATE_LOGIC_FORBIDDEN`) kèm mã `error.code`, nút **Copy `correlationId`** và **Thử lại**.
  5. *Populated:* Hiển thị đầy đủ Wizard + Phase Preview + `ProgressBanner` có nút **Hủy** khi đang quét Repo Local.

---

### Màn hình 2: Knowledge Hub (`Split-Pane 30% / 70%`, 3 Tabs)
- **Mục đích:** Trung tâm cập nhật tri thức 3 tầng có kiểm duyệt.
- **Tab 1 — Pack Sync & 1-Click Rollback:**
  - Trái (`30%`): Thông tin Pack hiện tại (`pack_version`, `manifest_hash`), nút **Check for Updates**, nút **Import Local `.zip`**, và danh sách `pack_history` (Virtualized).
  - Phải (`70%`): Chi tiết bản cập nhật mới (thêm/sửa/xóa block, số xung đột với User Override) và nút **Sync Now** hoặc **Rollback to this Version** (bật `ConfirmDialog`).
- **Tab 2 — Live Tech Radar (LTS / EOL / CVE):**
  - Trái (`30%`): Bộ lọc theo trạng thái (`All`, `EOL`, `High/Critical CVE`, `Healthy`) + nút **Quét Radar ngay** (`ProgressBanner` có nút **Hủy**).
  - Phải (`70%`): Virtualized DataGrid hiển thị `stack_key`, `current_lts`, `eol_date`, badge `cve_severity`, `recommended_version`, `checked_at` (`tabular-nums`).
- **Tab 3 — AI Ingestion & 3-Way Staging Diff Reviewer:**
  - Trái (`30%`): Vùng kéo-thả tài liệu `.md`/`.txt` (`< 2MB`, chọn Provider BYOK hoặc Local Ollama) + danh sách hàng chờ `knowledge_staging` (`PENDING`, `APPROVED`, `REJECTED`).
  - Phải (`70%`): Khung **Pooled `WebView2` 3-Way Diff Viewer** (Base cũ vs Pack/AI mới vs User Override) kèm thanh hành động **Approve & Merge**, **Reject (kèm ghi chú)**, **Open Full 3-Way Merge Dialog**.
- **5 Trạng thái UI:** Đầy đủ Skeleton khi nạp, Empty + CTA (*"Chưa có đề xuất nào trong hàng chờ — Thả tài liệu hoặc bấm Check for Updates"*), Filtered Empty + Reset Filter, Error (`SYNC_HASH_MISMATCH`, `SYNC_APP_VERSION_OUTDATED`, `RADAR_FETCH_FAILED`, `AI_INJECTION_BLOCKED`) + Copy `correlationId` + Retry, Populated + ProgressBanner có nút Hủy.

---

### Màn hình 3: Block & Rule CMS (`Split-Pane 35% / 65%`)
- **Mục đích:** Tìm kiếm, quản trị Atomic Blocks (Base vs User Override), Logic Rules và chạy giả lập **Dry-Run Simulator**.
- **Trái (`35%`):**
  - Ô tìm kiếm toàn văn **SQLite FTS5** (debounce `150ms`) + bộ lọc Platform / Phase / Trạng thái (`All`, `Base Only`, `Overridden`).
  - Danh sách Virtualized (`ListView`) phân biệt trực quan bằng badge `Base` (xám) vs `Override` (vàng cảnh báo) và Context Menu chuột phải.
- **Phải (`65%`):**
  - Chế độ chuyển đổi 3 sub-tabs:
    1. **Block Editor & Version History:** Chỉnh sửa vào `user_block_overrides`, kiểm tra cú pháp cấm `if/else` theo thời gian thực, nút **Reset to Base** (`ConfirmDialog`), lịch sử phiên bản.
    2. **Logic Rules Inspector:** Xem/sửa JSON AST (`all`/`any`/`not`), `priority`, `action_type`, `depends_on_block_id`, hiển thị trạng thái DAG hợp lệ.
    3. **Dry-Run Rule Simulator:** Chọn cấu hình giả lập -> bấm **Run Simulation** -> xem bảng **Execution Trace** chi tiết từng luật (Matched/Skipped, thứ tự Topo Sort, Block Included/Excluded, Conflict Highlight).
- **5 Trạng thái UI:** Đầy đủ Skeleton, Empty + CTA, Filtered Empty (*"Không tìm thấy block khớp từ khóa FTS5"* + nút **Xóa bộ lọc**), Error + Copy `correlationId` + Retry, Populated.

---

### Màn hình 4: Projects & Dynamic Phase Tracker
- **Mục đích:** Quản lý danh sách dự án, lịch sử biên dịch (`compiled_runs`) và checklist nghiệm thu (DoD) theo từng Phase.
- **Bố cục:**
  - Danh sách dự án (Virtualized) kèm thông tin Repo Local, `config_schema_version`, thời gian cập nhật, Context Menu.
  - Chi tiết dự án đang chọn:
    - **Dynamic Phase Progress Bar:** Tự động hiển thị các Phase từ `compiled_runs.phase_checklist_json` với trạng thái `Locked` / `In Progress` / `Done`.
    - **Checklist DoD tương tác:** Đánh dấu hoàn thành từng mục DoD để mở khóa Phase tiếp theo.
    - **Snapshot History:** Xem lại và so sánh các bản `compiled_runs` trước đó, hoặc xuất lại qua Export Bridge.
- **5 Trạng thái UI:** Đầy đủ Skeleton, Empty + CTA (*"Tạo dự án đầu tiên"*), Filtered Empty + Reset, Error (`CONFIG_UPCAST_FAILED`, `DB_CONCURRENCY_CONFLICT`) + Copy `correlationId` + Retry, Populated + ProgressBanner có nút Hủy khi quét repo.

---

### Màn hình 5: Settings & Diagnostics
- **Mục đích:** Cấu hình bảo mật OS Vault, nhà cung cấp LLM, Pack Registry, Giao diện/Ngôn ngữ và chẩn đoán sự cố.
- **Các khu vực chính:**
  1. **OS Secret Vault (BYOK & Local LLM):** Nhập/Cập nhật/Xóa API Key cho OpenAI, Gemini, Claude, GitHub Token (chỉ hiện trạng thái `Configured` / `Not Set`, **không bao giờ hiển thị lại plaintext key**); cấu hình Endpoint & Model cho **Local Ollama / LM Studio**.
  2. **Knowledge Pack Registry & Tech Radar:** URL nguồn Sync HTTPS, chu kỳ quét Tech Radar tự động.
  3. **Appearance & Language:** Chuyển nóng Theme (`Dark` / `Light` / `System`) và Ngôn ngữ (`Tiếng Việt` / `English`).
  4. **Backup Retention Status:** Hiển thị danh sách tối đa 5 bản backup `.db` gần nhất trong `%LOCALAPPDATA%\PromptForgeStudio\backups\`, nút **Create Manual Backup**.
  5. **Diagnostics & Logs:** Virtualized Log Viewer (lọc theo mức độ `Info/Warn/Error`), nút **Copy `correlationId`** trên từng dòng lỗi, và nút **Export Diagnostic Bundle (`.zip`)** (đã scrub 100% secret).
- **5 Trạng thái UI:** Đầy đủ Skeleton, Empty (khi chưa có log lỗi/backup), Filtered Empty + Reset, Error (`VAULT_ACCESS_DENIED`) + Copy `correlationId` + Retry, Populated + ProgressBanner có nút Hủy khi xuất bundle.

---

## 3. Đặc tả 5 Dialogs Cốt lõi

| Dialog | Trigger | Nội dung & Hành động bắt buộc |
| :--- | :--- | :--- |
| **`ThemeAdvisorDialog`** | Nút "Theme Advisor (Bước 0.5)" tại Prompt Studio | Chọn 2 phương án (`1 Backbone + 1 Accent`), xem trước đồng thời Dark & Light, bảng kiểm tra WCAG 2.1 AA Contrast Ratio (`>= 4.5:1`), nút **Khóa Theme vào Phase 0**. |
| **`ExportDiffConfirmDialog`** | Bấm Export ghi ra `local_repo_path` | Liệt kê mọi file sẽ tạo mới (`NEW`) hoặc ghi đè (`MODIFIED`); click từng file xem diff trên Pooled `WebView2`; nút **Xác nhận ghi file** bị khóa cho đến khi người dùng tick xác nhận xem diff. |
| **`ThreeWayMergeDialog`** | Xử lý xung đột `PACK_SYNC` trên block có `user_block_overrides` | Hiển thị 3 cột (Base cũ / Pack mới / User Override) + vùng kết quả hợp nhất; nút hành động nhanh theo từng đoạn: **Giữ bản cá nhân**, **Lấy bản Pack mới**, **Gộp thủ công**, sau đó **Approve & Merge**. |
| **`ConfirmDialog`** | Rollback Pack, Reset Override, Xóa Project, Dirty State Guard | Tiêu đề rõ hậu quả, nút chính mang màu `AppDangerBrush` cho hành động phá hủy, hỗ trợ `Esc` để hủy an toàn. |
| **`CommandPalette`** | `Ctrl + K` hoặc click thanh tìm kiếm trên TitleBar | Tìm nhanh xuyên suốt màn hình, dự án, Atomic Blocks (FTS5) và lệnh hành động (`Sync Pack`, `Scan Radar`, `Export Diagnostic Bundle`, `Toggle Theme`); điều hướng 100% bằng phím mũi tên + `Enter`. |
