// Copies a list of issued IDs into the shared register (Firestore, in the
// company's Firebase project). Run by someone with a Keystone account, after
// the register's rules are deployed.
//
//   node register/migrate.mjs <Register.csv>            copy the rows
//   node register/migrate.mjs <Register.csv> --dry-run  only say what would be copied
//
// <Register.csv> is either of:
// - the old register's "Register" tab saved from Google Sheets:
//   File -> Download -> Comma-separated values (.csv);
// - the list an ID Maker keeps on its own computer, saved from Issued IDs ->
//   "Save the list as CSV". A copy built without the shared register (no
//   FIREBASE secrets) keeps every card there and never sends one, so this is
//   how those cards reach the register.
//
// It asks for the email and password of a Keystone account, signs in the way
// the app does, and creates one document per number. It never changes or
// removes anything. A number already in the register under the same name is
// left as it is; under another name it is somebody else's, so the row is not
// copied and is reported for a person to settle. A second row for the same
// number (a replacement card) goes under the first. Running it twice copies
// nothing twice.
//
// Needs Node 18 or later and nothing else. It is a script, not part of the
// app: the app has no Node in it. It is here because a one-off copy between
// two services is not worth a screen in the app.
//
// With FIREBASE_AUTH_EMULATOR_HOST and FIRESTORE_EMULATOR_HOST set (as
// `firebase emulators:exec` sets them) it talks to the emulators instead.

import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { createInterface } from 'node:readline';

/** The project to copy into. It is not written in this repository: it comes from the environment, as it does for a release build. */
function project() {
  const projectId = (process.env.IDMAKER_FIREBASE_PROJECT_ID ?? '').trim();
  const apiKey = (process.env.IDMAKER_FIREBASE_API_KEY ?? '').trim();
  if (!projectId || !apiKey) throw new Error('Set IDMAKER_FIREBASE_PROJECT_ID and IDMAKER_FIREBASE_API_KEY first (the Firebase console: Project settings › Your apps › Web app).');
  return { projectId, apiKey, company: 'apg' };
}

function endpoints({ projectId, apiKey, company }) {
  const auth = process.env.FIREBASE_AUTH_EMULATOR_HOST;
  const store = process.env.FIRESTORE_EMULATOR_HOST;
  if (Boolean(auth) !== Boolean(store)) throw new Error('Set both FIREBASE_AUTH_EMULATOR_HOST and FIRESTORE_EMULATOR_HOST, or neither.');
  const signIn = auth
    ? `http://${auth}/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=${encodeURIComponent(apiKey)}`
    : `https://identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=${encodeURIComponent(apiKey)}`;
  const base = store ? `http://${store}` : 'https://firestore.googleapis.com';
  return {
    signIn,
    list: `${base}/v1/projects/${encodeURIComponent(projectId)}/databases/(default)/documents/keystone/${encodeURIComponent(company)}/idreg`,
    where: auth ? `the emulators (${store})` : `the project ${projectId}`,
  };
}

/** Minimal RFC 4180 reader: quoted fields, doubled quotes, CR / LF / CRLF. The same rules as the app's (Register.cs, Csv.Parse). */
export function parseCsv(text) {
  const rows = [];
  let row = [];
  let field = '';
  let quoted = false;
  const s = text.startsWith('﻿') ? text.slice(1) : text;
  for (let i = 0; i < s.length; i++) {
    const c = s[i];
    if (quoted) {
      if (c === '"') {
        if (s[i + 1] === '"') { field += '"'; i++; } else quoted = false;
      } else field += c;
      continue;
    }
    if (c === '"') quoted = true;
    else if (c === ',') { row.push(field); field = ''; }
    else if (c === '\r') { /* the \n that follows ends the row */ }
    else if (c === '\n') { row.push(field); rows.push(row); row = []; field = ''; }
    else field += c;
  }
  if (field.length > 0 || row.length > 0) { row.push(field); rows.push(row); }
  return rows.filter((r) => r.some((v) => v.trim().length > 0));
}

/** Who a card is for, as the register writes it (Register.cs, PersonKind.Parse): "intern", "employee", "partner", or "" when the text is none of them. */
export function kindOf(text) {
  const k = String(text ?? '').trim().toLowerCase();
  return k === 'intern' || k === 'employee' || k === 'partner' ? k : '';
}

/** The same person, whatever the case and spacing of the name. */
export const samePerson = (a, b) => String(a ?? '').trim().replace(/\s+/g, ' ').toLowerCase() === String(b ?? '').trim().replace(/\s+/g, ' ').toLowerCase();

