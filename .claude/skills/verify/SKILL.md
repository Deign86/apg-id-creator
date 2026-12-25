---
name: verify
description: Run the real ID Maker window on Windows, inside Windows Sandbox, and make a card the way an operator does. Use after any change to the window, the card, the form, the PDF or the issued-ID list, before calling it done or opening a pull request.
---

# Verify the ID Maker

Tests alone don't show that the app works. Run the checks, then drive the real program.

## 1. Checks

```powershell
dotnet build windows/IdMaker.sln
dotnet test windows/IdMaker.Tests
dotnet test windows/IdMaker.App.Tests
```

You need the .NET 8 SDK. The window tests open real windows and need Windows. The Mac app is checked in CI
(`--selftest` and `--windowtest`, in `.github/workflows/mac.yml`), not here.

## 2. Start it in Windows Sandbox

**Never start the app on the computer itself, not even with `dotnet run`.** It uses the installed app's own folder,
`%LOCALAPPDATA%\Alpha Premier\ID Maker`, which holds the real list and may hold a sign-in to the shared register. Sandbox
is a clean Windows that forgets everything when it closes. Don't set the Firebase variables for the build, don't sign in
to the register, and use made-up names and `assets/example-cut-out.png` only.

If `C:\Windows\System32\WindowsSandbox.exe` is missing, stop and ask: turning Sandbox on needs an administrator and a
restart.

From the top of the repository, after the build, run this block as **one** command:

```powershell
$repo = (Get-Location).Path
$out = Join-Path $env:TEMP "idmaker-verify-$(Get-Date -Format yyyyMMdd-HHmmss)"
New-Item -ItemType Directory $out | Out-Null
$folders = @(
  @("$repo\windows\IdMaker.App\bin\Debug\net8.0-windows", 'C:\app', 'true'),
  @("$env:ProgramFiles\dotnet", 'C:\dotnet', 'true'),
  @("$repo\assets", 'C:\assets', 'true'),
  @("$repo\.claude\skills\verify", 'C:\verify', 'true'),
  @($out, 'C:\out', 'false')
) | ForEach-Object { "<MappedFolder><HostFolder>$($_[0])</HostFolder><SandboxFolder>$($_[1])</SandboxFolder><ReadOnly>$($_[2])</ReadOnly></MappedFolder>" }
@"
<Configuration>
  <Networking>Disable</Networking>
  <PrinterRedirection>Disable</PrinterRedirection>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <VGpu>Disable</VGpu>
  <MemoryInMB>2048</MemoryInMB>
  <MappedFolders>$folders</MappedFolders>
  <LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\verify\operator.ps1</Command></LogonCommand>
</Configuration>
"@ | Set-Content "$out\verify.wsb" -Encoding UTF8
Start-Process "$env:WINDIR\System32\WindowsSandbox.exe" -ArgumentList "`"$out\verify.wsb`""
"Results: $out"
```

It has no network and no printer. If Sandbox says "Update failed. Continuing with Classic Windows Sandbox", answer **No**
to its feedback question and it carries on.

## 3. What it does, and what to expect

`operator.ps1` works the window with the mouse and keyboard, and writes `log.txt`, a screenshot of each step and
`card.pdf` to the results folder. Leave the Sandbox window alone until the log ends with `RESULT passed` or
`RESULT failed`, about a minute. The log must start with the user `WDAGUtilityAccount` and "data folder there before the
start: False".

| Flow | Do | Expect |
| --- | --- | --- |
| Empty form | **Next** with nothing typed | "Please complete the highlighted fields." and "Required." |
| Name | Testa Sampleton | The name appears on the card as it is typed |
| Job and number | An employee, HR Associate, 9001 | "Checked against this computer only."; the number is on the card |
| Photo | **Choose a photo**, the example cut-out | The photo is on the card |
| Signature | The signing screen opens by itself; draw, then Enter | The ink is on the card |
| Check | Look at the last step | Name, HR ASSOCIATE, APG-(year)-9001; front and back on an A4 sheet |
| Save as PDF | **Save**, **Save the PDF (to print)** | `card.pdf`, one page, starting `%PDF-1.4`; **Start a new ID** is offered |
| Duplicate | A new card for Demo Placeholder with 9001 | "APG-(year)-9001 was already issued to Testa Sampleton…"; **Next** stays on the step |
| Issued IDs | Open the tool | One ID; "This copy of the app keeps its own list only." |

Look at every screenshot and at `card.pdf`, not only the log. If you changed a flow that isn't in the table, add it to
`operator.ps1` and to the table in the same pull request.

Not covered: an ordinary photo (background removal), a scanned signature, a replacement card, batches, the card design,
dark mode, a pen tablet, printing, and the shared register. The register is tested only with `FakeFirebase`.

## 4. Clean up and report

Close the Sandbox window and delete the results folder. Say what you ran and what you saw, in the commit's `Verified:`
line too, for example "build and both test projects pass; in Sandbox, saved a card as PDF and 9001 was refused the second
time". Name anything you could not check.
