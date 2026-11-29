import {
  Badge,
  Button,
  Switch,
  Tab,
  TabList,
  Text,
  ToggleButton,
  makeStyles,
  tokens,
} from '@fluentui/react-components'
import {
  ArrowClockwise16Regular,
  CheckmarkCircle16Regular,
  Desktop16Regular,
  DismissCircle16Regular,
  ShieldCheckmark16Regular,
  WeatherMoon16Regular,
  WeatherSunny16Regular,
} from '@fluentui/react-icons'
import type { ReactElement } from 'react'
import { THEME_OPTIONS, formatRelativeTime, type ThemePreference } from './theme'

export type DashboardTab = 'overview' | 'swarm' | 'orders' | 'market'

export const DASHBOARD_TABS: ReadonlyArray<{ value: DashboardTab; label: string }> = [
  { value: 'overview', label: 'Overview' },
  { value: 'swarm', label: 'Decision Swarm' },
  { value: 'orders', label: 'Risk & Execution' },
  { value: 'market', label: 'Market Data' },
]

const THEME_ICONS: Record<ThemePreference, ReactElement> = {
  system: <Desktop16Regular />,
  light: <WeatherSunny16Regular />,
  dark: <WeatherMoon16Regular />,
}

const useStyles = makeStyles({
  header: {
    position: 'sticky',
    top: 0,
    zIndex: 20,
    backgroundColor: tokens.colorNeutralBackground1,
    borderBottom: `1px solid ${tokens.colorNeutralStroke2}`,
    padding: '10px 24px 0',
  },
  inner: {
    maxWidth: '1440px',
    margin: '0 auto',
    display: 'flex',
    flexDirection: 'column',
    gap: '6px',
  },
  topRow: {
    display: 'flex',
    flexWrap: 'wrap',
    alignItems: 'center',
    justifyContent: 'space-between',
    gap: '12px',
  },
  brandGroup: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: '10px' },
  title: {
    margin: 0,
    fontSize: tokens.fontSizeBase500,
    lineHeight: tokens.lineHeightBase500,
    fontWeight: tokens.fontWeightSemibold,
    color: tokens.colorNeutralForeground1,
    letterSpacing: '-0.01em',
  },
  controls: { display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: '10px' },
  muted: { color: tokens.colorNeutralForeground3 },
  themeGroup: {
    display: 'inline-flex',
    alignItems: 'center',
    gap: '2px',
    padding: '2px',
    borderRadius: tokens.borderRadiusMedium,
    backgroundColor: tokens.colorNeutralBackground3,
    border: `1px solid ${tokens.colorNeutralStroke2}`,
  },
  tabRow: { display: 'flex', alignItems: 'center', overflowX: 'auto' },
})

export interface StatusHeaderProps {
  appVersion: string
  telemetryLoaded: boolean
  hostOnline: boolean
  lastChecked?: Date
  nowMs: number
  autoRefresh: boolean
  onAutoRefreshChange: (value: boolean) => void
  onRefresh: () => void
  themePreference: ThemePreference
  onThemeChange: (preference: ThemePreference) => void
  activeTab: DashboardTab
  onTabChange: (tab: DashboardTab) => void
}

export function StatusHeader(props: StatusHeaderProps) {
  const styles = useStyles()
  const { appVersion, telemetryLoaded, hostOnline } = props
  return (
    <header className={styles.header}>
      <div className={styles.inner}>
        <div className={styles.topRow}>
          <div className={styles.brandGroup}>
            <h1 className={styles.title}>MONEYflow — Shadow Dashboard</h1>
            <Badge appearance="outline" color="subtle" shape="rounded" className="mono" aria-label="Application version">
              v{appVersion}
            </Badge>
            <Badge
              appearance="tint"
              color="informative"
              shape="rounded"
              icon={<ShieldCheckmark16Regular />}
              aria-label="Safety mode: Shadow and Paper only, read-only telemetry"
            >
              Shadow / Paper Only
            </Badge>
            {!telemetryLoaded ? (
              <Badge appearance="tint" color="subtle" shape="rounded">Checking host…</Badge>
            ) : (
              <Badge
                appearance="tint"
                color={hostOnline ? 'success' : 'danger'}
                shape="rounded"
                icon={hostOnline ? <CheckmarkCircle16Regular /> : <DismissCircle16Regular />}
              >
                {hostOnline ? 'Host online' : 'Host offline'}
              </Badge>
            )}
          </div>

          <div className={styles.controls}>
            <Text size={200} className={styles.muted} role="status">
              Updated: {formatRelativeTime(props.lastChecked, props.nowMs)}
            </Text>
            <Switch
              label="Auto-refresh"
              checked={props.autoRefresh}
              onChange={(_, data) => props.onAutoRefreshChange(data.checked)}
            />
            <Button
              appearance="subtle"
              size="small"
              icon={<ArrowClockwise16Regular />}
              onClick={props.onRefresh}
            >
              Refresh
            </Button>
            <div className={styles.themeGroup} role="group" aria-label="Color theme">
              {THEME_OPTIONS.map(option => (
                <ToggleButton
                  key={option.value}
                  size="small"
                  appearance="subtle"
                  checked={props.themePreference === option.value}
                  icon={THEME_ICONS[option.value]}
                  onClick={() => props.onThemeChange(option.value)}
                >
                  {option.label}
                </ToggleButton>
              ))}
            </div>
          </div>
        </div>

        <div className={styles.tabRow}>
          <TabList
            size="small"
            selectedValue={props.activeTab}
            onTabSelect={(_, data) => props.onTabChange(data.value as DashboardTab)}
            aria-label="Dashboard sections"
          >
            {DASHBOARD_TABS.map(tab => (
              <Tab key={tab.value} value={tab.value} id={`tab-${tab.value}`} aria-controls={`panel-${tab.value}`}>
                {tab.label}
              </Tab>
            ))}
          </TabList>
        </div>
      </div>
    </header>
  )
}
