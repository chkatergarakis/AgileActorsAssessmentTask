# Appends the most recent user question + Claude answer to a daily markdown log.
# Invoked by the Stop hook. Reads hook JSON (with transcript_path) from stdin.
# Fails silently (exit 0) so it never blocks the session.

$ErrorActionPreference = 'Stop'
try {
    $raw = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($raw)) { exit 0 }
    $hook = $raw | ConvertFrom-Json

    $transcript = $hook.transcript_path
    if ([string]::IsNullOrWhiteSpace($transcript) -or -not (Test-Path $transcript)) { exit 0 }

    # Project root = two levels up from this script (.claude/scripts -> root)
    $root    = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
    $logDir  = Join-Path $root 'conversation-logs'
    $stateFile = Join-Path $PSScriptRoot '.last-logged'

    # Parse the JSONL transcript into entries.
    $entries = @()
    foreach ($line in Get-Content -LiteralPath $transcript) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $entries += ($line | ConvertFrom-Json) } catch { }
    }
    if ($entries.Count -eq 0) { exit 0 }

    # Helper: flatten a message's content to plain text.
    function Get-Text($content) {
        if ($null -eq $content) { return $null }
        if ($content -is [string]) { return $content }
        $parts = @()
        foreach ($block in $content) {
            if ($block.type -eq 'text' -and $block.text) { $parts += $block.text }
        }
        if ($parts.Count -gt 0) { return ($parts -join "`n") }
        return $null
    }

    # Is this user entry a genuine typed prompt (not a tool result)?
    function Is-RealUserPrompt($entry) {
        if ($entry.type -ne 'user') { return $false }
        $c = $entry.message.content
        if ($c -is [string]) { return $true }
        foreach ($block in $c) {
            if ($block.type -eq 'tool_result') { return $false }
        }
        return ($null -ne (Get-Text $c))
    }

    # Find the last assistant message that produced text.
    $lastAssistantIdx = -1
    for ($i = $entries.Count - 1; $i -ge 0; $i--) {
        if ($entries[$i].type -eq 'assistant' -and (Get-Text $entries[$i].message.content)) {
            $lastAssistantIdx = $i; break
        }
    }
    if ($lastAssistantIdx -lt 0) { exit 0 }
    $assistant = $entries[$lastAssistantIdx]

    # Dedup: skip if we already logged this assistant turn.
    $marker = $assistant.uuid
    if (-not $marker) { $marker = $assistant.timestamp }
    if ((Test-Path $stateFile) -and ((Get-Content -LiteralPath $stateFile -Raw).Trim() -eq $marker)) { exit 0 }

    # Find the nearest real user prompt before that assistant message.
    $question = $null
    for ($i = $lastAssistantIdx - 1; $i -ge 0; $i--) {
        if (Is-RealUserPrompt $entries[$i]) { $question = (Get-Text $entries[$i].message.content); break }
    }
    if ([string]::IsNullOrWhiteSpace($question)) { exit 0 }

    $answer = Get-Text $assistant.message.content

    # Strip any injected <system-reminder>...</system-reminder> noise from the question.
    $question = [regex]::Replace($question, '(?s)<system-reminder>.*?</system-reminder>', '').Trim()
    if ([string]::IsNullOrWhiteSpace($question)) { exit 0 }

    # Build and append the log entry.
    if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
    $date    = Get-Date -Format 'yyyy-MM-dd'
    $time    = Get-Date -Format 'HH:mm'
    $logFile = Join-Path $logDir "$date.md"

    $title = ($question -split "`n")[0]
    if ($title.Length -gt 72) { $title = $title.Substring(0, 72) + '...' }

    $sb = New-Object System.Text.StringBuilder
    if (-not (Test-Path $logFile)) {
        [void]$sb.AppendLine("# Conversation Log - $date")
        [void]$sb.AppendLine()
    }
    [void]$sb.AppendLine("## [$time] $title")
    [void]$sb.AppendLine()
    [void]$sb.AppendLine("**Q:** $question")
    [void]$sb.AppendLine()
    [void]$sb.AppendLine("**A:** $answer")
    [void]$sb.AppendLine()
    [void]$sb.AppendLine('---')
    [void]$sb.AppendLine()

    Add-Content -LiteralPath $logFile -Value $sb.ToString() -Encoding UTF8
    Set-Content -LiteralPath $stateFile -Value $marker -Encoding UTF8 -NoNewline
}
catch { }
exit 0
