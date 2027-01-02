# The web version

The ID maker in an ordinary browser, on a computer, a tablet or a phone.
It is the same `windows/IdMaker.Core` the desktop apps are made of,
compiled to WebAssembly (Blazor, .NET 10), with a page where they have a
window. Every rule, number, message and PDF is Core's, so a change to one
reaches all three.

The people who use the app want the **[README at the top](../README.md)**.

## What is different from the desktop apps

- **The PDF goes to the browser's downloads.** It is made in the page's
  memory. There is no "choose where to keep it", and no opening its folder.
- **The list on this computer is this browser's.** Clearing the browser's
  site data clears it, and the sign-in with it. The shared register has
  every card, so sign in.
- **A batch is 50 people at most**, not 200: a page has less memory.
- **Pen pressure comes from the browser.** The page cannot tell whether a
  tablet's driver is installed, or install one.
- **The first photo needs the background model (25 MB).** The browser keeps
  it for the next time.
- **The maintainer's guides** (Ctrl+Shift+G) are not here.

A photo is opened, cut out and drawn in the browser. It is never sent
anywhere, here either: `e2e/card.e2e.ts` checks that nothing is sent.

## What is where

```
web/
  IdMaker.Web/
    Window.razor, .razor.cs  the page: what MainWindow is on the desktop
    Parts/                   Issued IDs, the batch, signing, the map's boxes
    Platform/                what the browser does for Core: storage, pictures,
                             the cut-out, the sign-in's key, drawing
    wwwroot/js/browser.js    the browser's side of Platform/
    wwwroot/js/vision.worker.js  runs the background model, off the page
    wwwroot/js/update.js     offers a newer version to an open page
    wwwroot/css/app.css      the look, by the desktop's colour names
  e2e/                       end-to-end tests, and the server they run on
  build.sh                   builds it into dist/
  vercel.json                how it is hosted: the build and the headers
```

Two dependencies, besides .NET itself: `onnxruntime-web`, the browser
build of the ONNX Runtime the desktop apps use, at the same version; and
`e2e`, the test runner, which is not in what is published.

## Build and test

Needs the .NET 10 SDK (or `build.sh` fetches it) and Node 22.

```bash
cd web
npm ci
IDMAKER_FIREBASE_PROJECT_ID=demo-idmaker IDMAKER_FIREBASE_API_KEY=test-api-key npm run build
npm run typecheck:e2e
npm run test:e2e
```

The first time, `npx @e2e-dev/web install chromium`. One file:
`npx e2e run e2e/card.e2e.ts`. After a failure, read
`.e2e/results/<test>/trace.md`.

The tests use the built page with the headers `vercel.json` gives it, and
`windows/IdMaker.Tests/FakeFirebase.cs` in place of Firebase. Build with the
two values above or signing in goes nowhere. No test uses a photo of a
person: `e2e/support/made-up-person.png` is a drawing.

## The sign-in

The same account, register and rules as the desktop apps. The browser
keeps the sign-in encrypted with a key it will use but never give out
(`Platform/Keeping.cs`), where Windows uses DPAPI and the Mac its
Keychain. The project's name and web API key are in the published page, as
they are in Keystone's: they say which project to ask, and open nothing.

## Publishing

Set up once, by someone who owns the repository on GitHub:

1. On Vercel, **Add New → Project**, import this repository, and set
   **Root Directory** to `web`. Leave "Include files outside the root
   directory" on. The rest is in `vercel.json`.
2. Under **Environment Variables**, add `IDMAKER_FIREBASE_PROJECT_ID` and
   `IDMAKER_FIREBASE_API_KEY`, with the values the releases use. A
   production build without them stops.
3. Under **Settings → Build and Deployment → Deployment Checks**, add the
   GitHub check **Web tests**.
4. Add the site's own address under **Domains**.

From then on it updates itself. Each merge to `main` is built, and published
once Web tests has passed. A page already open looks for a newer version
when it opens and every four hours, and offers it: **Later**, or **Update
and restart**. It never restarts by itself, so an ID half made is safe.
