// Card reader protocol (Web Serial), ported from ReaderNew/*.cs
let port, rd, wr, buf = [], stop = false, busy = false, readerVersion = '';
const st = t => { const el = $('st'); if (el) el.textContent = t; };
const stDetail = t => { const el = $('stDetail'); if (el) el.textContent = t; };
const sleep = ms => new Promise(r => setTimeout(r, ms));

const R_CODES = {
  0x30: 'NoCard', 0x31: 'CardOverMag', 0x32: 'CardOverThermal',
  0x33: 'CardBetweenThermalDispenser', 0x34: 'CardInSlot',
  0x36: 'CardNotInDispenser', 0x37: 'ShutterError', 0x38: 'CardJammed'
};
const P_CODES = {
  0x30: 'NoError', 0x31: 'CommandError', 0x32: 'ParamError',
  0x33: 'ReadError', 0x34: 'WriteError', 0x35: 'CardJam', 0x36: 'SensorError'
};
const S_CODES = {
  0x30: 'JobEnd', 0x31: 'EmptyDispenser', 0x32: 'FullDispenser',
  0x33: 'ExecutingCommand', 0x34: 'DispenserNearEmpty'
};
function fmtRPS(r) {
  const rn = R_CODES[r.R] || ('0x' + r.R.toString(16));
  const pn = P_CODES[r.P] || ('0x' + r.P.toString(16));
  const sn = S_CODES[r.S] || ('0x' + r.S.toString(16));
  return `${readerVersion ? readerVersion + ' · ' : ''}R:${rn} · P:${pn} · S:${sn}`;
}

async function connect() {
  if (!navigator.serial) throw Error('This browser does not support Web Serial (use Chrome or Edge on desktop).');
  if (port) return st('Already connected');
  const p = await navigator.serial.requestPort();
  await p.open({ baudRate: +$('baud').value, parity: $('par').value });
  port = p;
  rd = p.readable.getReader();
  wr = p.writable.getWriter();
  (async () => {
    for (;;) {
      const { value, done } = await rd.read();
      if (done) break;
      buf.push(...value);
    }
  })().catch(e => st(e.message));

  await job(async () => {
    const stRes = await cmd([0x20, 0, 0, 0]);
    try {
      const vRes = await cmd([0x11, 0, 0, 0]);
      readerVersion = new TextDecoder().decode(Uint8Array.from(vRes.data)).replace(/\0+$/, '');
    } catch { readerVersion = ''; }
    if (stRes.R === 0x31 || stRes.R === 0x32 || stRes.R === 0x33 || stRes.R === 0x34) {
      st('Ejecting leftover card...');
      await out();
    }
    await cmd([0x10, 0, 0, 0, 0x30, 0x30]);
    stDetail(fmtRPS(stRes));
  });
  st('Connected');
  const btn = $('btnConnectReader');
  if (btn) btn.textContent = 'Disconnect';
}

async function disconnect() {
  if (!port) return;
  try { await rd?.cancel(); } catch {}
  try { rd?.releaseLock(); } catch {}
  try { wr?.releaseLock(); } catch {}
  try { await port.close(); } catch {}
  port = rd = wr = null;
  buf = [];
  readerVersion = '';
  st('Disconnected');
  stDetail('Idle');
  const btn = $('btnConnectReader');
  if (btn) btn.textContent = 'Connect';
}

async function toggleConnect() {
  if (port) await disconnect();
  else await connect();
}

async function job(f) {
  if (!port) throw Error('Please connect the card reader first.');
  if (busy) throw Error('Reader is currently busy.');
  busy = true;
  stop = false;
  try { return await f(); }
  finally { busy = false; }
}

async function byte() {
  for (let i = 0; i < 200; i++) {
    if (buf.length) return buf.shift();
    await sleep(5);
  }
  throw Error('Reader did not respond (timeout).');
}

const enq = () => wr.write(Uint8Array.of(5));

async function frame() {
  let b;
  do {
    b = await byte();
    if (b === 255) throw Error('Invalid serial response');
  } while (b !== 2);
  const n = await byte(), d = [];
  for (let i = 0; i < n; i++) d.push(await byte());
  const sum = d.pop();
  if (d.reduce((a, x) => a ^ x, n) !== sum) throw Error('Invalid serial checksum');
  d.pop();
  return d;
}

