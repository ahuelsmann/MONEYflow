import assert from 'node:assert/strict'
import { mkdtempSync, readFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join } from 'node:path'
import test, { before } from 'node:test'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { build } from 'esbuild'
import {
  THEME_STORAGE_KEY,
  formatRelativeTime,
  normalizeThemePreference,
  readStoredTheme,
  resolveIsDark,
  writeStoredTheme,
} from '../src/theme.ts'

const webRoot = join(dirname(fileURLToPath(import.meta.url)), '..')
const ts = '2026-06-04T12:00:00Z'
let ui

before(async () => {
  const outfile = join(mkdtempSync(join(tmpdir(), 'moneyflow-render-')), 'entry.mjs')
  await build({
    entryPoints: [join(webRoot, 'test', 'render-entry.tsx')],
    outfile,
    bundle: true,
    format: 'esm',
    platform: 'node',
    jsx: 'automatic',
    logLevel: 'silent',
    define: { __APP_VERSION__: JSON.stringify('0.5.0'), 'process.env.NODE_ENV': '"production"' },
    banner: { js: "import { createRequire } from 'node:module'; const require = createRequire(import.meta.url);" },
  })
  ui = await import(pathToFileURL(outfile).href)
})

const ready = value => ({ state: 'ready', value })
const items = list => ready({ items: list, dropped: 0 })
const telemetry = {
  health: ready({
    status: 'ok', version: null, native: 'READY', phase: 4, tradingEnabled: false, tradingState: 'ACTIVE',
    paperSwitchArmed: false, paperExecutionConfigured: true, databaseReachable: true,
  }),
  overview: ready({
    version: null, phase: 4, nativeStatus: 'READY', orderExecutionEnabled: false, tradingState: 'ACTIVE',
    paperSwitchArmed: false, paperExecutionConfigured: true, databaseConfigured: true, decisionSwarmConfigured: true,
    counts: {
      events: 1234, fastPathPassed: 56, debates: 7, riskEvaluated: 9, riskApproved: 3, ordersTotal: 5,
      ordersSubmitted: 4, ordersPending: 1, ordersRejected: 0, cachedQuotes: 12, upcomingCalendar: 2,
    },
  }),
  orders: items([{
    clientOrderId: 'SX-20260604-AAPL-BUY-abcdef12', alpacaOrderId: null, proposalId: null, symbol: 'AAPL', side: 'BUY',
    orderType: 'limit', qty: 3, limitPrice: 190.5, stopLossPrice: 180, takeProfitPrice: 210, status: 'PENDING_SUBMIT',
    filledAvgPrice: null, submittedAtUtc: null, updatedAtUtc: ts,
  }]),
  debates: items([{
    proposalId: 'p-1', eventId: 'e-1', headline: 'Apple beats earnings', source: 'SEC_EDGAR', publishedAtUtc: ts,
    ticker: 'AAPL', finalAction: 'HOLD', confidence: 0.5,
  }]),
  quotes: items([{ symbol: 'MSFT', bidPrice: 400, askPrice: 400.2, midPrice: 400.1, spreadBps: 5, timestampUtc: ts }]),
  calendar: items([{
    id: 'c-1', eventType: 'EARNINGS', ticker: 'NVDA', title: 'NVDA earnings', session: 'AMC', scheduledAtUtc: ts, source: 'finnhub',
  }]),
}

test('theme helpers normalize, persist and resolve System | Light | Dark', () => {
  assert.equal(THEME_STORAGE_KEY, 'moneyflow-theme')
  assert.equal(normalizeThemePreference('weird'), 'system')
  assert.equal(normalizeThemePreference(null), 'system')
  for (const pref of ['system', 'light', 'dark']) assert.equal(normalizeThemePreference(pref), pref)

  assert.equal(resolveIsDark('dark', false), true)
  assert.equal(resolveIsDark('light', true), false)
  assert.equal(resolveIsDark('system', true), true)
  assert.equal(resolveIsDark('system', false), false)

  const store = new Map()
  const storage = { getItem: key => store.get(key) ?? null, setItem: (key, value) => store.set(key, value) }
  assert.equal(readStoredTheme(storage), 'system')
  writeStoredTheme('dark', storage)
  assert.equal(store.get('moneyflow-theme'), 'dark')
  assert.equal(readStoredTheme(storage), 'dark')
  assert.equal(readStoredTheme({ getItem: () => { throw new Error('blocked') } }), 'system')

  const now = Date.parse(ts)
  assert.equal(formatRelativeTime(undefined, now), 'never')
  assert.equal(formatRelativeTime(new Date(now - 2000), now), 'just now')
  assert.equal(formatRelativeTime(new Date(now - 30000), now), '30s ago')
  assert.equal(formatRelativeTime(new Date(now - 180000), now), '3m ago')
})

