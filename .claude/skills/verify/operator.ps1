# Goes through the ID Maker the way an operator does, with the mouse and the
# keyboard, inside Windows Sandbox. SKILL.md starts it; do not run it by hand.
# It writes what it saw to C:\out: log.txt, one screenshot per step, card.pdf.

$ErrorActionPreference = 'Stop'

# The app keeps its data in one per-user folder. Anywhere but Sandbox that is the real one.
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'This runs only inside Windows Sandbox.' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Win -Name Api -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, System.UIntPtr extra);
'@
[void][Win.Api]::SetProcessDPIAware()

$Out  = 'C:\out'
$Data = Join-Path $env:LOCALAPPDATA 'Alpha Premier\ID Maker'
$Auto = [System.Windows.Automation.AutomationElement]
$script:Shot = 0

function Write-Log($text) { "$(Get-Date -Format HH:mm:ss)  $text" | Add-Content -Path "$Out\log.txt" -Encoding UTF8 }

function Save-Screen($name) {
    $script:Shot++
    $area = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $picture = New-Object System.Drawing.Bitmap $area.Width, $area.Height
    $canvas = [System.Drawing.Graphics]::FromImage($picture)
    $canvas.CopyFromScreen($area.Left, $area.Top, 0, 0, $picture.Size)
    $picture.Save(('{0}\{1:00}-{2}.png' -f $Out, $script:Shot, $name))
    $canvas.Dispose(); $picture.Dispose()
}

# Wait for the thing itself, never a fixed time.
function Wait-For($what, [scriptblock]$test, $seconds = 30) {
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        $found = & $test
        if ($found) { return $found }
        Start-Sleep -Milliseconds 150
    }
    throw "Waited $seconds seconds for $what."
}

function Find-Element($property, $value, $under = $script:Window) {
    $condition = New-Object System.Windows.Automation.PropertyCondition $property, $value
    $under.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}
function Get-ById($id, $under = $script:Window) { Wait-For $id { Find-Element $Auto::AutomationIdProperty $id $under }.GetNewClosure() }
function Get-Text($id) {
    $element = Find-Element $Auto::AutomationIdProperty $id
    if ($element) { $element.Current.Name } else { '' }
}

