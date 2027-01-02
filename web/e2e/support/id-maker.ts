import type { App, Screen } from 'e2e';
import type { Browser } from '@e2e-dev/web';

/** The one account of the pretend Firebase (windows/IdMaker.Tests/FakeFirebase.cs). */
export const HR = { email: 'hr@apg.test', password: 'correct horse' } as const;

/** An attendance kiosk's account: it reads the register, and is no member of Keystone (e2e/server/Program.cs). */
export const KIOSK = { email: 'kiosk@apg.test', password: 'kiosk pass' } as const;

/** A drawing of nobody, on a plain wall: no real photograph is ever a test's. */
export const MADE_UP_PERSON = 'e2e/support/made-up-person.png';

/** What the pretend server answers for "no network" (e2e/server/Program.cs). */
const NO_NETWORK = 599;

export interface Fixtures {
  readonly app: App;
  readonly screen: Screen;
  readonly browser: Browser;
}

export interface Issued {
  readonly id: string;
  readonly year: number;
  readonly seq: number;
  readonly name: string;
  readonly title: string;
  readonly issuedAt: string;
}

/** An empty register, and a browser whose every request for Firebase goes to the pretend one. */
export async function startAgain({ app, browser }: Pick<Fixtures, 'app' | 'browser'>): Promise<void> {
  await fetch(`${app.baseUrl}/reset`, { method: 'POST' });
  const cors = { 'access-control-allow-origin': '*', 'access-control-allow-headers': 'authorization, content-type', 'access-control-allow-methods': 'GET, POST, DELETE' };
  await browser.route(/^https:/, async (route) => {
    const { url, method, headers, postData } = route.request;
    if (!new URL(url).hostname.endsWith('.googleapis.com')) return route.abort();
    if (method === 'OPTIONS') return route.fulfill({ status: 204, headers: cors });
    const answer = await fetch(`${app.baseUrl}/fake?url=${encodeURIComponent(url)}`, {
      method,
      headers: headers.authorization ? { authorization: headers.authorization } : {},
      body: method === 'POST' ? (postData ?? '') : undefined,
    });
    if (answer.status === NO_NETWORK) return route.abort();
    return route.fulfill({ status: answer.status, headers: cors, contentType: 'application/json', body: await answer.text() });
  });
}

/** The network to Firebase goes, or comes back. */
export async function offline(app: App, on: boolean): Promise<void> {
  await fetch(`${app.baseUrl}/offline?on=${on}`, { method: 'POST' });
}

/** What the shared register holds. */
export async function register(app: App): Promise<Issued[]> {
  return (await (await fetch(`${app.baseUrl}/register`)).json()) as Issued[];
}

/** An ID somebody issued on another computer. */
export async function issuedElsewhere(app: App, issued: Issued): Promise<void> {
  const reply = await fetch(`${app.baseUrl}/register`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(issued) });
  if (!reply.ok) throw new Error(`The register did not take it: ${reply.status} ${await reply.text()}`);
}

/** HR's account stays as it is, is no longer a member of Keystone, or is turned off. */
export async function account(app: App, now: { readonly member: boolean; readonly disabled: boolean }): Promise<void> {
  await fetch(`${app.baseUrl}/account?member=${now.member}&disabled=${now.disabled}`, { method: 'POST' });
}

/** Opens the page where nobody is signed in: at its sign-in. */
export async function openSignedOut({ app, screen }: Pick<Fixtures, 'app' | 'screen'>): Promise<void> {
  await app.open('/');
  await screen.getByRole('heading', 'Sign in').waitFor({ timeout: 30_000 });
}

/** Fills in the sign-in and sends it. */
export async function signIn(screen: Screen, who: { readonly email: string; readonly password: string } = HR): Promise<void> {
  await screen.getByLabel('Email').fill(who.email);
  await screen.getByLabel('Password').fill(who.password);
  await screen.getByRole('button', 'Sign in', { exact: true }).tap();
}

/** Opens the page for the first time on a device, and signs in as HR. */
export async function open(fixtures: Pick<Fixtures, 'app' | 'screen'>): Promise<void> {
  await openSignedOut(fixtures);
  await signIn(fixtures.screen);
  await ready(fixtures.screen);
}

/** The ID maker is open, at its first step. */
export async function ready(screen: Screen): Promise<void> {
  await screen.getByLabel('Last name').waitFor({ timeout: 30_000 });
}

export async function closeTool(screen: Screen): Promise<void> {
  await screen.getByRole('button', 'Close', { exact: true }).tap();
}

export async function next(screen: Screen): Promise<void> {
  await screen.getByRole('button', 'Next', { exact: true }).tap();
}

export interface Person {
  readonly last: string;
  readonly first: string;
  readonly middle?: string;
  readonly title: string;
  readonly number: string;
}

export const JUAN: Person = { last: 'dela cruz', first: 'juan', middle: 'santos', title: 'IT Associate', number: '124' };

/** Steps 1 and 2 as an operator fills them in, ending on the photo step. */
export async function fillDetails(screen: Screen, who: Person): Promise<void> {
  await screen.getByLabel('Last name').fill(who.last);
  await screen.getByLabel('First name').fill(who.first);
  if (who.middle) await screen.getByLabel('Middle name').fill(who.middle);
  await next(screen);
  await screen.getByLabel('This ID is for').selectOption('An employee');
  await screen.getByRole('radio', who.title, { exact: true }).check();
  await screen.getByRole('textbox', 'Employee number').fill(who.number);
  await next(screen);
}

/** Step 3: chooses a photo and waits until it is on the card. */
export async function choosePhoto(screen: Screen, file: string): Promise<void> {
  await screen.getByLabel('Choose the photo').setInputFiles(file);
  await screen.getByRole('button', 'Choose a different photo').waitFor({ timeout: 60_000 });
}

/** Signs on the pad, which opens by itself on step 4: one wave of the mouse. */
export async function sign({ screen, browser }: Pick<Fixtures, 'screen' | 'browser'>): Promise<void> {
  const box = await screen.getByRole('img', /^Signature pad/).boundingBox();
  if (!box) throw new Error('The signature pad is not on screen.');
  const at = (i: number) => [box.x + box.width * (0.2 + i * 0.03), box.y + box.height * (0.5 + 0.2 * Math.sin(i / 2))] as const;
  await browser.mouse.move(...at(0));
  await browser.mouse.down();
  for (let i = 1; i < 20; i++) await browser.mouse.move(...at(i));
  await browser.mouse.up();
  await screen.getByRole('button', 'Use this signature').tap();
}

/** A whole card, from the name to the last step, where it is checked and saved. */
export async function makeCard({ screen, browser }: Pick<Fixtures, 'screen' | 'browser'>, who: Person): Promise<void> {
  await fillDetails(screen, who);
  await choosePhoto(screen, MADE_UP_PERSON);
  await next(screen);
  await sign({ screen, browser });
  await next(screen);
  await screen.getByRole('heading', 'Is everything correct?').waitFor();
}
