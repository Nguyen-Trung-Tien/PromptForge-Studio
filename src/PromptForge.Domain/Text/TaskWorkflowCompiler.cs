using System.Text;
using PromptForge.Domain.Models;

namespace PromptForge.Domain.Text;

public static class TaskWorkflowCompiler
{
    public static IReadOnlyList<TaskWorkflowStep> CreatePresetSteps(string taskType, bool isVietnamese = true)
    {
        return taskType.ToUpperInvariant() switch
        {
            TaskWorkflowTypes.Bugfix => isVietnamese
                ?
                [
                    new("step_1", 1, "Tái hiện & Khoanh vùng lỗi", "Đọc log/stack trace, xác định chính xác tệp và dòng mã gây lỗi. Không sửa vội trước khi chứng minh nguyên nhân gốc.", "Báo cáo ngắn nguyên nhân gốc (Root Cause) và phạm vi ảnh hưởng."),
                    new("step_2", 2, "Sửa lỗi tối thiểu & An toàn", "Áp dụng bản vá đúng nguyên nhân gốc, giữ nguyên hành vi các nhánh hợp lệ khác và tuân thủ toàn bộ Rules đính kèm.", "Mã nguồn đã sửa sạch sẽ, không sinh lỗi phụ."),
                    new("step_3", 3, "Viết Regression Test & Xác minh", "Bổ sung unit/integration test tái hiện lỗi cũ để đảm bảo lỗi không quay lại. Chạy toàn bộ build và test suite.", "Build 0 lỗi, 0 warning và toàn bộ test xanh 100%.")
                ]
                :
                [
                    new("step_1", 1, "Reproduce & Isolate Root Cause", "Inspect logs/stack trace and pinpoint the exact root cause before modifying code.", "Concise root-cause summary and impacted file list."),
                    new("step_2", 2, "Apply Minimal Safe Fix", "Fix the root cause cleanly while adhering to all attached Rules and Skills.", "Clean diff with zero unintended side effects."),
                    new("step_3", 3, "Add Regression Test & Verify", "Add automated test covering the bug and run full build + test suite.", "0 warnings, 0 errors, 100% passing tests.")
                ],
            TaskWorkflowTypes.Refactor => isVietnamese
                ?
                [
                    new("step_1", 1, "Đánh giá kiến trúc & Lập kế hoạch", "Phân tích điểm yếu hiện tại, ranh giới module và chia nhỏ các bước refactor an toàn (giữ nguyên hành vi công khai).", "Danh sách bước refactor độc lập kèm rủi ro cần tránh."),
                    new("step_2", 2, "Tái cấu trúc từng bước nhỏ", "Thực hiện refactor theo từng phần gọn gàng, không phá vỡ hợp đồng API/Port đang sử dụng.", "Mã nguồn gọn, dễ bảo trì, đúng chuẩn kiến trúc."),
                    new("step_3", 3, "Kiểm thử hồi quy & Xác nhận", "Chạy toàn bộ bộ test hiện có và bổ sung test cho phần tách mới để bảo đảm không suy giảm hành vi.", "Build xanh, 100% test pass, diff sạch.")
                ]
                :
                [
                    new("step_1", 1, "Analyze & Plan Safe Steps", "Audit current coupling and break refactoring into behavior-preserving increments.", "Ordered refactoring plan with invariants."),
                    new("step_2", 2, "Execute Incremental Refactor", "Refactor module by module without breaking public contracts.", "Cleaner, maintainable implementation."),
                    new("step_3", 3, "Regression Test & Verify", "Run full test suite and add tests for newly extracted components.", "Green build and 100% passing tests.")
                ],
            TaskWorkflowTypes.Audit => isVietnamese
                ?
                [
                    new("step_1", 1, "Quét toàn diện mã nguồn", "Kiểm tra logic, xử lý ngoại lệ, bảo mật (injection, path traversal, lộ secret), hiệu năng và memory/handle leak.", "Danh sách phát hiện phân loại theo Critical / Major / Minor."),
                    new("step_2", 2, "Đề xuất & Khắc phục điểm nghiêm trọng", "Chỉ rõ tệp/dòng và triển khai bản sửa cho các vấn đề Critical & Major được phê duyệt.", "Các lỗ hổng và lỗi nghiêm trọng đã được xử lý."),
                    new("step_3", 3, "Chạy cổng kiểm định chất lượng", "Chạy build, kiểm tra bảo mật phụ thuộc và toàn bộ bộ test tự động.", "Báo cáo tổng kết sau kiểm định với kết quả xác minh thực tế.")
                ]
                :
                [
                    new("step_1", 1, "Comprehensive Code Audit", "Inspect logic, error handling, security, performance, and resource leaks.", "Prioritized findings (Critical / Major / Minor) with file references."),
                    new("step_2", 2, "Remediate High-Severity Findings", "Implement targeted fixes for Critical and Major findings.", "Resolved issues with minimal clean diffs."),
                    new("step_3", 3, "Run Quality & Security Gates", "Execute build, vulnerability scan, and full automated test suite.", "Verified audit summary.")
                ],
            _ => isVietnamese
                ?
                [
                    new("step_1", 1, "Khảo sát & Chốt thiết kế", "Đọc các tệp liên quan trong phạm vi mục tiêu, xác định hợp đồng dữ liệu/Port và các điểm thay đổi trước khi viết code.", "Kế hoạch triển khai ngắn gọn, rõ danh sách tệp sẽ tạo/sửa."),
                    new("step_2", 2, "Triển khai lõi nghiệp vụ & Giao diện", "Viết mã hoàn chỉnh (không để TODO/placeholder), tuân thủ chặt Rules & Skills đính kèm và xử lý đầy đủ trường hợp biên.", "Tính năng hoạt động trọn vẹn end-to-end."),
                    new("step_3", 3, "Viết kiểm thử tự động", "Bổ sung unit test / integration test cho luồng chính và các nhánh lỗi quan trọng.", "Các test mới đều chạy xanh và rõ ràng."),
                    new("step_4", 4, "Xác minh Build & Bàn giao", "Chạy build không cảnh báo, chạy toàn bộ bộ test hiện có và tóm tắt ngắn gọn các tệp đã thay đổi.", "Build 0 lỗi/0 cảnh báo, 100% test pass, báo cáo bàn giao súc tích.")
                ]
                :
                [
                    new("step_1", 1, "Inspect & Design", "Read relevant files in scope, identify contracts/ports, and outline exact file changes before coding.", "Concise implementation plan and impacted files."),
                    new("step_2", 2, "Implement Core & UI", "Write complete production code (no placeholders/TODOs) following attached Rules and Skills.", "End-to-end working feature."),
                    new("step_3", 3, "Add Automated Tests", "Add unit/integration tests covering happy paths and edge cases.", "Passing new test coverage."),
                    new("step_4", 4, "Verify Build & Handoff", "Run full build (0 warnings) and test suite, then summarize changes with file links.", "Verified green build and concise summary.")
                ]
        };
    }

