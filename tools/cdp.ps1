# Minimal Chrome DevTools Protocol driver for headless Edge, for testing BobTag's page behaviour.
# Opens -Url in a hidden Edge (1280x900), optionally does real mouse clicks on CSS selectors, optionally saves a
# full-page screenshot, then evaluates -Script (a JS expression returning a string) and prints any script errors
# and the result.
#
# Example:
#   tools\cdp.ps1 -Url "http://127.0.0.1:5199/?batch=<id>" -ClickSelectors '#match-filenames' `
#       -Screenshot "$env:TEMP\page.png" -Script "document.querySelector('.track-filename').value"
#
# -Script can be several expressions; they run in turn, 3 seconds apart (e.g. to check the page after a reload).
param([string]$Url, [string[]]$Script, [int]$Port = 9333, [string[]]$ClickSelectors = @(), [string]$Screenshot)

$ErrorActionPreference = 'Stop'
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$profileDir = Join-Path $env:TEMP 'bobtag-cdp-edge-profile'
$proc = Start-Process $edge -ArgumentList "--headless=new", "--disable-gpu", "--no-first-run", "--remote-debugging-port=$Port", "--user-data-dir=$profileDir", "about:blank" -PassThru

try {
    $target = $null
    for ($i = 0; $i -lt 30 -and -not $target; $i++) {
        try { $target = (Invoke-RestMethod "http://127.0.0.1:$Port/json/list") | Where-Object { $_.type -eq 'page' } | Select-Object -First 1 } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $target) { throw "DevTools not reachable" }

    $ws = New-Object System.Net.WebSockets.ClientWebSocket
    $ws.ConnectAsync([Uri]$target.webSocketDebuggerUrl, [Threading.CancellationToken]::None).Wait()
    $script:id = 0
    $events = New-Object System.Collections.Generic.List[object]

    function Receive-Message {
        $buffer = New-Object byte[] 1048576
        $sb = New-Object System.Text.StringBuilder
        do {
            $seg = New-Object ArraySegment[byte] -ArgumentList (, $buffer)
            $r = $ws.ReceiveAsync($seg, [Threading.CancellationToken]::None).Result
            [void]$sb.Append([Text.Encoding]::UTF8.GetString($buffer, 0, $r.Count))
        } while (-not $r.EndOfMessage)
        return $sb.ToString() | ConvertFrom-Json
    }

    function Send-Command($method, $params) {
        $script:id++
        $msg = @{ id = $script:id; method = $method; params = $params } | ConvertTo-Json -Depth 10 -Compress
        $bytes = [Text.Encoding]::UTF8.GetBytes($msg)
        $ws.SendAsync((New-Object ArraySegment[byte] -ArgumentList (, $bytes)), 'Text', $true, [Threading.CancellationToken]::None).Wait()
        while ($true) {
            $m = Receive-Message
            if ($m.id -eq $script:id) { return $m }
            $events.Add($m)
        }
    }

    [void](Send-Command 'Runtime.enable' @{})
    [void](Send-Command 'Log.enable' @{})
    [void](Send-Command 'Page.enable' @{})
    [void](Send-Command 'Page.navigate' @{ url = $Url })
    Start-Sleep -Seconds 3
    [void](Send-Command 'Emulation.setDeviceMetricsOverride' @{ width = 1280; height = 900; deviceScaleFactor = 1; mobile = $false })
    foreach ($sel in $ClickSelectors) {
        # Real mouse click at the element's on-screen centre (scrolled into view first).
        $pos = (Send-Command 'Runtime.evaluate' @{ returnByValue = $true; expression = "(() => { const e = document.querySelector('$sel'); e.scrollIntoView({block:'center'}); const r = e.getBoundingClientRect(); return JSON.stringify({x: r.left + r.width/2, y: r.top + r.height/2}); })()" }).result.result.value | ConvertFrom-Json
        foreach ($type in 'mousePressed', 'mouseReleased') {
            [void](Send-Command 'Input.dispatchMouseEvent' @{ type = $type; x = $pos.x; y = $pos.y; button = 'left'; clickCount = 1 })
        }
        Start-Sleep -Milliseconds 300
    }
    if ($Screenshot) {
        [void](Send-Command 'Runtime.evaluate' @{ expression = "window.scrollTo(0,0)" })
        $shot = Send-Command 'Page.captureScreenshot' @{ format = 'png'; captureBeyondViewport = $true }
        [IO.File]::WriteAllBytes($Screenshot, [Convert]::FromBase64String($shot.result.data))
    }
    $results = @()
    for ($n = 0; $n -lt $Script.Count; $n++) {
        if ($n -gt 0) { Start-Sleep -Seconds 3 }
        $r = Send-Command 'Runtime.evaluate' @{ expression = $Script[$n]; returnByValue = $true; awaitPromise = $true }
        $results += $(if ($r.error) { "EVAL ERROR: " + $r.error.message }
                      elseif ($r.result.exceptionDetails) { "EVAL EXCEPTION: " + $r.result.exceptionDetails.exception.description }
                      else { $r.result.result.value })
    }

    "--- script errors / console errors:"
    $events | Where-Object { $_.method -eq 'Runtime.exceptionThrown' } | ForEach-Object { "EXCEPTION: " + $_.params.exceptionDetails.exception.description }
    $events | Where-Object { $_.method -eq 'Runtime.consoleAPICalled' -and $_.params.type -eq 'error' } | ForEach-Object { "CONSOLE ERROR: " + ($_.params.args | ForEach-Object { $_.value }) -join ' ' }
    $events | Where-Object { $_.method -eq 'Log.entryAdded' -and $_.params.entry.level -eq 'error' } | ForEach-Object { "LOG ERROR: " + $_.params.entry.text + " " + $_.params.entry.url }
    "--- result:"
    $results
}
finally {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
}
