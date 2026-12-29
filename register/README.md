# Shared register

Every card the ID Maker issues is written to one shared register, and
every number typed is checked against it. The register, not the laptop,
is the record of who holds which ID.

It is a list in the company's Firebase project, `apg-keystone`, the same
project APG Keystone keeps its records in. HR signs in to it with their
Keystone account, once on each computer.

It replaced a Google Sheet behind an Apps Script web app (removed on
17 Nov 2026, in git history before that). That web app was open to
anyone who held its address, so the address worked as a password. Now
nothing in the app or in this repository opens the register: a person's
sign-in does.

## For whoever issues cards

1. Ask the CEO for a Keystone account, if you do not have one: in
   Keystone, **Settings › User Accounts › Make account**.
2. In the ID Maker, click **Issued IDs** on the left, type that email and
   password under **Shared register**, and click **Sign in**.

That is asked once on each computer. From then on every number is checked
against every computer's cards, and every card you save is written to
the register under your name.

- **Forgot the password?** Reset it from Keystone's sign-in screen
  (**Forgot password?**), then sign in here again.
- **"This account may not use the ID register."** The account exists but
  the CEO has not added it in Keystone, or has removed it.
- **Not signed in, or offline?** The app still works. It checks numbers
  against this computer only and says so, keeps each card you save, and
  writes them to the register by itself once it is signed in and online.

## What is kept, and where

In Firestore, one document per employee number, named by the number:

```
keystone/apg/idreg/APG-2026-124
keystone/apg/idreg/APG-2026-124/replacements/20261201T020000000Z
```

| Field | What |
| --- | --- |
| `id`, `year`, `seq` | the employee number and its two parts |
| `name`, `title` | as printed on the card |
| `last`, `first`, `middle`, `suffix`, `role1`, `role2` | as typed |
| `issuedAt` | when the PDF was saved, ISO 8601, UTC |
| `replacement` | whether it was issued as a replacement card |
| `kind` | `intern`, `employee` or `partner` (v2.5.0): who the card is for. Left out on cards issued before the form asked (v2.0.3 and earlier) |
| `by`, `byEmail` | the account that issued it |

**No photograph and no signature.** Neither ever leaves the computer.

Three more are there only once an issued ID has been corrected, and never on
a new document:

| Field | What it says |
| --- | --- |
| `editedBy` | the account that last corrected it |
| `editedAt` | when, ISO 8601, UTC |
| `edits` | a list with one entry for each correction, oldest first: `at`, `by`, `byEmail`, and the fields it changed as they were (`was`) and as they became (`now`) |

`edits` is only added to: a correction that drops or rewords an earlier
entry is refused. It goes with the card to a new number, and is deleted with
it. A correction made by v2.2.0 has no entry, so the app says that what the
card said before was not kept.

`kind` is for the attendance system, which keeps interns only: it is how
a new intern can be added there from the register (not built yet, as of
v2.0.4). The form asks it of every card and never guesses.

