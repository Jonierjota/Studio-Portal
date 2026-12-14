// Prueba de humo E2E del cliente: invitaciones, inicio de sesión, cambio de organización, inscripción MFA y administración.
// Uso: ver README (sección "Prueba de humo E2E"). Requiere una base recién sembrada con seed-demo.
const { chromium } = require('playwright');
const crypto = require('crypto');
const fs = require('fs');
const lines = fs.readFileSync(process.env.SEED_FILE ?? 'seed.txt', 'utf8').split('\n');
const inv = (email, tenant) => lines.find(l => l.includes(email + ' → ' + tenant)).match(/#token=(\S+)/)[1];
const PASS = 'Clave-de-prueba-e2e-2026';
function b32(s) { const a='ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'; let bits=''; for (const c of s.replace(/=+$/,'')) bits += a.indexOf(c).toString(2).padStart(5,'0'); const out=[]; for (let i=0;i+8<=bits.length;i+=8) out.push(parseInt(bits.slice(i,i+8),2)); return Buffer.from(out); }
function totp(secret, offset=0) { const step = Math.floor(Date.now()/30000)+offset; const buf=Buffer.alloc(8); buf.writeBigUInt64BE(BigInt(step)); const h=crypto.createHmac('sha1', b32(secret)).update(buf).digest(); const o=h[h.length-1]&15; return ((h.readUInt32BE(o)&0x7fffffff)%1e6).toString().padStart(6,'0'); }
(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1280, height: 800 } });
  const page = await ctx.newPage();
  const errors = [];
  page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', e => errors.push(e.message));
  const base = process.env.BASE_URL ?? 'https://localhost:5443';
  for (const [email, tenant] of [['ana@demo.local','demo-a'],['ana@demo.local','demo-b'],['admin-a@demo.local','demo-a']]) {
    const ip = await ctx.newPage();
    await ip.goto(base + '/invitacion#token=' + inv(email, tenant));
    await ip.fill('input[name=password]', PASS);
    await ip.click('button[type=submit]');
    await ip.locator('.alert').first().waitFor(); console.log(email, tenant, '→', await ip.locator('.alert').first().textContent());
    console.log('url tras leer token:', ip.url());
    await ip.close();
  }
  await page.goto(base + '/login');
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/01-login.png' });
  await page.fill('input[name=email]', 'ana@demo.local');
  await page.fill('input[name=password]', PASS);
  await page.click('button[type=submit]');
  await page.waitForURL('**/organizacion**');
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/02-organizacion.png' });
  await page.getByRole('button', { name: 'Organización Demo A' }).click();
  await page.waitForURL('**/inicio');
  await page.getByText('Solicitar vacaciones').waitFor();
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/03-inicio-a.png' });
  await page.selectOption('select', 'demo-b');
  await page.waitForTimeout(800);
  const textB = await page.textContent('main');
  if (textB.includes('Solicitar vacaciones') || !textB.includes('Tablero de ventas')) throw new Error('El contexto de la organización anterior sigue visible.');
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/04-inicio-b.png' });
  await page.goto(base + '/tareas'); await page.waitForTimeout(500);
  await page.goto(base + '/admin/miembros'); await page.waitForTimeout(500);
  if (!page.url().endsWith('/inicio')) throw new Error('Un usuario final abrió la administración.');
  await page.click('text=Salir'); await page.waitForURL('**/login');

  await page.fill('input[name=email]', 'admin-a@demo.local');
  await page.fill('input[name=password]', PASS);
  await page.click('button[type=submit]');
  await page.waitForURL('**/seguridad/mfa');
  await page.click('text=Comenzar');
  await page.click('summary');
  const secret = (await page.textContent('details code')).trim();
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/05-mfa.png' });
  await page.fill('input[name=code]', totp(secret));
  await page.click('text=Activar');
  await page.getByText('Segundo factor activado').waitFor();
  await page.click('text=Continuar');
  await page.waitForURL('**/inicio');
  await page.click('text=Miembros');
  await page.getByText('ana@demo.local').waitFor();
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/06-miembros.png', fullPage: true });
  await page.click('text=Centro de seguridad');
  await page.getByText('Política vigente').waitFor();
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/07-seguridad.png', fullPage: true });
  await page.setViewportSize({ width: 390, height: 800 });
  await page.click('text=☰').catch(() => {});
  await page.screenshot({ path: (process.env.SHOTS ?? '.') + '/08-movil.png' });
  if (errors.length) throw new Error('Errores de consola: ' + JSON.stringify(errors));
  console.log('Prueba de humo E2E aprobada.');
  await browser.close();
})().catch(e => { console.error('FALLO', e); process.exit(1); });
