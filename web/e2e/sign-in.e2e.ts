import { beforeEach, test } from '@e2e-dev/web';
import { expect } from 'e2e';
import { HR, JUAN, KIOSK, account, offline, open, openSignedOut, ready, signIn, startAgain } from './support/id-maker.ts';
import type { Fixtures } from './support/id-maker.ts';

// The door: the ID maker opens for a Keystone account, and for nobody else.

beforeEach(startAgain);

/** The sign-in is all there is: no tool, no step and no card. */
async function shut(screen: Fixtures['screen']): Promise<void> {
  await expect(screen.getByRole('heading', 'Sign in')).toBeVisible({ timeout: 30_000 });
  await expect(screen.getByRole('button', /^(Issued IDs|Batch from CSV|Printer setting|Card design|Next)/)).toHaveCount(0);
  await expect(screen.getByLabel('Last name')).toHaveCount(0);
}

/** As when somebody comes back to this tab: the page asks again whether the account may be here. */
async function lookedAtAgain(browser: Fixtures['browser']): Promise<void> {
  await browser.evaluate("document.dispatchEvent(new Event('visibilitychange'))");
}

test('nothing opens before signing in, and a wrong password is refused', async ({ app, screen, browser }) => {
  await openSignedOut({ app, screen });
  await shut(screen);
  await signIn(screen, { email: HR.email, password: 'not it' });
  await expect(screen.getByRole('alert').filter({ hasText: 'That email or password is not right' })).toBeVisible();
  // A password box is not for a test to read, but that it was emptied is.
  expect(await browser.evaluate("document.getElementById('password').value")).toBe('');
  await shut(screen);
});

test('a Keystone account opens it, is remembered, and signs out', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await browser.reload();
  await ready(screen);
  // What is kept on this device says neither the password nor the pass that stands for it.
  const kept = String(await browser.evaluate('JSON.stringify({ ...localStorage })'));
  expect(kept).not.toContain(HR.password);
  expect(kept).not.toMatch(/refresh-?token/i);

  await screen.getByLabel('Last name').fill(JUAN.last);
  await screen.getByRole('button', /^Issued IDs/).tap();
  await expect(screen.getByText(`Signed in as ${HR.email}.`, { exact: true })).toBeVisible();
  await screen.getByRole('button', 'Sign out').tap();
  await screen.getByRole('alertdialog').getByRole('button', 'Sign out').tap();
  await shut(screen);
  await browser.reload();
  await shut(screen);

  // Whoever signs in next does not find the card that was left.
  await signIn(screen);
  await ready(screen);
  await expect(screen.getByLabel('Last name')).toHaveValue('');
});

test('a sign-in that is no Keystone account is refused, though it reads the register', async ({ app, screen }) => {
  await openSignedOut({ app, screen });
  await signIn(screen, KIOSK);
  await expect(screen.getByRole('alert').filter({ hasText: 'Ask the CEO to add it in Keystone' })).toBeVisible();
  await shut(screen);
});

test('an account removed from Keystone is put out of an open page, and cannot come back', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await account(app, { member: false, disabled: false });
  await lookedAtAgain(browser);
  await expect(screen.getByRole('alert').filter({ hasText: 'Ask the CEO to add it in Keystone' })).toBeVisible();
  await shut(screen);
  await signIn(screen);
  await expect(screen.getByRole('alert').filter({ hasText: 'Ask the CEO to add it in Keystone' })).toBeVisible();
  await shut(screen);
});

test('an account that was turned off is not let back in by the sign-in it left', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await account(app, { member: true, disabled: true });
  await browser.reload();
  await expect(screen.getByRole('alert').filter({ hasText: 'Your sign-in is no longer accepted' })).toBeVisible({ timeout: 30_000 });
  await shut(screen);
  await signIn(screen);
  await expect(screen.getByRole('alert').filter({ hasText: 'This account has been turned off' })).toBeVisible();
  await shut(screen);
});

test('with no network an open page keeps the card being made, and a new page waits', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await screen.getByLabel('Last name').fill(JUAN.last);
  await offline(app, true);
  await lookedAtAgain(browser);
  await expect(screen.getByLabel('Last name')).toHaveValue(JUAN.last);

  await screen.getByLabel('Last name').fill('');
  await browser.reload();
  await expect(screen.getByRole('alert').filter({ hasText: 'could not reach the shared register' })).toBeVisible({ timeout: 30_000 });
  await expect(screen.getByRole('button', 'Card design')).toHaveCount(0);
  await offline(app, false);
  await screen.getByRole('button', 'Try again').tap();
  await ready(screen);
});
