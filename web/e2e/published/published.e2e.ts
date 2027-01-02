import { test } from '@e2e-dev/web';
import { expect } from 'e2e';

test('the page opens as Cloudflare serves it, under its own content policy', async ({ app, screen }) => {
  await app.open('/');
  await expect(screen.getByRole('heading', 'Sign in')).toBeVisible({ timeout: 30_000 });
  await expect(screen.getByRole('button', 'Card design')).toHaveCount(0);

  const page = await fetch(app.baseUrl);
  expect(page.headers.get('content-security-policy')).toContain("frame-ancestors 'none'");
  expect(page.headers.get('cache-control')).toBe('no-cache');
  const model = await fetch(new URL('/vision/modnet.onnx', app.baseUrl), { method: 'HEAD' });
  expect(model.status).toBe(200);
  expect(model.headers.get('cache-control')).toBe('public, max-age=604800');
  expect((await fetch(new URL('/_headers', app.baseUrl))).status).toBe(404);
});
