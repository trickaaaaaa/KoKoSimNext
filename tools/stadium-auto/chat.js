#!/usr/bin/env node
// claude.ai の「新規作成 → デザイン」を専用の Chrome で操作する（run.py から呼ぶ）。
//   node chat.js login                         ログイン画面を開く（人がログインする。1回だけ）
//   node chat.js new    <依頼文.md>            新しいデザインのチャットを作って送る。最後の行に URL
//   node chat.js reply  <URL> <依頼文.md>      同じチャットに手直しを頼む
//   node chat.js wait   <URL> <秒>             応答が終わるまで待つ
//   node chat.js fetch  <URL> <モデル名> <出力先>  最新の OBJ と MTL を保存する
// 決まり:
//   - 自分が起動した Chrome（専用プロフィール）だけにつなぐ。ポートの持ち主のプロフィールを必ず確かめる
//   - claude.ai 以外のタブと、サイドバーの会話履歴は読まない
// 終了コード: 0＝成功／3＝未ログイン／4＝時間切れ／1＝そのほか
const fs = require('fs'), os = require('os'), path = require('path');
const { spawn, execFileSync } = require('child_process');
const CACHE = path.join(os.homedir(), '.cache', 'kokosim-stadium-auto');
const { chromium } = require(path.join(CACHE, 'node_modules', 'playwright-core'));
const PROFILE = path.join(os.homedir(), '.cache', 'kokosim-claude-design-profile');
const PORT = Number(process.env.STADIUM_CHROME_PORT || 9447);
const CHROME = '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const sleep = ms => new Promise(r => setTimeout(r, ms));
const sh = (c, a) => { try { return execFileSync(c, a, { encoding: 'utf8' }); } catch { return ''; } };
const die = (code, msg) => { console.error(msg); process.exit(code); };

