[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFile((Join-Path $PSScriptRoot 'CodexUsageOverlay.exe'))
$instanceFlags = [Reflection.BindingFlags]'Instance,NonPublic'
$overlayType = $assembly.GetType('CodexUsageOverlay.OverlayForm', $true)
$form = [Activator]::CreateInstance($overlayType)
$settings = $null
$testRoot = Join-Path $PSScriptRoot '.verify-data'

try {
    $capture = $overlayType.GetMethod('CaptureBaseLayout', $instanceFlags)
    $apply = $overlayType.GetMethod('ApplyFontScale', $instanceFlags)
    $compact = $overlayType.GetMethod('SetCompact', $instanceFlags)
    $scaleField = $overlayType.GetField('fontScalePercent', $instanceFlags)
    $expandedField = $overlayType.GetField('expanded', $instanceFlags)
    $secondaryLabelField = $overlayType.GetField('secondaryLabel', $instanceFlags)
    $secondaryBarField = $overlayType.GetField('secondaryBar', $instanceFlags)
    $compactSizeField = $overlayType.GetField('compactBaseClientSize', $instanceFlags)
    $compactLayout = $overlayType.GetMethod('ApplyCompactQuotaLayout', $instanceFlags)

    $null = $capture.Invoke($form, @())
    $initial = $form.ClientSize
    $null = $compactLayout.Invoke($form, [object[]]@($true, $false))
    $singleQuotaCompactWidth = $compactSizeField.GetValue($form).Width
    $null = $compactLayout.Invoke($form, [object[]]@($true, $true))
    $twoQuotaCompactWidth = $compactSizeField.GetValue($form).Width
    $null = $apply.Invoke($form, [object[]]@(160))
    $expanded160 = $form.ClientSize
    $null = $compact.Invoke($form, [object[]]@($true))
    $compact160 = $form.ClientSize

    $expandedPanel = $expandedField.GetValue($form)
    $settingsButtons = @($expandedPanel.Controls | Where-Object { $_.GetType().FullName -eq 'CodexUsageOverlay.SettingsButton' })
    $secondaryLabel = $secondaryLabelField.GetValue($form)
    $secondaryBar = $secondaryBarField.GetValue($form)
    $secondaryGap = $secondaryBar.Top - $secondaryLabel.Bottom

    $settingsType = $assembly.GetType('CodexUsageOverlay.SettingsForm', $true)
    $constructor = $settingsType.GetConstructor([type[]]@([int]))
    $settings = $constructor.Invoke([object[]]@(125))
    $settingsScale = $settingsType.GetProperty('FontScalePercent').GetValue($settings, $null)

    if (Test-Path -LiteralPath $testRoot) {
        $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
        $expectedTestRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.verify-data'))
        if ($resolvedTestRoot -ne $expectedTestRoot) { throw 'Unexpected verification data path.' }
        Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
    }
    $null = New-Item -ItemType Directory -Path $testRoot

    $oldGeneralEvent = [ordered]@{
        timestamp = '2026-08-13T01:18:00Z'
        type = 'event_msg'
        payload = [ordered]@{
            type = 'token_count'
            info = [ordered]@{ last_token_usage = [ordered]@{ total_tokens = 500 }; model_context_window = 1000 }
            rate_limits = [ordered]@{
                limit_id = 'codex'
                primary = [ordered]@{ window_minutes = 10080; used_percent = 31; resets_at = 1787011560 }
                secondary = $null
                plan_type = 'pro'
            }
        }
    }
    $newGeneralEvent = [ordered]@{
        timestamp = '2026-08-13T01:19:00Z'
        type = 'event_msg'
        payload = [ordered]@{
            type = 'token_count'
            info = [ordered]@{ last_token_usage = [ordered]@{ total_tokens = 600 }; model_context_window = 1000 }
            rate_limits = [ordered]@{
                limit_id = 'codex'
                primary = [ordered]@{ window_minutes = 10080; used_percent = 0; resets_at = 1787188740 }
                secondary = $null
                plan_type = 'pro'
            }
        }
    }
    $modelEvent = [ordered]@{
        timestamp = '2026-08-13T01:20:00Z'
        type = 'event_msg'
        payload = [ordered]@{
            type = 'token_count'
            info = [ordered]@{ last_token_usage = [ordered]@{ total_tokens = 742 }; model_context_window = 1000 }
            rate_limits = [ordered]@{
                limit_id = 'codex_bengalfox'
                limit_name = 'GPT-5.3-Codex-Spark'
                primary = [ordered]@{ window_minutes = 10080; used_percent = 0; resets_at = 1787188740 }
                secondary = $null
                plan_type = 'pro'
            }
        }
    }
    $utf8 = [Text.UTF8Encoding]::new($false)
    $oldGeneralPath = Join-Path $testRoot 'old-general-late-write.jsonl'
    $newGeneralPath = Join-Path $testRoot 'new-general.jsonl'
    $modelPath = Join-Path $testRoot 'model.jsonl'
    [IO.File]::WriteAllText($oldGeneralPath, (($oldGeneralEvent | ConvertTo-Json -Compress -Depth 8) + [Environment]::NewLine), $utf8)
    [IO.File]::WriteAllText($newGeneralPath, (($newGeneralEvent | ConvertTo-Json -Compress -Depth 8) + [Environment]::NewLine), $utf8)
    [IO.File]::WriteAllText($modelPath, (($modelEvent | ConvertTo-Json -Compress -Depth 8) + [Environment]::NewLine), $utf8)
    [IO.File]::SetLastWriteTimeUtc($oldGeneralPath, [datetime]'2026-08-13T01:21:00Z')
    [IO.File]::SetLastWriteTimeUtc($newGeneralPath, [datetime]'2026-08-13T01:19:00Z')
    [IO.File]::SetLastWriteTimeUtc($modelPath, [datetime]'2026-08-13T01:20:00Z')

    $usageReaderType = $assembly.GetType('CodexUsageOverlay.UsageReader', $true)
    $readFromRoot = $usageReaderType.GetMethod('ReadLatestFromRoot', [Reflection.BindingFlags]'Static,NonPublic')
    $readArguments = [object[]]::new(1)
    $readArguments[0] = [string]$testRoot
    $snapshot = $readFromRoot.Invoke($null, $readArguments)
    $snapshotType = $snapshot.GetType()
    $selectedContextPercent = [double]$snapshotType.GetField('ContextPercent').GetValue($snapshot)
    $selectedQuotaRemaining = [double]$snapshotType.GetField('PrimaryRemaining').GetValue($snapshot)
    $selectedQuotaEventTime = [datetime]$snapshotType.GetField('QuotaEventTime').GetValue($snapshot)
    $selectedSessionFile = [string]$snapshotType.GetField('SessionFile').GetValue($snapshot)
    $selectedQuotaSource = [string]$snapshotType.GetField('QuotaSource').GetValue($snapshot)

    $liveResponse = [ordered]@{
        id = 2
        result = [ordered]@{
            rateLimits = [ordered]@{
                limitId = 'codex'
                primary = [ordered]@{ usedPercent = 54; windowDurationMins = 10080; resetsAt = 1788144822 }
                secondary = $null
                planType = 'pro'
            }
            rateLimitsByLimitId = [ordered]@{
                codex_bengalfox = [ordered]@{
                    limitId = 'codex_bengalfox'
                    primary = [ordered]@{ usedPercent = 0; windowDurationMins = 300; resetsAt = 1787574209 }
                    secondary = [ordered]@{ usedPercent = 0; windowDurationMins = 10080; resetsAt = 1788161009 }
                    planType = 'pro'
                }
                codex = [ordered]@{
                    limitId = 'codex'
                    primary = [ordered]@{ usedPercent = 2; windowDurationMins = 10080; resetsAt = 1788144822 }
                    secondary = $null
                    planType = 'pro'
                }
            }
        }
    }
    $liveReaderType = $assembly.GetType('CodexUsageOverlay.LiveQuotaReader', $true)
    $parseLive = $liveReaderType.GetMethod('ParseRateLimitResponse', [Reflection.BindingFlags]'Static,NonPublic')
    [string]$liveJson = $liveResponse | ConvertTo-Json -Compress -Depth 10
    $liveArguments = [object[]]::new(1)
    $liveArguments[0] = $liveJson
    $liveSnapshot = $parseLive.Invoke($null, $liveArguments)
    $liveSnapshotType = $liveSnapshot.GetType()
    $livePrimaryRemaining = [double]$liveSnapshotType.GetField('PrimaryRemaining').GetValue($liveSnapshot)
    $livePrimaryLabel = [string]$liveSnapshotType.GetField('PrimaryLabel').GetValue($liveSnapshot)
    $liveSecondaryAvailable = [bool]$liveSnapshotType.GetField('SecondaryAvailable').GetValue($liveSnapshot)

    $result = [ordered]@{
        SettingsButtonCount = $settingsButtons.Count
        SecondaryLabelBarGap = $secondaryGap
        SingleQuotaCompactWidth = $singleQuotaCompactWidth
        TwoQuotaCompactWidth = $twoQuotaCompactWidth
        InitialSize = $initial.ToString()
        ExpandedAt160 = $expanded160.ToString()
        CompactAt160 = $compact160.ToString()
        AppliedScale = $scaleField.GetValue($form)
        SettingsInitialScale = $settingsScale
        SelectedContextPercent = $selectedContextPercent
        SelectedQuotaRemaining = $selectedQuotaRemaining
        SelectedQuotaEventTime = $selectedQuotaEventTime.ToString('yyyy-MM-dd HH:mm:ss')
        SelectedSessionFile = $selectedSessionFile
        SelectedQuotaSource = $selectedQuotaSource
        LivePrimaryRemaining = $livePrimaryRemaining
        LivePrimaryLabel = $livePrimaryLabel
        LiveSecondaryAvailable = $liveSecondaryAvailable
    }

    if ($result.SettingsButtonCount -ne 1) { throw 'Settings button verification failed.' }
    if ($result.SecondaryLabelBarGap -lt 6) { throw 'Quota label and progress bar are too close.' }
    if ($result.SingleQuotaCompactWidth -ge $result.TwoQuotaCompactWidth) { throw 'Compact quota layout did not collapse.' }
    if ($result.AppliedScale -ne 160) { throw 'Font scale verification failed.' }
    if ($result.SettingsInitialScale -ne 125) { throw 'Settings dialog verification failed.' }
    if ($expanded160.Width -le $initial.Width -or $expanded160.Height -le $initial.Height) { throw 'Expanded layout did not scale.' }
    if ($result.SelectedContextPercent -ne 74.2) { throw 'Latest-session context selection failed.' }
    if ($result.SelectedQuotaRemaining -ne 100.0) { throw 'Newest general Codex quota selection failed.' }
    $expectedQuotaUtc = [DateTimeOffset]::Parse('2026-08-13T01:19:00Z').UtcDateTime
    if ($selectedQuotaEventTime.ToUniversalTime().Ticks -ne $expectedQuotaUtc.Ticks) { throw ('Quota event timestamp selection failed: {0:o}' -f $selectedQuotaEventTime) }
    if ($result.SelectedSessionFile -ne 'model.jsonl') { throw 'Latest-session source selection failed.' }
    if ($result.SelectedQuotaSource -ne 'Session fallback') { throw 'Session fallback source label failed.' }
    if ($result.LivePrimaryRemaining -ne 98.0) { throw 'Live general Codex quota parsing failed.' }
    if ($result.LivePrimaryLabel -ne '7-day quota') { throw 'Live quota window label failed.' }
    if ($result.LiveSecondaryAvailable) { throw 'Missing live quota window should stay hidden.' }

    [pscustomobject]$result
}
finally {
    if ($null -ne $settings) { $settings.Dispose() }
    $form.Dispose()
    if (Test-Path -LiteralPath $testRoot) {
        $resolvedTestRoot = [IO.Path]::GetFullPath($testRoot)
        $expectedTestRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.verify-data'))
        if ($resolvedTestRoot -eq $expectedTestRoot) { Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force }
    }
}
