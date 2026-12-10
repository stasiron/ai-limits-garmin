#!/usr/bin/env node
// AI Limits for Garmin - PC agent.
// Reads Claude and Antigravity usage limits WITHOUT spending any model tokens:
//  - Claude: the read-only /api/oauth/usage endpoint Claude Code itself uses for /usage,
//    called with the user's own Claude Code login (or data from the Claude Code status line).
//  - Antigravity: RetrieveUserQuotaSummary (fallback GetUserStatus) of the local Antigravity
//    language server (127.0.0.1), the same data the IDE shows in its quota panel.
// Publishes ~60 bytes of percentages to an ntfy topic that only the paired watch knows.
// No dependencies: Node >= 18.

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import https from 'node:https';
import http from 'node:http';
import crypto from 'node:crypto';
import { execFile } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const DIR = path.join(os.homedir(), '.ai-limits-garmin');
const CFG = path.join(DIR, 'config.json');
const STATE = path.join(DIR, 'state.json');
const STATUSLINE = path.join(DIR, 'claude-statusline.json'); // written only by the status line hook
const LOCK = path.join(DIR, 'agent.pid');      // running agent ("run")
const CYCLE_LOCK = path.join(DIR, 'cycle.lock'); // serializes cycles (run / once / setup)
const SELF = fileURLToPath(import.meta.url);
const SYS32 = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32');
const PWSH = path.join(SYS32, 'WindowsPowerShell', 'v1.0', 'powershell.exe');

const TICK_MS = 5 * 60e3;          // agent cycle
const CLAUDE_API_EVERY = 10 * 60;  // s, gentle polling of the usage endpoint
const PUB_MIN_GAP = 10 * 60;       // s, never publish more often (ntfy.sh free tier friendly)
const PUB_HEARTBEAT = 30 * 60;     // s, republish unchanged data so the watch sees it is fresh
const H5 = 5 * 3600;
const MAX_AGE = 8 * 86400;         // s, source data older than this is not published at all

const now = () => Math.floor(Date.now() / 1000);
const log = (...a) => console.log(new Date().toISOString().slice(11, 19), ...a);

function readJson(f, def) { try { return JSON.parse(fs.readFileSync(f, 'utf8')); } catch { return def; } }
// Atomic: readers never see a half-written file.
function writeJson(f, v) {
  fs.mkdirSync(path.dirname(f), { recursive: true });
  const tmp = `${f}.${process.pid}.tmp`;
  fs.writeFileSync(tmp, JSON.stringify(v, null, 2));
  fs.renameSync(tmp, f);
}
const sleep = ms => new Promise(r => setTimeout(r, ms));

function loadConfig() {
  let c = readJson(CFG, null);
  if (!c) {
    // 16 chars of [a-z0-9] = ~82 bits: the topic is unguessable, it is the pairing code.
    const abc = 'abcdefghijkmnpqrstuvwxyz23456789';
    const code = Array.from(crypto.randomBytes(16), b => abc[b % abc.length]).join('');
    c = { topic: 'ail' + code, server: 'https://ntfy.sh' };
    writeJson(CFG, c);
  }
  return c;
}

function toEpoch(v) {
  if (v == null) return 0;
  if (typeof v === 'number') return Math.floor(v > 1e12 ? v / 1000 : v);
  const t = Date.parse(v); return Number.isFinite(t) ? Math.floor(t / 1000) : 0;
}
const pct = v => (typeof v === 'number' && Number.isFinite(v)) ? Math.max(0, Math.min(100, Math.round(v))) : -1;