/** The list's rows as register entries, oldest first. Rows without a number are counted and left out. */
export function entriesOf(csvText) {
  const rows = parseCsv(csvText);
  if (rows.length === 0) return { entries: [], skipped: [] };
  const head = rows[0].map((h) => h.trim().toLowerCase());
  if (!head.includes('id')) throw new Error('That file has no "id" column. Save the sheet\'s "Register" tab, or the ID Maker\'s list (Issued IDs, "Save the list as CSV"), as CSV with its header row.');
  const cell = (r, name) => { const i = head.indexOf(name); return i >= 0 && i < r.length ? r[i].trim() : ''; };
  const entries = [];
  const skipped = [];
  rows.slice(1).forEach((r, at) => {
    const id = cell(r, 'id');
    const line = at + 2;
    if (!/^APG-\d{4}-\d{3,6}$/.test(id)) { skipped.push(`row ${line}: "${id}" is not an employee number`); return; }
    const [, year, seq] = /^APG-(\d{4})-(\d+)$/.exec(id);
    const name = cell(r, 'name');
    if (name.length === 0) { skipped.push(`row ${line}: ${id} has no name`); return; }
    const issued = cell(r, 'issuedat');
    const when = new Date(issued);
    entries.push({
      id, year: Number(cell(r, 'year')) || Number(year), seq: Number(cell(r, 'seq')) || Number(seq), name, title: cell(r, 'title'),
      // the sheet may hold a date cell rather than the app's own text; both become the app's form
      issuedAt: Number.isNaN(when.getTime()) ? issued : when.toISOString(),
      replacement: ['yes', 'true'].includes(cell(r, 'replacement').toLowerCase()),
      last: cell(r, 'last'), first: cell(r, 'first'), middle: cell(r, 'middle'), suffix: cell(r, 'suffix'),
      role1: cell(r, 'role1'), role2: cell(r, 'role2'),
      // the app's list says who the card is for; the old sheet never did. Any other word is left out, as the app does.
      kind: kindOf(cell(r, 'kind')),
    });
  });
  entries.sort((a, b) => a.issuedAt.localeCompare(b.issuedAt));
  return { entries, skipped };
}

const text = (v) => ({ stringValue: v });
const whole = (v) => ({ integerValue: String(v) });

function documentOf(e, replacement, who) {
  const fields = {
    id: text(e.id), year: whole(e.year), seq: whole(e.seq), name: text(e.name), title: text(e.title), issuedAt: text(e.issuedAt),
    replacement: { booleanValue: replacement },
    last: text(e.last), first: text(e.first), middle: text(e.middle), suffix: text(e.suffix), role1: text(e.role1), role2: text(e.role2),
    by: text(who.uid), byEmail: text(who.email),
  };
  // sent only when it is known, as the app sends it: the rules take a card without it, and no other word
  if (e.kind) fields.kind = text(e.kind);
  return { fields };
}

const replacementName = (e) => e.issuedAt.replace(/[^A-Za-z0-9]/g, '') || 'undated';

async function ask(question, hidden = false) {
  const rl = createInterface({ input: process.stdin, output: process.stdout, terminal: true });
  if (hidden) {
    // show the question, then nothing of what is typed
    rl._writeToOutput = (s) => { if (s.includes(question)) rl.output.write(question); };
  }
  const answer = await new Promise((resolve) => rl.question(question, resolve));
  rl.close();
  if (hidden) process.stdout.write('\n');
  return answer;
}

async function signIn(url, email, password) {
  const res = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, returnSecureToken: true }) });
  const body = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(`Signing in was refused (${body?.error?.message ?? `HTTP ${res.status}`}). Check the email and password.`);
  return { token: body.idToken, uid: body.localId, email: body.email ?? email };
}

/** Who a card in the register was issued to, and when, from Firestore's document. */
const holderOf = (d) => ({ name: d?.fields?.name?.stringValue ?? '', issuedAt: d?.fields?.issuedAt?.stringValue ?? '' });

/** Every card in the register, by number. */
async function holdersIn(list, token) {
  const held = new Map();
  let page = '';
  do {
    const res = await fetch(`${list}?pageSize=300${page ? `&pageToken=${encodeURIComponent(page)}` : ''}`, { headers: { Authorization: `Bearer ${token}` } });
    if (res.status === 403) throw new Error('This account may not use the ID register. Ask the CEO to add it in Keystone (Settings › User Accounts), and check the register\'s rules are deployed.');
    if (!res.ok) throw new Error(`The register answered with an error (HTTP ${res.status}).`);
    const body = await res.json();
    for (const d of body.documents ?? []) held.set(d.name.slice(d.name.lastIndexOf('/') + 1), holderOf(d));
    page = body.nextPageToken ?? '';
  } while (page);
  return held;
}

async function create(url, token, document) {
  const res = await fetch(url, { method: 'POST', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: JSON.stringify(document) });
  return res.status;
}