function Invoke-Click($element) {
    try { $element.SetFocus() } catch [System.InvalidOperationException] { }   # not everything takes the focus
    $box = $element.Current.BoundingRectangle
    [void][Win.Api]::SetCursorPos([int]($box.X + $box.Width / 2), [int]($box.Y + $box.Height / 2))
    [Win.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    [Win.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}
function Send-Keys($keys) { [System.Windows.Forms.SendKeys]::SendWait($keys) }
function Set-Field($id, $text) {
    $box = Get-ById $id
    $box.SetFocus(); Send-Keys '^a'; Send-Keys $text
    [void](Wait-For "$id to say $text" { $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq $text }.GetNewClosure())
}

# A Windows file dialog opens with the cursor in the file name. Windows PowerShell sees
# the dialog's controls only as plain panes, so the box is known by its window class.
function Set-DialogFile($title, $path) {
    [void](Wait-For "the dialog '$title'" { Find-Element $Auto::NameProperty $title $Auto::RootElement }.GetNewClosure())
    [void](Wait-For 'the cursor in its file name' { $on = $Auto::FocusedElement; $on -and $on.Current.ClassName -eq 'Edit' })
    Send-Keys '^a'; Send-Keys $path
    Send-Keys '{ENTER}'
    [void](Wait-For 'the dialog to close' { -not (Find-Element $Auto::NameProperty $title $Auto::RootElement) }.GetNewClosure())
}

function Test-That($what, $ok, $saw) {
    if ($ok) { Write-Log "PASS  $what  [$saw]" } else { Write-Log "FAIL  $what  [$saw]"; $script:Failed = $true }
}

try {
    Write-Log "User $env:USERNAME; data folder there before the start: $(Test-Path $Data)"
    $env:DOTNET_ROOT = 'C:\dotnet'
    $app = Start-Process 'C:\app\AlphaPremierIdMaker.exe' -PassThru
    # the app's first window is not always the one with the form, so look for the form itself
    $script:Window = Wait-For 'the window' {
        $condition = New-Object System.Windows.Automation.PropertyCondition $Auto::ProcessIdProperty, $app.Id
        $Auto::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $condition) |
            Where-Object { Find-Element $Auto::AutomationIdProperty 'TxtLast' $_ } | Select-Object -First 1
    } 60
    Write-Log "Opened '$($Window.Current.Name)', $(Get-Text 'AppVersion')"
    Save-Screen 'opened'

    # 1. name
    Invoke-Click (Get-ById 'BtnNext')
    [void](Wait-For 'the refusal' { Get-Text 'Blocked' })
    Test-That 'An empty form is refused' ((Get-Text 'MsgLast') -eq 'Required.') "$(Get-Text 'Blocked') / $(Get-Text 'MsgLast')"
    Set-Field 'TxtLast' 'Sampleton'
    Set-Field 'TxtFirst' 'Testa'
    Save-Screen 'name'
    Invoke-Click (Get-ById 'BtnNext')

    # 2. job and number
    (Get-ById 'CmbKind').SetFocus(); Send-Keys '{DOWN}'
    Invoke-Click (Wait-For 'the HR Associate chip' { Find-Element $Auto::NameProperty 'HR Associate' })
    Set-Field 'TxtSeq' '9001'
    Save-Screen 'job-and-number'
    Invoke-Click (Get-ById 'BtnNext')

    # 3. photo
    Invoke-Click (Get-ById 'BtnPhoto')
    Set-DialogFile 'Choose the photo' 'C:\assets\example-cut-out.png'
    [void](Wait-For 'the photo to be read' { Find-Element $Auto::AutomationIdProperty 'AdjustBox' } 60)
    Test-That 'The sample photo is taken' $true "$(Get-Text 'PhotoName') / $(Get-Text 'PhotoMsg')"
    Save-Screen 'photo'
    Invoke-Click (Get-ById 'BtnNext')

    # 4. signature: the full-screen pad opens by itself
    $use = Wait-For 'the signing screen' { Find-Element $Auto::NameProperty 'Use this signature' $Auto::RootElement }
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $x = [int]($screen.Width / 2); $y = [int]($screen.Height / 2)
    [void][Win.Api]::SetCursorPos($x - 150, $y)
    [Win.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    for ($i = 0; $i -le 60; $i++) {
        [void][Win.Api]::SetCursorPos($x - 150 + 5 * $i, $y + [int](45 * [Math]::Sin($i / 4)))
        Start-Sleep -Milliseconds 12
    }
    [Win.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Save-Screen 'signing'
    Send-Keys '{ENTER}'
    [void](Wait-For 'the signing screen to close' { -not (Find-Element $Auto::NameProperty 'Use this signature' $Auto::RootElement) })
    [void](Get-ById 'SigSizeOut')
    Save-Screen 'signature'
    Invoke-Click (Get-ById 'BtnNext')

    # 5. check, then save as PDF
    [void](Get-ById 'SumName')
    $summary = "$(Get-Text 'SumName') / $(Get-Text 'SumTitle') / $(Get-Text 'SumNumber')"
    Test-That 'The check step shows the card' ($summary -match '^Testa Sampleton / HR Associate / APG-\d{4}-9001$') $summary
    Save-Screen 'check'
    Invoke-Click (Get-ById 'BtnDownload')
    Invoke-Click (Get-ById 'MenuPdf' $Auto::RootElement)
    Set-DialogFile 'Save the print file' "$Out\card.pdf"
    [void](Wait-For 'Start a new ID, offered once the PDF is saved' { Find-Element $Auto::AutomationIdProperty 'BtnNewId' } 60)
    $pdf = Get-Item "$Out\card.pdf"
    $head = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($pdf.FullName)[0..7])
    Test-That 'The PDF is saved' ($head -eq '%PDF-1.4') "$($pdf.Name), $($pdf.Length) bytes, $head"
    Save-Screen 'saved'

    # 6. the same number again, for somebody else
    Invoke-Click (Get-ById 'BtnNewId')
    Set-Field 'TxtLast' 'Placeholder'
    Set-Field 'TxtFirst' 'Demo'
    Invoke-Click (Get-ById 'BtnNext')
    (Get-ById 'CmbKind').SetFocus(); Send-Keys '{DOWN}'
    Invoke-Click (Wait-For 'the HR Associate chip' { Find-Element $Auto::NameProperty 'HR Associate' })
    Set-Field 'TxtSeq' '9001'
    Invoke-Click (Get-ById 'BtnNext')
    [void](Wait-For 'the refusal' { Get-Text 'Blocked' })
    $stayed = $null -ne (Find-Element $Auto::AutomationIdProperty 'TxtSeq')
    Test-That 'A duplicate number is refused' ($stayed -and (Get-Text 'MsgSeq') -match 'already issued to Testa Sampleton') (Get-Text 'MsgSeq')
    Save-Screen 'duplicate'

    # 7. what the register tool lists, and that it is this computer's list only
    Invoke-Click (Get-ById 'RailRegister')
    [void](Get-ById 'RegisterAccount')
    Write-Log "Issued IDs: count $(Get-Text 'RailRegisterCount'); shared register: $(Get-Text 'RegisterAccount')"
    Save-Screen 'issued-ids'
    Write-Log "Files the app kept: $((Get-ChildItem $Data -File | Select-Object -Expand Name) -join ', ')"
    if ($script:Failed) { Write-Log 'RESULT failed' } else { Write-Log 'RESULT passed' }
}
catch {
    Write-Log "STOPPED line $($_.InvocationInfo.ScriptLineNumber): $($_.Exception.Message)"
    try { Save-Screen 'stopped' } catch { Write-Log "No screenshot: $($_.Exception.Message)" }
    Write-Log 'RESULT failed'
}
