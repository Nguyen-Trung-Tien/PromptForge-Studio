# CLAUDE.md — PromptForge Studio

Dự án này sử dụng hệ thống quản trị thống nhất tại [`AGENTS.md`](AGENTS.md) và thư mục [`.agents/rules/`](.agents/rules/).

## Chỉ dẫn nhanh cho Claude Code
1. Luôn đọc [`AGENTS.md`](AGENTS.md) và toàn bộ 5 file trong `.agents/rules/` trước khi sửa hoặc tạo tệp.
2. Tuân thủ tuyệt đối **4-Tier File Permission Matrix** trong `.agents/rules/03-security-permissions.md`:
   - Tier 1 (Read/Write): `src/`, `docs/`, `tests/`, `Strings/`
   - Tier 2 (Create-Only): `database/migrations/`
   - Tier 3 (Read-Only trừ khi user yêu cầu): `.agents/rules/`, `Directory.Build.props`, `Directory.Packages.props`, CI configs
   - Tier 4 (Deny-All): `.env`, `.env.local`, `*.pfx`, `*.snk`, private keys
3. Nạp skill tương ứng trong `.agents/skills/` khi triển khai Service, UI WinUI 3, DB Migration, i18n hoặc QA/Memory Audit.
4. Chạy đầy đủ cổng `verify` trong `.agents/rules/04-git-quality-gates.md` trước khi báo hoàn thành.