function request(url, { method = 'GET', headers = {}, body, timeout = 8000, insecureLocal = false } = {}) {
  return new Promise((res0, rej0) => {
    let done = false;
    const resolve = v => { if (!done) { done = true; res0(v); } };
    const reject = e => { if (!done) { done = true; rej0(e); } };
    const u = new URL(url);
    const lib = u.protocol === 'https:' ? https : http;
    const opts = { method, headers, timeout };
    // Antigravity's local server uses a self-signed cert; only ever relaxed for 127.0.0.1.
    if (insecureLocal && u.hostname === '127.0.0.1') opts.rejectUnauthorized = false;
    const req = lib.request(u, opts, res => {
      let d = ''; res.setEncoding('utf8');
      res.on('data', c => { d += c; if (d.length > 2e6) { reject(new Error('response too large')); req.destroy(); } });
      res.on('end', () => resolve({ status: res.statusCode, body: d }));
      res.on('error', reject);
      res.on('aborted', () => reject(new Error('aborted')));
      res.on('close', () => reject(new Error('connection closed')));
    });
    // Hard deadline covers a server that stalls mid-body.
    const hard = setTimeout(() => { reject(new Error('timeout')); req.destroy(); }, timeout + 2000);
    const clear = () => clearTimeout(hard);
    req.on('close', clear);
    req.on('timeout', () => req.destroy(new Error('timeout')));
    req.on('error', reject);
    if (body) req.write(body);
    req.end();
  });
}

function run(cmd, args) {
  return new Promise(res => execFile(cmd, args, { timeout: 15000, windowsHide: true, maxBuffer: 8e6 },
    (err, out) => res(err ? '' : String(out))));
}

// ---------------- Claude ----------------

async function claudeCredentials() {
  const f = path.join(process.env.CLAUDE_CONFIG_DIR || path.join(os.homedir(), '.claude'), '.credentials.json');
  let j = readJson(f, null);
  if (!j && process.platform === 'darwin') {
    const out = await run('security', ['find-generic-password', '-s', 'Claude Code-credentials', '-w']);
    try { j = JSON.parse(out); } catch { /* none */ }
  }
  return j?.claudeAiOauth || null;
}

async function readClaudeApi(state) {
  const t = now();
  if (t < (state.claudeApiNext || 0)) return;
  state.claudeApiNext = t + CLAUDE_API_EVERY;
  let cr = await claudeCredentials();
  const expired = c => !c?.accessToken || (c.expiresAt && c.expiresAt < Date.now() + 60e3);
  let usageText = null;
  if (expired(cr)) {
    // Never refresh the token ourselves. Claude Code's own local /usage command
    // (0 turns, 0 tokens) refreshes its login the official way; then we read JSON.
    usageText = await claudeUsageCommand();
    cr = await claudeCredentials();
  }
  if (expired(cr)) {
    const p = parseUsageText(usageText);
    if (p) { state.claude = { ...p, ts: t, src: 'cli' }; state.claudeErr = null; }
    else state.claudeErr = cr ? 'token expired, `claude` CLI not found' : 'no Claude Code login';
    return;
  }
  try {
    const r = await request('https://api.anthropic.com/api/oauth/usage', {
      headers: { Authorization: `Bearer ${cr.accessToken}`, 'anthropic-beta': 'oauth-2025-04-20', 'User-Agent': 'ai-limits-garmin/1.0', Accept: 'application/json' },
    });
    if (r.status === 429) { state.claudeApiNext = t + 30 * 60; state.claudeErr = 'rate limited'; return; }
    if (r.status !== 200) { state.claudeErr = 'HTTP ' + r.status; return; }
    const j = JSON.parse(r.body);
    state.claude = {
      h5: pct(j.five_hour?.utilization), h5r: toEpoch(j.five_hour?.resets_at),
      w: pct(j.seven_day?.utilization), wr: toEpoch(j.seven_day?.resets_at), ts: t, src: 'api',
    };
    state.claudeErr = null;
  } catch (e) { state.claudeErr = e.message; }
}

async function claudeUsageCommand() {
  const env = { ...process.env };
  for (const k of Object.keys(env)) if (/^CLAUDE_?CODE|^CLAUDECODE$|^ANTHROPIC_BASE_URL$/.test(k)) delete env[k];
  const args = ['-p', '/usage', '--output-format', 'json'];
  const [cmd, argv] = process.platform === 'win32' ? [path.join(SYS32, 'cmd.exe'), ['/d', '/s', '/c', 'claude', ...args]] : ['claude', args];
  const out = await new Promise(res => execFile(cmd, argv, { timeout: 60000, windowsHide: true, env, maxBuffer: 4e6 },
    (err, o) => res(err ? '' : String(o))));
  try {
    const j = JSON.parse(out.slice(out.indexOf('{')));
    // Safety net: this must be the local command, never a model turn.
    if (j.local_command === 'usage' && !j.num_turns) return j.result || '';
  } catch { /* not available */ }
  return null;
}

