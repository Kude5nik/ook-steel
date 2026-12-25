// Makes the pictures of the install guide: node shot.js <output folder>
const { chromium } = require('playwright'), path = require('path');
(async () => {
  const out = process.argv[2], b = await chromium.launch();
  for (const lang of ['ru', 'en']) {
    const p = await (await b.newContext({ deviceScaleFactor: 2, viewport: { width: 1100, height: 900 } })).newPage();
    await p.goto('file://' + path.join(__dirname, 'pictures.html') + '#' + lang);
    await p.waitForLoadState('networkidle');
    for (const e of await p.$$('.pic')) await e.screenshot({ path: path.join(out, lang, await e.getAttribute('id') + '.png') });
  }
  await b.close();
})();
