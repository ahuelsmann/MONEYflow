import { renderToStaticMarkup } from 'react-dom/server'
import { FluentProvider, webDarkTheme, webLightTheme } from '@fluentui/react-components'
import App, { AppShell, type ShellProps } from '../src/App'

const noop = () => {}

export function renderShell(overrides: Partial<ShellProps> = {}, dark = false) {
  const props: ShellProps = {
    telemetry: undefined,
    lastChecked: undefined,
    nowMs: 0,
    autoRefresh: true,
    onAutoRefreshChange: noop,
    onRefresh: noop,
    themePreference: 'system',
    onThemeChange: noop,
    activeTab: 'overview',
    onTabChange: noop,
    confirmingResume: false,
    onConfirmingResumeChange: noop,
    actionPending: null,
    actionError: null,
    onKillSwitch: noop,
    ...overrides,
  }
  return renderToStaticMarkup(
    <FluentProvider theme={dark ? webDarkTheme : webLightTheme}>
      <AppShell {...props} />
    </FluentProvider>,
  )
}

export function renderApp() {
  return renderToStaticMarkup(<App />)
}