test('index.html pre-hydrates the stored theme and keeps the Shadow Dashboard title', () => {
  const html = readFileSync(join(webRoot, 'index.html'), 'utf8')
  assert.match(html, /<title>MONEYflow · Shadow Dashboard<\/title>/)
  assert.match(html, /localStorage\.getItem\('moneyflow-theme'\)/)
  assert.match(html, /setAttribute\('data-theme'/)
})

test('header renders title, v0.5.0 badge, Shadow/Paper pill and host state', () => {
  const loading = ui.renderApp()
  assert.match(loading, /<h1[^>]*>MONEYflow — Shadow Dashboard<\/h1>/)
  assert.match(loading, /v0\.5\.0/)
  assert.match(loading, /Shadow \/ Paper Only/)
  assert.match(loading, /Checking host/)

  const online = ui.renderShell({ telemetry, lastChecked: new Date(Date.parse(ts) - 30000), nowMs: Date.parse(ts) })
  assert.match(online, /Host online/)
  assert.match(online, /Updated: (<!-- -->)?30s ago/)
  assert.match(online, /Refresh/)
  assert.match(online, /Auto-refresh/)

  const offline = ui.renderShell({ telemetry: { ...telemetry, health: { state: 'offline' }, overview: { state: 'offline' } } })
  assert.match(offline, /Host offline/)

  const withHostVersion = ui.renderShell({
    telemetry: { ...telemetry, overview: ready({ ...telemetry.overview.value, version: '0.5.1+abc1234' }) },
  })
  assert.match(withHostVersion, /v0\.5\.1\+abc1234/)
})

test('theme toggle group exposes System | Light | Dark with the active preference pressed', () => {
  for (const pref of ['system', 'light', 'dark']) {
    const html = ui.renderShell({ themePreference: pref })
    assert.match(html, /aria-label="Color theme"/)
    const buttons = [...html.matchAll(/<button[^>]*aria-pressed="(true|false)"[^>]*>(.*?)<\/button>/g)]
      .map(m => ({ pressed: m[1] === 'true', label: m[2].replace(/<[^>]+>/g, '') }))
      .filter(b => ['System', 'Light', 'Dark'].includes(b.label))
    assert.deepEqual(buttons.map(b => b.label), ['System', 'Light', 'Dark'])
    assert.deepEqual(buttons.filter(b => b.pressed).map(b => b.label), [pref[0].toUpperCase() + pref.slice(1)])
  }
})

test('light and dark Fluent themes both render the shell', () => {
  const light = ui.renderShell({}, false)
  const dark = ui.renderShell({}, true)
  assert.match(light, /MONEYflow — Shadow Dashboard/)
  assert.match(dark, /MONEYflow — Shadow Dashboard/)
})

test('tabs organize telemetry with zero data loss', () => {
  const base = { telemetry, lastChecked: new Date(), nowMs: Date.now() }
  const html = ui.renderShell(base)
  for (const label of ['Overview', 'Decision Swarm', 'Risk &amp; Execution', 'Market Data']) assert.match(html, new RegExp(label))
  assert.match(html, /role="tablist"/)

  assert.match(html, /Kill-switch &amp; execution mode/)
  assert.match(html, /Disabled \(Shadow Only\)/)
  assert.match(html, /Engage Kill-Switch \(HALT\)/)
  assert.match(html, /1,234/)
  assert.match(html, /4 \/ 5/)
  assert.match(html, /7 debates/)

  const swarm = ui.renderShell({ ...base, activeTab: 'swarm' })
  assert.match(swarm, /Live debates/)
  assert.match(swarm, /Apple beats earnings/)

  const orders = ui.renderShell({ ...base, activeTab: 'orders' })
  assert.match(orders, /Paper orders audit/)
  assert.match(orders, /SX-20260604-AAPL-BUY-abcdef12/)
  assert.match(orders, /Pending submit/)

  const market = ui.renderShell({ ...base, activeTab: 'market' })
  assert.match(market, /Live IEX quotes/)
  assert.match(market, /MSFT/)
  assert.match(market, /14-day calendar/)
  assert.match(market, /NVDA earnings/)
})

test('kill-switch and paper-armed safety invariants stay visible across tabs', () => {
  const halted = ui.renderShell({
    activeTab: 'orders',
    telemetry: {
      ...telemetry,
      health: ready({ ...telemetry.health.value, tradingState: 'HALTED_MANUAL' }),
      overview: ready({ ...telemetry.overview.value, tradingState: 'HALTED_MANUAL' }),
    },
  })
  assert.match(halted, /Kill-Switch Engaged · Halted manual/)
  assert.match(halted, /role="alert"/)

  const armed = ui.renderShell({
    telemetry: {
      ...telemetry,
      health: ready({ ...telemetry.health.value, paperSwitchArmed: true }),
      overview: ready({ ...telemetry.overview.value, paperSwitchArmed: true }),
    },
  })
  assert.match(armed, /Paper Armed \(paper-api\.alpaca\.markets\)/)
  assert.match(armed, /Long-Only whole-share bracket orders/)
})