// Fallback only (no reset times): "Current session: 80% used", "Current week (all models): 6% used".
function parseUsageText(s) {
  if (!s) return null;
  const h5 = s.match(/Current session:\s*(\d+)%/i), w = s.match(/Current week \(all models\):\s*(\d+)%/i);
  return h5 || w ? { h5: h5 ? +h5[1] : -1, h5r: 0, w: w ? +w[1] : -1, wr: 0 } : null;
}

// Claude Code status line hook: zero extra requests, data arrives with every prompt.
async function statusline() {
  let input = '';
  for await (const c of process.stdin) input += c;
  let j = {}; try { j = JSON.parse(input); } catch { /* ignore */ }
  const rl = j.rate_limits;
  if (rl) {
    const c = {
      h5: pct(rl.five_hour?.used_percentage), h5r: toEpoch(rl.five_hour?.resets_at),
      w: pct(rl.seven_day?.used_percentage), wr: toEpoch(rl.seven_day?.resets_at), ts: now(), src: 'statusline',
    };
    writeJson(STATUSLINE, c); // the agent merges it; never touches state.json
    process.stdout.write(`5h ${c.h5}% · 7d ${c.w}%`);
  }
}

// ---------------- Antigravity ----------------

let agCache = null; // { port, csrf, pid }

