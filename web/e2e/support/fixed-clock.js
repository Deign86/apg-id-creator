// Runs in the page before its own code (initScripts in e2e.config.ts). Every page opens at 10:00 on December 1, 2026 in
// Manila and ticks from there, so the year offered for a new number is always the one on test/golden-front.png.
(() => {
  const RealDate = Date;
  const offset = RealDate.parse('2026-12-01T10:00:00+08:00') - RealDate.now();

  class TestDate extends RealDate {
    constructor(...args) {
      if (args.length === 0) super(RealDate.now() + offset);
      else super(...args);
    }

    static now() {
      return RealDate.now() + offset;
    }
  }

  globalThis.Date = TestDate;
})();