    public static string CompileFullPrompt(TaskWorkflowSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var sb = new StringBuilder();

        var title = string.IsNullOrWhiteSpace(spec.TaskTitle) ? "Agent Coding Task" : spec.TaskTitle.Trim();
        sb.Append("# Agent Coding Task: ").Append(title).Append("\n\n");
        sb.Append("- **Task Type:** `").Append(spec.TaskType).Append("`\n");
        if (!string.IsNullOrWhiteSpace(spec.TargetScope))
        {
            sb.Append("- **Target Scope / Files:** ").Append(spec.TargetScope.Trim()).Append('\n');
        }

        sb.Append('\n');

        if (spec.AttachedRules.Count > 0 || spec.AttachedSkills.Count > 0)
        {
            sb.Append("## Mandatory Governance (Rules & Skills)\n");
            if (spec.AttachedRules.Count > 0)
            {
                sb.Append("- **Rules to follow:**\n");
                foreach (var r in spec.AttachedRules)
                {
                    sb.Append("  - `").Append(r).Append("`\n");
                }
            }

            if (spec.AttachedSkills.Count > 0)
            {
                sb.Append("- **Skills to apply:**\n");
                foreach (var s in spec.AttachedSkills)
                {
                    sb.Append("  - `").Append(s).Append("`\n");
                }
            }

            sb.Append('\n');
        }

        var activeSteps = spec.Steps.Where(s => s.IsEnabled).OrderBy(s => s.Order).ToList();
        sb.Append("## Execution Workflow (Follow Strictly In Order)\n\n");
        for (var i = 0; i < activeSteps.Count; i++)
        {
            var step = activeSteps[i];
            sb.Append("### Step ").Append(i + 1).Append(": ").Append(step.Title.Trim()).Append('\n');
            sb.Append(step.Instruction.Trim()).Append('\n');
            if (!string.IsNullOrWhiteSpace(step.ExpectedOutput))
            {
                sb.Append("- **Expected Output:** ").Append(step.ExpectedOutput.Trim()).Append('\n');
            }

            sb.Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(spec.Constraints))
        {
            sb.Append("## Constraints & Guardrails\n");
            sb.Append(spec.Constraints.Trim()).Append("\n\n");
        }

        if (!string.IsNullOrWhiteSpace(spec.AcceptanceCriteria))
        {
            sb.Append("## Definition of Done (Acceptance Criteria)\n");
            sb.Append(spec.AcceptanceCriteria.Trim()).Append('\n');
        }

        return MarkdownNormalizer.NormalizeToLf(sb.ToString());
    }

    public static string CompileSingleStepPrompt(TaskWorkflowSpec spec, TaskWorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(step);

        var singleSpec = spec with { Steps = [step with { IsEnabled = true, Order = 1 }] };
        return CompileFullPrompt(singleSpec);
    }
}
