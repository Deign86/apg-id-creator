---
name: e2e
description: Write, run and debug the ID Maker's end-to-end tests, the ones that open the real window on Windows and on a Mac and use it the way an operator does. Use when a step, a tool or a message is added or changed, when a bug is fixed, or when a window test fails. Working the finished program by hand in Windows Sandbox is the verify skill, not this one.
---

# End-to-end tests for the ID Maker

## What the tests are

| Where | What it does |
| --- | --- |
| `windows/IdMaker.App.Tests/AppTests.cs`, `WindowTests` | Opens the real Windows window and works it |
| The same file, `RenderTests` | Draws the card and holds it to `test/golden-front.png` |
| `mac/IdMaker.Mac/Tests/WindowTest.cs` | Opens the real Mac window and works the same main flows |
| `.claude/skills/verify/SKILL.md` | The finished program in Windows Sandbox, before calling a change done |

A rule that needs no window is not tested here. It goes in `IdMaker.Core`, with its test in `windows/IdMaker.Tests`.

## Pick the job

- **Check a change.** Run the tests below. If the change is one an operator can see, run the verify skill too.
- **A new step, tool or message.** Write one test for each thing an operator does. Write it for Windows and for the Mac
  in the same piece of work.
- **A bug.** Write the test that shows it first, and see it fail. Then fix the bug, and see it pass.
- **A failed test.** Go to "Fixing a failed test".

## Run

On Windows, with the .NET 8 SDK. The tests open real windows, so leave the mouse and keyboard alone while they run.

```powershell
dotnet build windows/IdMaker.sln
dotnet test windows/IdMaker.App.Tests
```

One test, by part of its name:

```powershell
dotnet test windows/IdMaker.App.Tests --filter "FullyQualifiedName~A_card_can_be_made"
```

On a Mac, the commands are in `mac/README.md`, under "Building and checking". `--windowtest` runs every Mac window test;
there is no filter.

With no Windows computer or no Mac, push the branch: CI runs both on the pull request (`windows.yml` and `mac.yml`).
Say in the commit which ones only CI ran.

## Writing a test

- **Name it as a sentence** about the operator: `An_issued_id_is_removed_once_the_operator_has_said_yes`.
- **Open the window with the helper.** On Windows, `Open(folder)` has no shared register and `OpenShared(folder, firebase)`
  has the pretend one, `FakeFirebase`. On the Mac, `Open(folder, register)` takes the register. The folder is always a
  new `TempFolder()`.
- **Press the real buttons**: `Click` on Windows, `Press` on the Mac. Type into the real boxes.
- **Use the stand-ins for what a test cannot answer.** `AcceptPhotoFile` gives the photo without the file picker.
  `Confirm` answers a question. `AskForSignature` signs without the signing screen.
- **On Windows, touch the window only inside `Ui.Run`** or `Ui.RunAsync`, and call `Ui.Settle` after opening it.
- **Wait with `Until`**, which stops as soon as the thing has happened. Never add a new `Task.Delay`. The one left in
  the Windows card test is not a pattern to copy.
- **Check what the operator reads and what was saved**: the words on the window, then the PDF, the issued IDs or
  `firebase.Docs`.
- **Check the refusals too**: the empty box, the number already issued, the "no" to a question, the save that fails.
- **Keep a picture of a new screen** with `Shoot(window, "name")`, and look at it.
- **Close the window** at the end.
- **Use made-up names and `assets/example-cut-out.png` only.** Never a real person's name, number or photo.
- **Call a new Mac test from `WindowTest.Run`.** One that is not in that list never runs, and nothing says so.

## Fixing a failed test

1. Read the line that failed. On Windows it is in the test output, and in CI under "What failed, briefly". On the Mac it
   starts with `FAILED`.
2. Look at the pictures. On Windows they are in `%TEMP%\idmaker-report`, on a Mac in the folder `IDMAKER_REPORT_DIR`
   names, and in CI in the artifacts `render-report` and `mac-report`.
3. Find the cause before changing anything. The usual ones:

| What you see | Usual cause |
| --- | --- |
| "Waited five seconds for…" | The thing never happened, or the test waits for the wrong thing. A longer wait hides it |
| "The calling thread cannot access this object" | The window was touched outside `Ui.Run` |
| "The native card differs from the web app's" | The printed card moved. Look at `front-difference.png` and fix the drawing. Never replace `golden-front.png` to make it pass |
| "did not finish in four minutes" on the Mac | A question is open with nobody to answer it. Give the test its stand-in |
| It passes on one system only | The two windows differ. Make them do the same, or say in the commit what is left and why |

If it still fails after three attempts, stop. Say what fails and what was tried.

## Rules

- No skipped test, no sleep, and no running it again until it passes.
- Never the real register, a real sign-in or a real password. `FakeFirebase` and `FakeKeeper` stand in.
- The commit's `Verified:` line says what was run and what it said, and names what was left to CI.