async function agProcesses() {
  const list = [];
  if (process.platform === 'win32') {
    const out = await run(PWSH, ['-NoProfile', '-NonInteractive', '-Command',
      "Get-CimInstance Win32_Process -Filter \"Name like 'language_server%'\" | Select-Object ProcessId,CommandLine | ConvertTo-Json -Compress"]);
    let arr = []; try { arr = JSON.parse(out || '[]'); } catch { /* none */ }
    for (const p of [].concat(arr)) if (p?.CommandLine) list.push({ pid: p.ProcessId, cmd: p.CommandLine });
  } else {
    const out = await run('ps', ['-axo', 'pid=,command=']);
    for (const l of out.split('\n')) {
      const m = l.trim().match(/^(\d+)\s+(.*language_server.*)$/);
      if (m) list.push({ pid: +m[1], cmd: m[2] });
    }
  }
  return list
    .filter(p => /antigravity/i.test(p.cmd))
    .map(p => ({ pid: p.pid, csrf: p.cmd.match(/--csrf_token[= ]+"?([\w-]+)/)?.[1], ext: +(p.cmd.match(/--extension_server_port[= ]+(\d+)/)?.[1] || 0) }))
    .filter(p => p.csrf);
}

async function listeningPorts(pid) {
  const ports = new Set();
  if (process.platform === 'win32') {
    const out = await run('netstat', ['-ano', '-p', 'TCP']);
    for (const l of out.split('\n')) {
      const m = l.trim().split(/\s+/);
      if (m.length >= 5 && /LISTEN/i.test(m[3]) && +m[4] === pid) ports.add(+m[1].split(':').pop());
    }
  } else {
    const out = await run('lsof', ['-nP', '-iTCP', '-sTCP:LISTEN', '-a', '-p', String(pid)]);
    for (const m of out.matchAll(/:(\d+) \(LISTEN\)/g)) ports.add(+m[1]);
  }
  return [...ports];
}

async function agCall(port, csrf, method, proto = 'http') {
  const body = JSON.stringify({ metadata: { ideName: 'antigravity', extensionName: 'antigravity', locale: 'en' } });
  try {
    const r = await request(`${proto}://127.0.0.1:${port}/exa.language_server_pb.LanguageServerService/${method}`, {
      method: 'POST', body, timeout: 3000, insecureLocal: true,
      headers: { 'Content-Type': 'application/json', 'Connect-Protocol-Version': '1', 'X-Codeium-Csrf-Token': csrf },
    });
    if (r.status === 200) return JSON.parse(r.body);
  } catch { /* unreachable */ }
  return null;
}

function alive(pid) { try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; } }

// Antigravity >= 2.34 ("hub") writes ~/.gemini/antigravity/daemon/hub_<port>.json {pid, httpPort, httpsPort, csrfToken}.
function agHubEndpoints() {
  const d = path.join(os.homedir(), '.gemini', 'antigravity', 'daemon');
  let files = []; try { files = fs.readdirSync(d).filter(f => /^hub_\d+\.json$/.test(f)); } catch { return []; }
  const mtime = f => { try { return fs.statSync(path.join(d, f)).mtimeMs; } catch { return 0; } };
  return files.map(f => ({ f, m: mtime(f), j: readJson(path.join(d, f), {}) }))
    .filter(x => x.j.csrfToken && x.j.pid && alive(x.j.pid))
    .sort((a, b) => b.m - a.m)
    .flatMap(x => [{ port: x.j.httpPort, proto: 'http', csrf: x.j.csrfToken }, { port: x.j.httpsPort, proto: 'https', csrf: x.j.csrfToken }])
    .filter(e => e.port);
}

// Older Antigravity: token on the language server command line.
async function agLegacyEndpoints() {
  const out = [];
  for (const p of await agProcesses()) {
    const ports = await listeningPorts(p.pid);
    if (p.ext) ports.push(p.ext);
    for (const port of ports) out.push({ port, proto: 'https', csrf: p.csrf }, { port, proto: 'http', csrf: p.csrf });
  }
  return out;
}

async function agQuery(ep) {
  const q = await agCall(ep.port, ep.csrf, 'RetrieveUserQuotaSummary', ep.proto);
  if (q?.response) return { q };
  const s = await agCall(ep.port, ep.csrf, 'GetUserStatus', ep.proto);
  return s?.userStatus ? { s } : null;
}

async function readAntigravity(state) {
  let r = agCache ? await agQuery(agCache) : null;
  if (!r) {
    agCache = null;
    const eps = agHubEndpoints();
    if (!eps.length) eps.push(...await agLegacyEndpoints());
    for (const ep of eps) { r = await agQuery(ep); if (r) { agCache = ep; break; } }
  }
  if (!r) { state.agErr = 'Antigravity not running'; return; }
  const t = now();
  let h5 = -1, h5r = 0, w = -1, wr = 0;
  const take = (win, rem, reset) => {
    const used = pct((1 - (typeof rem === 'number' ? rem : 0)) * 100), rs = toEpoch(reset);
    if (win === 'weekly') { if (used > w) { w = used; wr = rs; } }
    else if (used > h5) { h5 = used; h5r = rs; }
  };
  if (r.q) {
    // Explicit windows: groups[].buckets[] {window: "5h" | "weekly", remainingFraction, resetTime}.
    for (const g of r.q.response.groups || []) for (const b of g.buckets || []) take(b.window === 'weekly' ? 'weekly' : '5h', b.remainingFraction, b.resetTime);
  } else {
    // Fallback: per-model buckets; long reset => weekly.
    for (const c of r.s.cascadeModelConfigData?.clientModelConfigs || []) {
      const q = c.quotaInfo; if (!q) continue;
      take(toEpoch(q.resetTime) - t > H5 + 1800 ? 'weekly' : '5h', q.remainingFraction, q.resetTime);
    }
  }
  state.ag = { h5, h5r, w, wr, ts: t };
  state.agErr = null;
}

// ---------------- publish ----------------

// Values only (no timestamps): used to detect a change worth publishing.
function values(st) {
  const fresh = x => x && now() - (x.ts || 0) < MAX_AGE ? x : {};
  const c = fresh(st.claude), a = fresh(st.ag);
  const v = x => (x == null ? -1 : x), r = x => x || 0;
  return { c, a, core: [v(c.h5), r(c.h5r), v(c.w), r(c.wr), v(a.h5), r(a.h5r), v(a.w), r(a.wr)].join(';') };
}

// Protocol 2: "2;pub;cTs;c5;c5r;c7;c7r;aTs;a5;a5r;a7;a7r". Each source carries the time it was
// really read, so the watch shows true data age even when a heartbeat republishes old numbers.
function payload(st, t) {
  const { c, a } = values(st);
  const v = x => (x == null ? -1 : x), r = x => x || 0;
  return [2, t, r(c.ts), v(c.h5), r(c.h5r), v(c.w), r(c.wr), r(a.ts), v(a.h5), r(a.h5r), v(a.w), r(a.wr)].join(';');
}

async function publish(cfg, st, force = false) {
  const { core } = values(st), t = now();
  if (!st.claude && !st.ag) return false;
  const changed = core !== st.lastCore;
  const since = t - (st.lastPub || 0);
  if (!force && !(changed && since >= PUB_MIN_GAP) && since < PUB_HEARTBEAT) return false;
  const r = await request(`${cfg.server.replace(/\/+$/, '')}/${cfg.topic}`, {
    method: 'POST', body: payload(st, t), headers: { 'Content-Type': 'text/plain', Cache: 'yes', Firebase: 'no' },
  });
  if (r.status !== 200) throw new Error('ntfy HTTP ' + r.status + ' ' + r.body.slice(0, 120));
  st.lastCore = core; st.lastPub = t;
  return true;
}

// Only one cycle at a time across processes (run, once, setup). A lock older than 3 min is stale.
async function withCycleLock(fn) {
  fs.mkdirSync(DIR, { recursive: true });
  for (let i = 0; ; i++) {
    try { fs.closeSync(fs.openSync(CYCLE_LOCK, 'wx')); break; } catch (e) {
      if (e.code !== 'EEXIST') throw e;
      let age = 0; try { age = Date.now() - fs.statSync(CYCLE_LOCK).mtimeMs; } catch { continue; }
      if (age > 180e3 || i > 120) { try { fs.unlinkSync(CYCLE_LOCK); } catch { /* raced */ } continue; }
      await sleep(1000);
    }
  }
  try { return await fn(); } finally { try { fs.unlinkSync(CYCLE_LOCK); } catch { /* gone */ } }
}

async function safe(name, fn, st, errKey) {
  try { await fn(st); } catch (e) { st[errKey] = `${name}: ${e.message}`; log(name, 'failed:', e.message); }
}

async function cycle(cfg, force) {
  return withCycleLock(async () => {
    const st = readJson(STATE, {});
    await Promise.all([safe('claude', readClaudeApi, st, 'claudeErr'), safe('antigravity', readAntigravity, st, 'agErr')]);
    // Merge status line data (owned by the hook) if it is newer.
    const sl = readJson(STATUSLINE, null);
    if (sl?.ts && sl.ts > (st.claude?.ts || 0)) { st.claude = sl; st.claudeErr = null; }
    try { if (await publish(cfg, st, force)) log('published', values(st).core); }
    catch (e) { log('publish failed:', e.message); }
    writeJson(STATE, st);
    return st;
  });
}

// ---------------- autostart ----------------

function startupFile() {
  if (process.platform === 'win32') return path.join(process.env.APPDATA, 'Microsoft', 'Windows', 'Start Menu', 'Programs', 'Startup', 'ai-limits-garmin.vbs');
  if (process.platform === 'darwin') return path.join(os.homedir(), 'Library', 'LaunchAgents', 'com.ailimits.garmin.plist');
  return path.join(os.homedir(), '.config', 'systemd', 'user', 'ai-limits-garmin.service');
}

async function install() {
  const f = startupFile(), node = process.execPath;
  fs.mkdirSync(path.dirname(f), { recursive: true });
  if (process.platform === 'win32') {
    fs.writeFileSync(f, `CreateObject("WScript.Shell").Run """${node}"" ""${SELF}"" run", 0, False\r\n`);
    await run('wscript.exe', [f]);
  } else if (process.platform === 'darwin') {
    fs.writeFileSync(f, `<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict><key>Label</key><string>com.ailimits.garmin</string>
<key>ProgramArguments</key><array><string>${node}</string><string>${SELF}</string><string>run</string></array>
<key>RunAtLoad</key><true/><key>KeepAlive</key><true/><key>ProcessType</key><string>Background</string></dict></plist>\n`);
    await run('launchctl', ['load', '-w', f]);
  } else {
    fs.writeFileSync(f, `[Unit]\nDescription=AI Limits for Garmin\n[Service]\nExecStart="${node}" "${SELF}" run\nRestart=on-failure\nNice=10\n[Install]\nWantedBy=default.target\n`);
    await run('systemctl', ['--user', 'daemon-reload']);
    await run('systemctl', ['--user', 'enable', '--now', 'ai-limits-garmin.service']);
  }
  console.log('Autostart installed:', f);
}

async function uninstall() {
  const f = startupFile();
  if (process.platform === 'darwin') await run('launchctl', ['unload', '-w', f]);
  if (process.platform === 'linux') await run('systemctl', ['--user', 'disable', '--now', 'ai-limits-garmin.service']);
  const pid = await runningAgentPid();
  if (pid) { try { process.kill(pid); } catch { /* already gone */ } }
  try { fs.unlinkSync(LOCK); } catch { /* none */ }
  try { fs.unlinkSync(f); } catch { /* none */ }
  console.log('Autostart removed.');
}
function readFileSafe(f) { try { return fs.readFileSync(f, 'utf8'); } catch { return ''; } }

// Command line of a process, '' if it does not exist.
async function commandLine(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return '';
  if (process.platform === 'win32') {
    return (await run(PWSH, ['-NoProfile', '-NonInteractive', '-Command',
      `(Get-CimInstance Win32_Process -Filter "ProcessId=${pid}").CommandLine`])).trim();
  }
  return (await run('ps', ['-o', 'command=', '-p', String(pid)])).trim();
}

// PID from the lock file, but only if that process really is this agent (PIDs get reused).
async function runningAgentPid() {
  const pid = parseInt(readFileSafe(LOCK), 10);
  if (!pid || pid === process.pid) return 0;
  const cmd = await commandLine(pid);
  return cmd.includes(path.basename(SELF)) && /\brun\b/.test(cmd) ? pid : 0;
}

async function singleInstance() {
  if (await runningAgentPid()) return false;
  fs.mkdirSync(DIR, { recursive: true });
  fs.writeFileSync(LOCK, String(process.pid));
  const release = () => { try { if (readFileSafe(LOCK) === String(process.pid)) fs.unlinkSync(LOCK); } catch { /* gone */ } };
  process.on('exit', release);
  for (const sig of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(sig, () => process.exit(0));
  return true;
}

function show(st) {
  const f = (x, r) => x == null || x < 0 ? '--' : `${x}%` + (r ? ` (reset ${new Date(r * 1000).toLocaleString()})` : '');
  console.log(`Claude       5h: ${f(st.claude?.h5, st.claude?.h5r)}  7d: ${f(st.claude?.w, st.claude?.wr)}${st.claudeErr ? '  [' + st.claudeErr + ']' : ''}`);
  console.log(`Antigravity  5h: ${f(st.ag?.h5, st.ag?.h5r)}  week: ${f(st.ag?.w, st.ag?.wr)}${st.agErr ? '  [' + st.agErr + ']' : ''}`);
}

// ---------------- main ----------------

// Child programs (claude, powershell) must never be picked up from the folder the agent was
// started in (e.g. Downloads): work from our own data folder and disable the cwd lookup.
fs.mkdirSync(DIR, { recursive: true });
process.chdir(DIR);
process.env.NoDefaultCurrentDirectoryInExePath = '1';

const [cmd = 'help', ...args] = process.argv.slice(2);
const cfg = cmd === 'statusline' ? null : loadConfig();
if (cfg && args[0] === '--server' && args[1]) { cfg.server = args[1]; writeJson(CFG, cfg); }

switch (cmd) {
  case 'setup': {
    const st = await cycle(cfg, true);
    show(st);
    await install();
    console.log('\n  Pairing code (Garmin Connect app -> AI Limits -> Settings):\n');
    console.log('      ' + cfg.topic + '\n');
    break;
  }
  case 'run': {
    if (!(await singleInstance())) { log('already running'); break; }
    process.on('unhandledRejection', e => log('unhandled:', e?.message || e));
    log('agent running, topic', cfg.topic);
    const tick = force => cycle(cfg, force).catch(e => log('cycle error', e.message));
    await tick(true);
    setInterval(() => tick(false), TICK_MS);
    break;
  }
  case 'once': show(await cycle(cfg, true)); break;
  case 'status': show(readJson(STATE, {})); console.log('pair code:', cfg.topic); break;
  case 'code': console.log(cfg.topic); break;
  case 'statusline': await statusline(); break;
  case 'install': await install(); break;
  case 'uninstall': await uninstall(); break;
  default:
    console.log('usage: node ai-limits.mjs setup | run | once | status | code | install | uninstall | statusline\n  [--server https://your-ntfy.example]');
}