On the computer, in `%LOCALAPPDATA%\Alpha Premier\ID Maker\`:

| File | What |
| --- | --- |
| `register-signin.json` | this computer's sign-in, wrapped by Windows (DPAPI) so only the same Windows account on the same computer can open it. It holds the renewal token Firebase gave, never the password |
| `register-outbox.json` | cards issued but not yet written to the register |
| `register-outbox-unsent.json` | which of those are known never to have been sent, so they can be corrected or removed there without asking the register |
| `register-refused.json` | cards the register refused because the number was already somebody else's |

## Why a number cannot be issued twice

- **Each number is one document, and issuing a card only ever creates
  one.** The app asks Firestore to *create* `idreg/APG-2026-124`. If that document is
  already there, the create is refused. Two computers issuing the same
  number at the same moment cannot both succeed.
- **Nothing is written over by accident.** Correcting or removing an
  issued ID is a request of its own (below), made only when somebody
  presses **Edit** or **Remove** on that ID.
- **A replacement card is the one exception, and is recorded as one**:
  a new document under the card it replaces, which stays as it was.
- **When the app is told a number was taken**, it says so at once: the
  card just made is a duplicate, is not to be handed out, and is listed
  under **Issued IDs** until someone has dealt with it.

The form's own check (the number box turning red) reads the register
once and answers from memory, so it is fast. The create is the check
that cannot be wrong.

## Correcting or removing an issued ID

An issued ID used to be final. **Issued IDs** now has **Edit** and
**Remove** on the card shown.

It lists every ID in the shared register once somebody is signed in, not
only this computer's, and reads the register again each time it is opened.
So an ID issued on another computer, or brought in with `migrate.mjs`, is
found, corrected and printed again here too. Correcting one does not copy
it to this computer's own list, the one **Save the list as CSV** writes out.

- **Edit** changes the record, not the card in somebody's hand: **Print
  again** makes a new card with what the record now says. What is typed is
  held to the same rules as a new card.
- **Another number** moves the document: the new number is created, the old
  one deleted and its replacement cards moved with it, all in one commit or
  not at all. A number somebody already has is refused, as it is when a
  card is issued.
- **Remove** deletes the document and its replacement cards, after asking.
  The number is then free.
- **Somebody else's change is never written over.** Each request is made on
  the condition that the document is as it was when it was read
  (`updateTime`). If it is not, nothing is written, and the app shows what
  it says now.
- **Nothing is queued.** Signed out, or with the register out of reach, an
  ID in the register is not changed at all. A card still in the outbox that
  was never sent is changed there, and is written with its new words. One
  that may have got there (it was sent and the answer never came) is looked
  for in the register first.
- **A refusal is never taken for success.** Until the rules allow changes,
  the register answers 403 and the app says that it does not take changes
  yet, or that the account may not make them.
- **A computer's own list** follows a change made on that computer. Another
  computer that issued the card keeps its old words in its list until
  **Edit** or **Remove** is pressed there: both read the register first.

## The rules

They live in the Keystone repository, with the rest of that project's
rules: `firestore.rules` in `Deign86/apg-keystone`, the `idreg` block
(its `docs/adr/0025` says why). They are deployed from there:

```bash
npx -y firebase-tools@latest deploy --only firestore:rules --project apg-keystone
```

The app sends exactly the fields in the tables above. If the rules'
`issuedId` function and those tables ever disagree, every write is refused
and the cards wait in the outbox: change both together.

## How the app talks to it

Over HTTPS with `HttpClient`, with no Firebase package
(`windows/IdMaker.Core/Register.cs`):

| What | Request |
| --- | --- |
| Sign in | `POST identitytoolkit.googleapis.com/v1/accounts:signInWithPassword` |
| Renew the hour-long pass | `POST securetoken.googleapis.com/v1/token` |
| Read the register | `GET firestore.googleapis.com/v1/projects/apg-keystone/databases/(default)/documents/keystone/apg/idreg`, 300 a page |
| Issue a number | `POST …/idreg?documentId=APG-2026-124` (a create) |
| Record a replacement | `POST …/idreg/APG-2026-124/replacements?documentId=<issue time>` |
| Read one before changing it | `GET …/idreg/APG-2026-124`, and `GET …/idreg/APG-2026-124/replacements` when the number changes or it is removed |
| Correct one, give it another number, or remove it | `POST …/documents:commit`, one commit |

What a change sends, which the rules check:

- **The same number:** an update of the whole document (with its
  `updateTime`). `id`, `year`, `seq`, `by`,
  `byEmail`, `issuedAt` and `replacement` as they were (`byEmail` stays
  away if it was not there), the words, `kind` added or changed but never
  taken away, and `editedBy` (the account asking) and `editedAt`.
- **Another number:** a create of the new document (`exists: false`) with
  `by` and `byEmail` of the account asking, no `editedBy` or `editedAt`, and
  the old card's `edits` with this change added,
  a delete of the old one (with its `updateTime`), and the same pair for
  each replacement, whose `id`, `year` and `seq` follow the new number.
- **Remove:** a delete of the document and of each replacement, each with
  its `updateTime`.

REST is enough: the app reads one list and writes one document, or one
card's documents, at a time. It needs
no live updates and no offline cache beyond its own outbox, which are
what the Firebase SDK would add.

## Telling the app which project

The project's name and its web API key are not written in the source.
The release build puts them into the app from two repository secrets:

| Secret | Value |
| --- | --- |
| `FIREBASE_PROJECT_ID` | `apg-keystone` |
| `FIREBASE_API_KEY` | the web API key: Firebase console → Project settings → Your apps → the Web app's `apiKey` |

Set them once, with the GitHub CLI:

```bash
gh secret set FIREBASE_PROJECT_ID --repo Deign86/apg-id-creator --body "apg-keystone"
```

```bash
gh secret set FIREBASE_API_KEY --repo Deign86/apg-id-creator
```

The second asks for the value: paste the key and press Enter. Or add
both under the repository's **Settings → Secrets and variables →
Actions → New repository secret**.

Every release built after that has the register built in. A release
without them stops with a message saying so, so an app with no shared
register is never shipped by accident. Builds on a developer's computer,
and the checks run on pull requests, have no shared register: they keep
their own list.

Neither value opens the register. Signing in does, and the rules decide
what a sign-in may do. Anyone holding the released `.exe` can read both
values out of it, because the app has to send them; that gives them
nothing without an account the CEO made.

## Moving to another project

Change the two secrets, deploy the rules there, make the accounts, and
release a new version. Every computer signs in once more. To carry the
cards over, export them from the old project and run the copy below
against the new one.

## Copying the old Sheet's rows in

One-off, after the rules are deployed. Needs Node 18 or later.

1. Open the old spreadsheet, go to its **Register** tab, and choose
   *File → Download → Comma-separated values (.csv)*.
2. Say which project, the same two values as the secrets above (on
   Windows PowerShell, `$env:NAME = "value"` instead of `export`):

   ```bash
   export IDMAKER_FIREBASE_PROJECT_ID="apg-keystone"
   export IDMAKER_FIREBASE_API_KEY="<the web API key>"
   ```

3. See what would be copied, without writing anything:

   ```bash
   node register/migrate.mjs Register.csv --dry-run
   ```

4. Copy it:

   ```bash
   node register/migrate.mjs Register.csv
   ```

It asks for a Keystone email and password, prints how many numbers the
new register holds before and after, and never changes a number that is
already there. Run twice, it copies nothing twice (but a card removed from
the register since is copied in again if its row is still in the file). A later row for the
same number goes under the first as a replacement. A row whose number the
register already holds under another name is not copied: see *Given
twice* below.

Then archive the Apps Script deployment (*Deploy → Manage deployments →
Archive*) so the old address stops working, and delete the `REGISTER_URL`
repository secret, which nothing reads any more.

## Copying one computer's own list in

A copy of the app built without the two secrets (a developer's build, or
one built before the secrets were added) has no shared register. It keeps
every card it issues in its own list, `register.json` in
`%LOCALAPPDATA%\Alpha Premier\ID Maker\`, checks numbers against that
list only, and never sends a card
anywhere, not even after a version with the register is installed over
it. To bring those cards into the register:

1. On that computer, open the ID Maker, click **Issued IDs**, then
   **Save the list as CSV**. It suggests `apg-id-register-<date>.csv` in
   Documents.
2. Say which project, as in step 2 above.
3. See what would be copied, then copy it:

   ```bash
   node register/migrate.mjs apg-id-register-2026-12-15.csv --dry-run
   node register/migrate.mjs apg-id-register-2026-12-15.csv
   ```

Each card keeps who it is for (`kind`: intern, employee or partner), which the
attendance system reads. A replacement card goes under its first card when
the register has that; when it does not (the first card was issued on
another computer, or on the old sheet and not copied in), it is recorded
as a card of its own, marked as a replacement.

### Given twice

That computer never checked its numbers against the register, so one of
them may already be somebody else's. Such a row is not copied: the script
says *NOT copied, the number is somebody else's*, lists each one under
*given twice* with whose it is in the register, and ends with a failure.
The register's card stays as it is. A person decides who keeps the
number, and the other person is given a new card with a new number from
the ID Maker. Names are compared ignoring case and spacing; any other
difference (a middle initial, a misspelling) counts as somebody else, for
a person to look at.