// 送信とダウンロードは1つずつ行う（保存先の指定は Chrome 全体に効くので、同時に走ると混ざる）。待つ間は並行してよい
const LOCK = path.join(CACHE, 'chat.lock');
async function lock() {
  for (let i = 0; i < 600; i++) {
    try { fs.writeFileSync(LOCK, String(process.pid), { flag: 'wx' }); process.on('exit', () => fs.rmSync(LOCK, { force: true })); return; } catch { }
    let pid = 0; try { pid = Number(fs.readFileSync(LOCK, 'utf8')); } catch { }
    if (pid && !sh('ps', ['-o', 'pid=', '-p', String(pid)]).trim()) fs.rmSync(LOCK, { force: true });   // 前の持ち主は落ちている
    await sleep(1000);
  }
  die(1, 'ほかの chat.js が終わらない');
}
function portOwner() {
  const pid = sh('lsof', ['-nP', '-t', `-iTCP:${PORT}`, '-sTCP:LISTEN']).trim().split('\n')[0];
  return pid ? sh('ps', ['-ww', '-o', 'command=', '-p', pid]) : '';
}
async function connect() {
  let owner = portOwner();
  if (owner && !owner.includes(`--user-data-dir=${PROFILE}`)) die(1, `ポート ${PORT} は別のプログラムが使っている。STADIUM_CHROME_PORT で別の番号を指定する`);
  if (!owner) {
    fs.mkdirSync(PROFILE, { recursive: true, mode: 0o700 });
    // node が Intel 版だと Chrome も Intel 版で起動し、変換しながら動いて使い物にならない＝arm64 を指定する
    const arm = sh('sysctl', ['-n', 'hw.optional.arm64']).trim() === '1';
    spawn(arm ? '/usr/bin/arch' : CHROME, [...(arm ? ['-arm64', CHROME] : []), `--user-data-dir=${PROFILE}`, `--remote-debugging-port=${PORT}`, '--remote-debugging-address=127.0.0.1',
      '--no-first-run', '--no-default-browser-check', '--window-size=1400,950', 'about:blank'], { detached: true, stdio: 'ignore' }).unref();
    for (let i = 0; i < 60 && !portOwner(); i++) await sleep(1000);
    owner = portOwner();
    if (!owner.includes(`--user-data-dir=${PROFILE}`)) die(1, '専用の Chrome を起動できない');
  }
  return (await chromium.connectOverCDP(`http://127.0.0.1:${PORT}`, { timeout: 90000 })).contexts()[0];
}
async function open(ctx, url) {
  const id = (url.match(/chat\/([0-9a-f-]+)/) || [])[1];
  let p = id && ctx.pages().find(x => x.url().includes(id));
  if (!p) { p = await ctx.newPage(); await p.goto(url, { waitUntil: 'domcontentloaded' }); }
  await sleep(5000);
  if (/\/login|claude\.com/.test(p.url())) die(3, '未ログイン。`node tools/stadium-auto/chat.js login` を実行して、開いた Chrome でログインする');
  return p;
}
const busy = p => p.evaluate(() => [...document.querySelectorAll('button')].some(b => /応答を停止|Stop response/i.test(b.getAttribute('aria-label') || '')));
async function send(p, file, onSent) {
  const text = fs.readFileSync(file, 'utf8');
  const box = p.locator('[data-testid=chat-input]').first();
  await box.waitFor({ timeout: 60000 });
  await box.click();
  await p.keyboard.insertText(text);
  await sleep(1500);
  if ((await box.innerText()).length < text.length * 0.7) die(1, '入力欄に全文が入らなかった（送信していない）');
  await p.locator('[data-testid=chat-input-send]').first().click();
  if (onSent) onSent();
  for (let i = 0; i < 30; i++) { if (await busy(p)) return; await sleep(1000); }
  die(1, '送信したが応答が始まらない');
}
const cmds = {
  async login() { const p = await (await connect()).newPage(); await p.goto('https://claude.ai/login?returnTo=%2Fartifacts'); await p.bringToFront(); console.log('開いた Chrome でログインしてください'); },
  async new(file) {
    const p = await open(await connect(), 'https://claude.ai/artifacts');
    const tile = p.locator('main').getByRole('button', { name: /^(デザイン|Design)$/ }).first();
    try { await tile.click({ timeout: 60000 }); }
    catch { await p.reload({ waitUntil: 'domcontentloaded' }); await tile.click({ timeout: 90000 }); }   // 開いた直後は重い
    await p.waitForURL(/\/chat\//, { timeout: 60000 });
    await sleep(4000);
    // 送信を押した直後に出す。応答が始まらず失敗しても、呼び出し側が URL を残せる（最後の行にも出す）。
    // 送信の前の失敗では出さない＝空のチャットを待ち続けず、次の実行で作り直す
    await send(p, file, () => console.log(p.url().split(/[?#]/)[0]));
    console.log(p.url().split(/[?#]/)[0]);
  },
  async reply(url, file) { await send(await open(await connect(), url), file); console.log(url); },
  async wait(url, sec) {
    const p = await open(await connect(), url), end = Date.now() + Number(sec) * 1000;
    let idle = 0;   // 道具の切れ目で一瞬止まって見えるので、20秒続けて止まっていたら完了とみなす
    while (Date.now() < end) { idle = (await busy(p)) ? 0 : idle + 1; if (idle >= 4) return console.log('完了'); await sleep(5000); }
    die(4, '時間切れ');
  },
  async fetch(url, model, out) {
    const ctx = await connect(), p = await open(ctx, url);
    fs.mkdirSync(out, { recursive: true });
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'stadium-'));
    const s = await ctx.newCDPSession(p), names = {};
    await s.send('Browser.setDownloadBehavior', { behavior: 'allowAndName', downloadPath: tmp, eventsEnabled: true });
    s.on('Browser.downloadWillBegin', e => { names[e.guid] = { name: e.suggestedFilename }; });
    s.on('Browser.downloadProgress', e => { if (e.state === 'completed' && names[e.guid]) names[e.guid].done = true; });
    // ファイルのカードは表示名に拡張子が無い（OBJ も MTL も同じ名前）。新しいものから順に押し、ファイル名で見分ける
    const want = new Set([`${model}-stadium.obj`, `${model}-stadium.mtl`]);
    const bs = p.getByRole('button', { name: /.(をダウンロード)$|^Download ./ });
    for (let i = await bs.count() - 1; i >= 0 && want.size; i--) {
      const before = Object.keys(names).length;
      await bs.nth(i).evaluate(e => e.click());   // カードに重なっていて、通常のクリックは届かない
      for (let k = 0; k < 30; k++) { await sleep(500); const v = Object.values(names); if (v.length > before && v.every(x => x.done)) break; }
      for (const [g, v] of Object.entries(names)) if (v.done && want.delete(v.name)) { fs.copyFileSync(path.join(tmp, g), path.join(out, v.name)); console.log(path.join(out, v.name)); }
    }
    await s.send('Browser.setDownloadBehavior', { behavior: 'default' });
    fs.rmSync(tmp, { recursive: true, force: true });
    if (!want.size) await p.close();   // 数をこなすとタブが溜まるので閉じる（続きは URL から開き直す）
    if (want.size) die(1, `保存できなかった: ${[...want].join(', ')}`);
  },
};
const [cmd, ...args] = process.argv.slice(2);
if (!cmds[cmd]) die(1, '使い方: chat.js login|new|reply|wait|fetch（このファイルの先頭を参照）');
(cmd === 'wait' ? Promise.resolve() : lock()).then(() => cmds[cmd](...args)).then(() => process.exit(0), e => die(1, String(e.message).slice(0, 800)));
