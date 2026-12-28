# ADR-002: Data-Driven Knowledge Pack, DAG Rule Engine & Two-Layer Override Model

- **Trạng thái:** `ACCEPTED`
- **Ngày chốt:** `2026-12-28`

## 1. Bối cảnh (Context)
Một công cụ biên dịch prompt thường chết yểu vì 2 lý do: (1) hardcode Wizard/Phase trong code khiến việc thêm nền tảng mới (Mobile, Microservices) hoặc Phase 5+ phải build lại `.exe`; (2) nhúng `if/else` vào trong file Markdown làm mất khả năng kiểm chứng logic, đồng thời mỗi lần cập nhật template mới từ cộng đồng lại ghi đè mất tinh chỉnh cá nhân của người dùng.

## 2. Quyết định (Decision)
1. **Data-Driven Knowledge Pack Manifest:** Định dạng phân phối gồm `manifest.json` + thư mục `blocks/` và `rules/` đóng gói `.zip` (hoặc tải qua HTTPS), bắt buộc có `manifestVersion`, `minAppVersion`, `packVersion`, `sha256` (kèm per-block `content_hash`) và trường `signature` (Ed25519) chừa sẵn cho tương lai. Wizard steps, Platforms và Phases được render động 100% từ Manifest.
2. **DAG Rule Engine + Structured JSON AST:**
   - Biểu thức điều kiện `if_expr_json` dùng JSON AST thuần (`all`/`any`/`not` + toán tử lá `eq`, `neq`, `in`, `contains`, `exists`, `semver_lt`) — tuyệt đối không `eval` chuỗi động.
   - Chạy `GraphValidator` kiểm tra đồ thị phụ thuộc `depends_on_block_id` -> có chu trình trả `RULE_CYCLE_DETECTED`.
   - Sắp xếp Topological Sort; nếu tại cùng mức `priority` cao nhất có 2 luật đối nghịch (`REQUIRE` vs `EXCLUDE`) cùng khớp -> **Fail-fast** trả `RULE_CONFLICT_AMBIGUOUS`, cấm tự suy diễn.
3. **Strict Template Syntax:** `content_md` chỉ chấp nhận biến `{{snake_case_var}}`. Mọi cú pháp rẽ nhánh/vòng lặp (`{%`, `{{#if`, `@if`, v.v.) bị chặn cứng với lỗi `TEMPLATE_LOGIC_FORBIDDEN`.
4. **Two-Layer Override + 3-Way Diff + 1-Click Rollback:**
   - Tách cứng Base Layer (`prompt_blocks`) và User Override Layer (`user_block_overrides` gắn `base_version` + `base_hash`).
   - Khi Sync Pack thay đổi 1 block đang có User Override, không bao giờ ghi đè âm thầm mà đẩy vào `knowledge_staging` (`PACK_SYNC`) để giải quyết qua **3-Way Diff** (Base cũ vs Pack mới vs User Override).
   - Trước mỗi lần Sync, chụp snapshot vào `pack_history` cho phép **Rollback 1 chạm** trong 1 transaction nguyên tử.

## 3. Hệ quả (Consequences)
- **Tích cực:** 100% tất định, giải thích được từng bước trong Dry-Run Simulator, mở rộng nền tảng/Phase không cần sửa code, và bảo toàn tuyệt đối tri thức cá nhân hóa của người dùng.
- **Trade-off:** Tác giả Knowledge Pack phải tách các biến thể nội dung thành các Atomic Blocks riêng biệt gắn `logic_rules` thay vì viết `if/else` inline — đánh đổi một chút độ dài danh sách block để lấy tính tất định và khả năng kiểm chứng tuyệt đối.
