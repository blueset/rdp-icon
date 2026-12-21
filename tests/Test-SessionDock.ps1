[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Executable
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, UIAutomationClient, UIAutomationTypes
$session = (Get-Process -Id $PID).SessionId
if (Get-Process RdpIconMonitor -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session) {
    throw 'Exit the running monitor before testing the dock.'
}

$exe = (Resolve-Path -LiteralPath $Executable).Path
$config = Join-Path ([IO.Path]::GetTempPath()) "dock test $([guid]::NewGuid()).json"
$target = [System.Windows.Forms.Form]@{ Text = 'Session dock test target' }
$app = $null
$element = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]

function Set-Rows([string[]]$Labels) {
    $hosts = @(foreach ($label in $Labels) {
        @{ name = $label; process = (Get-Process -Id $PID).ProcessName }
    })
    @{ instances = @(); dock = @{ enabled = $Labels.Count -gt 0 }; hostApps = $hosts } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $config -Encoding utf8
}

function Wait-Dock([int]$Count) {
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    $owned = [System.Windows.Automation.PropertyCondition]::new($element::ProcessIdProperty, $app.Id)
    $title = [System.Windows.Automation.PropertyCondition]::new($element::NameProperty, 'RDP session dock')
    $match = [System.Windows.Automation.AndCondition]::new($owned, $title)
    do {
        [System.Windows.Forms.Application]::DoEvents()
        if ($app.HasExited) { throw "Monitor exited unexpectedly: $($app.ExitCode)" }
        $window = $element::RootElement.FindFirst($scope::Children, $match)
        if (!$window -and !$Count) { return }
        if ($window -and $Count) {
            $id = [System.Windows.Automation.PropertyCondition]::new($element::AutomationIdProperty, "SessionLabel$($Count - 1)")
            if ($window.FindFirst($scope::Descendants, $id)) { return $window }
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timed out waiting for the dock with $Count rows."
}

try {
    $target.Show()
    Set-Rows @('First')
    $app = Start-Process $exe -ArgumentList "--config `"$config`"" -PassThru
    $null = Wait-Dock 1
    Set-Rows @('First', 'Second')
    $window = Wait-Dock 2
    $viewportId = [System.Windows.Automation.PropertyCondition]::new($element::AutomationIdProperty, 'Viewport')
    $viewport = $window.FindFirst($scope::Descendants, $viewportId)
    if ($viewport.Current.BoundingRectangle.Width -ne $window.Current.BoundingRectangle.Width) {
        throw 'The dock has a non-client frame outside its content.'
    }
    foreach ($index in 0, 1) {
        $id = [System.Windows.Automation.PropertyCondition]::new($element::AutomationIdProperty, "SessionLabel$index")
        $label = $window.FindFirst($scope::Descendants, $id)
        if ($label.Current.Name -cne @('First', 'Second')[$index]) {
            throw "Row $index should display only its configured label."
        }
        $range = $label.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
        if ($range.GetAttributeValue([System.Windows.Automation.TextPattern]::FontSizeAttribute) -ne 14 -or
            $range.GetAttributeValue([System.Windows.Automation.TextPattern]::FontWeightAttribute) -ne 600) {
            throw "Row $index lost its compact semibold font after a reload."
        }
    }
    $actionId = [System.Windows.Automation.PropertyCondition]::new($element::AutomationIdProperty, 'ActivateSession0')
    $minimizeId = [System.Windows.Automation.PropertyCondition]::new($element::AutomationIdProperty, 'MinimizeSession0')
    $action = $window.FindFirst($scope::Descendants, $actionId)
    $normalWidth = $action.Current.BoundingRectangle.Width
    if (!$window.FindFirst($scope::Descendants, $minimizeId)) { throw 'Minimize action missing.' }
    $target.WindowState = [System.Windows.Forms.FormWindowState]::Minimized
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        [System.Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 100
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Minimized row did not expand into the minimize action.' }
    } while ($action.Current.BoundingRectangle.Width -le $normalWidth -or
        $window.FindFirst($scope::Descendants, $minimizeId))
    $target.WindowState = [System.Windows.Forms.FormWindowState]::Normal
    Set-Rows @()
    Wait-Dock 0
    Set-Rows @('Reopened')
    $null = Wait-Dock 1
}
finally {
    try {
        if ($app -and !$app.HasExited) {
            $stop = Start-Process $exe -ArgumentList '--stop' -PassThru -Wait
            if ($stop.ExitCode -ne 0 -or !$app.WaitForExit(15000) -or $app.ExitCode -ne 0) {
                throw 'The test monitor did not stop gracefully.'
            }
        }
    }
    finally {
        $target.Dispose()
        if (Test-Path -LiteralPath $config) { Remove-Item -LiteralPath $config }
    }
}
