import { useCallback, useEffect, useState, type ReactNode } from 'react'
import {
  Badge,
  Button,
  Card,
  FluentProvider,
  MessageBar,
  MessageBarBody,
  MessageBarTitle,
  TableCell,
  TableRow,
  Text,
  makeStyles,
  mergeClasses,
  tokens,
  webDarkTheme,
  webLightTheme,
} from '@fluentui/react-components'
import {
  postKillSwitchAction,
  readTelemetry,
  resolveOrderExecution,
  resolvePaperExecutionConfigured,
  resolvePaperSwitchArmed,
  resolveTradingState,
  resolveVersion,
} from './telemetry'
import { StatusHeader, type DashboardTab } from './StatusHeader'
import { readStoredTheme, resolveIsDark, writeStoredTheme, type ThemePreference } from './theme'
import {
  DataList,
  DataTable,
  DebateList,
  Heading,
  OrdersTable,
  UtcTime,
  formatTradingStateLabel,
  number,
  readableStatus,
  useViewStyles,
  type BadgeColor,
} from './views'

type Telemetry = Awaited<ReturnType<typeof readTelemetry>>

const useStyles = makeStyles({
  root: {
    minHeight: '100vh',
    backgroundColor: tokens.colorNeutralBackground2,
    color: tokens.colorNeutralForeground1,
  },
  main: {
    maxWidth: '1440px',
    margin: '0 auto',
    padding: '20px 24px 48px',
    display: 'flex',
    flexDirection: 'column',
    gap: tokens.spacingVerticalL,
  },
  kpiLabel: { color: tokens.colorNeutralForeground3 },
})

export interface ShellProps {
  telemetry?: Telemetry
  lastChecked?: Date
  nowMs: number
  autoRefresh: boolean
  onAutoRefreshChange: (value: boolean) => void
  onRefresh: () => void
  themePreference: ThemePreference
  onThemeChange: (preference: ThemePreference) => void
  activeTab: DashboardTab
  onTabChange: (tab: DashboardTab) => void
  confirmingResume: boolean
  onConfirmingResumeChange: (value: boolean) => void
  actionPending: 'halt' | 'resume' | null
  actionError: string | null
  onKillSwitch: (action: 'halt' | 'resume') => void
}

function Kpi({ label, value }: { label: string; value: string }) {
  const styles = useViewStyles()
  const local = useStyles()
  return (
    <Card className={styles.card} size="small">
      <Text size={200} className={local.kpiLabel}>{label}</Text>
      <Text className={styles.kpiValue}>{value}</Text>
    </Card>
  )
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  const styles = useViewStyles()
  const local = useStyles()
  return (
    <Card className={styles.card} size="small">
      <Text size={200} className={local.kpiLabel}>{label}</Text>
      <Text weight="semibold" block>{children}</Text>
    </Card>
  )
}

