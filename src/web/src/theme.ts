export type ThemePreference = 'system' | 'light' | 'dark'

export const THEME_STORAGE_KEY = 'moneyflow-theme'
export const THEME_OPTIONS: ReadonlyArray<{ value: ThemePreference; label: string }> = [
  { value: 'system', label: 'System' },
  { value: 'light', label: 'Light' },
  { value: 'dark', label: 'Dark' },
]

export function normalizeThemePreference(value: unknown): ThemePreference {
  return value === 'light' || value === 'dark' || value === 'system' ? value : 'system'
}

export function readStoredTheme(storage?: Pick<Storage, 'getItem'> | null): ThemePreference {
  try {
    const source = storage === undefined ? globalThis.localStorage : storage
    return normalizeThemePreference(source?.getItem(THEME_STORAGE_KEY))
  } catch {
    return 'system'
  }
}

export function writeStoredTheme(preference: ThemePreference, storage?: Pick<Storage, 'setItem'> | null) {
  try {
    const target = storage === undefined ? globalThis.localStorage : storage
    target?.setItem(THEME_STORAGE_KEY, preference)
  } catch {
    // Storage may be unavailable (private mode); the preference then lasts for this session only.
  }
}

export function resolveIsDark(preference: ThemePreference, systemPrefersDark: boolean): boolean {
  return preference === 'dark' || (preference === 'system' && systemPrefersDark)
}

export function formatRelativeTime(then: Date | undefined, nowMs: number): string {
  if (!then) return 'never'
  const seconds = Math.max(0, Math.round((nowMs - then.getTime()) / 1000))
  if (seconds < 5) return 'just now'
  if (seconds < 60) return `${seconds}s ago`
  const minutes = Math.floor(seconds / 60)
  if (minutes < 60) return `${minutes}m ago`
  return `${Math.floor(minutes / 60)}h ago`
}