/** The card at this address, or null when there is none to read. */
async function cardAt(url, token) {
  const res = await fetch(url, { headers: { Authorization: `Bearer ${token}` } });
  return res.status === 200 ? holderOf(await res.json()) : null;
}

export async function main(argv, credentials) {
  const dry = argv.includes('--dry-run');
  const file = argv.find((a) => !a.startsWith('--'));
  if (!file) {
    console.error('Usage: node register/migrate.mjs <Register.csv> [--dry-run]');
    return 2;
  }
  const { entries, skipped } = entriesOf(readFileSync(file, 'utf8'));
  const urls = endpoints(project());
  console.log(`Rows in the list: ${entries.length}${skipped.length ? ` (and ${skipped.length} left out)` : ''}`);
  for (const s of skipped) console.log(`  left out, ${s}`);

  const email = credentials?.email ?? await ask('Keystone email: ');
  const password = credentials?.password ?? await ask('Password: ', true);
  const who = await signIn(urls.signIn, email.trim(), password);

  const held = await holdersIn(urls.list, who.token);
  const before = held.size;
  console.log(`Numbers in the register (${urls.where}) before: ${before}`);

  let copied = 0;
  let replacements = 0;
  let already = 0;
  const failed = [];
  const clashes = [];
  for (const e of entries) {
    const number = encodeURIComponent(e.id);
    if (!held.has(e.id)) {
      if (dry) { console.log(`  would copy ${e.id}  ${e.name}`); held.set(e.id, e); copied++; continue; }
      const status = await create(`${urls.list}?documentId=${number}`, who.token, documentOf(e, e.replacement, who));
      if (status === 200) { console.log(`  copied ${e.id}  ${e.name}`); held.set(e.id, e); copied++; continue; }
      // somebody issued it in the register meanwhile: compare with theirs, as with any number already there
      const there = status === 409 || status === 403 ? await cardAt(`${urls.list}/${number}`, who.token) : null;
      if (!there) { failed.push(`${e.id} (HTTP ${status})`); continue; }
      held.set(e.id, there);
    }
    const holder = held.get(e.id);
    if (!samePerson(holder.name, e.name)) {
      // the number was given to two people: the register's card stays, this one is for a person to settle
      console.log(`  NOT copied, the number is somebody else's: ${e.id}  ${e.name}`);
      clashes.push(`${e.id} is ${holder.name}'s in the register${holder.issuedAt ? ` (issued ${holder.issuedAt.slice(0, 10)})` : ''}, and ${e.name}'s in the list`);
      continue;
    }
    // the same card, even one that was a replacement when first copied (a number whose first card is not in the list)
    if (!e.replacement || holder.issuedAt === e.issuedAt) { console.log(`  already there, left as it is: ${e.id}`); already++; continue; }
    // a later row for a number that is already there: a replacement card, kept under the first
    const name = replacementName(e);
    const under = `${urls.list}/${number}/replacements`;
    if (dry) { console.log(`  would copy ${e.id}  ${e.name} (replacement)`); replacements++; continue; }
    const status = await create(`${under}?documentId=${encodeURIComponent(name)}`, who.token, documentOf(e, true, who));
    if (status === 200) { console.log(`  copied ${e.id}  ${e.name} (replacement)`); replacements++; }
    else if (status === 409 || (status === 403 && await cardAt(`${under}/${encodeURIComponent(name)}`, who.token))) { console.log(`  already there, left as it is: ${e.id} (replacement)`); already++; }
    else failed.push(`${e.id} replacement (HTTP ${status})`);
  }

  const after = dry ? null : await holdersIn(urls.list, who.token);
  console.log(`Numbers in the register after: ${after ? after.size : before}${dry ? ' (nothing was written: --dry-run)' : ''}`);
  console.log(`${dry ? 'Would copy' : 'Copied'}: ${copied} number${copied === 1 ? '' : 's'}, ${replacements} replacement${replacements === 1 ? '' : 's'}. Already there: ${already}. Somebody else's: ${clashes.length}. Failed: ${failed.length}.`);
  for (const f of failed) console.log(`  failed: ${f}`);
  for (const c of clashes) console.log(`  given twice: ${c}`);
  if (clashes.length > 0) console.log('Each number given twice needs a person: decide who keeps it, and give the other a new card with a new number in the ID Maker.');
  const missing = after ? [...new Set(entries.map((e) => e.id))].filter((id) => !after.has(id)) : [];
  if (missing.length > 0) console.log(`NOT in the register: ${missing.join(', ')}`);
  else if (after && clashes.length === 0) console.log('Every number in the list is in the register.');
  return failed.length === 0 && missing.length === 0 && clashes.length === 0 ? 0 : 1;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  main(process.argv.slice(2)).then((code) => { process.exitCode = code; }, (e) => { console.error(e.message); process.exitCode = 1; });
}