export function AppShell(props: ShellProps) {
  const { telemetry, activeTab } = props
  const styles = useStyles()
  const view = useViewStyles()

  const health = telemetry?.health.state === 'ready' ? telemetry.health.value : null
  const overview = telemetry?.overview.state === 'ready' ? telemetry.overview.value : null
  const appVersion = resolveVersion(health, overview)
  const nativeState = overview?.nativeStatus ?? health?.native
  const counts = overview?.counts
  const orderExecution = resolveOrderExecution(health, overview)
  const tradingState = resolveTradingState(health, overview)
  const paperSwitchArmed = resolvePaperSwitchArmed(health, overview)
  const paperExecutionConfigured = resolvePaperExecutionConfigured(health, overview)
  const isHalted = Boolean(tradingState?.startsWith('HALTED'))
  const databaseUnreachable = Boolean(health) && (tradingState === 'UNAVAILABLE' || health?.databaseReachable === false)
  const controlsAvailable =
    Boolean(health) &&
    overview?.databaseConfigured !== false &&
    tradingState !== 'UNAVAILABLE' &&
    health?.databaseReachable !== false
  const { actionPending, confirmingResume } = props

  let executionColor: BadgeColor = 'subtle'
  let executionText = 'Disabled (Shadow Only)'
  if (paperSwitchArmed === true && paperExecutionConfigured === false) {
    executionColor = 'danger'
    executionText = 'Paper Switch Armed · Credentials Missing (Fail-Closed)'
  } else if (paperSwitchArmed === true && tradingState === 'ACTIVE') {
    executionColor = 'warning'
    executionText = 'Paper Armed (paper-api.alpaca.markets)'
  } else if (paperSwitchArmed === true) {
    executionColor = 'danger'
    executionText = 'Paper Switch Armed · Halted'
  } else if (paperSwitchArmed === null && orderExecution === true) {
    executionColor = 'warning'
    executionText = 'Paper Armed (paper-api.alpaca.markets)'
  } else if (paperSwitchArmed === null && orderExecution === null) {
    executionColor = 'danger'
    executionText = 'Unverified'
  }
  const tradingColor: BadgeColor = tradingState === 'ACTIVE' ? 'success' : isHalted ? 'danger' : 'subtle'

  const count = (value: number | null | undefined) => (value != null ? number.format(value) : '—')

  return (
    <div className={styles.root}>
      <StatusHeader
        appVersion={appVersion}
        telemetryLoaded={Boolean(telemetry)}
        hostOnline={Boolean(health)}
        lastChecked={props.lastChecked}
        nowMs={props.nowMs}
        autoRefresh={props.autoRefresh}
        onAutoRefreshChange={props.onAutoRefreshChange}
        onRefresh={props.onRefresh}
        themePreference={props.themePreference}
        onThemeChange={props.onThemeChange}
        activeTab={activeTab}
        onTabChange={props.onTabChange}
      />
      <main className={styles.main}>
        <Text size={200} className={view.muted}>
          Phase {overview?.phase ?? health?.phase ?? '4'} · Paper-only execution &amp; read-only telemetry
        </Text>

        {databaseUnreachable && (
          <MessageBar intent="error" role="alert">
            <MessageBarBody>
              PostgreSQL is unreachable — trading state cannot be verified and paper execution is blocked fail-closed.
            </MessageBarBody>
          </MessageBar>
        )}
        {isHalted && tradingState && (
          <MessageBar intent="error" role="alert">
            <MessageBarBody>
              <MessageBarTitle>Kill-Switch Engaged · {readableStatus(tradingState)}</MessageBarTitle>
              All paper order submissions are blocked fail-closed until trading state returns to Active.
            </MessageBarBody>
          </MessageBar>
        )}
        {paperSwitchArmed === true && paperExecutionConfigured !== false && tradingState === 'ACTIVE' && (
          <MessageBar intent="warning" role="status">
            <MessageBarBody>
              Paper Armed (paper-api.alpaca.markets) — HardRiskManager-approved proposals dispatch Long-Only whole-share bracket orders to Alpaca Paper API.
            </MessageBarBody>
          </MessageBar>
        )}
        {paperSwitchArmed === null && orderExecution === null && (
          <MessageBar intent="error" role="alert">
            <MessageBarBody>The host has not confirmed execution mode status.</MessageBarBody>
          </MessageBar>
        )}
        {props.actionError && (
          <MessageBar intent="error" role="alert">
            <MessageBarBody>{props.actionError}</MessageBarBody>
          </MessageBar>
        )}

        {activeTab === 'overview' && (
          <div className={view.stack} role="tabpanel" id="panel-overview" aria-labelledby="tab-overview">
            <section aria-labelledby="kill-switch" className={view.stack}>
              <Heading
                id="kill-switch"
                aside={props.lastChecked && (
                  <Text size={200} className={view.muted}>Last checked <UtcTime value={props.lastChecked.toISOString()} /></Text>
                )}
              >
                Kill-switch &amp; execution mode
              </Heading>
              <div className={view.grid}>
                <Fact label="Trading State">
                  <Badge appearance="tint" color={tradingColor} shape="rounded">{formatTradingStateLabel(tradingState)}</Badge>
                </Fact>
                <Fact label="Execution Mode">
                  <Badge appearance="tint" color={executionColor} shape="rounded">{executionText}</Badge>
                </Fact>
                <Fact label="Native Scorer">{nativeState ? readableStatus(nativeState) : 'Unknown'}</Fact>
                <Fact label="Decision Swarm">
                  {overview?.decisionSwarmConfigured === false
                    ? 'Not configured'
                    : counts?.debates != null ? number.format(counts.debates) + ' debates' : 'No telemetry'}
                </Fact>
              </div>

              <Card className={view.card} size="small">
                <div className={view.operator}>
                  {tradingState === 'ACTIVE' && (
                    <Button
                      className={view.danger}
                      disabled={!controlsAvailable || actionPending !== null}
                      onClick={() => props.onKillSwitch('halt')}
                    >
                      {actionPending === 'halt' ? 'Engaging kill-switch…' : 'Engage Kill-Switch (HALT)'}
                    </Button>
                  )}

                  {tradingState === 'HALTED_MANUAL' && !confirmingResume && (
                    <Button
                      disabled={!controlsAvailable || actionPending !== null}
                      onClick={() => props.onConfirmingResumeChange(true)}
                    >
                      Resume to Active
                    </Button>
                  )}

                  {tradingState === 'HALTED_MANUAL' && confirmingResume && (
                    <div className={view.operator} role="group" aria-label="Confirm manual resume">
                      <Text className={view.muted}>Re-arm trading state to Active?</Text>
                      <Button
                        className={view.warning}
                        disabled={!controlsAvailable || actionPending !== null}
                        onClick={() => props.onKillSwitch('resume')}
                      >
                        {actionPending === 'resume' ? 'Resuming…' : 'Confirm Resume'}
                      </Button>
                      <Button disabled={actionPending !== null} onClick={() => props.onConfirmingResumeChange(false)}>
                        Cancel
                      </Button>
                    </div>
                  )}

                  {(tradingState === 'HALTED_DAILY_LOSS' || tradingState === 'HALTED_SYSTEM_ERROR') && (
                    <MessageBar intent="warning">
                      <MessageBarBody>
                        Manual UI resume is locked by the hard-risk circuit breaker (database recovery required).
                      </MessageBarBody>
                    </MessageBar>
                  )}

                  {!controlsAvailable && (
                    <Text className={view.muted}>
                      {overview?.databaseConfigured === false
                        ? 'Operator kill-switch controls require PostgreSQL to be configured.'
                        : 'Connect to a live host with PostgreSQL to operate the persisted kill-switch.'}
                    </Text>
                  )}
                </div>
              </Card>

              <div className={view.grid}>
                <Kpi label="Events" value={count(counts?.events)} />
                <Kpi label="Fast-path passes" value={count(counts?.fastPathPassed)} />
                <Kpi label="Risk approvals" value={count(counts?.riskApproved)} />
                <Kpi
                  label="Paper orders"
                  value={counts?.ordersSubmitted != null && counts?.ordersTotal != null
                    ? `${number.format(counts.ordersSubmitted)} / ${number.format(counts.ordersTotal)}`
                    : '—'}
                />
                <Kpi label="Cached quotes" value={count(counts?.cachedQuotes)} />
              </div>
            </section>
          </div>
        )}

        {activeTab === 'swarm' && (
          <section className={view.stack} role="tabpanel" id="panel-swarm" aria-labelledby="tab-swarm">
            <Heading id="debates">Live debates</Heading>
            <DataList section={telemetry?.debates} empty="No debates have been recorded.">
              {items => <DebateList items={items} />}
            </DataList>
          </section>
        )}

        {activeTab === 'orders' && (
          <section className={view.stack} role="tabpanel" id="panel-orders" aria-labelledby="tab-orders">
            <Heading id="orders">Paper orders audit</Heading>
            <DataList section={telemetry?.orders} empty="No paper orders have been recorded.">
              {items => <OrdersTable items={items} />}
            </DataList>
          </section>
        )}

        {activeTab === 'market' && (
          <div className={mergeClasses(view.twoCol)} role="tabpanel" id="panel-market" aria-labelledby="tab-market">
            <section aria-labelledby="quotes" className={view.stack}>
              <Heading id="quotes">Live IEX quotes</Heading>
              <DataList section={telemetry?.quotes} empty="No IEX quotes are cached.">
                {items => (
                  <DataTable label="Live IEX quotes" columns={['Symbol', 'Bid', 'Ask', 'Mid', 'Spread (bps)', 'As of']}>
                    {items.map(quote => (
                      <TableRow key={quote.symbol}>
                        <TableCell><Text weight="semibold">{quote.symbol}</Text></TableCell>
                        <TableCell>{number.format(quote.bidPrice)}</TableCell>
                        <TableCell>{number.format(quote.askPrice)}</TableCell>
                        <TableCell>{number.format(quote.midPrice)}</TableCell>
                        <TableCell>{quote.spreadBps == null ? '—' : number.format(quote.spreadBps)}</TableCell>
                        <TableCell className={view.nowrap}><UtcTime value={quote.timestampUtc} /></TableCell>
                      </TableRow>
                    ))}
                  </DataTable>
                )}
              </DataList>
            </section>

            <section aria-labelledby="calendar" className={view.stack}>
              <Heading id="calendar">14-day calendar</Heading>
              <DataList section={telemetry?.calendar} empty="No events are scheduled in the next 14 days.">
                {items => (
                  <DataTable label="14-day calendar" columns={['Event', 'Type', 'Symbol', 'Scheduled', 'Session', 'Source']}>
                    {items.map(event => (
                      <TableRow key={event.id}>
                        <TableCell><Text weight="semibold">{event.title}</Text></TableCell>
                        <TableCell>{event.eventType}</TableCell>
                        <TableCell>{event.ticker ?? '—'}</TableCell>
                        <TableCell className={view.nowrap}><UtcTime value={event.scheduledAtUtc} /></TableCell>
                        <TableCell>{event.session ?? '—'}</TableCell>
                        <TableCell>{event.source}</TableCell>
                      </TableRow>
                    ))}
                  </DataTable>
                )}
              </DataList>
            </section>
          </div>
        )}
      </main>
    </div>
  )
}

