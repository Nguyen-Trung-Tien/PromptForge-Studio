# ADR-003: Hexagonal LLM Port, Offline Tokenizer & Three-Tier Knowledge Sync

- **Trạng thái:** `ACCEPTED`
- **Ngày chốt:** `2026-12-28`

## 1. Bối cảnh (Context)
- Hệ sinh thái LLM thay đổi nhanh (OpenAI, Gemini, Claude, Local Ollama/LM Studio); gắn chặt vào 1 SDK duy nhất gây Vendor Lock-in và không đáp ứng được người dùng muốn chạy 100% cục bộ.
- Đếm token bằng công thức ước lượng thô `chars / 4` sai lệch nặng (`30–60%`) với tiếng Việt có dấu UTF-8.
- Cho phép AI đọc tài liệu ngoài (`.md`) để gợi ý cập nhật tri thức mang rủi ro *Prompt Injection* nghiêm trọng nếu ghi thẳng vào cơ sở dữ liệu tri thức.

## 2. Quyết định (Decision)
1. **Hexagonal `ILlmProviderPort`:** Cô lập hoàn toàn tích hợp LLM phía sau 1 cổng duy nhất trong `PromptForge.Application.Ports`. Tầng `Infrastructure` cung cấp các Adapter độc lập:
   - Cloud BYOK: `OpenAiLlmAdapter`, `GeminiLlmAdapter`, `ClaudeLlmAdapter` (lấy API Key tức thời từ `ISecretStorePort` — Windows DPAPI).
   - Local Offline: `OllamaCompatibleLlmAdapter` (hỗ trợ Ollama / LM Studio qua chuẩn OpenAI-compatible localhost endpoint).
2. **Offline Token Counting (`Microsoft.ML.Tokenizers`):** Dùng thư viện chính thức `Microsoft.ML.Tokenizers` tải sẵn bộ mã hóa `o200k_base` và `cl100k_base` nội bộ để đếm token 100% offline, sai số ~0% trên tiếng Việt có dấu. Cấm tuyệt đối ước lượng `chars / 4`.
3. **Kiến trúc cập nhật tri thức 3 tầng có kiểm duyệt:**
   - **Tầng 1 (Pack Sync):** Đồng bộ tri thức chuẩn hóa theo SemVer + SHA-256 + `minAppVersion` + 3-Way Diff + Rollback.
   - **Tầng 2 (Live Tech Radar):** Quét nền có `CancellationToken` tới `endoflife.date`, NuGet, npm, GitHub Advisory -> lưu `tech_radar_items` cảnh báo trực tiếp trên Wizard.
   - **Tầng 3 (AI Knowledge Ingestion với Phòng thủ 3 lớp):**
     1. *Pre-flight:* Giới hạn `< 2MB`, chỉ UTF-8 `.md`/`.txt`, strip ký tự vô hình/bidi override, lọc mẫu injection cơ bản (`AI_FILE_TOO_LARGE`, `AI_INJECTION_BLOCKED`).
     2. *LLM Framing:* Bọc nội dung trong `<untrusted_document nonce="...">` + ép JSON Schema Structured Output (`StagingProposalDto`).
     3. *Post-parse Gate:* Chạy `TemplateSyntaxValidator` + `GraphValidator` rồi đưa vào `knowledge_staging` (`PENDING`) — **bắt buộc duyệt tay** qua Diff Viewer trước khi hợp nhất.

## 3. Hệ quả (Consequences)
- **Tích cực:** Không phụ thuộc bất kỳ nhà cung cấp AI nào; hỗ trợ người dùng chạy hoàn toàn cục bộ với Ollama; đo ngân sách token tiếng Việt chính xác; triệt tiêu rủi ro Prompt Injection tự động làm hỏng kho luật.
- **Trade-off:** Tăng thêm kích thước gói cài đặt vài MB cho bảng từ vựng tokenizer offline (`o200k_base`/`cl100k_base`) — hoàn toàn chấp nhận được để đạt tính offline-first và độ chính xác tuyệt đối.
