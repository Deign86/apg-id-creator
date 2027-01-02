# The web version

The ID maker in an ordinary browser, on a computer, a tablet or a phone.
It is the same `windows/IdMaker.Core` the desktop apps are made of,
compiled to WebAssembly (Blazor, .NET 10), with a page where they have a
window. Every rule, number, message and PDF is Core's, so a change to one
reaches all three.

The people who use the app want the **[README at the top](../README.md)**.

## What is different from the desktop apps

- **Nothing opens before a Keystone account signs in** ("The sign-in", below).
- **The PDF goes to the browser's downloads.** It is made in the page's
  memory. There is no "choose where to keep it", and no opening its folder.
- **The list on this computer is this browser's.** Clearing the browser's
  site data clears it, and the sign-in with it. The shared register has
  every card.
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
    Gate.razor               signing in, before anything else is shown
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
  wrangler.jsonc, _headers   how Cloudflare hosts it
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
npm run test:e2e:published   # as Cloudflare serves it
```

The first time, `npx @e2e-dev/web install chromium`. One file:
`npx e2e run e2e/card.e2e.ts`. After a failure, read
`.e2e/results/<test>/trace.md`.

The tests use the built page with the headers `_headers` gives it, and
`windows/IdMaker.Tests/FakeFirebase.cs` in place of Firebase. Build with the
two values above or signing in goes nowhere. No test uses a photo of a
person: `e2e/support/made-up-person.png` is a drawing.

## The sign-in

The same account, register and rules as the desktop apps, but asked for
first: `Gate.razor` shows nothing else until a member of Keystone has signed
in. It asks again when the page is opened, when it is looked at again and
every ten minutes, and closes the page on an account that was removed or
turned off. With no network, an open page stays open, so a card half made is
not lost.

The door keeps people out of the page, not out of its files: the program and
the blank card's artwork are published, and anyone can download them, as with
any website. They hold no issued ID and no photo. Issued IDs are in the
register, which Keystone's `firestore.rules` guard whatever page asks.

The browser keeps the sign-in encrypted with a key it will use but never
give out (`Platform/Keeping.cs`), where Windows uses DPAPI and the Mac its
Keychain. The project's name and web API key are in the published page, as
they are in Keystone's: they say which project to ask, and open nothing.

## Publishing

Cloudflare hosts it, as a Worker named `apg-id-creator` that only serves
files. It builds and publishes from this repository by itself, so no key
is kept here. Set up once:

1. On Cloudflare, under **Workers & Pages**, create a Worker with that name
   from the Hello World template.
2. On the Worker, under **Settings → Build**, connect this repository:
   branch `main`, root directory `web`, build command `npm run build`,
   deploy command `npx wrangler deploy`. Turn off builds for other branches.
3. In the same place, add the build variables `NODE_VERSION` with the value
   `22`, and `IDMAKER_FIREBASE_PROJECT_ID` and `IDMAKER_FIREBASE_API_KEY`
   with the values the releases use. Cloudflare's build stops without them.
4. In Firebase, under **Authentication → Settings → Authorized domains**,
   add the site's own address.
5. Merge something to `main`. Connecting alone publishes nothing.
6. On the Worker, under **Settings → Domains & Routes**, add the address
   as a custom domain.

From then on it updates itself with each merge to `main`. **Cloudflare does
not wait for the tests**, so merge only when Web tests has passed on the
pull request. To go back to an earlier version, choose it on the Worker
under **Deployments** and roll back. A page already open looks for a newer version
when it opens and every four hours, and offers it: **Later**, or **Update
and restart**. It never restarts by itself, so an ID half made is safe.
