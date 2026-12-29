using System.Text.Json;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Domain.Rules;

public static class JsonAstEvaluator
{
    public static Result<bool, AppError> Evaluate(string ifExprJson, ProjectConfig config)
    {
        if (string.IsNullOrWhiteSpace(ifExprJson))
        {
            return Result<bool, AppError>.Ok(true);
        }

        try
        {
            using var doc = JsonDocument.Parse(ifExprJson);
            var lookup = config.ToLookupDictionary();
            return EvaluateNode(doc.RootElement, lookup);
        }
        catch (JsonException ex)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Invalid if_expr_json: {ex.Message}"));
        }
    }

    private static Result<bool, AppError> EvaluateNode(JsonElement element, IReadOnlyDictionary<string, string> lookup)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "AST expression node must be a JSON object."));
        }

        // Empty object {} represents an unconditional (always-true) rule
        using (var enumerator = element.EnumerateObject())
        {
            if (!enumerator.MoveNext())
            {
                return Result<bool, AppError>.Ok(true);
            }
        }

        // Form A (docs/01): { "all": [...] } / { "and": [...] } / { "any": [...] } / { "or": [...] } / { "not": {...} }
        if (TryGetPropertyIgnoreCase(element, "all", out var allArr) ||
            TryGetPropertyIgnoreCase(element, "and", out allArr))
        {
            return EvaluateAll(allArr, lookup);
        }

        if (TryGetPropertyIgnoreCase(element, "any", out var anyArr) ||
            TryGetPropertyIgnoreCase(element, "or", out anyArr))
        {
            return EvaluateAny(anyArr, lookup);
        }

        if (TryGetPropertyIgnoreCase(element, "not", out var notNode))
        {
            var inner = EvaluateNode(notNode, lookup);
            return inner.IsFailure ? inner : Result<bool, AppError>.Ok(!inner.Value);
        }

        // Form B (DatabaseSeeder): { "op": "all"|"and"|"any"|"or"|"not", "conditions": [...] } or leaf { "op": "eq", "field": "...", "value": ... }
        if (!TryGetPropertyIgnoreCase(element, "op", out var opElem) || opElem.ValueKind != JsonValueKind.String)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "AST node missing 'op' or logical combinator."));
        }

        var op = opElem.GetString()!.Trim().ToLowerInvariant();
        if (op is "all" or "and")
        {
            if (!TryGetPropertyIgnoreCase(element, "conditions", out var conds))
            {
                return Result<bool, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Combinator '{op}' requires 'conditions' array."));
            }

            return EvaluateAll(conds, lookup);
        }

        if (op is "any" or "or")
        {
            if (!TryGetPropertyIgnoreCase(element, "conditions", out var conds))
            {
                return Result<bool, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Combinator '{op}' requires 'conditions' array."));
            }

            return EvaluateAny(conds, lookup);
        }

        if (op == "not")
        {
            if (TryGetPropertyIgnoreCase(element, "condition", out var singleCond))
            {
                var inner = EvaluateNode(singleCond, lookup);
                return inner.IsFailure ? inner : Result<bool, AppError>.Ok(!inner.Value);
            }

            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Combinator 'not' requires 'condition' object."));
        }

        // Leaf operator
        if (!TryGetPropertyIgnoreCase(element, "field", out var fieldElem) || fieldElem.ValueKind != JsonValueKind.String)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Leaf operator '{op}' requires 'field'."));
        }

        var fieldName = fieldElem.GetString()!;
        var hasField = lookup.TryGetValue(fieldName, out var actualValue) && !string.IsNullOrEmpty(actualValue);

        if (op == "exists")
        {
            var expectedExists = !TryGetPropertyIgnoreCase(element, "value", out var exVal) ||
                                 exVal.ValueKind != JsonValueKind.False;
            return Result<bool, AppError>.Ok(hasField == expectedExists);
        }

        if (!TryGetPropertyIgnoreCase(element, "value", out var valueElem))
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Leaf operator '{op}' requires 'value'."));
        }

        return op switch
        {
            "eq" or "==" => Result<bool, AppError>.Ok(
                hasField && string.Equals(actualValue, ElementToString(valueElem), StringComparison.OrdinalIgnoreCase)),
            "neq" or "!=" => Result<bool, AppError>.Ok(
                !hasField || !string.Equals(actualValue, ElementToString(valueElem), StringComparison.OrdinalIgnoreCase)),
            "in" => EvaluateIn(hasField ? actualValue : null, valueElem, negate: false),
            "not_in" => EvaluateIn(hasField ? actualValue : null, valueElem, negate: true),
            "contains" => Result<bool, AppError>.Ok(
                hasField && actualValue!.Contains(ElementToString(valueElem), StringComparison.OrdinalIgnoreCase)),
            "semver_lt" => EvaluateSemVerLt(hasField ? actualValue : null, ElementToString(valueElem)),
            _ => Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Unsupported AST operator '{op}'."))
        };
    }

    private static Result<bool, AppError> EvaluateAll(JsonElement arrayElem, IReadOnlyDictionary<string, string> lookup)
    {
        if (arrayElem.ValueKind != JsonValueKind.Array)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "'all'/'and' must be an array."));
        }

        foreach (var child in arrayElem.EnumerateArray())
        {
            var res = EvaluateNode(child, lookup);
            if (res.IsFailure)
            {
                return res;
            }

            if (!res.Value)
            {
                return Result<bool, AppError>.Ok(false);
            }
        }

        return Result<bool, AppError>.Ok(true);
    }

    private static Result<bool, AppError> EvaluateAny(JsonElement arrayElem, IReadOnlyDictionary<string, string> lookup)
    {
        if (arrayElem.ValueKind != JsonValueKind.Array)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "'any'/'or' must be an array."));
        }

        foreach (var child in arrayElem.EnumerateArray())
        {
            var res = EvaluateNode(child, lookup);
            if (res.IsFailure)
            {
                return res;
            }

            if (res.Value)
            {
                return Result<bool, AppError>.Ok(true);
            }
        }

        return Result<bool, AppError>.Ok(false);
    }

    private static Result<bool, AppError> EvaluateIn(string? actualValue, JsonElement valueElem, bool negate)
    {
        if (valueElem.ValueKind != JsonValueKind.Array)
        {
            return Result<bool, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "'in'/'not_in' requires an array value."));
        }

        var found = false;
        if (actualValue is not null)
        {
            foreach (var item in valueElem.EnumerateArray())
            {
                if (string.Equals(actualValue, ElementToString(item), StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
        }

        return Result<bool, AppError>.Ok(negate ? !found : found);
    }

    private static Result<bool, AppError> EvaluateSemVerLt(string? actualValue, string targetVersion)
    {
        if (string.IsNullOrWhiteSpace(actualValue) ||
            !SemVer.TryParse(actualValue, out var left) ||
            !SemVer.TryParse(targetVersion, out var right))
        {
            return Result<bool, AppError>.Ok(false);
        }

        return Result<bool, AppError>.Ok(left < right);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string propertyName, out JsonElement value)
    {
        if (obj.TryGetProperty(propertyName, out value))
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string ElementToString(JsonElement elem) =>
        elem.ValueKind == JsonValueKind.String ? elem.GetString() ?? string.Empty : elem.ToString();
}