function systemPrefersDark() {
  return typeof window !== 'undefined' && typeof window.matchMedia === 'function'
    ? window.matchMedia('(prefers-color-scheme: dark)').matches
    : false
}

export default function App() {
  const [telemetry, setTelemetry] = useState<Telemetry>()
  const [lastChecked, setLastChecked] = useState<Date>()
  const [nowMs, setNowMs] = useState(() => Date.now())
  const [autoRefresh, setAutoRefresh] = useState(true)
  const [confirmingResume, setConfirmingResume] = useState(false)
  const [actionPending, setActionPending] = useState<'halt' | 'resume' | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const [activeTab, setActiveTab] = useState<DashboardTab>('overview')
  const [themePreference, setThemePreference] = useState<ThemePreference>(() => readStoredTheme())
  const [prefersDark, setPrefersDark] = useState(systemPrefersDark)

  const isDark = resolveIsDark(themePreference, prefersDark)

  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return
    const query = window.matchMedia('(prefers-color-scheme: dark)')
    const listener = (event: MediaQueryListEvent) => setPrefersDark(event.matches)
    setPrefersDark(query.matches)
    query.addEventListener('change', listener)
    return () => query.removeEventListener('change', listener)
  }, [])

  useEffect(() => {
    document.documentElement.dataset.theme = isDark ? 'dark' : 'light'
  }, [isDark])

  useEffect(() => {
    const timer = window.setInterval(() => setNowMs(Date.now()), 5000)
    return () => window.clearInterval(timer)
  }, [])

  const changeTheme = useCallback((preference: ThemePreference) => {
    setThemePreference(preference)
    writeStoredTheme(preference)
  }, [])

  const refreshNow = useCallback(async (parentSignal?: AbortSignal) => {
    const signal = parentSignal
      ? AbortSignal.any([parentSignal, AbortSignal.timeout(5000)])
      : AbortSignal.timeout(5000)
    const data = await readTelemetry(signal)
    if (parentSignal?.aborted) return
    setTelemetry(data)
    setLastChecked(new Date())
    setNowMs(Date.now())
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    let timer: number | undefined

    async function poll() {
      await refreshNow(controller.signal)
      if (!controller.signal.aborted && autoRefresh) {
        timer = window.setTimeout(poll, 15000)
      }
    }

    if (autoRefresh) void poll()
    return () => {
      controller.abort()
      window.clearTimeout(timer)
    }
  }, [autoRefresh, refreshNow])

  const health = telemetry?.health.state === 'ready' ? telemetry.health.value : null
  const overview = telemetry?.overview.state === 'ready' ? telemetry.overview.value : null
  const appVersion = resolveVersion(health, overview)
  const tradingState = resolveTradingState(health, overview)

  useEffect(() => {
    document.title = `MONEYflow · Shadow Dashboard (v${appVersion})`
  }, [appVersion])

  useEffect(() => {
    if (tradingState !== 'HALTED_MANUAL') {
      setConfirmingResume(false)
    }
  }, [tradingState])

  async function handleKillSwitch(action: 'halt' | 'resume') {
    setActionPending(action)
    setActionError(null)
    try {
      const result = await postKillSwitchAction(action, AbortSignal.timeout(5000))
      setConfirmingResume(false)
      if (!result.ok) {
        const message = result.error === 'cannot_resume_state'
          ? `Manual resume blocked while trading state is ${readableStatus(result.tradingState ?? 'halted')}.`
          : result.error === 'database_not_configured'
            ? 'PostgreSQL is not configured on the host.'
            : `Kill-switch ${action} failed (${readableStatus(result.error)}).`
        setActionError(message)
      }
      await refreshNow()
    } finally {
      setActionPending(null)
    }
  }

  return (
    <FluentProvider theme={isDark ? webDarkTheme : webLightTheme}>
      <AppShell
        telemetry={telemetry}
        lastChecked={lastChecked}
        nowMs={nowMs}
        autoRefresh={autoRefresh}
        onAutoRefreshChange={setAutoRefresh}
        onRefresh={() => void refreshNow()}
        themePreference={themePreference}
        onThemeChange={changeTheme}
        activeTab={activeTab}
        onTabChange={setActiveTab}
        confirmingResume={confirmingResume}
        onConfirmingResumeChange={value => {
          setActionError(null)
          setConfirmingResume(value)
        }}
        actionPending={actionPending}
        actionError={actionError}
        onKillSwitch={action => void handleKillSwitch(action)}
      />
    </FluentProvider>
  )
}
