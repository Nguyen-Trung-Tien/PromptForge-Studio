# PromptForge Studio - XAML Semantic Tokens, Emoji & Hardcoded UI Text Gate
# Enforces 0 hardcoded HEX colors, 0 Emoji, and 0 hardcoded UI text in XAML outside Themes/SemanticTokens.xaml
param(
    [string]$AppPath = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($AppPath)) {
    $AppPath = Join-Path $repoRoot "src\PromptForge.App"
}

Write-Host "[xaml-gate] Auditing XAML files in $AppPath..." -ForegroundColor Cyan

$xamlFiles = Get-ChildItem -Path $AppPath -Recurse -Filter "*.xaml" |
    Where-Object {
        $_.FullName -notmatch '\\(bin|obj)\\' -and
        $_.FullName -notmatch 'Themes\\SemanticTokens\.xaml$' -and
        $_.FullName -notmatch 'App\.xaml$'
    }

$violations = New-Object System.Collections.Generic.List[string]

# 1. Hardcoded HEX colors (#RRGGBB or #AARRGGBB)
$hexRegex = [regex]'#[0-9A-Fa-f]{6,8}\b'

# 2. Emoji Unicode ranges (surrogate pairs U+1F000..U+1FFFF, Dingbats U+2700..U+27BF, Misc Symbols U+2600..U+26FF)
$emojiRegex = [regex]'(\uD83C[\uDC00-\uDFFF]|\uD83D[\uDC00-\uDFFF]|\uD83E[\uDC00-\uDFFF]|[\u2600-\u27BF])'

# 3. Hardcoded UI text attributes (must bind via {Binding ...}, {x:Bind ...}, {StaticResource ...}, {ThemeResource ...})
$textAttrRegex = [regex]'(?<attr>\b(?:Text|Content|Header|PlaceholderText|Title|ToolTipService\.ToolTip))="(?<val>[^"]*)"'

foreach ($file in $xamlFiles) {
    $lines = Get-Content -Path $file.FullName -Encoding UTF8
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $lineNum = $i + 1
        $line = $lines[$i]
        $trimmed = $line.Trim()
        if ($trimmed.StartsWith("<!--")) { continue }

        if ($hexRegex.IsMatch($line)) {
            $violations.Add("$($file.Name):$lineNum [HEX] Hardcoded HEX color: $trimmed")
        }

        if ($emojiRegex.IsMatch($line)) {
            $violations.Add("$($file.Name):$lineNum [EMOJI] Emoji character detected: $trimmed")
        }

        foreach ($m in $textAttrRegex.Matches($line)) {
            $attr = $m.Groups['attr'].Value
            $val = $m.Groups['val'].Value.Trim()
            if ([string]::IsNullOrWhiteSpace($val)) { continue }
            if ($val.StartsWith("{")) { continue }
            # Allow pure punctuation/separators or numeric symbols (e.g. "/", ":", "-", "0", "%")
            if ($val -match '^[\d\.\-/:%\+\(\)\[\]\|•·\s]+$') { continue }
            # Allow x:Class / FontIcon Glyph (not matched by attr list) or single symbol
            $violations.Add("$($file.Name):$lineNum [TEXT] Hardcoded $attr=`"$val`" (must bind via Loc/x:Bind/Resource)")
        }
    }
}

if ($violations.Count -gt 0) {
    Write-Host "[FAIL] XAML token gate found $($violations.Count) violation(s):" -ForegroundColor Red
    foreach ($v in $violations) {
        Write-Host "  - $v" -ForegroundColor Red
    }
    exit 1
}

Write-Host "[OK]   XAML token gate passed: 0 HEX, 0 Emoji, 0 hardcoded UI strings across $($xamlFiles.Count) file(s)." -ForegroundColor Green
exit 0
