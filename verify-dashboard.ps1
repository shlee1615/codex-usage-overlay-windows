# Invoked by verify.ps1 with the assembly and synthetic Codex fixtures.
$reportType = $assembly.GetType('CodexUsageOverlay.Report', $true)
$dashboardType = $assembly.GetType('CodexUsageOverlay.Dashboard', $true)
$ctxParser = $assembly.GetType('CodexUsageOverlay.ContextBridge', $true).GetMethod('Parse', [Reflection.BindingFlags]'Static,NonPublic')
$now = [datetime]::UtcNow
$next = $now.AddDays(2).ToString('o')
$old = $now.AddDays(-1).ToString('o')

$claude = $reportType::Claude(@"
{"type":"system","subtype":"init"}
{"type":"assistant","usage_report":{"rate_limits":{"limits":[{"kind":"session","percent":0,"resets_at":null},{"kind":"weekly_all","percent":54,"resets_at":"$next"},{"kind":"weekly_scoped","scope":{"model":{"display_name":"Fable"}},"percent":65,"resets_at":"$next"},{"kind":"weekly_all","percent":null},{"kind":"session","percent":120}]}}}
{"type":"result","num_turns":0}
"@)
if ($claude.Quotas.Count -ne 3 -or $claude.Quotas[0].Left -ne 100 -or $claude.Quotas[1].Left -ne 46 -or
    $claude.Quotas[2].Scope -ne 'Fable' -or $claude.Quotas[2].Left -ne 35 -or $claude.Context) {
    throw 'Claude usage rows mixed or incorrectly converted.'
}
$tab = [char]9
$agy = $reportType::Antigravity(@"
Gemini Models$($tab)Weekly Limit Remaining$($tab)62.5%$tab$next
Gemini Models$($tab)Five Hour Limit Remaining$($tab)100%$tab$next
Claude and GPT models$($tab)Weekly Limit Remaining$($tab)0%$($tab)1970-01-01T00:00:00Z
Claude and GPT models$($tab)Five Hour Limit Remaining$($tab)12%$tab$next
Other Models$($tab)Weekly Limit Remaining$($tab)30%$tab$old
Gemini Models$($tab)Weekly Limit Remaining$($tab)N/A$tab$next
Gemini Models$($tab)Weekly Limit Used$($tab)38%$tab$next
"@)
if (@($agy.ValidQuotas($now)).Count -ne 4 -or $agy.Quotas[0].Left -ne 62.5 -or $agy.Quotas[2].Left -ne 0 -or
    $agy.Quotas[2].Scope -ne 'Claude / GPT' -or $null -ne $agy.Quotas[2].ResetUtc -or
    $agy.Quotas[0].ResetUtc -ne $now.AddDays(2)) { throw 'Antigravity quota grouping, expiry or time conversion failed.' }

$context = '{"context_window":{"current_usage":{"input_tokens":40},"context_window_size":100,"used_percentage":40.5}}'
if ($ctxParser.Invoke($null,@($context)) -ne 40.5 -or
    $null -ne $ctxParser.Invoke($null,@($context.Replace('"input_tokens":40', '"input_tokens":0'))) -or
    $null -ne $ctxParser.Invoke($null,@($context.Replace('{"input_tokens":40}', 'null'))) -or
    $null -ne $ctxParser.Invoke($null,@($context.Replace('40.5', 'null')))) {
    throw 'Missing or cleared context must not look like a measured 0%.'
}
$sample = [string](Join-Path $testRoot 'claude.ctx')
$writer = $ctxParser.DeclaringType.GetMethod('WriteSample', [Reflection.BindingFlags]'Static,NonPublic')
$reader = $ctxParser.DeclaringType.GetMethod('ReadSample', [Reflection.BindingFlags]'Static,NonPublic')
$writer.Invoke($null,@($sample,40.5))
$seen = [IO.File]::GetLastWriteTimeUtc($sample)
if ([IO.File]::ReadAllText($sample) -ne '40.5' -or
    $reader.Invoke($null,@($sample,$seen)).Used -ne 40.5 -or
    $null -ne $reader.Invoke($null,@($sample,$seen.AddMinutes(15)))) {
    throw 'Context persistence or expiry failed.'
}
$writer.Invoke($null,@($sample,$null))
if ((Get-Item -LiteralPath $sample).Length -ne 0) { throw 'Context not cleared.' }
$idCheck = $liveReaderType.GetMethod('IsInitializeResponse',[Reflection.BindingFlags]'Static,NonPublic')
if ($idCheck.Invoke($null,@('{"id":10,"result":{}}')) -or !$idCheck.Invoke($null,@('{"result":{}, "id": 1}'))) {
    throw 'A quota response was mistaken for initialization.'
}
$empty = $parseLive.Invoke($null,@('{"result":{"rateLimits":{"primary":{},"secondary":null}}}'))
if ($empty.PrimaryAvailable -or $empty.SecondaryAvailable) { throw 'Empty quota shown as available.' }

$snapshot.QuotaSource = 'Live Codex'
$snapshot.QuotaEventTime = $now.ToLocalTime()
$snapshot.PrimaryReset = $now.AddDays(6)
$snapshot.PrimaryRemaining = 82
$snapshot.ContextText = '191.8K / 258.4K'
$codex = $reportType::FromCodex($snapshot)
$reports = [Array]::CreateInstance($reportType, 3)
$reports[0] = $codex
$reports[1] = $claude
$reports[2] = $agy
$modeType = $assembly.GetType('CodexUsageOverlay.DisplayMode', $true)
$fields = $assembly.GetType('CodexUsageOverlay.Fields', $true)
$one = [Array]::CreateInstance($reportType, 1)
$one[0] = $codex
$single = $dashboardType::Arrange($one, $modeType::Compact, $now)
if (($single.Marks.Text -join ' ') -match '5h' -or $single.Height -ne $dashboardType::Header -or $single.Width -ge $dashboardType::Arrange($reports, $modeType::Compact, $now).Width) {
    throw 'Compact mode reserved space for an unreported quota.'
}
$strip = $dashboardType::Arrange($reports, $modeType::Minimal, $now)
$labels = $strip.Marks.Text
if ($strip.Height -ne $dashboardType::Header -or ($labels -join ' ') -match 'CTX|5h|Fable|74.2%|35%|100%' -or
    '82%' -notin $labels -or '46%' -notin $labels -or 'G 62.5%' -notin $labels -or 'C/G 0%' -notin $labels) {
    throw 'Minimal mode mixed model-specific, context or window data.'
}
$agy.Quotas[2].Left = 62.5
if (@($dashboardType::Arrange($reports, $modeType::Minimal, $now).Marks.Text | Where-Object { $_ -eq '62.5%' }).Count -ne 1) {
    throw 'Equal Google quotas should show once.'
}
$agy.Quotas[2].Left = 0
$claude.Quotas[1].ResetUtc = $now.AddDays(-1)
$labels = $dashboardType::Arrange($reports, $modeType::Minimal, $now).Marks.Text
if ('35%' -in $labels -or '46%' -in $labels -or '100%' -in $labels -or ([string][char]0x2014) -notin $labels) {
    throw 'Missing weekly total must not be inferred from other quotas.'
}
$claude.Quotas[1].ResetUtc = $now.AddDays(2)
foreach ($r in $claude,$agy) {
    $pct = if ($r.Provider -eq 'Claude') { 27.1 } else { 14.2 }
    $value = $ctxParser.Invoke($null, @($context.Replace('40.5', $pct.ToString([Globalization.CultureInfo]::InvariantCulture))))
    $file = [string](Join-Path $testRoot ($r.Provider.ToLowerInvariant()+'.ctx'))
    $writer.Invoke($null, @($file, $value))
    $r.Context = $reader.Invoke($null, @($file,[IO.File]::GetLastWriteTimeUtc($file)))
}

$prefsType = $assembly.GetType('CodexUsageOverlay.Preferences', $true)
$prefs = (New-Object System.Web.Script.Serialization.JavaScriptSerializer).Deserialize(
    '{"fontScalePercent":135,"left":40,"top":20,"compact":true}', $prefsType)
if (!$prefs.claude -or !$prefs.antigravity -or !$prefs.compact -or $prefs.left -ne 40 -or $prefs.minimal -or
    $prefs.language -ne 'auto' -or $prefs.transparencyPercent -ne 0) { throw 'Preference migration failed.' }
if ($prefsType::OpacityFor(-20) -ne 1 -or $prefsType::OpacityFor(20) -ne 0.8 -or $prefsType::OpacityFor(120) -ne 0.25) { throw 'Opacity clamping failed.' }
$settings = [Activator]::CreateInstance($assembly.GetType('CodexUsageOverlay.SettingsForm'), @($prefs))
if ($settings.GetType().GetField('scale', $instanceFlags).GetValue($settings).Value -ne 135) { throw 'Settings scale failed.' }
$slider = $settings.GetType().GetField('slider', $instanceFlags).GetValue($settings)
$numeric = $settings.GetType().GetField('transparency', $instanceFlags).GetValue($settings)
$slider.Value = 21
if ($numeric.Value -ne 21) { throw 'Slider not linked.' }
$numeric.Value = 50
if ($slider.Value -ne 50 -or $prefs.transparencyPercent -ne 0) { throw 'Preview changed preferences without saving.' }

function Save-Preview($window, $name) {
    if (!$PreviewDirectory) { return }
    $null = $window.Handle
    foreach ($control in $window.Controls) { $null = $control.Handle }
    $bmp = [Drawing.Bitmap]::new($window.Width, $window.Height)
    try {
        $window.DrawToBitmap($bmp, [Drawing.Rectangle]::new([Drawing.Point]::Empty, $bmp.Size))
        # WM_PRINT draws some child controls behind their siblings on hidden forms.
        if ($name -ne 'settings') {
            foreach ($button in $window.Controls) {
                if ($button -is [Windows.Forms.Button]) { $button.DrawToBitmap($bmp, $button.Bounds) }
            }
        }
        $bmp.Save((Join-Path $PreviewDirectory "$name.png"), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $bmp.Dispose() }
}

$present = $overlayType.GetMethod('Present', $instanceFlags)
$view = $overlayType.GetField('view', $instanceFlags).GetValue($form)
$scroll = $overlayType.GetField('scroll', $instanceFlags).GetValue($form)
$rectMethod = $view.GetType().GetMethod('ScaleBounds', $instanceFlags)
$fontMethod = $view.GetType().GetMethod('FontFor', $instanceFlags)
# WinForms limits top-level windows to the real desktop even on a headless
# runner. Pass the working area as the app does, so tall views can scroll.
$display = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
Write-Host "Verifying dashboard on $display"
function Get-ReachableBounds($layout) {
    $canvas = $rectMethod.Invoke($view, @([Drawing.Rectangle]::new(0,0,$layout.Width,$layout.Height)))
    $viewport = $view.ClientRectangle
    if (!$form.ClientRectangle.Contains($view.Bounds) -or $canvas.Width -ne $viewport.Width) {
        throw "Clipped viewport: $($view.Bounds) in $($form.ClientRectangle)"
    }
    foreach ($button in $form.Controls) {
        if ($button -is [Windows.Forms.Button] -and !$viewport.Contains($button.Bounds)) {
            throw "Offscreen button: $($button.AccessibleName)"
        }
    }
    if ($canvas.Height -gt $viewport.Height) {
        $travel = $scroll.Maximum - $scroll.LargeChange + 1
        if (!$form.ClientRectangle.Contains($scroll.Bounds) -or $scroll.Left -ne $viewport.Right -or
            $viewport.Height + $travel -ne $canvas.Height) { throw 'Unreachable scroll content.' }
        $scroll.Value = $travel
        if ($view.GetType().GetField('OffsetY', $instanceFlags).GetValue($view) -ne $travel) {
            throw 'Scroll did not reach the last row.'
        }
        $scroll.Value = 0
    }
    return $canvas
}
$savedCulture = [Threading.Thread]::CurrentThread.CurrentUICulture
$exitType = $assembly.GetType('CodexUsageOverlay.ExitPrompt', $true)
try {
    foreach ($language in 'en-US','zh-TW') {
        $system = if ($language -eq 'en-US') { 'zh-TW' } else { 'en-US' }
        [Threading.Thread]::CurrentThread.CurrentUICulture = [Globalization.CultureInfo]::GetCultureInfo($system)
        $fields::Language = 'auto'
        if ($fields::T('en-US','zh-TW') -ne $system) { throw 'System language not followed.' }
        $fields::Language = if ($language -eq 'en-US') { 'en' } else { 'zh-TW' }
        if ($fields::T('en-US','zh-TW') -ne $language) { throw 'Language override ignored.' }
        foreach ($factor in 1.0, 1.65, 2.4) {
            $prompt = [Activator]::CreateInstance($exitType, @([single]$factor, [Drawing.Rectangle]::new(0,0,800,600)))
            try {
                $cancel = $prompt.CancelButton
                $exit = @($prompt.Controls | Where-Object { $_ -is [Windows.Forms.Button] -and
                    $_.DialogResult -eq [Windows.Forms.DialogResult]::OK })
                if ($exit.Count -ne 1 -or $cancel.DialogResult -ne [Windows.Forms.DialogResult]::Cancel -or
                    $prompt.AcceptButton -ne $cancel -or $prompt.ActiveControl -ne $cancel) {
                    throw 'Exit must be explicit; Enter and Escape should default to Cancel.'
                }
                if ($exit[0].Bounds.IntersectsWith($cancel.Bounds)) { throw 'Overlapping exit buttons.' }
                if (($language -eq 'en-US') -ne ($prompt.Text -eq 'Confirm exit' -and
                    $cancel.Text -eq 'Cancel' -and $exit[0].Text -eq 'Exit')) { throw 'Exit prompt language mismatch.' }
                foreach ($c in $prompt.Controls) {
                    if (!$prompt.ClientRectangle.Contains($c.Bounds)) { throw "Offscreen exit control: $($c.Text)" }
                    $size = [Windows.Forms.TextRenderer]::MeasureText($c.Text, $c.Font)
                    if ($size.Width -gt $c.Width -or $size.Height -gt $c.Height) { throw "Clipped exit text: $($c.Text)" }
                }
            } finally { $prompt.Dispose() }
        }
        $reports[0] = $reportType::FromCodex($snapshot)
        $settings.Dispose()
        $settings = [Activator]::CreateInstance($assembly.GetType('CodexUsageOverlay.SettingsForm'), @($prefs))
        $fit = $settings.GetType().GetMethod('Fit', $instanceFlags)
        $null = $settings.Handle
        foreach ($c in $settings.Controls) { $null = $c.Handle }
        foreach ($factor in 1.0, 1.6, 2.025, 1.35, 1.35) {
            $fit.Invoke($settings,@([single]$factor,$display))
            foreach ($c in $settings.Controls) {
                $null = $c.Font.GetHeight([single]96)
                if (!$settings.ClientRectangle.Contains($c.Bounds)) { throw "Offscreen setting: $($c.Text)" }
                foreach ($other in $settings.Controls) {
                    if ($other -ne $c -and $c.Bounds.IntersectsWith($other.Bounds)) {
                        throw "Overlapping settings: $($c.Text) ($($c.Bounds)) and $($other.Text) ($($other.Bounds))"
                    }
                }
            }
        }
        foreach ($mode in [Enum]::GetValues($modeType)) {
            foreach ($factor in 0.75, 1.0, 1.35, 1.6, 2.025) {
                $null = $present.Invoke($form, @($reports, $mode, [single]$factor, $display))
                $layout = $view.GetType().GetField('View', $instanceFlags).GetValue($view)
                $canvas = Get-ReachableBounds $layout
                $marks = $layout.Marks
                if ($mode -ne $modeType::Minimal) {
                    foreach ($provider in 'Claude','Antigravity') {
                        $expected = if ($provider -eq 'Claude') {'27.1%'} else {'14.2%'}
                        if (!($marks | Where-Object { $_.Text -like "*$expected*" -and $_.Tip -like "$provider*" })) {
                            throw "CTX missing for $provider in $mode"
                        }
                    }
                }
                $textRects = New-Object 'System.Collections.Generic.List[System.Drawing.Rectangle]'
                foreach ($mark in $marks) {
                    $rect = $rectMethod.Invoke($view,@($mark.Bounds))
                    $bounds = if ($mark.Bounds.Top -lt $dashboardType::Header) { $view.ClientRectangle } else { $canvas }
                    if (!$bounds.Contains($rect)) { throw "Offscreen content ($mode, $language, $factor): $rect in $bounds" }
                    if ($mark.Text) {
                        $face = $fontMethod.Invoke($view,@($mark))
                        $measure = [Windows.Forms.TextRenderer]::MeasureText($mark.Text, $face, [Drawing.Size]::Empty,
                            [Windows.Forms.TextFormatFlags]'NoPrefix,NoPadding,SingleLine')
                        if ($measure.Height -gt $rect.Height -or $measure.Width -gt $rect.Width) {
                            throw ("Clipped label ({0}x, {1}): {2} in {3}, needs {4}" -f $factor,$language,$mark.Text,$rect.Size,$measure)
                        }
                        foreach ($labelRect in $textRects) {
                            if ($rect.IntersectsWith($labelRect)) { throw "Overlapping label: $($mark.Text)" }
                        }
                        $textRects.Add($rect)
                    } elseif ($mark.Bounds.Height -eq 5) {
                        foreach ($labelRect in $textRects) {
                            if ($rect.IntersectsWith($labelRect)) { throw 'Progress bar covers label.' }
                        }
                    }
                }
                if ($factor -eq 1.35) {
                    $name = if ($mode -eq $modeType::Full) { 'expanded' } else { $mode.ToString().ToLowerInvariant() }
                    if ($language -eq 'en-US') { $name += '-en' }
                    Save-Preview $form $name
                }
            }
        }
    }
    $small = [Drawing.Rectangle]::new(-800,0,800,600)
    $null = $present.Invoke($form, @($reports, $modeType::Full, [single]2.4, $small))
    if (!$small.Contains($form.Bounds) -or $scroll.Maximum -lt $scroll.LargeChange) { throw 'Low resolution scroll/fit failed.' }
    $null = Get-ReachableBounds ($view.GetType().GetField('View', $instanceFlags).GetValue($view))
    $null = $present.Invoke($form, @($reports, $modeType::Minimal, [single]2.4, $small))
    if (!$small.Contains($form.Bounds) -or $form.Height -gt [math]::Ceiling(34 * 2.4)) { throw 'Minimal strip outside display.' }
    Save-Preview $settings 'settings'

    # Exercise the real relocation path without starting any query or saving user settings.
    $overlayType.GetField('config', $instanceFlags).SetValue($form, $prefs)
    $overlayType.GetField('scale', $instanceFlags).SetValue($form, 160)
    $overlayType.GetMethod('ConfigureSources', $instanceFlags).Invoke($form, $null)
    $sources = $overlayType.GetField('sources', $instanceFlags).GetValue($form)
    foreach ($source in $sources) {
        $sampleReport = $reports | Where-Object { $_.Provider -eq $source.Name }
        $source.GetType().GetProperty('Latest').SetValue($source, $sampleReport, $null)
    }
    $recall = $overlayType.GetMethod('MoveForRecall', $instanceFlags)
    $checkLayout = $overlayType.GetMethod('CheckLayout', $instanceFlags)
    $restorePosition = $overlayType.GetMethod('RestorePosition', $instanceFlags)
    $fits = $assembly.GetType('CodexUsageOverlay.WindowRecovery').GetMethod('RegionFits', [Reflection.BindingFlags]'Static,NonPublic')
    if (!$form.ShowInTaskbar) { throw 'Default window must be discoverable from the taskbar.' }
    $primary = [Drawing.Rectangle]::new(48,36,800,544)
    foreach ($mode in [Enum]::GetValues($modeType)) {
        $prefs.minimal = $mode -eq $modeType::Minimal
        $prefs.compact = $mode -ne $modeType::Full
        foreach ($oldX in -2000, 3200) {
            $form.Location = [Drawing.Point]::new($oldX,-400)
            $recall.Invoke($form, @($primary))
            $gap = ($form.Left - $primary.Left) - ($primary.Right - $form.Right)
            if (!$primary.Contains($form.Bounds) -or [Math]::Abs($gap) -gt 1 -or
                $form.Top -le $primary.Top -or $form.Top -gt $primary.Top + $primary.Height / 12) {
                throw "Recall misplaced $mode from $oldX at $($form.Bounds) on $primary"
            }
            $first = $form.Bounds
            # Reproduce a visible, correctly positioned HWND that clips every pixel.
            # The second layout has the *same* size, so a resize-only repair misses it.
            $form.Region = [Drawing.Region]::new([Drawing.Rectangle]::Empty)
            if ($fits.Invoke($null, @($form.Handle,$form.ClientSize))) { throw 'Invalid empty-region fixture.' }
            $recall.Invoke($form, @($primary))
            if ($form.Bounds -ne $first) { throw "Repeat recall shifted $mode." }
            if (!$fits.Invoke($null, @($form.Handle,$form.ClientSize))) { throw "Recall left $mode invisible at unchanged size." }
        }

        # No user settings or network: call only layout code, not Load, Save or Tick.
        $prefs.left = -32000
        $prefs.right = -31000
        $prefs.top = -32000
        $restorePosition.Invoke($form, $null)
        if (!$display.Contains($form.Bounds) -or [math]::Abs(($form.Left - $display.Left) - ($display.Right - $form.Right)) -gt 1) {
            throw "Startup on a disconnected display did not recover $mode."
        }
        $stable = $form.Bounds
        $form.WindowState = [Windows.Forms.FormWindowState]::Minimized
        $checkLayout.Invoke($form, @($true))
        if (!$overlayType.GetField('layoutPending', $instanceFlags).GetValue($form)) { throw 'Minimized layout not deferred.' }
        $form.WindowState = [Windows.Forms.FormWindowState]::Normal
        $checkLayout.Invoke($form, @($false))
        if ($form.Bounds -ne $stable) { throw "Restore shifted $mode." }
        foreach ($bad in [Drawing.Rectangle]::Empty, [Drawing.Rectangle]::new(0,0,2,2)) {
            $form.Region = [Drawing.Region]::new($bad)
            $checkLayout.Invoke($form, @($false))
            if ($form.Bounds -ne $stable -or !$fits.Invoke($null, @($form.Handle,$form.ClientSize))) {
                throw "Idle recovery failed for $mode with mask $bad."
            }
        }
    }
    foreach ($source in $sources) { $source.Dispose() }
    $result['Recall'] = 'Three modes, repeat recall, invalid region, idle repair, minimized and disconnected display passed'
    $result['ExitConfirmation'] = 'Cancel default and exit layouts in 2 languages x 3 scales passed'
} finally {
    $fields::Language = 'auto'
    [Threading.Thread]::CurrentThread.CurrentUICulture = $savedCulture
}
$result['Dashboard'] = 'Quota scopes, both CLI contexts, opacity, 2 languages x 3 modes x 5 scales passed'