async function reply() {
  for (;;) {
    const d = await frame();
    const r = { R: d[1], P: d[2], S: d[3], data: d.slice(4) };
    stDetail(fmtRPS(r));
    if (r.S !== 0x33) return r;
    await sleep(20);
    await enq();
  }
}

async function sendOnly(req) {
  buf = [];
  const body = [...req, 3], n = body.length + 1;
  await wr.write(Uint8Array.from([2, n, ...body, body.reduce((a, x) => a ^ x, n)]));
  let b;
  do b = await byte(); while (b !== 6 && b !== 255);
}

async function cmd(req) {
  await sendOnly(req);
  await enq();
  return reply();
}

function check(r) {
  if (r.P !== 0x30) throw Error(`Reader error: ${P_CODES[r.P] || ('0x' + r.P.toString(16))}`);
  return r;
}

async function until(req, done) {
  let r = check(await cmd(req));
  while (!(r.S === 0x30 && done(r.R))) {
    if (stop) throw Error('Cancelled by user');
    await sleep(100);
    await enq();
    r = check(await reply());
  }
  return r;
}

const readCmd = mode => [0x33, 0, 0, 0, mode, 0x31, 0x36];
const insert = () => { st('Insert a card into the reader...'); return until(readCmd(0x32), R => R === 0x31); };
const out = async () => {
  st('Ejecting card...');
  await until([0x80, 0, 0, 0], R => R === 0x30);
  st('Done (take your card)');
};

async function eject() { await job(out); }
async function cancel() {
  if (busy) { stop = true; return; }
  await job(() => cmd([0x40, 0, 0, 0]));
  st('Cancelled');
}

async function readCard() {
  const data = await job(async () => {
    await insert();
    st('Reading card...');
    const r = check(await cmd(readCmd(0x30)));
    await out();
    return r.data;
  });
  const b64str = btoa(String.fromCharCode(...data));
  await open1('Reader ' + new Date().toLocaleString(), b64str);
  st('Card read & loaded into editor');
}

async function writeRawToCard(rawB64) {
  const data = [...atob(rawB64)].map(c => c.charCodeAt(0));
  const verify = $('chkVerifyWrite') ? $('chkVerifyWrite').checked : true;
  await job(async () => {
    let useDispenser = false;
    try {
      const hasCards = await cmd([0xB0, 0, 0, 0, 0x30]);
      if (hasCards.R === 0x30 && hasCards.P === 0x30 && (hasCards.S === 0x30 || hasCards.S === 0x32)) {
        useDispenser = confirm('Dispenser has cards in stock! Pull a blank card from the dispenser?\n(Cancel = insert card manually)');
      }
    } catch {}
    if (useDispenser) {
      st('Pulling card from dispenser...');
      check(await cmd([0xB0, 0, 0, 0, 0x31]));
    } else {
      await insert();
    }
    st('Writing to card...');
    check(await cmd([0x53, 0, 0, 0, 0x30, 0x31, 0x36, ...data]));
    if (verify) {
      st('Verifying card data...');
      const v = check(await cmd(readCmd(0x30)));
      if (v.data.join() !== data.join()) {
        await out();
        throw Error('Verification failed: card data does not match source!');
      }
    }
    await out();
    st(verify ? 'Card written & verified!' : 'Card written successfully!');
  });
}

async function writeCard() {
  if (!card) throw Error('Open or create a card in the editor first.');
  if (!confirm('Write the currently open card to a physical card? Existing card data will be overwritten.')) return;
  const { raw } = await api('save', { ...card, version: $('sv').value });
  await writeRawToCard(raw);
}

async function printImageBytes(w, h, x, y, bytes) {
  await job(async () => {
    st('Sending image to card printer...');
    const seqCount = Math.floor(bytes.length / 237);
    for (let i = 0; i < bytes.length; i += 237) {
      const chunk = bytes.slice(i, Math.min(bytes.length, i + 237));
      await sendOnly([
        0x7B, 0, 0, 0, 0x30, 0x30,
        (w >> 8) & 0xFF, w & 0xFF,
        (h >> 8) & 0xFF, h & 0xFF,
        (x >> 8) & 0xFF, x & 0xFF,
        (y >> 8) & 0xFF, y & 0xFF,
        Math.floor(i / 237), seqCount,
        ...chunk
      ]);
    }
    await enq();
    check(await reply());
    st('Image print completed!');
  });
}

async function testPrint() {
  await printImageBytes(128, 128, 0, 0, new Uint8Array(1024));
}
