// A newer version of this page. Each one published has its name in version.json, and this page has its own in the
// "build" tag (build.sh puts both in). A page left open since before is offered the new one, never made to take it:
// opening the page again is the browser's to ask about while an ID is started (browser.js guard).
{
  const mine = document.querySelector('meta[name="build"]').content;
  const notice = document.getElementById('update');
  let put = '';                                           // the version put off with Later

  async function look() {
    try {
      const answer = await fetch('/version.json', { cache: 'no-store' });
      if (!answer.ok) return;
      const { build } = await answer.json();
      notice.hidden = build === mine || build === put;
      notice.dataset.build = build;
    } catch (e) {
      // Out of reach, or not an answer of ours: nothing to say, and the next look asks again.
      if (!(e instanceof TypeError || e instanceof SyntaxError)) throw e;
    }
  }

  document.getElementById('update-now').addEventListener('click', () => location.reload());
  document.getElementById('update-later').addEventListener('click', () => { put = notice.dataset.build; notice.hidden = true; });
  setTimeout(look, 4_000);
  setInterval(look, 4 * 60 * 60 * 1000);
}
